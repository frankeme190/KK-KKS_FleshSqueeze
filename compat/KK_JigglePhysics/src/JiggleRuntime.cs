using System;
using System.Collections.Generic;
using System.Diagnostics;
using Studio;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleRuntime
    {
        private readonly List<JiggleCharacterBinding> _characters = new List<JiggleCharacterBinding>();
        private readonly List<PendingRestore> _pendingRestores = new List<PendingRestore>();
        private readonly List<SkinnedMeshRenderer> _rigRenderers = new List<SkinnedMeshRenderer>();
        private const int RigAuditInterval = 30;
        private int _pendingDynamicPoseSignals;
        private int _renderDepth;
        private int _restoreCompleted;
        private int _restoreUnresolved;
        private readonly Stopwatch _updateWatch = new Stopwatch();
        public readonly JigglePerformanceStats Performance = new JigglePerformanceStats();
        public bool Enabled = true;
        public int SelectedCharacterIndex;
        public string Status = "请选择 Studio 角色并扫描。";

        public IList<JiggleCharacterBinding> Characters { get { return _characters; } }
        public JiggleCharacterBinding SelectedCharacter
        {
            get
            {
                return SelectedCharacterIndex >= 0 && SelectedCharacterIndex < _characters.Count
                    ? _characters[SelectedCharacterIndex]
                    : null;
            }
        }

        public void ScanSelected()
        {
            List<ObjectCtrlInfo> selected = JiggleStudioAdapter.GetSelectedObjects();
            int added = 0;
            int refreshed = 0;
            for (int i = 0; i < selected.Count; i++)
            {
                ObjectCtrlInfo info = selected[i];
                OCIChar character = info as OCIChar;
                if (character == null)
                    continue;
                int id = JiggleStudioAdapter.GetObjectId(info);
                GameObject root = JiggleStudioAdapter.GetRootObject(info);
                if (root == null)
                    continue;
                JiggleCharacterBinding existing = FindCharacter(id);
                if (existing != null && existing.StudioOwner == info)
                {
                    existing.SuspendRig();
                    existing.NextRigAuditFrame = Time.frameCount;
                    refreshed++;
                    continue;
                }
                if (existing != null)
                {
                    existing.RestoreOriginal();
                    _characters.Remove(existing);
                }
                if (_pendingRestores.Exists(pending => pending.ObjectInfo == info))
                    continue;
                JiggleCharacterBinding binding = new JiggleCharacterBinding(id, root, root.name);
                binding.StudioOwner = info;
                ulong signature = IsReady(info) ? GetRigSignature(root) : 0;
                if (signature != 0)
                {
                    binding.ScanRenderers();
                    binding.RigSignature = signature;
                    binding.NextRigAuditFrame = NextRigAudit(Time.frameCount, id);
                }
                else
                    binding.SuspendRig();
                _characters.Add(binding);
                added++;
            }
            if (_characters.Count > 0 && SelectedCharacterIndex >= _characters.Count)
                SelectedCharacterIndex = 0;
            Status = "扫描完成：新增 " + added + "，刷新 " + refreshed + " 个角色。";
            if (added == 0 && refreshed == 0)
                Status = "未在 Studio 当前选择中找到角色。";
        }

        public void Update(float deltaTime, bool playerLoopFallback)
        {
            Performance.ResetFrame();
            Performance.CaptureActive = JiggleBlenderFrameClock.IsCaptureActive;
            Performance.CaptureFrameRate = JiggleBlenderFrameClock.CaptureFrameRate;
            Performance.SamplingStage = playerLoopFallback
                ? "LateUpdate fallback (capture determinism limited)"
                : JiggleFrameDriver.SamplingStage;
            Performance.DynamicPoseSignals = _pendingDynamicPoseSignals;
            _pendingDynamicPoseSignals = 0;
            UpdateBindings(Time.frameCount);
            if (!Enabled)
                return;
            Stopwatch watch = _updateWatch;
            watch.Restart();
            try { JiggleFleshSqueezeCompatibility.PreparePhysics(); }
            catch (Exception ex) { Performance.LastError = "FleshSqueeze pause: " + ex.Message; }
            double phase = watch.Elapsed.TotalMilliseconds;
            Performance.InputMilliseconds = (float)phase;
            for (int i = 0; i < _characters.Count; i++)
            {
                JiggleCharacterBinding character = _characters[i];
                if (character == null || !character.Enabled || !character.IsValid)
                    continue;
                try
                {
                    character.Update(deltaTime, Performance,
                        JiggleBlenderFrameClock.IsCaptureActive, JiggleBlenderFrameClock.CaptureFrameRate);
                    Performance.ActiveCharacters++;
                }
                catch (Exception ex)
                {
                    character.LastError = ex.GetType().Name + ": " + ex.Message;
                    Performance.LastError = character.LastError;
                }
            }
            Performance.SimulationMilliseconds = (float)(watch.Elapsed.TotalMilliseconds - phase);
            phase = watch.Elapsed.TotalMilliseconds;
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null && _characters[i].Enabled && _characters[i].IsValid)
                    try { _characters[i].PrepareSurfaceInputs(); }
                    catch (Exception ex) { _characters[i].LastError = ex.Message; Performance.LastError = ex.Message; }
            Performance.InputMilliseconds += (float)(watch.Elapsed.TotalMilliseconds - phase);
            phase = watch.Elapsed.TotalMilliseconds;
            try { JiggleFleshSqueezeCompatibility.EvaluateSurface(); }
            catch (Exception ex) { Performance.LastError = "FleshSqueeze: " + ex.Message; }
            Performance.FleshSqueezeMilliseconds = (float)(watch.Elapsed.TotalMilliseconds - phase);
            phase = watch.Elapsed.TotalMilliseconds;
            for (int i = 0; i < _characters.Count; i++)
            {
                var character = _characters[i];
                if (character == null || !character.Enabled || !character.IsValid) continue;
                try { character.Present(Performance); }
                catch (Exception ex) { character.LastError = ex.Message; Performance.LastError = ex.Message; }
            }
            Performance.RendererMilliseconds = Mathf.Max(0f, (float)(watch.Elapsed.TotalMilliseconds - phase)
                - Performance.BakeMilliseconds - Performance.SurfaceMilliseconds
                - Performance.FusedSurfaceMilliseconds - Performance.VertexMilliseconds - Performance.UploadMilliseconds);
            phase = watch.Elapsed.TotalMilliseconds;
            try { JiggleFleshSqueezeCompatibility.PresentationComplete(); }
            catch (Exception ex) { Performance.LastError = "FleshSqueeze display: " + ex.Message; }
            watch.Stop();
            Performance.SnapshotMilliseconds = (float)(watch.Elapsed.TotalMilliseconds - phase);
            Performance.TotalMilliseconds = (float)watch.Elapsed.TotalMilliseconds;
        }

        public void BeginRender()
        {
            if (!Enabled)
                return;
            _renderDepth++;
            if (_renderDepth != 1)
                return;
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null)
                    _characters[i].BeginRender();
        }

        public void EndRender()
        {
            if (_renderDepth <= 0)
                return;
            _renderDepth--;
            if (_renderDepth != 0)
                return;
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null)
                    _characters[i].EndRender();
        }

        public void NotifyDynamicPoseSignal()
        {
            _pendingDynamicPoseSignals++;
        }

        public void BeforeCharacterReload(ChaControl control)
        {
            if (control == null)
                return;
            for (int i = 0; i < _characters.Count; i++)
            {
                JiggleCharacterBinding binding = _characters[i];
                OCIChar owner = binding.StudioOwner as OCIChar;
                if (owner != null && owner.charInfo == control)
                {
                    binding.SuspendRig();
                    binding.RigStability = new JiggleRigStability();
                    binding.NextRigAuditFrame = Time.frameCount;
                }
            }
            for (int i = 0; i < _pendingRestores.Count; i++)
            {
                PendingRestore restore = _pendingRestores[i];
                OCIChar owner = restore.ObjectInfo as OCIChar;
                if (owner != null && owner.charInfo == control)
                {
                    restore.Stability = new JiggleRigStability();
                    restore.NextProbeFrame = Time.frameCount;
                }
            }
        }

        public void ResetAll()
        {
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null)
                    _characters[i].Reset();
            Status = "已重置所有 Jiggle 模拟。";
        }

        public void Clear()
        {
            _pendingRestores.Clear();
            EndRenderNow();
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null)
                    _characters[i].RestoreOriginal();
            _characters.Clear();
            SelectedCharacterIndex = 0;
            Status = "已清理 Jiggle 运行时。";
        }

        public void RemoveObject(ObjectCtrlInfo info)
        {
            if (info == null)
                return;
            bool removedPending = false;
            for (int i = _pendingRestores.Count - 1; i >= 0; i--)
            {
                PendingRestore pending = _pendingRestores[i];
                if (pending.ObjectInfo == info)
                {
                    _pendingRestores.RemoveAt(i);
                    _restoreUnresolved++;
                    removedPending = true;
                }
            }
            for (int i = _characters.Count - 1; i >= 0; i--)
            {
                if (_characters[i].StudioOwner == info)
                {
                    _characters[i].EndRenderNow();
                    _characters[i].RestoreOriginal();
                    _characters.RemoveAt(i);
                }
            }
            if (removedPending && _pendingRestores.Count == 0)
                FinishPendingRestore();
        }

        public JiggleSceneState CaptureState()
        {
            JiggleSceneState state = new JiggleSceneState();
            state.Enabled = Enabled;
            List<JiggleCharacterRecord> records = new List<JiggleCharacterRecord>(_characters.Count + _pendingRestores.Count);
            for (int i = 0; i < _characters.Count; i++)
                records.Add(_characters[i].ToRecord());
            for (int i = 0; i < _pendingRestores.Count; i++)
                if (FindCharacter(_pendingRestores[i].Record.StudioObjectId) == null)
                    records.Add(_pendingRestores[i].Record);
            state.Characters = records.ToArray();
            return state;
        }

        public void BeginRestoreState(JiggleSceneState state, IDictionary<int, ObjectCtrlInfo> loadedItems, bool import)
        {
            if (!import)
                Clear();
            if (state == null || state.Version != JiggleSceneState.CurrentVersion)
            {
                Status = "Ignored unsupported Jiggle scene data.";
                return;
            }
            if (!import)
                Enabled = state.Enabled;
            if (_pendingRestores.Count == 0)
            {
                _restoreCompleted = 0;
                _restoreUnresolved = 0;
            }
            if (state.Characters != null)
            {
                for (int i = 0; i < state.Characters.Length; i++)
                {
                    JiggleCharacterRecord record = state.Characters[i];
                    if (record == null)
                        continue;
                    ObjectCtrlInfo info = null;
                    if (loadedItems != null)
                        loadedItems.TryGetValue(record.StudioObjectId, out info);
                    if (info == null && !import)
                        info = JiggleStudioAdapter.FindObjectById(record.StudioObjectId);
                    if (info == null)
                    {
                        _restoreUnresolved++;
                        continue;
                    }
                    int actualId = JiggleStudioAdapter.GetObjectId(info);
                    if (actualId < 0)
                    {
                        _restoreUnresolved++;
                        continue;
                    }
                    _pendingRestores.RemoveAll(pending => pending.ObjectInfo == info);
                    _pendingRestores.Add(new PendingRestore(record, info, actualId));
                }
            }
            Status = "Jiggle scene restore queued: " + _pendingRestores.Count + " character(s).";
            if (_pendingRestores.Count == 0)
                FinishPendingRestore();
        }

        public void HandleObjectsCopied(IDictionary<int, ObjectCtrlInfo> copiedItems)
        {
            if (copiedItems == null || copiedItems.Count == 0)
                return;
            JiggleSceneState captured = CaptureState();
            List<JiggleCharacterRecord> records = new List<JiggleCharacterRecord>();
            for (int i = 0; captured.Characters != null && i < captured.Characters.Length; i++)
            {
                JiggleCharacterRecord record = captured.Characters[i];
                if (record != null && copiedItems.ContainsKey(record.StudioObjectId))
                    records.Add(record);
            }
            if (records.Count == 0)
                return;
            JiggleSceneState copiedState = new JiggleSceneState
            {
                Enabled = Enabled,
                Characters = records.ToArray()
            };
            BeginRestoreState(copiedState, copiedItems, true);
        }

        public JiggleCharacterBinding FindCharacter(int id)
        {
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null && _characters[i].StudioObjectId == id)
                    return _characters[i];
            return null;
        }

        internal void UpdateBindings(int frame)
        {
            ProcessPendingRestores(frame);
            MaintainBindings(frame);
        }

        private void MaintainBindings(int frame)
        {
            for (int i = _characters.Count - 1; i >= 0; i--)
            {
                JiggleCharacterBinding binding = _characters[i];
                if (frame < binding.NextRigAuditFrame && (binding.IsValid || binding.WaitingForRig))
                    continue;
                ObjectCtrlInfo owner = JiggleStudioAdapter.FindObjectById(binding.StudioObjectId);
                if (owner == null || owner != binding.StudioOwner)
                {
                    binding.RestoreOriginal();
                    _characters.RemoveAt(i);
                    continue;
                }
                GameObject root = JiggleStudioAdapter.GetRootObject(owner);
                ulong signature = IsReady(owner) ? GetRigSignature(root) : 0;
                if (!binding.WaitingForRig && root == binding.Root && signature != 0 && signature == binding.RigSignature)
                {
                    binding.NextRigAuditFrame = NextRigAudit(frame, binding.StudioObjectId);
                    continue;
                }
                binding.SuspendRig();
                if (!binding.RigStability.Observe(signature, frame))
                {
                    binding.NextRigAuditFrame = frame + (signature != 0 ? 1 : RigAuditInterval);
                    continue;
                }
                try { binding.BindRig(root, signature, NextRigAudit(frame, binding.StudioObjectId)); }
                catch (Exception ex)
                {
                    binding.LastError = "Character rig rebind: " + ex.Message;
                    binding.NextRigAuditFrame = frame + RigAuditInterval;
                }
            }
            if (SelectedCharacterIndex >= _characters.Count)
                SelectedCharacterIndex = Mathf.Max(0, _characters.Count - 1);
        }

        private static int NextRigAudit(int frame, int objectId)
        {
            int offset = objectId % RigAuditInterval - frame % RigAuditInterval;
            return frame + (offset > 0 ? offset : RigAuditInterval + offset);
        }

        public void EndRenderNow()
        {
            _renderDepth = 0;
            for (int i = 0; i < _characters.Count; i++)
                if (_characters[i] != null)
                    _characters[i].EndRenderNow();
        }

        private void ProcessPendingRestores(int frame)
        {
            if (_pendingRestores.Count == 0)
                return;
            for (int i = _pendingRestores.Count - 1; i >= 0; i--)
            {
                PendingRestore pending = _pendingRestores[i];
                if (frame < pending.NextProbeFrame)
                    continue;
                ObjectCtrlInfo owner = JiggleStudioAdapter.FindObjectById(pending.Record.StudioObjectId);
                if (owner != null && owner != pending.ObjectInfo)
                {
                    _restoreUnresolved++;
                    _pendingRestores.RemoveAt(i);
                    continue;
                }
                GameObject root = JiggleStudioAdapter.GetRootObject(pending.ObjectInfo);
                ulong signature = owner == pending.ObjectInfo && IsReady(owner) ? GetRigSignature(root) : 0;
                if (!pending.Stability.Observe(signature, frame))
                {
                    pending.NextProbeFrame = frame + (signature == 0 ? RigAuditInterval : 1);
                    continue;
                }

                string warning = null;
                if (TryRestoreRecord(pending.Record, pending.ObjectInfo, root, signature, frame, out warning))
                {
                    _restoreCompleted++;
                    _pendingRestores.RemoveAt(i);
                }
                else
                {
                    pending.Stability = new JiggleRigStability();
                    pending.NextProbeFrame = frame + RigAuditInterval;
                }
                if (!string.IsNullOrEmpty(warning))
                    Performance.LastError = warning;
            }
            if (_pendingRestores.Count == 0)
                FinishPendingRestore();
        }

        private bool TryRestoreRecord(JiggleCharacterRecord record, ObjectCtrlInfo info, GameObject root,
            ulong signature, int frame, out string warning)
        {
            warning = null;
            if (record == null || info == null || root == null)
            {
                warning = "Scene restore record has no Studio object or character root.";
                return false;
            }
            int actualId = JiggleStudioAdapter.GetObjectId(info);
            if (actualId < 0)
            {
                warning = "Scene restore could not resolve the new Studio object id.";
                return false;
            }
            JiggleCharacterBinding existing = FindCharacter(actualId);
            if (existing != null)
            {
                existing.EndRenderNow();
                existing.RestoreOriginal();
                _characters.Remove(existing);
            }

            JiggleCharacterBinding binding = new JiggleCharacterBinding(actualId, root, root.name);
            binding.StudioOwner = info;
            try
            {
                binding.ScanRenderers();
                int missingBones = 0;
                int invalidBones = 0;
                int missingRenderers = 0;
                int invalidRenderers = 0;
                if (record.Bones != null)
                {
                    for (int i = 0; i < record.Bones.Length; i++)
                    {
                        JiggleBoneRecord bone = record.Bones[i];
                        if (bone == null || string.IsNullOrEmpty(bone.BonePath)
                            || JiggleStudioAdapter.FindByCanonicalPath(root.transform, bone.BonePath) == null)
                        {
                            missingBones++;
                            continue;
                        }
                        JiggleBoneSettings restoredSettings = bone.Parameters != null ? bone.Parameters.ToSettings() : null;
                        string validationError;
                        if (restoredSettings == null || !restoredSettings.TryValidate(out validationError))
                            invalidBones++;
                    }
                }
                if (record.Renderers != null)
                {
                    for (int i = 0; i < record.Renderers.Length; i++)
                    {
                        JiggleRendererRecord renderer = record.Renderers[i];
                        string rendererValidationError;
                        if (renderer == null || renderer.RendererPath == null
                            || renderer.RendererKind != (int)JiggleRendererKind.SkinnedMeshRenderer
                            || renderer.Settings == null
                            || !renderer.Settings.TryValidate(out rendererValidationError))
                        {
                            invalidRenderers++;
                            continue;
                        }
                        bool found = false;
                        for (int j = 0; j < binding.Renderers.Count; j++)
                        {
                            if (binding.Renderers[j].Path == renderer.RendererPath)
                            {
                                found = true;
                                break;
                            }
                        }
                        if (!found)
                            missingRenderers++;
                    }
                }
                binding.ApplyRecord(record);
                binding.Rebuild();
                binding.RigSignature = signature;
                binding.NextRigAuditFrame = NextRigAudit(frame, actualId);
                if (missingBones > 0 || invalidBones > 0 || missingRenderers > 0 || invalidRenderers > 0)
                {
                    warning = "Partial Jiggle restore for " + binding.DisplayName + ": "
                        + missingBones + " missing bone path(s), " + invalidBones + " invalid bone setting(s), "
                        + missingRenderers + " missing renderer path(s), " + invalidRenderers + " invalid renderer setting(s).";
                    binding.LastError = warning;
                }
                _characters.Add(binding);
                return true;
            }
            catch (Exception ex)
            {
                binding.RestoreOriginal();
                warning = "Jiggle restore failed for object " + actualId + ": " + ex.Message;
                return false;
            }
        }

        private static bool IsReady(ObjectCtrlInfo info)
        {
            OCIChar character = info as OCIChar;
            return character == null || (character.charInfo != null && character.charInfo.loadEnd);
        }

        private ulong GetRigSignature(GameObject root)
        {
            if (root == null)
                return 0;
            root.GetComponentsInChildren(true, _rigRenderers);
            bool hasBones = false;
            unchecked
            {
                ulong hash = Mix(14695981039346656037UL, root.GetInstanceID());
                for (int i = 0; i < _rigRenderers.Count; i++)
                {
                    SkinnedMeshRenderer renderer = _rigRenderers[i];
                    if (renderer == null || renderer.sharedMesh == null
                        || renderer.GetComponent<JiggleProxyMarker>() != null
                        || JiggleFleshSqueezeCompatibility.IsHelper(renderer.transform))
                        continue;
                    Transform[] bones = renderer.bones;
                    hash = Mix(hash, renderer.GetInstanceID());
                    hash = Mix(hash, ObjectId(renderer.transform.parent));
                    hash = Mix(hash, ObjectId(renderer.rootBone));
                    hash = Mix(hash, bones != null ? bones.Length : 0);
                    for (int boneIndex = 0; bones != null && boneIndex < bones.Length; boneIndex++)
                    {
                        int boneId = ObjectId(bones[boneIndex]);
                        hasBones |= boneId != 0;
                        hash = Mix(hash, boneId);
                    }
                }
                _rigRenderers.Clear();
                return hasBones ? (hash == 0 ? 1UL : hash) : 0;
            }
        }

        private static int ObjectId(UnityEngine.Object obj)
        {
            return obj != null ? obj.GetInstanceID() : 0;
        }

        private static ulong Mix(ulong signature, int id)
        {
            return unchecked((signature ^ (uint)id) * 1099511628211UL);
        }

        private void FinishPendingRestore()
        {
            Status = "Scene restore: " + _restoreCompleted + " restored, " + _restoreUnresolved + " unresolved.";
            if (_characters.Count > 0 && SelectedCharacterIndex >= _characters.Count)
                SelectedCharacterIndex = 0;
        }

        private sealed class PendingRestore
        {
            public readonly JiggleCharacterRecord Record;
            public readonly ObjectCtrlInfo ObjectInfo;
            public JiggleRigStability Stability;
            public int NextProbeFrame;

            public PendingRestore(JiggleCharacterRecord record, ObjectCtrlInfo objectInfo, int actualId)
            {
                Record = record.WithObjectId(actualId);
                ObjectInfo = objectInfo;
            }
        }

    }
}
