using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleRendererBinding
    {
        private struct AffectedVertexInfluences
        {
            public int VertexIndex;
            public int BoneIndex0;
            public int BoneIndex1;
            public int BoneIndex2;
            public int BoneIndex3;
            public float Weight0;
            public float Weight1;
            public float Weight2;
            public float Weight3;
        }

        private readonly JiggleCharacterBinding _character;
        private readonly SkinnedMeshRenderer _source;
        private readonly Mesh _bakeMesh;
        private readonly int _sourceTriangleCount;
        private Mesh _renderMesh;
        private JiggleProcessedMesh _processedMesh;
        private Mesh _runtimeMesh;
        private GameObject _proxyObject;
        private MeshRenderer _proxyRenderer;
        private MeshFilter _proxyFilter;
        private SkinnedMeshRenderer _proxySkinnedRenderer;
        private SkinnedMeshRenderer _postSampler;
        private GameObject _postSamplerObject;
        private BoneWeight[] _boneWeights = new BoneWeight[0];
        private Transform[] _sourceBones = new Transform[0];
        private JiggleParticle[] _sourceBoneParticles = new JiggleParticle[0];
        private int[] _sourceBoneSnapshotIndices = new int[0];
        private int[] _fastRigSourceIndices = new int[0];
        private Matrix4x4[] _cachedBoneDeltas = new Matrix4x4[0];
        private Matrix4x4[] _cachedNormalDeltas = new Matrix4x4[0];
        private bool[] _cachedBoneHasDelta = new bool[0];
        private readonly List<int> _affectedVertices = new List<int>();
        private AffectedVertexInfluences[] _affectedInfluences = new AffectedVertexInfluences[0];
        private int[] _surfaceInfluenceIndices = new int[0];
        private readonly List<Vector3> _bakedVertices = new List<Vector3>();
        private List<Vector3> _outputVertices;
        private readonly List<Vector3> _bakedNormals = new List<Vector3>();
        private List<Vector3> _outputNormals;
        private readonly List<Vector4> _bakedTangents = new List<Vector4>();
        private List<Vector4> _outputTangents;
        private readonly List<Vector3> _mappedVertices = new List<Vector3>();
        private readonly List<Vector3> _mappedNormals = new List<Vector3>();
        private readonly List<Vector4> _mappedTangents = new List<Vector4>();
        private bool _identitySurface;
        private int _physicalPoseRevision, _boneDeltaRevision = -1;
        public int FrameBoneTransformBuilds { get; private set; }
        public int FramePostSkinInputVertices { get; private set; }
        internal int SurfaceWorkerCount = Math.Min(4, Math.Max(1, Environment.ProcessorCount - 1));
        internal bool SurfaceFusionEnabled = true;
        private readonly ParallelOptions _surfaceParallelOptions = new ParallelOptions();
        private readonly Action<int> _surfaceRange;
        private readonly Action<int> _sampleRange, _mappingRange;
        private readonly Action<int> _fusedRange;
        private SurfaceResult[] _surfaceResults;
        private Matrix4x4 _surfaceLocalToWorld, _surfaceWorldToLocal, _surfaceNormalToWorld, _surfaceNormalToLocal;
        private bool _surfaceHasNormals, _surfaceHasTangents;
        private int _surfaceRanges;
        private Matrix4x4 _sampleToSource;
        private bool _sampleHasNormals, _sampleHasTangents, _sampleMappedIdentity;
        private int _sampleCount;

        private struct SurfaceResult
        {
            public Vector3 Position, Normal;
            public Vector4 Tangent;
        }
        private readonly List<Material> _sourceMaterials = new List<Material>();
        private readonly List<Material> _proxyMaterials = new List<Material>();
        private readonly List<Vector3> _fallbackNormals = new List<Vector3>();
        private readonly List<Vector4> _fallbackTangents = new List<Vector4>();
        private readonly List<BoneWeight> _fallbackWeights = new List<BoneWeight>();
        private readonly List<Matrix4x4> _fallbackBindposes = new List<Matrix4x4>();
        private Matrix4x4[] _fallbackSkinMatrices;
        private Matrix4x4[] _fallbackNormalMatrices;
        private readonly System.Diagnostics.Stopwatch _postSkinWatch = new System.Diagnostics.Stopwatch();
        private float[] _blendShapeWeights;
        private string _fastRigStatus;
        private bool _hasSurfaceStatus;
        private int _surfaceStatusFlags;
        private string _postSkinStatus;
        private bool _ready;
        private bool _topologyCopied;
        private bool _hadOriginalForceRenderingOff;
        private bool _originalForceRenderingOff;
        private bool _usingForceRenderingOff;
        private bool _originalEnabled;
        private bool _renderPassActive;
        private JiggleRenderMode _actualMode;
        private string _fallbackReason = string.Empty;
        private float _matrixError;
        private bool _outputValid;
        private bool _surfaceFallbackUsed;
        private int _sourceMeshId;
        private int _signatureVertexCount;
        private int _signatureSubMeshCount;
        private int _signatureRootBoneId;
        private Transform _sourceParent;
        private bool _upstreamDirty = true;
        private Transform[] _interopBones;
        private BoneWeight[] _interopWeights, _inputWeights;
        private Matrix4x4[][] _interopPost;
        private Vector3[][] _interopDisplayed;
        private int _interopPostFrame = -1, _poseRevision;
        private int _presentedRevision = -1, _presentedNormalsRevision = -1;
        private Matrix4x4 _presentedMatrix;
        private bool _presentedRecalculate;
        public int PresentedPositionUpdates { get; private set; }
        public int PresentedNormalUpdates { get; private set; }
        private readonly MaterialPropertyBlock _propertyBlock = new MaterialPropertyBlock();
        private Renderer _settingsTarget;
        private RendererState _rendererState;
        private bool _globalBlockEmpty;
        private readonly List<bool> _slotBlocksEmpty = new List<bool>();
        public bool UpstreamDirty { get { return _upstreamDirty; } }

        private struct RendererState
        {
            public int Shadows, Light, Reflection, Layer, Order, Motion;
            public bool Receive, Occlusion;
            public Transform Probe;
            public SkinQuality Quality;
            public Bounds Bounds;
            public bool Same(RendererState other)
            {
                return Shadows == other.Shadows && Light == other.Light && Reflection == other.Reflection
                    && Layer == other.Layer && Order == other.Order && Motion == other.Motion
                    && Receive == other.Receive && Occlusion == other.Occlusion && Probe == other.Probe
                    && Quality == other.Quality && Bounds.Equals(other.Bounds);
            }
        }

        public string Path { get; private set; }
        public string ShortName { get { return JiggleStudioAdapter.ShortName(Path, _source != null ? _source.transform : null); } }
        public JiggleRendererSettings Settings { get; set; }
        public int AffectedVertexCount { get { return _affectedVertices.Count; } }
        public int SourceVertexCount { get { return _source != null && _source.sharedMesh != null ? _source.sharedMesh.vertexCount : 0; } }
        public int VertexCount { get { return _renderMesh != null ? _renderMesh.vertexCount : SourceVertexCount; } }
        public int SourceTriangleCount { get { return _processedMesh != null ? _processedMesh.SourceTriangleCount : _sourceTriangleCount; } }
        public int TriangleCount { get { return _processedMesh != null ? _processedMesh.ResultTriangleCount : SourceTriangleCount; } }
        public int SeamGroupCount { get { return _processedMesh != null ? _processedMesh.SmoothingStats.SeamGroups : 0; } }
        public int SeamVertexCount { get { return _processedMesh != null ? _processedMesh.SmoothingStats.SeamVertices : 0; } }
        public string Status { get; private set; }
        public JiggleRenderMode ActualMode { get { return _actualMode; } }
        public string FallbackReason { get { return _fallbackReason; } }
        public float MatrixError { get { return _matrixError; } }
        public bool IsReady { get { return _ready; } }
        public bool HasJiggleBoneBindings
        {
            get
            {
                if (_source == null)
                    return false;
                for (int i = 0; i < _sourceBoneParticles.Length; i++)
                    if (_sourceBoneParticles[i] != null)
                        return true;
                return false;
            }
        }

        public void AppendBoneTransforms(ICollection<Transform> transforms)
        {
            if (transforms == null || _source == null)
                return;
            Transform[] bones = _sourceBones;
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null)
                    transforms.Add(bones[i]);
        }

        public void AppendSnapshotTransforms(ICollection<Transform> transforms)
        {
            if (transforms == null || _source == null)
                return;
            Transform[] bones = _source.bones ?? new Transform[0];
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null)
                    transforms.Add(bones[i]);
            Transform sourceRoot = _source.rootBone != null
                ? _source.rootBone
                : (bones.Length > 0 ? bones[0] : null);
            if (sourceRoot != null)
                transforms.Add(sourceRoot);
        }

        public JiggleRendererBinding(JiggleCharacterBinding character, SkinnedMeshRenderer source, string path, JiggleRendererSettings settings)
        {
            _surfaceRange = DeformSurfaceRange;
            _sampleRange = TransformSampleRange;
            _mappingRange = MapSurfaceRange;
            _fusedRange = FusedSurfaceRange;
            ConfigureSurfaceBuffers();
            _character = character;
            _source = source;
            Path = path ?? string.Empty;
            Settings = settings ?? new JiggleRendererSettings();
            Settings.Normalize();
            _bakeMesh = new Mesh();
            _bakeMesh.name = "KKS Jiggle Bake " + Path;
            _sourceTriangleCount = CountTriangles(source != null ? source.sharedMesh : null);
            _sourceBones = source != null ? (source.bones ?? new Transform[0]) : new Transform[0];
            CaptureSourceSignature();
        }

        public void Rebuild()
        {
            DestroyProxyObjects();
            _affectedVertices.Clear();
            _affectedInfluences = new AffectedVertexInfluences[0];
            _surfaceInfluenceIndices = new int[0];
            _fallbackReason = string.Empty;
            _matrixError = 0f;
            _outputValid = false;
            _surfaceFallbackUsed = false;
            CaptureSourceSignature();
            if (!_character.HasJiggleBones)
            {
                Status = "等待启用 Jiggle 骨骼。";
                _ready = false;
                return;
            }
            if (_source == null || _source.sharedMesh == null)
            {
                Status = "Missing source SkinnedMeshRenderer or mesh.";
                _ready = false;
                return;
            }
            _sourceBones = _source.bones ?? new Transform[0];
            BuildBoneLookupCache();
            _cachedBoneDeltas = new Matrix4x4[_sourceBones.Length];
            _cachedNormalDeltas = new Matrix4x4[_sourceBones.Length];
            _cachedBoneHasDelta = new bool[_sourceBones.Length];
            if (!HasJiggleBoneBindings)
            {
                Status = "Renderer has no bones in the active jiggle tree.";
                _ready = false;
                return;
            }
            bool processMesh = Settings.SubdivisionLevel > 0
                || Settings.WeightSmoothing != JiggleWeightSmoothingMode.InterpolateOnly;
            if (processMesh)
            {
                Transform[] sourceBones = _sourceBones;
                bool[] jiggleBones = new bool[sourceBones.Length];
                for (int i = 0; i < sourceBones.Length; i++)
                    jiggleBones[i] = sourceBones[i] != null && _character.IsJiggleBone(sourceBones[i]);
                try
                {
                    _processedMesh = JiggleMeshProcessor.Process(
                        _source.sharedMesh,
                        jiggleBones,
                        Settings,
                        "KKS Jiggle Processed " + Path);
                }
                catch (Exception exception)
                {
                    Status = "Mesh processing failed: " + exception.Message;
                    _ready = false;
                    return;
                }
            }
            _renderMesh = _processedMesh != null ? _processedMesh.Mesh : _source.sharedMesh;
            ConfigureSurfaceBuffers();
            _boneDeltaRevision = -1;
            _inputWeights = _source.sharedMesh.boneWeights;
            _interopWeights = null;
            _interopPost = null;
            _interopPostFrame = -1;
            _boneWeights = _renderMesh != null ? _renderMesh.boneWeights : new BoneWeight[0];
            if (_source == null || _source.sharedMesh == null || _boneWeights == null || _boneWeights.Length == 0)
            {
                Status = "No readable mesh or bone weights.";
                _ready = false;
                return;
            }

            Transform[] bones = _sourceBones;
            for (int i = 0; i < _boneWeights.Length; i++)
            {
                BoneWeight weight = _boneWeights[i];
                if (IsJiggleBone(bones, weight.boneIndex0) && weight.weight0 > 0.0001f
                    || IsJiggleBone(bones, weight.boneIndex1) && weight.weight1 > 0.0001f
                    || IsJiggleBone(bones, weight.boneIndex2) && weight.weight2 > 0.0001f
                    || IsJiggleBone(bones, weight.boneIndex3) && weight.weight3 > 0.0001f)
                    _affectedVertices.Add(i);
            }
            if (_affectedVertices.Count == 0)
            {
                Status = "No vertices are influenced by the active jiggle bone tree.";
                _ready = false;
                if (_processedMesh != null && _processedMesh.Mesh != null)
                    UnityEngine.Object.Destroy(_processedMesh.Mesh);
                _processedMesh = null;
                _renderMesh = null;
                return;
            }
            BuildAffectedInfluenceCache();
            if (Settings.RenderMode == JiggleRenderMode.Auto || Settings.RenderMode == JiggleRenderMode.FastRig)
                BuildFastRig();
            if (Settings.RenderMode == JiggleRenderMode.PostSkinProxy)
                BuildPostSkinProxy();
            _ready = _proxyObject != null || _proxySkinnedRenderer != null;
            if (!_ready)
                Status = "Proxy creation failed.";
            else
            {
                string mode = _actualMode == JiggleRenderMode.PostSkinProxy ? "PostSkin" : "FastRig";
                Status = mode + " ready | " + SourceVertexCount + " -> " + VertexCount + " vertices";
            }
            SetProxyVisible(false);
            _upstreamDirty = true;
            if (_ready)
            {
                JiggleFleshSqueezeCompatibility.Register(this, _source, GetInputBones,
                    GetInputWeights, GetPostSkinInput, delegate { return _poseRevision; },
                    delegate { return _ready && Settings.Enabled && _character.Enabled
                        && (JigglePhysicsPlugin.Instance == null || JigglePhysicsPlugin.Instance.Runtime.Enabled); },
                    delegate { return _actualMode == JiggleRenderMode.PostSkinProxy || _processedMesh != null; },
                    delegate { return _source != null && (_renderPassActive ? _originalEnabled : _source.enabled); },
                    delegate { _upstreamDirty = true; }, GetPresented);
                JiggleFleshSqueezeCompatibility.RegisterPreview(this, _source, GetPresentedPositions);
            }
        }

        public void PrepareExternalInput()
        {
            if (!Settings.Enabled || !RefreshSourceMesh() || !_ready) return;
            if (_proxySkinnedRenderer != null && _character.FastRig.MaximumMatrixError > 0.0001f)
            {
                string error;
                if (!_character.FastRig.Validate(_fastRigSourceIndices, out _matrixError, out error)
                    && Settings.RenderMode == JiggleRenderMode.Auto)
                {
                    _fallbackReason = error;
                    SwitchToPostSkin();
                }
            }
        }

        public void NotifyPoseUpdated()
        {
            _interopPostFrame = -1;
            _physicalPoseRevision++;
            _poseRevision++;
        }

        public void BeginFrameStats()
        {
            FrameBoneTransformBuilds = 0;
            FramePostSkinInputVertices = 0;
        }

        private void ConfigureSurfaceBuffers()
        {
            _identitySurface = _processedMesh == null;
            if (_processedMesh != null && _processedMesh.Sources.Length == _processedMesh.SourceVertexCount)
            {
                _identitySurface = true;
                for (int i = 0; i < _processedMesh.Sources.Length; i++)
                {
                    var s = _processedMesh.Sources[i];
                    if (s.Index0 != i || s.Weight0 != 1f || s.Weight1 != 0f || s.Weight2 != 0f || s.Weight3 != 0f)
                    { _identitySurface = false; break; }
                }
            }
            _outputVertices = _identitySurface ? _bakedVertices : _mappedVertices;
            _outputNormals = _identitySurface ? _bakedNormals : _mappedNormals;
            _outputTangents = _identitySurface ? _bakedTangents : _mappedTangents;
        }

        private void PrepareBoneDeltas()
        {
            if (_boneDeltaRevision == _physicalPoseRevision) return;
            int count = _sourceBones.Length;
            if (_cachedBoneDeltas.Length != count)
            {
                _cachedBoneDeltas = new Matrix4x4[count];
                _cachedNormalDeltas = new Matrix4x4[count];
                _cachedBoneHasDelta = new bool[count];
            }
            for (int b = 0; b < count; b++)
            {
                Matrix4x4 delta = _character.GetBoneDelta(_sourceBoneSnapshotIndices[b], _sourceBoneParticles[b]);
                bool active = _sourceBones[b] != null && _sourceBoneParticles[b] != null
                    && JiggleMatrixUtil.MatrixError(delta, Matrix4x4.identity) > 0.000001f;
                _cachedBoneDeltas[b] = active ? delta : Matrix4x4.identity;
                _cachedNormalDeltas[b] = active ? delta.inverse.transpose : Matrix4x4.identity;
                _cachedBoneHasDelta[b] = active;
            }
            _boneDeltaRevision = _physicalPoseRevision;
            FrameBoneTransformBuilds++;
        }

        private Transform[] GetInputBones()
        {
            PrepareExternalInput();
            return _actualMode == JiggleRenderMode.FastRig ? _interopBones : null;
        }

        private BoneWeight[] GetInputWeights(Mesh input)
        {
            PrepareExternalInput();
            if (_actualMode != JiggleRenderMode.FastRig || _processedMesh == null) return null;
            if (input == null || input.vertexCount != _processedMesh.SourceVertexCount)
                throw new InvalidOperationException("FleshSqueeze/Jiggle input topology mismatch");
            if (_interopWeights == null)
            {
                _interopWeights = new BoneWeight[input.vertexCount];
                Array.Copy(_boneWeights, _interopWeights, _interopWeights.Length);
            }
            return _interopWeights;
        }

        private Matrix4x4[][] GetPostSkinInput(Mesh input)
        {
            PrepareExternalInput();
            if (_actualMode != JiggleRenderMode.PostSkinProxy) return null;
            if (input == null || _inputWeights.Length != input.vertexCount)
                throw new InvalidOperationException("FleshSqueeze/Jiggle post-skin topology mismatch");
            if (_interopPostFrame == Time.frameCount && _interopPost != null) return _interopPost;
            if (_interopPost == null || _interopPost[0].Length != input.vertexCount)
            {
                _interopPost = new[] { new Matrix4x4[input.vertexCount], new Matrix4x4[input.vertexCount] };
                for (int i = 0; i < input.vertexCount; i++)
                    _interopPost[0][i] = _interopPost[1][i] = Matrix4x4.identity;
            }
            Matrix4x4 local = _source.transform.localToWorldMatrix, inverse = _source.transform.worldToLocalMatrix;
            PrepareBoneDeltas();
            for (int affected = 0; affected < _affectedInfluences.Length; affected++)
            {
                int i = _affectedInfluences[affected].VertexIndex;
                if (i >= input.vertexCount) continue;
                BoneWeight w = _processedMesh != null ? _boneWeights[i] : _inputWeights[i];
                Matrix4x4 p = new Matrix4x4(), n = new Matrix4x4();
                float total = 0f;
                AddInputTransform(ref p, ref n, ref total, w.boneIndex0, w.weight0);
                AddInputTransform(ref p, ref n, ref total, w.boneIndex1, w.weight1);
                AddInputTransform(ref p, ref n, ref total, w.boneIndex2, w.weight2);
                AddInputTransform(ref p, ref n, ref total, w.boneIndex3, w.weight3);
                if (total <= 0.0001f) p = n = Matrix4x4.identity;
                else
                    for (int index = 0; index < 16; index++) { p[index] /= total; n[index] /= total; }
                _interopPost[0][i] = inverse * p * local;
                _interopPost[1][i] = local.transpose * n * inverse.transpose;
                FramePostSkinInputVertices++;
            }
            _interopPostFrame = Time.frameCount;
            _poseRevision++;
            return _interopPost;
        }

        private void AddInputTransform(ref Matrix4x4 p, ref Matrix4x4 n, ref float total, int bone, float weight)
        {
            if (weight <= 0.0001f) return;
            Matrix4x4 a = bone >= 0 && bone < _cachedBoneDeltas.Length ? _cachedBoneDeltas[bone] : Matrix4x4.identity;
            Matrix4x4 b = bone >= 0 && bone < _cachedNormalDeltas.Length ? _cachedNormalDeltas[bone] : Matrix4x4.identity;
            for (int i = 0; i < 16; i++) { p[i] += a[i] * weight; n[i] += b[i] * weight; }
            total += weight;
        }

        private Vector3[][] GetPresented()
        {
            var positions = GetPresentedPositions();
            if (positions == null) return null;
            if (_presentedNormalsRevision == _poseRevision && _presentedRecalculate == Settings.RecalculateNormals) return _interopDisplayed;
            var normals = _outputNormals;
            if (Settings.RecalculateNormals) { _runtimeMesh.GetNormals(_fallbackNormals); normals = _fallbackNormals; }
            Matrix4x4 normal = _presentedMatrix.inverse.transpose;
            for (int i = 0; i < positions.Length; i++)
            {
                _interopDisplayed[1][i] = normals.Count > i ? normal.MultiplyVector(normals[i]).normalized : Vector3.up;
            }
            _presentedNormalsRevision = _poseRevision; _presentedRecalculate = Settings.RecalculateNormals; PresentedNormalUpdates++;
            return _interopDisplayed;
        }

        private Vector3[] GetPresentedPositions()
        {
            if (_actualMode != JiggleRenderMode.PostSkinProxy || !_outputValid || _runtimeMesh == null) return null;
            int count = _inputWeights.Length;
            if (_outputVertices.Count < count) return null;
            if (_interopDisplayed == null || _interopDisplayed[0].Length != count)
            {
                _interopDisplayed = new[] { new Vector3[count], new Vector3[count] }; _presentedRevision = -1;
            }
            Matrix4x4 matrix = _source.transform.worldToLocalMatrix * _proxyRenderer.transform.localToWorldMatrix;
            if (_presentedRevision == _poseRevision && _presentedMatrix.Equals(matrix)) return _interopDisplayed[0];
            for (int i = 0; i < count; i++) _interopDisplayed[0][i] = matrix.MultiplyPoint3x4(_outputVertices[i]);
            _presentedMatrix = matrix; _presentedRevision = _poseRevision; _presentedNormalsRevision = -1; PresentedPositionUpdates++;
            return _interopDisplayed[0];
        }

        private void RefreshProcessedSurface()
        {
            if (!_upstreamDirty || _processedMesh == null || _actualMode != JiggleRenderMode.FastRig) return;
            var mesh = _source.sharedMesh;
            mesh.GetVertices(_bakedVertices);
            mesh.GetNormals(_bakedNormals);
            mesh.GetTangents(_bakedTangents);
            if (_bakedVertices.Count != _processedMesh.SourceVertexCount)
                throw new InvalidOperationException("Jiggle processed surface input count mismatch");
            if (_identitySurface)
            {
                bool normals = _bakedNormals.Count == _bakedVertices.Count, tangents = _bakedTangents.Count == _bakedVertices.Count;
                for (int i = 0; i < _bakedVertices.Count; i++)
                {
                    if (normals) _bakedNormals[i] = _bakedNormals[i].normalized;
                    if (tangents) _bakedTangents[i] = NormalizeTangent(_bakedTangents[i]);
                }
            }
            else
            {
                _outputVertices.Clear(); _outputNormals.Clear(); _outputTangents.Clear();
                for (int i = 0; i < _processedMesh.Sources.Length; i++)
                {
                    _outputVertices.Add(_processedMesh.Sources[i].Evaluate(_bakedVertices));
                    if (_bakedNormals.Count == _bakedVertices.Count)
                        _outputNormals.Add(_processedMesh.Evaluate(_bakedNormals, i).normalized);
                    if (_bakedTangents.Count == _bakedVertices.Count)
                        _outputTangents.Add(NormalizeTangent(_processedMesh.Evaluate(_bakedTangents, i)));
                }
            }
            _processedMesh.Mesh.SetVertices(_outputVertices);
            if (_outputNormals.Count == _outputVertices.Count) _processedMesh.Mesh.SetNormals(_outputNormals);
            if (_outputTangents.Count == _outputVertices.Count) _processedMesh.Mesh.SetTangents(_outputTangents);
            _processedMesh.Mesh.RecalculateBounds();
        }

        public void Update(JigglePerformanceStats stats)
        {
            if (!Settings.Enabled || !RefreshSourceMesh() || !_ready)
                return;
            if (!_source.gameObject.activeInHierarchy)
            {
                SetProxyVisible(false);
                return;
            }
            if (_proxySkinnedRenderer != null)
            {
                RefreshProcessedSurface();
                string rigError = string.Empty;
                bool validRig = true;
                if (_character.FastRig.MaximumMatrixError > 0.0001f)
                {
                    validRig = _character.FastRig.Validate(_fastRigSourceIndices, out _matrixError, out rigError);
                }
                else
                    _matrixError = 0f;
                if (!validRig)
                {
                    if (Settings.RenderMode == JiggleRenderMode.Auto)
                    {
                        _fallbackReason = rigError;
                        SwitchToPostSkin();
                        UpdatePostSkin(stats);
                        return;
                    }
                    Status = rigError;
                    _outputValid = false;
                    SetProxyVisible(false);
                    return;
                }
                CopySourceRendererSettings(_proxySkinnedRenderer);
                if (_proxySkinnedRenderer.sharedMesh != _renderMesh)
                    _proxySkinnedRenderer.sharedMesh = _renderMesh;
                CopyBlendShapes(_proxySkinnedRenderer);
                if (_fastRigStatus == null)
                    _fastRigStatus = "FastRig ready | matrix validated";
                Status = _fastRigStatus;
                _outputValid = true;
                _upstreamDirty = false;
                return;
            }
            UpdatePostSkin(stats);
        }

        public void BeginRender()
        {
            if (_renderPassActive || !_ready || !_outputValid || !ValidateSourceOwner() || !MatchesBoundMesh())
                return;
            if (!IsSourceRenderable())
            {
                SetProxyVisible(false);
                return;
            }
            if (_proxyObject == null || !_proxyObject.activeInHierarchy
                || _proxyObject.transform.parent != _source.transform
                || (_proxySkinnedRenderer == null && _proxyRenderer == null))
            {
                _character.SuspendRig();
                return;
            }
            _originalEnabled = _source.enabled;
            _hadOriginalForceRenderingOff = JiggleRendererVisibility.TryGet(_source, out _originalForceRenderingOff);
            _renderPassActive = true;
            _usingForceRenderingOff = JiggleRendererVisibility.TrySet(_source, true);
            if (!_usingForceRenderingOff)
                _source.enabled = false;
            SetProxyVisible(true);
        }

        public void EndRender()
        {
            if (!_renderPassActive)
                return;
            RestoreSourceVisibility();
            SetProxyVisible(false);
            _renderPassActive = false;
        }

        public void EndRenderNow()
        {
            if (!_renderPassActive)
            {
                SetProxyVisible(false);
                return;
            }
            RestoreSourceVisibility();
            SetProxyVisible(false);
            _renderPassActive = false;
        }

        public void Reset()
        {
            if (_proxyRenderer != null)
                _proxyRenderer.enabled = false;
        }

        public void Destroy()
        {
            EndRender();
            DestroyProxyObjects();
            if (_bakeMesh != null)
                UnityEngine.Object.Destroy(_bakeMesh);
            _ready = false;
        }

        public void ReleaseProxy()
        {
            EndRender();
            DestroyProxyObjects();
            _ready = false;
        }

        private void BuildFastRig()
        {
            if (_source == null)
                return;
            _proxyObject = new GameObject("KKS Jiggle FastRig " + _source.name);
            _proxyObject.hideFlags = HideFlags.HideAndDontSave;
            _proxyObject.AddComponent<JiggleProxyMarker>();
            _proxyObject.transform.SetParent(_source.transform, false);
            _proxyObject.layer = _source.gameObject.layer;
            _proxySkinnedRenderer = _proxyObject.AddComponent<SkinnedMeshRenderer>();
            _proxySkinnedRenderer.enabled = false;
            CopySourceRendererSettings(_proxySkinnedRenderer);
            _proxySkinnedRenderer.sharedMesh = _renderMesh;
            Transform sourceRoot = _source.rootBone != null ? _source.rootBone : (_sourceBones.Length > 0 ? _sourceBones[0] : null);
            if (sourceRoot == null)
            {
                RetireProxyObject(_proxyObject);
                _proxyObject = null;
                _proxySkinnedRenderer = null;
                return;
            }
            Transform[] sourceBones = _sourceBones;
            _proxySkinnedRenderer.bones = _character.FastRig.MapBones(sourceBones);
            _interopBones = _proxySkinnedRenderer.bones;
            _proxySkinnedRenderer.rootBone = _character.FastRig.GetOrCreate(sourceRoot);
            _fastRigSourceIndices = new int[sourceBones.Length];
            for (int i = 0; i < sourceBones.Length; i++)
                _fastRigSourceIndices[i] = _character.FastRig.GetSourceIndex(sourceBones[i]);
            _proxySkinnedRenderer.updateWhenOffscreen = _source.updateWhenOffscreen;
            _proxySkinnedRenderer.localBounds = _source.localBounds;
            _actualMode = JiggleRenderMode.FastRig;
        }

        private void BuildPostSkinProxy()
        {
            _proxyObject = new GameObject("KKS Jiggle PostSkin " + _source.name);
            _proxyObject.hideFlags = HideFlags.HideAndDontSave;
            _proxyObject.AddComponent<JiggleProxyMarker>();
            _proxyObject.transform.SetParent(_source.transform, false);
            _proxyObject.layer = _source.gameObject.layer;
            _proxyFilter = _proxyObject.AddComponent<MeshFilter>();
            _proxyRenderer = _proxyObject.AddComponent<MeshRenderer>();
            _proxyRenderer.enabled = false;
            _runtimeMesh = new Mesh();
            _runtimeMesh.name = "KKS Jiggle Runtime " + _source.name;
            _runtimeMesh.MarkDynamic();
            _proxyFilter.sharedMesh = _runtimeMesh;
            CopySourceRendererSettings(_proxyRenderer);
            _topologyCopied = false;
            _actualMode = JiggleRenderMode.PostSkinProxy;
            _postSamplerObject = new GameObject("KKS Jiggle PostSkin input " + _source.name);
            _postSamplerObject.hideFlags = HideFlags.HideAndDontSave;
            _postSamplerObject.AddComponent<JiggleProxyMarker>();
            _postSampler = _postSamplerObject.AddComponent<SkinnedMeshRenderer>();
            _postSampler.enabled = false;
            _postSampler.bones = _sourceBones;
            _postSampler.rootBone = _source.rootBone;
        }

        private void SwitchToPostSkin()
        {
            EndRender();
            RetireProxyObject(_proxyObject);
            _proxyObject = null;
            _proxySkinnedRenderer = null;
            BuildPostSkinProxy();
            _ready = _proxyObject != null;
            Status = "Auto -> PostSkin: " + _fallbackReason;
        }

        private void UpdatePostSkin(JigglePerformanceStats stats)
        {
            if (_source == null || _runtimeMesh == null)
                return;
            System.Diagnostics.Stopwatch watch = _postSkinWatch;
            watch.Restart();
            // Unity 2019 has no BakeMesh(useScale) overload. A neutral sampler avoids
            // baking renderer scale and then applying it again through the proxy parent.
            _postSampler.transform.position = _source.transform.position;
            _postSampler.transform.rotation = _source.transform.rotation;
            _postSampler.sharedMesh = _source.sharedMesh;
            _postSampler.quality = _source.quality;
            for (int i = 0; i < _source.sharedMesh.blendShapeCount; i++)
                _postSampler.SetBlendShapeWeight(i, _source.GetBlendShapeWeight(i));
            _bakeMesh.Clear();
            _postSampler.BakeMesh(_bakeMesh);
            watch.Stop();
            stats.BakeMilliseconds += (float)watch.Elapsed.TotalMilliseconds;
            stats.BakeCalls++;
            watch.Restart();
            _bakeMesh.GetVertices(_bakedVertices);
            _bakeMesh.GetNormals(_bakedNormals);
            _bakeMesh.GetTangents(_bakedTangents);
            Matrix4x4 sampleToSource = _source.transform.worldToLocalMatrix * _postSampler.transform.localToWorldMatrix;
            if (_bakedVertices.Count == 0)
            {
                Status = "PostSkin BakeMesh produced no vertices.";
                _outputValid = false;
                return;
            }
            _sampleToSource = sampleToSource;
            _sampleHasNormals = _bakedNormals.Count == _bakedVertices.Count;
            _sampleHasTangents = _bakedTangents.Count == _bakedVertices.Count;
            _sampleMappedIdentity = _identitySurface && _processedMesh != null;
            _sampleCount = _bakedVertices.Count;
            bool sampledNormals = _sampleHasNormals, sampledTangents = _sampleHasTangents;
            _surfaceFallbackUsed = false;
            bool fuse = SurfaceFusionEnabled && _identitySurface && sampledNormals && sampledTangents
                && _surfaceInfluenceIndices.Length == _sampleCount;
            if (fuse)
            {
                Matrix4x4 local = _source.transform.localToWorldMatrix, inverse = _source.transform.worldToLocalMatrix;
                PrepareBoneDeltas();
                _surfaceLocalToWorld = local; _surfaceWorldToLocal = inverse;
                _surfaceNormalToWorld = inverse.transpose; _surfaceNormalToLocal = local.transpose;
                _surfaceHasNormals = _surfaceHasTangents = true;
                stats.SurfaceMilliseconds += (float)watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                if (PrepareSurfaceRanges(_sampleCount))
                {
                    Parallel.For(0, _surfaceRanges, _surfaceParallelOptions, _fusedRange);
                    for (int i = 0; i < _sampleCount; i++) StoreSample(i, _surfaceResults[i]);
                    stats.ParallelPasses++;
                }
                else for (int i = 0; i < _sampleCount; i++) StoreSample(i, FusedSurface(i));
                stats.FusedSurfaceVertices += _sampleCount;
                stats.FusedSurfaceMilliseconds += (float)watch.Elapsed.TotalMilliseconds;
            }
            else
            {
                if (PrepareSurfaceRanges(_sampleCount))
                {
                    Parallel.For(0, _surfaceRanges, _surfaceParallelOptions, _sampleRange);
                    for (int i = 0; i < _sampleCount; i++) StoreSample(i, _surfaceResults[i]);
                    stats.ParallelPasses++;
                }
                else for (int i = 0; i < _sampleCount; i++) StoreSample(i, TransformSample(i));
                if (!_identitySurface)
                {
                    _sampleCount = _processedMesh.Sources.Length;
                    EnsureCount(_outputVertices, _sampleCount);
                    EnsureCount(_outputNormals, sampledNormals ? _sampleCount : 0);
                    EnsureCount(_outputTangents, sampledTangents ? _sampleCount : 0);
                    if (PrepareSurfaceRanges(_sampleCount))
                    {
                        Parallel.For(0, _surfaceRanges, _surfaceParallelOptions, _mappingRange);
                        for (int i = 0; i < _sampleCount; i++) StoreMapped(i, _surfaceResults[i]);
                        stats.ParallelPasses++;
                    }
                    else for (int i = 0; i < _sampleCount; i++) StoreMapped(i, MapSurface(i));
                    stats.SurfaceRemapVertices += _outputVertices.Count;
                }

                Matrix4x4 localToWorld = _source.transform.localToWorldMatrix;
                Matrix4x4 worldToLocal = _source.transform.worldToLocalMatrix;
                if (_outputNormals.Count != _outputVertices.Count || _outputTangents.Count != _outputVertices.Count)
                    BuildFallbackSurfaceData(localToWorld);
                stats.SurfaceMilliseconds += (float)watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                PrepareBoneDeltas();
                _surfaceLocalToWorld = localToWorld; _surfaceWorldToLocal = worldToLocal;
                _surfaceNormalToWorld = worldToLocal.transpose; _surfaceNormalToLocal = localToWorld.transpose;
                _surfaceHasNormals = _outputNormals.Count == _outputVertices.Count;
                _surfaceHasTangents = _outputTangents.Count == _outputVertices.Count;
                DeformSurface(stats);
                stats.VertexMilliseconds += (float)watch.Elapsed.TotalMilliseconds;
            }
            watch.Reset();
            watch.Start();
            if (!_topologyCopied)
            {
                _runtimeMesh.Clear();
                _runtimeMesh.SetVertices(_outputVertices);
                CopyTopology();
                _topologyCopied = true;
            }
            else
                _runtimeMesh.SetVertices(_outputVertices);
            if (_outputNormals.Count == _outputVertices.Count)
                _runtimeMesh.SetNormals(_outputNormals);
            if (_outputTangents.Count == _outputVertices.Count)
                _runtimeMesh.SetTangents(_outputTangents);
            if (Settings.RecalculateNormals)
                _runtimeMesh.RecalculateNormals();
            _runtimeMesh.RecalculateBounds();
            CopySourceRendererSettings(_proxyRenderer);
            int surfaceFlags = (_outputNormals.Count == _outputVertices.Count ? 1 : 0)
                | (_surfaceFallbackUsed ? 2 : 0) | (_outputTangents.Count == _outputVertices.Count ? 4 : 0);
            if (!_hasSurfaceStatus || _surfaceStatusFlags != surfaceFlags)
            {
                _postSkinStatus = "PostSkin ready | normals "
                    + ((surfaceFlags & 1) != 0 ? (_surfaceFallbackUsed ? "skinned fallback" : "custom") : "missing")
                    + " | tangents " + ((surfaceFlags & 4) != 0 ? "preserved" : "missing");
                _hasSurfaceStatus = true;
                _surfaceStatusFlags = surfaceFlags;
            }
            Status = _postSkinStatus;
            _outputValid = true;
            _upstreamDirty = false;
            stats.MeshUploads++;
            watch.Stop();
            stats.UploadMilliseconds += (float)watch.Elapsed.TotalMilliseconds;
        }

        private void DeformSurface(JigglePerformanceStats stats)
        {
            int count = _affectedInfluences.Length;
            if (PrepareSurfaceRanges(count))
            {
                // Workers read owned lists and immutable pose tables; only arrays are written.
                Parallel.For(0, _surfaceRanges, _surfaceParallelOptions, _surfaceRange);
                for (int i = 0; i < count; i++) StoreSurface(i, _surfaceResults[i]);
                stats.ParallelPasses++;
            }
            else for (int i = 0; i < count; i++) StoreSurface(i, DeformVertex(i));
        }

        private bool PrepareSurfaceRanges(int count)
        {
            if (SurfaceWorkerCount <= 1 || count < 8192) return false;
            if (_surfaceResults == null || _surfaceResults.Length < count) _surfaceResults = new SurfaceResult[count];
            _surfaceRanges = Math.Min(SurfaceWorkerCount, Math.Max(1, (count + 4095) / 4096));
            _surfaceParallelOptions.MaxDegreeOfParallelism = _surfaceRanges;
            return true;
        }

        private static void EnsureCount<T>(List<T> values, int count)
        {
            if (values.Capacity < count) values.Capacity = count;
            while (values.Count < count) values.Add(default(T));
            if (values.Count > count) values.RemoveRange(count, values.Count - count);
        }

        private SurfaceResult TransformSample(int i)
        {
            var result = new SurfaceResult { Position = _sampleToSource.MultiplyPoint3x4(_bakedVertices[i]) };
            if (_sampleHasNormals)
            {
                Vector3 normal = _sampleToSource.MultiplyVector(_bakedNormals[i]).normalized;
                result.Normal = _sampleMappedIdentity ? normal.normalized : normal;
            }
            if (_sampleHasTangents)
            {
                Vector4 old = _bakedTangents[i];
                Vector3 next = _sampleToSource.MultiplyVector(new Vector3(old.x, old.y, old.z)).normalized;
                Vector4 tangent = new Vector4(next.x, next.y, next.z, old.w);
                result.Tangent = _sampleMappedIdentity ? NormalizeTangent(tangent) : tangent;
            }
            return result;
        }

        private void TransformSampleRange(int range)
        {
            int start = _sampleCount * range / _surfaceRanges, end = _sampleCount * (range + 1) / _surfaceRanges;
            for (int i = start; i < end; i++) _surfaceResults[i] = TransformSample(i);
        }

        private SurfaceResult FusedSurface(int i)
        {
            SurfaceResult sampled = TransformSample(i);
            int affected = _surfaceInfluenceIndices[i];
            return affected >= 0 ? DeformVertex(affected, sampled) : sampled;
        }

        private void FusedSurfaceRange(int range)
        {
            // Small interleaved blocks distribute clustered physical regions across workers.
            const int blockSize = 256;
            for (int start = range * blockSize; start < _sampleCount; start += _surfaceRanges * blockSize)
                for (int i = start, end = Math.Min(start + blockSize, _sampleCount); i < end; i++)
                    _surfaceResults[i] = FusedSurface(i);
        }

        private void StoreSample(int i, SurfaceResult result)
        {
            _bakedVertices[i] = result.Position;
            if (_sampleHasNormals) _bakedNormals[i] = result.Normal;
            if (_sampleHasTangents) _bakedTangents[i] = result.Tangent;
        }

        private SurfaceResult MapSurface(int i)
        {
            return new SurfaceResult { Position = _processedMesh.Sources[i].Evaluate(_bakedVertices),
                Normal = _sampleHasNormals ? _processedMesh.Evaluate(_bakedNormals, i).normalized : Vector3.zero,
                Tangent = _sampleHasTangents ? NormalizeTangent(_processedMesh.Evaluate(_bakedTangents, i)) : Vector4.zero };
        }

        private void MapSurfaceRange(int range)
        {
            int start = _sampleCount * range / _surfaceRanges, end = _sampleCount * (range + 1) / _surfaceRanges;
            for (int i = start; i < end; i++) _surfaceResults[i] = MapSurface(i);
        }

        private void StoreMapped(int i, SurfaceResult result)
        {
            _outputVertices[i] = result.Position;
            if (_sampleHasNormals) _outputNormals[i] = result.Normal;
            if (_sampleHasTangents) _outputTangents[i] = result.Tangent;
        }

        private void DeformSurfaceRange(int range)
        {
            int count = _affectedInfluences.Length;
            int start = count * range / _surfaceRanges, end = count * (range + 1) / _surfaceRanges;
            for (int i = start; i < end; i++) _surfaceResults[i] = DeformVertex(i);
        }

        private SurfaceResult DeformVertex(int affected)
        {
            int i = _affectedInfluences[affected].VertexIndex;
            return DeformVertex(affected, new SurfaceResult { Position = _outputVertices[i],
                Normal = _surfaceHasNormals ? _outputNormals[i] : Vector3.zero,
                Tangent = _surfaceHasTangents ? _outputTangents[i] : Vector4.zero });
        }

        private SurfaceResult DeformVertex(int affected, SurfaceResult result)
        {
            var influences = _affectedInfluences[affected];
            Vector3 baseWorld = _surfaceLocalToWorld.MultiplyPoint3x4(result.Position);
            Vector3 baseNormalWorld = _surfaceHasNormals ? _surfaceNormalToWorld.MultiplyVector(result.Normal).normalized : Vector3.zero;
            Vector3 baseTangentWorld = _surfaceHasTangents
                ? _surfaceLocalToWorld.MultiplyVector(new Vector3(result.Tangent.x, result.Tangent.y, result.Tangent.z)).normalized : Vector3.zero;
            Vector3 outputWorld = Vector3.zero, outputNormalWorld = Vector3.zero, outputTangentWorld = Vector3.zero;
            float total = 0f;
            AddWeightedSurface(ref outputWorld, ref outputNormalWorld, ref outputTangentWorld, ref total,
                baseWorld, baseNormalWorld, baseTangentWorld, influences.BoneIndex0, influences.Weight0);
            AddWeightedSurface(ref outputWorld, ref outputNormalWorld, ref outputTangentWorld, ref total,
                baseWorld, baseNormalWorld, baseTangentWorld, influences.BoneIndex1, influences.Weight1);
            AddWeightedSurface(ref outputWorld, ref outputNormalWorld, ref outputTangentWorld, ref total,
                baseWorld, baseNormalWorld, baseTangentWorld, influences.BoneIndex2, influences.Weight2);
            AddWeightedSurface(ref outputWorld, ref outputNormalWorld, ref outputTangentWorld, ref total,
                baseWorld, baseNormalWorld, baseTangentWorld, influences.BoneIndex3, influences.Weight3);
            if (total <= .0001f) outputWorld = baseWorld;
            else { outputWorld /= total; outputNormalWorld /= total; outputTangentWorld /= total; }
            result.Position = _surfaceWorldToLocal.MultiplyPoint3x4(outputWorld);
            if (_surfaceHasNormals && outputNormalWorld.sqrMagnitude > .0000001f)
                result.Normal = _surfaceNormalToLocal.MultiplyVector(outputNormalWorld).normalized;
            if (_surfaceHasTangents && outputTangentWorld.sqrMagnitude > .0000001f)
            {
                Vector3 tangentLocal = _surfaceWorldToLocal.MultiplyVector(outputTangentWorld).normalized;
                if (_surfaceHasNormals) tangentLocal = JigglePostSkinMath.OrthogonalizeTangent(tangentLocal, result.Normal);
                result.Tangent = new Vector4(tangentLocal.x, tangentLocal.y, tangentLocal.z, result.Tangent.w);
            }
            return result;
        }

        private void StoreSurface(int affected, SurfaceResult result)
        {
            int i = _affectedInfluences[affected].VertexIndex;
            _outputVertices[i] = result.Position;
            if (_surfaceHasNormals) _outputNormals[i] = result.Normal;
            if (_surfaceHasTangents) _outputTangents[i] = result.Tangent;
        }

        private void AddWeightedSurface(
            ref Vector3 output,
            ref Vector3 outputNormal,
            ref Vector3 outputTangent,
            ref float total,
            Vector3 baseWorld,
            Vector3 baseNormal,
            Vector3 baseTangent,
            int boneIndex,
            float weight)
        {
            if (weight <= 0.0001f)
                return;
            bool hasDelta = boneIndex >= 0 && boneIndex < _cachedBoneHasDelta.Length
                && _cachedBoneHasDelta[boneIndex];
            if (!hasDelta)
            {
                output += baseWorld * weight;
                outputNormal += baseNormal * weight;
                outputTangent += baseTangent * weight;
                total += weight;
                return;
            }
            JigglePostSkinMath.Accumulate(
                ref output,
                ref outputNormal,
                ref outputTangent,
                ref total,
                baseWorld,
                baseNormal,
                baseTangent,
                ref _cachedBoneDeltas[boneIndex],
                ref _cachedNormalDeltas[boneIndex],
                weight);
        }

        private static Vector4 NormalizeTangent(Vector4 tangent)
        {
            Vector3 direction = new Vector3(tangent.x, tangent.y, tangent.z);
            if (direction.sqrMagnitude <= 0.0000001f)
                direction = Vector3.right;
            direction.Normalize();
            return new Vector4(direction.x, direction.y, direction.z, tangent.w < 0f ? -1f : 1f);
        }

        private void BuildFallbackSurfaceData(Matrix4x4 rendererLocalToWorld)
        {
            Mesh sourceMesh = _source != null ? _source.sharedMesh : null;
            if (sourceMesh == null)
                return;
            // Upstream deformers may change surface attributes without replacing sharedMesh.
            // Reuse buffers, but refresh values whenever the fallback is needed.
            sourceMesh.GetNormals(_fallbackNormals);
            sourceMesh.GetTangents(_fallbackTangents);
            sourceMesh.GetBoneWeights(_fallbackWeights);
            sourceMesh.GetBindposes(_fallbackBindposes);
            List<BoneWeight> sourceWeights = _fallbackWeights;
            List<Matrix4x4> bindposes = _fallbackBindposes;
            int sourceCount = sourceMesh.vertexCount;
            if (sourceWeights.Count != sourceCount)
                return;
            bool needNormals = _outputNormals.Count != _outputVertices.Count
                && _fallbackNormals.Count == sourceCount;
            bool needTangents = _outputTangents.Count != _outputVertices.Count
                && _fallbackTangents.Count == sourceCount;
            if (!needNormals && !needTangents)
                return;

            Matrix4x4 worldToRenderer = rendererLocalToWorld.inverse;
            if (_fallbackSkinMatrices == null || _fallbackSkinMatrices.Length != _sourceBones.Length)
            {
                _fallbackSkinMatrices = new Matrix4x4[_sourceBones.Length];
                _fallbackNormalMatrices = new Matrix4x4[_sourceBones.Length];
            }
            for (int bone = 0; bone < _sourceBones.Length && bone < bindposes.Count; bone++)
            {
                Matrix4x4 skin = _character.GetAnimatedWorldMatrix(_sourceBoneSnapshotIndices[bone]) * bindposes[bone];
                _fallbackSkinMatrices[bone] = skin;
                if (needNormals)
                    _fallbackNormalMatrices[bone] = skin.inverse.transpose;
            }
            List<Vector3> skinnedNormals = needNormals ? _bakedNormals : null;
            List<Vector4> skinnedTangents = needTangents ? _bakedTangents : null;
            if (needNormals) skinnedNormals.Clear();
            if (needTangents) skinnedTangents.Clear();
            for (int i = 0; i < sourceCount; i++)
            {
                BoneWeight weight = sourceWeights[i];
                Vector3 normalWorld = Vector3.zero;
                Vector3 tangentWorld = Vector3.zero;
                float total = 0f;
                AddFallbackInfluence(ref normalWorld, ref tangentWorld, ref total,
                    needNormals ? _fallbackNormals[i] : Vector3.zero,
                    needTangents ? new Vector3(_fallbackTangents[i].x, _fallbackTangents[i].y, _fallbackTangents[i].z) : Vector3.zero,
                    weight.boneIndex0, weight.weight0, bindposes);
                AddFallbackInfluence(ref normalWorld, ref tangentWorld, ref total,
                    needNormals ? _fallbackNormals[i] : Vector3.zero,
                    needTangents ? new Vector3(_fallbackTangents[i].x, _fallbackTangents[i].y, _fallbackTangents[i].z) : Vector3.zero,
                    weight.boneIndex1, weight.weight1, bindposes);
                AddFallbackInfluence(ref normalWorld, ref tangentWorld, ref total,
                    needNormals ? _fallbackNormals[i] : Vector3.zero,
                    needTangents ? new Vector3(_fallbackTangents[i].x, _fallbackTangents[i].y, _fallbackTangents[i].z) : Vector3.zero,
                    weight.boneIndex2, weight.weight2, bindposes);
                AddFallbackInfluence(ref normalWorld, ref tangentWorld, ref total,
                    needNormals ? _fallbackNormals[i] : Vector3.zero,
                    needTangents ? new Vector3(_fallbackTangents[i].x, _fallbackTangents[i].y, _fallbackTangents[i].z) : Vector3.zero,
                    weight.boneIndex3, weight.weight3, bindposes);
                if (needNormals)
                {
                    Vector3 localNormal = rendererLocalToWorld.transpose.MultiplyVector(normalWorld).normalized;
                    skinnedNormals.Add(localNormal);
                }
                if (needTangents)
                {
                    Vector3 localTangent = worldToRenderer.MultiplyVector(tangentWorld).normalized;
                    skinnedTangents.Add(new Vector4(
                        localTangent.x, localTangent.y, localTangent.z, _fallbackTangents[i].w < 0f ? -1f : 1f));
                }
            }

            if (needNormals && !_identitySurface)
            {
                _outputNormals.Clear();
                if (_processedMesh != null)
                    for (int i = 0; i < _processedMesh.Sources.Length; i++)
                        _outputNormals.Add(_processedMesh.Evaluate(skinnedNormals, i).normalized);
                else
                    _outputNormals.AddRange(skinnedNormals);
            }
            if (needTangents && !_identitySurface)
            {
                _outputTangents.Clear();
                if (_processedMesh != null)
                    for (int i = 0; i < _processedMesh.Sources.Length; i++)
                        _outputTangents.Add(NormalizeTangent(_processedMesh.Evaluate(skinnedTangents, i)));
                else
                    _outputTangents.AddRange(skinnedTangents);
            }
            _surfaceFallbackUsed = true;
        }

        private void AddFallbackInfluence(
            ref Vector3 normalWorld,
            ref Vector3 tangentWorld,
            ref float total,
            Vector3 sourceNormal,
            Vector3 sourceTangent,
            int boneIndex,
            float weight,
            List<Matrix4x4> bindposes)
        {
            if (weight <= 0.0001f || boneIndex < 0 || boneIndex >= _sourceBones.Length
                || boneIndex >= bindposes.Count || _sourceBones[boneIndex] == null)
                return;
            Matrix4x4 skin = _fallbackSkinMatrices[boneIndex];
            if (sourceNormal.sqrMagnitude > 0.0000001f)
                normalWorld += JiggleMatrixUtil.TransformNormalWithInverseTranspose(
                    _fallbackNormalMatrices[boneIndex], sourceNormal) * weight;
            if (sourceTangent.sqrMagnitude > 0.0000001f)
                tangentWorld += JiggleMatrixUtil.TransformDirection(skin, sourceTangent) * weight;
            total += weight;
        }

        private bool IsJiggleBone(Transform[] bones, int index)
        {
            return bones != null && index >= 0 && index < bones.Length
                && bones[index] != null && index < _sourceBoneParticles.Length
                && _sourceBoneParticles[index] != null;
        }

        private void BuildBoneLookupCache()
        {
            int count = _sourceBones.Length;
            _sourceBoneParticles = new JiggleParticle[count];
            _sourceBoneSnapshotIndices = new int[count];
            _fastRigSourceIndices = new int[count];
            for (int i = 0; i < count; i++)
            {
                JiggleParticle particle;
                Transform bone = _sourceBones[i];
                _sourceBoneParticles[i] = _character.TryGetParticle(bone, out particle) ? particle : null;
                _sourceBoneSnapshotIndices[i] = _character.GetSnapshotIndex(bone);
                _fastRigSourceIndices[i] = -1;
            }
        }

        private void BuildAffectedInfluenceCache()
        {
            _affectedInfluences = new AffectedVertexInfluences[_affectedVertices.Count];
            _surfaceInfluenceIndices = new int[_boneWeights.Length];
            for (int i = 0; i < _surfaceInfluenceIndices.Length; i++) _surfaceInfluenceIndices[i] = -1;
            for (int i = 0; i < _affectedVertices.Count; i++)
            {
                int vertexIndex = _affectedVertices[i];
                if (vertexIndex >= 0 && vertexIndex < _surfaceInfluenceIndices.Length)
                    _surfaceInfluenceIndices[vertexIndex] = i;
                BoneWeight weight = vertexIndex >= 0 && vertexIndex < _boneWeights.Length
                    ? _boneWeights[vertexIndex]
                    : new BoneWeight();
                _affectedInfluences[i] = new AffectedVertexInfluences
                {
                    VertexIndex = vertexIndex,
                    BoneIndex0 = weight.boneIndex0,
                    BoneIndex1 = weight.boneIndex1,
                    BoneIndex2 = weight.boneIndex2,
                    BoneIndex3 = weight.boneIndex3,
                    Weight0 = weight.weight0,
                    Weight1 = weight.weight1,
                    Weight2 = weight.weight2,
                    Weight3 = weight.weight3
                };
            }
        }

        private void CopyTopology()
        {
            if (_source == null || _source.sharedMesh == null || _runtimeMesh == null)
                return;
            Mesh sourceMesh = _processedMesh != null
                ? _processedMesh.Mesh
                : _source.sharedMesh;
            if (sourceMesh.vertexCount != _outputVertices.Count)
                throw new InvalidOperationException("PostSkin display topology does not match its input");
            // BakeMesh is a pose sample. Copy topology from the authoritative input,
            // and select index width before SetTriangles can truncate high indices.
            _runtimeMesh.indexFormat = _outputVertices.Count > 65535
                ? UnityEngine.Rendering.IndexFormat.UInt32 : sourceMesh.indexFormat;
            _runtimeMesh.subMeshCount = sourceMesh.subMeshCount;
            for (int i = 0; i < sourceMesh.subMeshCount; i++)
                _runtimeMesh.SetTriangles(sourceMesh.GetTriangles(i), i, false);
            _runtimeMesh.uv = sourceMesh.uv;
            _runtimeMesh.uv2 = sourceMesh.uv2;
            _runtimeMesh.uv3 = sourceMesh.uv3;
            _runtimeMesh.uv4 = sourceMesh.uv4;
            _runtimeMesh.colors = sourceMesh.colors;
            _proxyRenderer.sharedMaterials = _source.sharedMaterials;
        }

        private void CopyBlendShapes(SkinnedMeshRenderer target)
        {
            if (target == null || _source == null || _source.sharedMesh == null)
                return;
            int count = _source.sharedMesh.blendShapeCount;
            if (_blendShapeWeights == null || _blendShapeWeights.Length != count)
            {
                _blendShapeWeights = new float[count];
                for (int i = 0; i < count; i++) _blendShapeWeights[i] = float.NaN;
            }
            for (int i = 0; i < count; i++)
            {
                float weight = _source.GetBlendShapeWeight(i);
                if (_blendShapeWeights[i] == weight) continue;
                target.SetBlendShapeWeight(i, weight);
                _blendShapeWeights[i] = weight;
            }
        }

        private void CopySourceRendererSettings(Renderer target)
        {
            if (target == null || _source == null)
                return;
            bool newTarget = target != _settingsTarget;
            _source.GetSharedMaterials(_sourceMaterials);
            target.GetSharedMaterials(_proxyMaterials);
            bool materialsChanged = _sourceMaterials.Count != _proxyMaterials.Count;
            for (int i = 0; !materialsChanged && i < _sourceMaterials.Count; i++)
                materialsChanged = _sourceMaterials[i] != _proxyMaterials[i];
            if (materialsChanged)
                target.sharedMaterials = _sourceMaterials.ToArray();
            _source.GetPropertyBlock(_propertyBlock);
            bool empty = _propertyBlock.isEmpty;
            if (!empty || !_globalBlockEmpty || newTarget)
                target.SetPropertyBlock(empty ? null : _propertyBlock);
            _globalBlockEmpty = empty;
            while (_slotBlocksEmpty.Count < _sourceMaterials.Count) _slotBlocksEmpty.Add(false);
            for (int i = 0; i < _sourceMaterials.Count; i++)
            {
                _source.GetPropertyBlock(_propertyBlock, i);
                empty = _propertyBlock.isEmpty;
                if (!empty || !_slotBlocksEmpty[i] || newTarget)
                    target.SetPropertyBlock(empty ? null : _propertyBlock, i);
                _slotBlocksEmpty[i] = empty;
            }
            var skin = target as SkinnedMeshRenderer;
            var state = new RendererState { Shadows = (int)_source.shadowCastingMode, Receive = _source.receiveShadows,
                Light = (int)_source.lightProbeUsage, Reflection = (int)_source.reflectionProbeUsage, Probe = _source.probeAnchor,
                Layer = _source.sortingLayerID, Order = _source.sortingOrder, Motion = (int)_source.motionVectorGenerationMode,
                Occlusion = _source.allowOcclusionWhenDynamic, Quality = skin != null ? _source.quality : SkinQuality.Auto,
                Bounds = skin != null ? _source.localBounds : default(Bounds) };
            if (newTarget || !_rendererState.Same(state))
            {
                target.shadowCastingMode = (UnityEngine.Rendering.ShadowCastingMode)state.Shadows;
                target.receiveShadows = state.Receive;
                target.lightProbeUsage = (UnityEngine.Rendering.LightProbeUsage)state.Light;
                target.reflectionProbeUsage = (UnityEngine.Rendering.ReflectionProbeUsage)state.Reflection;
                target.probeAnchor = state.Probe;
                target.sortingLayerID = state.Layer; target.sortingOrder = state.Order;
                target.motionVectorGenerationMode = (MotionVectorGenerationMode)state.Motion;
                target.allowOcclusionWhenDynamic = state.Occlusion;
                if (skin != null) { skin.quality = state.Quality; skin.localBounds = state.Bounds; }
                _rendererState = state;
            }
            _settingsTarget = target;
        }

        private void SetProxyVisible(bool visible)
        {
            if (_proxySkinnedRenderer != null)
                _proxySkinnedRenderer.enabled = visible && _source != null && _source.gameObject.activeInHierarchy;
            if (_proxyRenderer != null)
                _proxyRenderer.enabled = visible && _source != null && _source.gameObject.activeInHierarchy;
        }

        private void DestroyProxyObjects()
        {
            RestoreSourceVisibility();
            RetireProxyObject(_proxyObject);
            RetireProxyObject(_postSamplerObject);
            try { JiggleFleshSqueezeCompatibility.Unregister(this, _source); }
            catch (Exception ex) { Status = "FleshSqueeze unregister: " + ex.Message; }
            if (_runtimeMesh != null)
                UnityEngine.Object.Destroy(_runtimeMesh);
            if (_processedMesh != null && _processedMesh.Mesh != null)
                UnityEngine.Object.Destroy(_processedMesh.Mesh);
            _proxyObject = null;
            _proxyRenderer = null;
            _proxyFilter = null;
            _proxySkinnedRenderer = null;
            _postSampler = null;
            _postSamplerObject = null;
            _runtimeMesh = null;
            _renderMesh = null;
            _processedMesh = null;
            _fallbackSkinMatrices = null;
            _fallbackNormalMatrices = null;
            _blendShapeWeights = null;
            _hasSurfaceStatus = false;
            _topologyCopied = false;
            _usingForceRenderingOff = false;
            _hadOriginalForceRenderingOff = false;
            _originalForceRenderingOff = false;
            _renderPassActive = false;
            _outputValid = false;
            _interopBones = null;
            _interopWeights = null;
            _interopPost = null;
            _interopPostFrame = -1;
        }

        private static void RetireProxyObject(GameObject proxy)
        {
            if (proxy == null)
                return;
            proxy.SetActive(false);
            // Destroy is deferred. Keep retired helpers out of the character's reload scan.
            proxy.transform.SetParent(null, false);
            UnityEngine.Object.Destroy(proxy);
        }

        private void RestoreSourceVisibility()
        {
            if (_source == null || !_renderPassActive)
                return;
            _source.enabled = _originalEnabled;
            if (_hadOriginalForceRenderingOff)
                JiggleRendererVisibility.TrySet(_source, _originalForceRenderingOff);
            else if (_usingForceRenderingOff)
                JiggleRendererVisibility.TrySet(_source, false);
        }

        private bool IsSourceRenderable()
        {
            if (_source == null || !_source.enabled || !_source.gameObject.activeInHierarchy || _source.sharedMesh == null)
                return false;
            bool forceOff;
            if (JiggleRendererVisibility.TryGet(_source, out forceOff) && forceOff)
                return false;
            _source.GetSharedMaterials(_sourceMaterials);
            if (_sourceMaterials.Count == 0)
                return false;
            int max = Mathf.Min(_sourceMaterials.Count, _source.sharedMesh.subMeshCount);
            for (int i = 0; i < max; i++)
                if (_sourceMaterials[i] != null)
                    return true;
            return false;
        }

        private static int CountTriangles(Mesh mesh)
        {
            if (mesh == null)
                return 0;
            int count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
                count += (int)(mesh.GetIndexCount(i) / 3);
            return count;
        }

        private void CaptureSourceSignature()
        {
            Mesh mesh = _source != null ? _source.sharedMesh : null;
            _sourceMeshId = mesh != null ? mesh.GetInstanceID() : 0;
            _signatureVertexCount = mesh != null ? mesh.vertexCount : 0;
            _signatureSubMeshCount = mesh != null ? mesh.subMeshCount : 0;
            _sourceParent = _source != null ? _source.transform.parent : null;
            Transform rootBone = _source != null ? _source.rootBone : null;
            _signatureRootBoneId = rootBone != null ? rootBone.GetInstanceID() : 0;
        }

        private bool MatchesBoundMesh()
        {
            Mesh mesh = _source.sharedMesh;
            return mesh != null && mesh.GetInstanceID() == _sourceMeshId
                && mesh.vertexCount == _signatureVertexCount && mesh.subMeshCount == _signatureSubMeshCount;
        }

        private bool ValidateSourceOwner()
        {
            if (_source != null && _source.transform.parent == _sourceParent)
            {
                Transform rootBone = _source.rootBone;
                if ((rootBone != null ? rootBone.GetInstanceID() : 0) == _signatureRootBoneId)
                    return true;
            }
            _character.SuspendRig();
            return false;
        }

        private bool RefreshSourceMesh()
        {
            if (!ValidateSourceOwner())
                return false;
            if (MatchesBoundMesh())
                return true;
            if (_source.sharedMesh == null)
            {
                if (_sourceMeshId != 0)
                    _character.SuspendRig();
                return false;
            }
            Transform[] bones = _source.bones;
            bool sameBones = bones != null && bones.Length == _sourceBones.Length;
            for (int i = 0; sameBones && i < bones.Length; i++)
                sameBones = bones[i] == _sourceBones[i];
            if (!sameBones)
            {
                _character.SuspendRig();
                return false;
            }
            // FleshSqueeze can change topology on the same renderer without replacing the skeleton.
            Rebuild();
            return _ready;
        }
    }
}
