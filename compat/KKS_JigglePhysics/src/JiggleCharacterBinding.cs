using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleBoneCatalogEntry
    {
        public readonly string Path;
        public readonly string ShortName;
        public readonly Transform Transform;

        public JiggleBoneCatalogEntry(string path, string shortName, Transform transform)
        {
            Path = path ?? string.Empty;
            ShortName = shortName ?? string.Empty;
            Transform = transform;
        }
    }

    internal sealed class JiggleCharacterBinding
    {
        private readonly Dictionary<string, JiggleBoneSettings> _boneSettings = new Dictionary<string, JiggleBoneSettings>(StringComparer.Ordinal);
        private readonly Dictionary<Transform, JiggleParticle> _particlesByBone = new Dictionary<Transform, JiggleParticle>();
        private readonly Dictionary<Transform, JiggleBoneGeometry> _geometryByBone = new Dictionary<Transform, JiggleBoneGeometry>();
        private JiggleParticle[] _outputParticles = new JiggleParticle[0];
        private Matrix4x4[] _boneDeltas = new Matrix4x4[0];
        private readonly List<JiggleParticle> _particles = new List<JiggleParticle>();
        private readonly List<JiggleRendererBinding> _renderers = new List<JiggleRendererBinding>();
        private readonly Dictionary<string, JiggleRendererSettings> _rendererSettings =
            new Dictionary<string, JiggleRendererSettings>(StringComparer.Ordinal);
        private readonly List<JiggleBoneCatalogEntry> _boneCatalog = new List<JiggleBoneCatalogEntry>();
        private readonly Dictionary<string, JiggleBoneCatalogEntry> _boneCatalogByPath =
            new Dictionary<string, JiggleBoneCatalogEntry>(StringComparer.Ordinal);
        private readonly JiggleSolver _solver = new JiggleSolver();
        private readonly JiggleAnimatedPoseSnapshot _snapshot = new JiggleAnimatedPoseSnapshot();
        private readonly JiggleFastRig _fastRig;
        private readonly JiggleBlenderFrameClock _frameClock = new JiggleBlenderFrameClock();
        private readonly JiggleRendererOutputClock _outputClock = new JiggleRendererOutputClock();
        private bool _built;
        private int _enabledBoneCount;
        private bool _updateOutput, _editingPaused;
        private bool _hasPreviousRootMatrix;
        private Matrix4x4 _previousRootMatrix = Matrix4x4.identity;

        public int StudioObjectId { get; private set; }
        public string DisplayName { get; private set; }
        public GameObject Root { get; private set; }
        public bool Enabled = true;
        public bool OnlyMarkedColliders = true;
        public int CollisionLayerMask = -1;
        public JiggleFrameRate BlenderSimulationRate = JiggleFrameRate.Hz60;
        public JiggleFrameRate RendererOutputRate = JiggleFrameRate.Hz60;
        public Vector3 Gravity = new Vector3(0f, -9.81f, 0f);
        public bool WindEnabled;
        public Vector3 WindDirection = Vector3.right;
        public float WindSpeed = 0.5f;
        public float WindTurbulence = 2f;
        public float WindEvolution = 0.1f;
        public float TeleportDistance = 5f;
        public float TeleportAngle = 150f;
        public float TeleportScaleRatio = 2f;
        public string LastError = string.Empty;
        public string LastResetReason = string.Empty;
        public string SamplingStage = "Waiting for PlayerLoop";

        public IList<JiggleParticle> Particles { get { return _particles; } }
        public IList<JiggleRendererBinding> Renderers { get { return _renderers; } }
        public IList<JiggleBoneCatalogEntry> BoneCatalog { get { return _boneCatalog; } }
        public int BoneCatalogRevision { get; private set; }
        public int BoneCount { get { return _particlesByBone.Count; } }
        public int EnabledBoneCount { get { return _enabledBoneCount; } }
        public int ColliderCount { get { return _solver.ColliderCount; } }
        public int MeshColliderFallbackCount { get { return _solver.MeshColliderFallbackCount; } }
        public int NonUniformColliderCount { get { return _solver.NonUniformColliderCount; } }
        public bool HasJiggleBones { get { return _enabledBoneCount > 0; } }
        public JiggleFastRig FastRig { get { return _fastRig; } }
        public ObjectCtrlInfo StudioOwner;
        public ulong RigSignature;
        public int NextRigAuditFrame;
        public JiggleRigStability RigStability;
        public bool WaitingForRig { get; private set; }

        public JiggleCharacterBinding(int studioObjectId, GameObject root, string displayName)
        {
            StudioObjectId = studioObjectId;
            Root = root;
            DisplayName = string.IsNullOrEmpty(displayName) ? (root != null ? root.name : "Character") : displayName;
            _fastRig = new JiggleFastRig(this);
        }

        public bool IsValid
        {
            get { return Root != null && Root.transform != null; }
        }

        public void ScanRenderers()
        {
            if (!IsValid)
                return;
            for (int i = 0; i < _renderers.Count; i++)
            {
                JiggleRendererBinding binding = _renderers[i];
                if (binding != null)
                {
                    _rendererSettings[binding.Path] = binding.Settings;
                    binding.Destroy();
                }
            }
            _renderers.Clear();
            SkinnedMeshRenderer[] renderers = Root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                SkinnedMeshRenderer renderer = renderers[i];
                if (renderer == null || JiggleFleshSqueezeCompatibility.IsHelper(renderer.transform) || renderer.sharedMesh == null
                    || renderer.GetComponent<JiggleProxyMarker>() != null)
                    continue;
                string path = JiggleStudioAdapter.RelativePath(Root.transform, renderer.transform);
                JiggleRendererSettings settings;
                if (!_rendererSettings.TryGetValue(path, out settings))
                    settings = new JiggleRendererSettings();
                _renderers.Add(new JiggleRendererBinding(this, renderer, path, settings));
            }
            RebuildBoneCatalog();
            _built = false;
        }

        public void SuspendRig()
        {
            if (WaitingForRig)
                return;
            WaitingForRig = true;
            RigStability = new JiggleRigStability();
            NextRigAuditFrame = Time.frameCount;
            _built = false;
            _updateOutput = false;
            LastError = "Character renderers are being rebound.";
            for (int i = 0; i < _renderers.Count; i++)
                _renderers[i].ReleaseProxy();
            _fastRig.Destroy();
        }

        public void BindRig(GameObject root, ulong signature, int nextAuditFrame)
        {
            Root = root;
            ScanRenderers();
            WaitingForRig = false;
            try
            {
                Rebuild();
                RigSignature = signature;
                NextRigAuditFrame = nextAuditFrame;
            }
            catch
            {
                SuspendRig();
                throw;
            }
        }

        public bool TryGetBoneCatalogEntry(string bonePath, out JiggleBoneCatalogEntry entry)
        {
            if (string.IsNullOrEmpty(bonePath))
            {
                entry = null;
                return false;
            }
            return _boneCatalogByPath.TryGetValue(bonePath, out entry) && entry != null && entry.Transform != null;
        }

        public bool TryGetBoneSettings(string bonePath, out JiggleBoneSettings settings)
        {
            if (string.IsNullOrEmpty(bonePath))
            {
                settings = null;
                return false;
            }
            return _boneSettings.TryGetValue(bonePath, out settings) && settings != null;
        }

        public JiggleBoneSettings GetBoneSettings(string bonePath)
        {
            if (string.IsNullOrEmpty(bonePath))
                return null;
            JiggleBoneSettings settings;
            if (!_boneSettings.TryGetValue(bonePath, out settings))
            {
                settings = new JiggleBoneSettings();
                _boneSettings[bonePath] = settings;
            }
            return settings;
        }

        public bool TryApplyBoneSettings(IList<string> bonePaths, JiggleBoneSettings settings, out string error)
        {
            if (bonePaths == null || bonePaths.Count == 0)
            {
                error = "Select at least one bone.";
                return false;
            }
            if (settings == null)
            {
                error = "Bone settings are required.";
                return false;
            }
            if (!settings.TryValidate(out error))
                return false;

            List<string> targets = new List<string>();
            HashSet<string> unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bonePaths.Count; i++)
            {
                string path = bonePaths[i];
                if (string.IsNullOrEmpty(path) || !unique.Add(path))
                    continue;
                JiggleBoneCatalogEntry ignored;
                if (!TryGetBoneCatalogEntry(path, out ignored))
                {
                    error = "Bone path is no longer valid: " + path;
                    return false;
                }
                targets.Add(path);
            }
            if (targets.Count == 0)
            {
                error = "No valid target bones were selected.";
                return false;
            }

            Dictionary<string, JiggleBoneSettings> previous = new Dictionary<string, JiggleBoneSettings>(StringComparer.Ordinal);
            for (int i = 0; i < targets.Count; i++)
            {
                JiggleBoneSettings current;
                if (_boneSettings.TryGetValue(targets[i], out current) && current != null)
                    previous[targets[i]] = current.Clone();
                else
                    previous[targets[i]] = null;
            }
            try
            {
                JiggleBoneSettings clean = JiggleBoneParameterData.FromSettings(settings).ToSettings();
                for (int i = 0; i < targets.Count; i++)
                    _boneSettings[targets[i]] = clean.Clone();
                _built = false;
                Rebuild();
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    JiggleBoneSettings old = previous[targets[i]];
                    if (old == null)
                        _boneSettings.Remove(targets[i]);
                    else
                        _boneSettings[targets[i]] = old;
                }
                try
                {
                    _built = false;
                    Rebuild();
                }
                catch (Exception rollbackException)
                {
                    error = "Batch apply failed: " + ex.Message + " Rollback rebuild also failed: " + rollbackException.Message;
                    return false;
                }
                error = "Batch apply failed and was rolled back: " + ex.Message;
                return false;
            }
        }

        public bool TrySetBonesEnabled(IList<string> bonePaths, bool enabled, out string error)
        {
            if (bonePaths == null || bonePaths.Count == 0)
            {
                error = "Select at least one bone.";
                return false;
            }
            List<string> targets = new List<string>();
            HashSet<string> unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bonePaths.Count; i++)
            {
                string path = bonePaths[i];
                if (string.IsNullOrEmpty(path) || !unique.Add(path))
                    continue;
                JiggleBoneCatalogEntry ignored;
                if (!TryGetBoneCatalogEntry(path, out ignored))
                {
                    error = "Bone path is no longer valid: " + path;
                    return false;
                }
                targets.Add(path);
            }
            if (targets.Count == 0)
            {
                error = "No valid target bones were selected.";
                return false;
            }

            Dictionary<string, JiggleBoneSettings> previous = new Dictionary<string, JiggleBoneSettings>(StringComparer.Ordinal);
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    JiggleBoneSettings current = GetBoneSettings(targets[i]);
                    previous[targets[i]] = current.Clone();
                    JiggleBoneSettings changed = current.Clone();
                    changed.Enabled = enabled;
                    _boneSettings[targets[i]] = changed;
                }
                _built = false;
                Rebuild();
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                foreach (KeyValuePair<string, JiggleBoneSettings> pair in previous)
                    _boneSettings[pair.Key] = pair.Value;
                try
                {
                    _built = false;
                    Rebuild();
                }
                catch (Exception rollbackException)
                {
                    error = "Batch enable failed: " + ex.Message + " Rollback rebuild also failed: " + rollbackException.Message;
                    return false;
                }
                error = "Batch enable failed and was rolled back: " + ex.Message;
                return false;
            }
        }

        public string GetGeometryWarning(string bonePath)
        {
            JiggleBoneCatalogEntry entry;
            Transform bone = TryGetBoneCatalogEntry(bonePath, out entry) ? entry.Transform : null;
            JiggleBoneGeometry geometry;
            if (bone == null || !_geometryByBone.TryGetValue(bone, out geometry))
                return string.Empty;
            Vector3 ignored = geometry.TailWorld;
            return geometry.Warning;
        }

        public bool GetResolvedConnected(string bonePath)
        {
            JiggleBoneCatalogEntry entry;
            Transform bone = TryGetBoneCatalogEntry(bonePath, out entry) ? entry.Transform : null;
            JiggleBoneGeometry geometry;
            JiggleBoneGeometry parent;
            return bone != null
                && _geometryByBone.TryGetValue(bone, out geometry)
                && bone.parent != null
                && _geometryByBone.TryGetValue(bone.parent, out parent)
                && geometry.ResolveConnected(parent);
        }

        public void Rebuild()
        {
            if (WaitingForRig)
                return;
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null)
                    _renderers[i].ReleaseProxy();
            _particles.Clear();
            _fastRig.Destroy();
            _particlesByBone.Clear();
            _geometryByBone.Clear();
            _outputParticles = new JiggleParticle[0];
            _boneDeltas = new Matrix4x4[0];
            _enabledBoneCount = 0;
            if (!IsValid)
                return;
            _snapshot.Capture(Root.transform);
            foreach (KeyValuePair<string, JiggleBoneSettings> pair in _boneSettings)
            {
                if (pair.Value != null)
                {
                    pair.Value.Clamp();
                    if (pair.Value.Enabled)
                        _enabledBoneCount++;
                }
            }

            JiggleTreeBuilder builder = new JiggleTreeBuilder(Root.transform, _boneSettings, _snapshot);
            builder.Build(_particles, _particlesByBone, _geometryByBone);
            ConfigureSnapshotScope();
            BuildOutputCache();
            _solver.SetParticles(_particles);
            ConfigureSolver();
            _solver.Reset();
            for (int i = 0; i < _renderers.Count; i++)
                _renderers[i].Rebuild();
            RebuildBoneCatalog();
            _built = true;
            _frameClock.Reset();
            _outputClock.Reset();
            _previousRootMatrix = _snapshot.RootWorldMatrix;
            _hasPreviousRootMatrix = true;
            LastError = string.Empty;
            LastResetReason = string.Empty;
        }

        private void RebuildBoneCatalog()
        {
            HashSet<Transform> uniqueBones = new HashSet<Transform>();
            for (int i = 0; i < _renderers.Count; i++)
            {
                JiggleRendererBinding renderer = _renderers[i];
                if (renderer != null)
                    renderer.AppendBoneTransforms(uniqueBones);
            }

            _boneCatalog.Clear();
            _boneCatalogByPath.Clear();
            Transform root = Root != null ? Root.transform : null;
            foreach (Transform bone in uniqueBones)
            {
                if (bone == null || root == null)
                    continue;
                string path = JiggleStudioAdapter.CanonicalPath(root, bone);
                if (string.IsNullOrEmpty(path) || _boneCatalogByPath.ContainsKey(path))
                    continue;
                JiggleBoneCatalogEntry entry = new JiggleBoneCatalogEntry(
                    path, JiggleStudioAdapter.ShortName(path, bone), bone);
                _boneCatalog.Add(entry);
                _boneCatalogByPath.Add(path, entry);
            }
            _boneCatalog.Sort(delegate(JiggleBoneCatalogEntry left, JiggleBoneCatalogEntry right)
            {
                return StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path);
            });
            BoneCatalogRevision++;
        }

        public void Update(float deltaTime, JigglePerformanceStats stats, bool captureActive, int captureRate)
        {
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null) _renderers[i].BeginFrameStats();
            _updateOutput = false;
            if (!Enabled || !IsValid || WaitingForRig)
                return;
            if (!_built)
                Rebuild();
            if (!_built || !HasJiggleBones)
                return;

            if (JiggleFleshSqueezeCompatibility.IsPaused(Root))
            {
                _editingPaused = true;
                return;
            }

            _snapshot.Capture(Root.transform);
            if (_editingPaused)
            {
                _editingPaused = false;
                _frameClock.Reset();
                _outputClock.Reset();
            }
            if (_snapshot.LayoutChanged)
            {
                SuspendRig();
                return;
            }
            bool teleportReset = DetectTeleport();
            if (teleportReset)
            {
                _solver.Reset();
                _frameClock.Reset();
                _outputClock.Reset();
            }
            ConfigureSolver();
            int simulationRate = Mathf.Max(1, (int)BlenderSimulationRate);
            float step = 1f / simulationRate;
            JiggleBlenderFrameAdvance advance = _frameClock.Advance(
                Mathf.Max(0f, deltaTime), simulationRate, captureActive, captureRate);
            int steps = advance.StepCount;

            // Blender evaluates the current animation pose once, then reuses that final pose
            // for every catch-up physics frame in jiggle_simulate(framecount).
            _snapshot.UseCurrentPose();
            _solver.ReadAnimatedPose(false);
            _solver.SetCollisionInterpolation(1f);
            if (!_solver.PrepareColliders(captureActive, false))
                _solver.RefreshCurrentColliderTransforms();
            for (int index = 0; index < steps; index++)
                _solver.Step(step, advance.FirstLogicalFrame + index);

            // Blender applies the pose once after the complete framecount loop. On repeated
            // logical frames we refresh matrices without advancing rolling_error.
            _solver.ReadAnimatedPose(false);
            _solver.RefreshOutputPose(steps == 0);
            RefreshBoneDeltas();

            bool updateOutput = _outputClock.Advance(
                Mathf.Max(0f, deltaTime), (int)RendererOutputRate, captureActive, captureRate);
            if (updateOutput)
                _fastRig.ApplyPose();
            _updateOutput = updateOutput;
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null) _renderers[i].NotifyPoseUpdated();

            _previousRootMatrix = _snapshot.RootWorldMatrix;
            _hasPreviousRootMatrix = true;
            SamplingStage = captureActive
                ? "PlayerLoop/EndOfPreLateUpdate Blender Exact capture"
                : "PlayerLoop/EndOfPreLateUpdate Blender Exact realtime";
            stats.LogicalSteps += steps;
            stats.LogicalFrameIndex = _frameClock.LogicalFrameIndex;
            stats.SkippedLogicalFrames += advance.SkippedForLargeJump;
            stats.OutputUpdated |= updateOutput;

            stats.ActiveBones += _particlesByBone.Count;
        }

        public void PrepareSurfaceInputs()
        {
            if (!Enabled || !_built) return;
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null && _renderers[i].Settings.Enabled)
                    _renderers[i].PrepareExternalInput();
        }

        public void Present(JigglePerformanceStats stats)
        {
            if (!Enabled || !_built || !HasJiggleBones) return;
            for (int i = 0; i < _renderers.Count; i++)
            {
                JiggleRendererBinding renderer = _renderers[i];
                if (renderer == null || !renderer.Settings.Enabled || !renderer.IsReady)
                    continue;
                if (_updateOutput || renderer.UpstreamDirty)
                    renderer.Update(stats);
                else
                    stats.SkippedUpdates++;
                stats.ActiveRenderers++;
                stats.AffectedVertices += renderer.AffectedVertexCount;
                stats.InputVertices += renderer.SourceVertexCount;
                stats.DisplayVertices += renderer.VertexCount;
                if (renderer.ActualMode == JiggleRenderMode.PostSkinProxy) stats.PostSkinRenderers++;
                else stats.FastRigRenderers++;
                stats.BoneTransformBuilds += renderer.FrameBoneTransformBuilds;
                stats.PostSkinInputVertices += renderer.FramePostSkinInputVertices;
            }
        }

        public void Reset()
        {
            _solver.Reset();
            _frameClock.Reset();
            _outputClock.Reset();
            RefreshBoneDeltas();
            _previousRootMatrix = _snapshot.RootWorldMatrix;
            _hasPreviousRootMatrix = true;
            for (int i = 0; i < _renderers.Count; i++)
                _renderers[i].Reset();
        }

        public void BeginRender()
        {
            if (!Enabled || !IsValid || WaitingForRig)
                return;
            if (StudioOwner != null && JiggleStudioAdapter.GetRootObject(StudioOwner) != Root)
            {
                SuspendRig();
                return;
            }
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null && _renderers[i].Settings.Enabled)
                    _renderers[i].BeginRender();
        }

        public void EndRender()
        {
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null)
                    _renderers[i].EndRender();
        }

        public void EndRenderNow()
        {
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null)
                    _renderers[i].EndRenderNow();
        }

        public bool TryGetParticle(Transform bone, out JiggleParticle particle)
        {
            return _particlesByBone.TryGetValue(bone, out particle);
        }

        public bool IsJiggleBone(Transform bone)
        {
            return bone != null && _particlesByBone.ContainsKey(bone);
        }

        public int GetSnapshotIndex(Transform bone)
        {
            return _snapshot.GetIndex(bone);
        }

        public Matrix4x4 GetBoneDelta(int snapshotIndex, JiggleParticle particle)
        {
            if (particle == null)
                return Matrix4x4.identity;
            int index = particle.OutputCacheIndex;
            return index >= 0 && index < _boneDeltas.Length
                ? _boneDeltas[index]
                : particle.SimulatedWorldMatrix * _snapshot.GetWorldMatrix(snapshotIndex).inverse;
        }

        public Matrix4x4 GetAnimatedWorldMatrix(int snapshotIndex)
        {
            return _snapshot.GetWorldMatrix(snapshotIndex);
        }

        public bool TryGetAnimatedLocalPose(int snapshotIndex, out JiggleAnimatedPoseSnapshot.LocalPose pose)
        {
            return _snapshot.TryGetLocalPose(snapshotIndex, out pose);
        }

        public Matrix4x4 GetOutputWorldMatrix(int snapshotIndex, JiggleParticle particle, Transform fallback)
        {
            if (particle != null)
                return particle.SimulatedWorldMatrix;
            return snapshotIndex >= 0
                ? _snapshot.GetWorldMatrix(snapshotIndex)
                : (fallback != null ? fallback.localToWorldMatrix : Matrix4x4.identity);
        }

        public void RestoreOriginal()
        {
            for (int i = 0; i < _renderers.Count; i++)
                _renderers[i].Destroy();
            _renderers.Clear();
            _fastRig.Destroy();
            _particles.Clear();
            _particlesByBone.Clear();
            _geometryByBone.Clear();
            _outputParticles = new JiggleParticle[0];
            _boneDeltas = new Matrix4x4[0];
            _built = false;
        }

        public JiggleCharacterRecord ToRecord()
        {
            List<JiggleBoneRecord> bones = new List<JiggleBoneRecord>();
            foreach (KeyValuePair<string, JiggleBoneSettings> pair in _boneSettings)
                bones.Add(new JiggleBoneRecord
                {
                    BonePath = pair.Key,
                    Parameters = JiggleBoneParameterData.FromSettings(pair.Value)
                });
            List<JiggleRendererRecord> renderers = new List<JiggleRendererRecord>();
            for (int i = 0; i < _renderers.Count; i++)
                _rendererSettings[_renderers[i].Path] = _renderers[i].Settings;
            foreach (KeyValuePair<string, JiggleRendererSettings> entry in _rendererSettings)
                renderers.Add(new JiggleRendererRecord
                {
                    RendererPath = entry.Key,
                    RendererKind = (int)JiggleRendererKind.SkinnedMeshRenderer,
                    Settings = entry.Value.Clone()
                });
            return new JiggleCharacterRecord
            {
                StudioObjectId = StudioObjectId,
                Enabled = Enabled,
                DisplayName = DisplayName,
                OnlyMarkedColliders = OnlyMarkedColliders,
                CollisionLayerMask = CollisionLayerMask,
                BlenderSimulationRate = BlenderSimulationRate,
                RendererOutputRate = RendererOutputRate,
                GravityX = Gravity.x,
                GravityY = Gravity.y,
                GravityZ = Gravity.z,
                WindEnabled = WindEnabled,
                WindX = WindDirection.x,
                WindY = WindDirection.y,
                WindZ = WindDirection.z,
                WindSpeed = WindSpeed,
                WindTurbulence = WindTurbulence,
                WindEvolution = WindEvolution,
                TeleportDistance = TeleportDistance,
                TeleportAngle = TeleportAngle,
                TeleportScaleRatio = TeleportScaleRatio,
                Bones = bones.ToArray(),
                Renderers = renderers.ToArray()
            };
        }

        public void ApplyRecord(JiggleCharacterRecord record)
        {
            if (record == null)
                return;
            Enabled = record.Enabled;
            OnlyMarkedColliders = record.OnlyMarkedColliders;
            CollisionLayerMask = record.CollisionLayerMask;
            Gravity = new Vector3(record.GravityX, record.GravityY, record.GravityZ);
            WindDirection = new Vector3(record.WindX, record.WindY, record.WindZ);
            WindSpeed = Mathf.Max(0f, record.WindSpeed);
            BlenderSimulationRate = IsValidRate(record.BlenderSimulationRate)
                ? record.BlenderSimulationRate
                : JiggleFrameRate.Hz60;
            RendererOutputRate = IsValidRate(record.RendererOutputRate)
                ? record.RendererOutputRate
                : JiggleFrameRate.Hz60;
            WindEnabled = record.WindEnabled;
            WindTurbulence = Mathf.Max(0f, record.WindTurbulence);
            WindEvolution = Mathf.Max(0f, record.WindEvolution);
            TeleportDistance = Mathf.Max(0.1f, record.TeleportDistance);
            TeleportAngle = Mathf.Clamp(record.TeleportAngle, 1f, 180f);
            TeleportScaleRatio = Mathf.Max(1.01f, record.TeleportScaleRatio);
            _boneSettings.Clear();
            if (record.Bones != null)
            {
                for (int i = 0; i < record.Bones.Length; i++)
                {
                    JiggleBoneRecord bone = record.Bones[i];
                    if (bone != null && !string.IsNullOrEmpty(bone.BonePath) && bone.Parameters != null)
                    {
                        JiggleBoneSettings settings = bone.Parameters.ToSettings();
                        string validationError;
                        if (settings.TryValidate(out validationError))
                            _boneSettings[bone.BonePath] = settings;
                    }
                }
            }
            _rendererSettings.Clear();
            if (record.Renderers != null)
            {
                for (int i = 0; i < record.Renderers.Length; i++)
                {
                    JiggleRendererRecord saved = record.Renderers[i];
                    string validationError;
                    if (saved != null && saved.RendererPath != null && saved.Settings != null
                        && saved.RendererKind == (int)JiggleRendererKind.SkinnedMeshRenderer
                        && saved.Settings.TryValidate(out validationError))
                        _rendererSettings[saved.RendererPath] = saved.Settings.Clone();
                }
            }
            for (int i = 0; i < _renderers.Count; i++)
            {
                JiggleRendererSettings settings;
                _renderers[i].Settings = _rendererSettings.TryGetValue(_renderers[i].Path, out settings)
                    ? settings : new JiggleRendererSettings();
            }
            _built = false;
        }

        private void ConfigureSolver()
        {
            _solver.Configure(
                Gravity,
                OnlyMarkedColliders,
                CollisionLayerMask,
                WindEnabled,
                WindDirection,
                WindSpeed,
                WindTurbulence,
                WindEvolution);
        }

        private void ConfigureSnapshotScope()
        {
            HashSet<Transform> required = new HashSet<Transform>();
            required.Add(Root.transform);
            for (int i = 0; i < _particles.Count; i++)
            {
                JiggleParticle particle = _particles[i];
                if (particle != null && particle.Geometry != null)
                    particle.Geometry.AppendSnapshotTransforms(required);
            }
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null)
                    _renderers[i].AppendSnapshotTransforms(required);
            _snapshot.ConfigureRequiredTransforms(Root.transform, required);
            _snapshot.Capture(Root.transform);
            foreach (KeyValuePair<Transform, JiggleBoneGeometry> pair in _geometryByBone)
                if (pair.Value != null)
                    pair.Value.BindSnapshotIndices();
            for (int i = 0; i < _particles.Count; i++)
                if (_particles[i] != null)
                    _particles[i].BindSnapshotIndex();
        }

        private void BuildOutputCache()
        {
            _outputParticles = new JiggleParticle[_particlesByBone.Count];
            _boneDeltas = new Matrix4x4[_particlesByBone.Count];
            int index = 0;
            foreach (KeyValuePair<Transform, JiggleParticle> pair in _particlesByBone)
            {
                JiggleParticle particle = pair.Value;
                _outputParticles[index] = particle;
                if (particle != null)
                    particle.OutputCacheIndex = index;
                _boneDeltas[index] = Matrix4x4.identity;
                index++;
            }
        }

        private void RefreshBoneDeltas()
        {
            for (int i = 0; i < _outputParticles.Length; i++)
            {
                JiggleParticle particle = _outputParticles[i];
                _boneDeltas[i] = particle != null
                    ? particle.SimulatedWorldMatrix * particle.AnimatedWorldMatrix.inverse
                    : Matrix4x4.identity;
            }
        }

        private static bool IsValidRate(JiggleFrameRate rate)
        {
            return rate == JiggleFrameRate.Hz60 || rate == JiggleFrameRate.Hz30 || rate == JiggleFrameRate.Hz20;
        }

        private bool DetectTeleport()
        {
            if (!_hasPreviousRootMatrix)
                return false;
            float distance = Vector3.Distance(
                JiggleMatrixUtil.Position(_previousRootMatrix),
                JiggleMatrixUtil.Position(_snapshot.RootWorldMatrix));
            float angle = Quaternion.Angle(
                JiggleMatrixUtil.Rotation(_previousRootMatrix),
                JiggleMatrixUtil.Rotation(_snapshot.RootWorldMatrix));
            float scaleRatio = JiggleMatrixUtil.ScaleRatio(_previousRootMatrix, _snapshot.RootWorldMatrix);
            if (distance <= TeleportDistance && angle <= TeleportAngle && scaleRatio <= TeleportScaleRatio)
                return false;
            LastResetReason = "Teleport reset: " + distance.ToString("0.00") + "m, "
                + angle.ToString("0.0") + "deg, scale " + scaleRatio.ToString("0.00") + "x";
            return true;
        }

    }
}
