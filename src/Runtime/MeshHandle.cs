using System;
using System.Collections.Generic;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Backends;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    public sealed class OwnedHelper : MonoBehaviour
    {
    }

    public sealed class MeshHandle : IDisposable
    {
        public sealed class PreparedGeometry
        {
            public Mesh Mesh;
            public string Signature, Topology;
            public Surface Rest, Input, Pick;
            public Bvh InputBvh, PickBvh;
            public NormalBuffer Normals;
            public V3[] Shading;
            public double[] PreparationMilliseconds;
            // Only call for an exact Unity Instantiate of this immutable prepared mesh.
            public PreparedGeometry ForClone(Mesh clone)
            {
                if (clone.vertexCount != Rest.Positions.Length)
                    throw new InvalidOperationException("Prepared clone vertex count mismatch");
                var rest = new Surface(Rest.Positions, Rest.Triangles, Rest.Normals, Rest.Neighbors);
                var input = new Surface((V3[])Rest.Positions.Clone(), Rest.Triangles, (V3[])Rest.Normals.Clone(), Rest.Neighbors);
                var pick = new Surface((V3[])Rest.Positions.Clone(), Rest.Triangles, (V3[])Rest.Normals.Clone(), Rest.Neighbors);
                return new PreparedGeometry
                {
                    Mesh = clone,
                    Signature = Signature,
                    Topology = Topology,
                    Rest = rest,
                    Input = input,
                    Pick = pick,
                    InputBvh = InputBvh.CloneFor(input),
                    PickBvh = PickBvh.CloneFor(pick),
                    Normals = Normals.CloneBuffers(),
                    Shading = Shading,
                    PreparationMilliseconds = PreparationMilliseconds
                };
            }

            public long MemoryBytes => Rest.Positions.Length * 180L + Rest.Triangles.Length * 72L;
        }

        public static WorkItem<PreparedGeometry> PrepareGeometry(Mesh mesh, string signature, int workers)
        {
            // Unity reads stay on the host thread; adjacency, BVH and shading use
            // owned managed snapshots. A cancelled context cannot publish them.
            var positions = MeshData.V(mesh.vertices);
            var normals = MeshData.V(mesh.normals);
            var triangles = mesh.triangles;
            string topology = MeshData.TopologySignature(mesh);
            var task = Work.Start(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var stages = new double[4];
                var rest = new Surface(positions, triangles, normals.Length == positions.Length ? normals : null);
                var input = new Surface((V3[])positions.Clone(), triangles, (V3[])rest.Normals.Clone(), rest.Neighbors);
                var pick = new Surface((V3[])positions.Clone(), triangles, (V3[])rest.Normals.Clone(), rest.Neighbors);
                stages[0] = watch.Elapsed.TotalMilliseconds; watch.Reset(); watch.Start();
                var buffer = new NormalBuffer(positions.Length, triangles);
                stages[1] = watch.Elapsed.TotalMilliseconds; watch.Reset(); watch.Start();
                var shading = new V3[positions.Length];
                buffer.CalculateShading(positions, shading, workers);
                stages[2] = watch.Elapsed.TotalMilliseconds; watch.Reset(); watch.Start();
                var bvh = new Bvh(input);
                var pickBvh = bvh.CloneFor(pick);
                stages[3] = watch.Elapsed.TotalMilliseconds;
                return new PreparedGeometry
                {
                    Mesh = mesh,
                    Signature = signature,
                    Topology = topology,
                    Rest = rest,
                    Input = input,
                    Pick = pick,
                    InputBvh = bvh,
                    PickBvh = pickBvh,
                    Normals = buffer,
                    Shading = shading,
                    PreparationMilliseconds = stages
                };
            });
            return task;
        }

        static int nextIdentity;
        public readonly int Identity = System.Threading.Interlocked.Increment(ref nextIdentity);
        public readonly Renderer Renderer;
        public Mesh Original { get; private set; }
        public Mesh Basis { get; private set; }
        public Mesh Output { get; private set; }
        public Surface Rest { get; private set; }
        public WeldMap Weld { get; private set; }
        public WeldMap EditWeld { get; private set; }
        TargetCorrection correction;
        public TargetCorrection Correction()
        {
            if (correction == null || correction.SourceNeighbors != Rest.Neighbors || correction.Weld != EditWeld)
                correction = new TargetCorrection(Rest.Neighbors, EditWeld);
            return correction;
        }

        MeshEditSettings weldSettings;
        string weldToken;
        public void ConfigureWeld(MeshEditSettings settings)
        {
            string token = settings == null ? "default" : settings.Weld + ":" + settings.Signature + ":" + string.Join(",", Array.ConvertAll(settings.Excluded, value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if (weldToken == token && EditWeld != null)
                return;
            weldSettings = settings;
            weldToken = token;
            if (settings == null || settings.Weld && (settings.Signature != Signature || settings.Excluded.Length == 0))
            {
                EditWeld = Weld;
                return;
            }
            int[] groups = (int[])Weld.Groups.Clone();
            var excluded = settings != null && settings.Signature == Signature ? new HashSet<int>(settings.Excluded) : new HashSet<int>();
            for (int i = 0; i < groups.Length; i++)
                if (settings != null && !settings.Weld || excluded.Contains(groups[i]))
                    groups[i] = i;
            EditWeld = new WeldMap(groups, Weld.Tolerance);
        }

        public Surface Input { get; private set; }
        public V3[] DisplayPositions { get; private set; }
        public Surface Pick { get; private set; }
        public Bvh PickBvh { get; private set; }
        public Bvh Bvh { get; private set; }
        public string Signature { get; private set; }
        public string OriginalSignature { get; private set; }
        public string TopologySignature { get; private set; }
        public int TopologyVersion { get; private set; }
        public int BasisVersion { get; private set; }
        public int InputVersion { get; private set; }

        public string Error;
        public string[] Regions;
        public bool Target;
        public bool PickNeeded = true, DisplayNeeded, Profile;
        public bool RuntimeDisplayNeeded;
        public bool NativePreview
        {
            get
            {
#if KK
                // Unity 5.6 does not reliably draw disabled skinned renderers.
                return false;
#else
                return Renderer is SkinnedMeshRenderer && MeshInterop.Resolve(Renderer) == null;
#endif
            }
        }
        public Vector3[] PreviewPositions { get; private set; }
        public int SkinPreparations { get; private set; }
        public int InputBvhRefits { get; private set; }
        public int PickBvhRefits { get; private set; }
        public int Workers = 1;
        public int LastCapturedFrame = -1;
        public int CaptureVersion { get; private set; }
        public int DisplayVersion { get; private set; }
        public int InfluenceLimit { get; private set; }

        GpuMesh gpu;
        public readonly double[] CaptureTimes = new double[5], OutputTimes = new double[4];
        public readonly double[] PrepareTimes = new double[5];
        public readonly double[] GpuOutputTimes = new double[3];
        readonly bool[] outputChanged = new bool[64];
        readonly V3[] displayMin = new V3[64], displayMax = new V3[64];
        readonly bool[] inputChanges = new bool[64];
        int bvhVersion = -1, pickVersion = -1, displayInputVersion = -1;
        bool liveOutput, baseOutputDirty = true, cpuSkinReady;
        NormalBuffer normalBuffer;
        readonly WorkOptions parallel = new WorkOptions();
        void Rows(int count, Action<int> action)
        {
            if (Workers > 1 && count >= 4096)
            {
                parallel.MaxDegreeOfParallelism = Workers;
                Work.For(0, count, parallel, action);
            }
            else
                for (int i = 0; i < count; i++)
                    action(i);
        }

        double Lap(ref long start)
        {
            if (!Profile)
                return 0;
            long next = System.Diagnostics.Stopwatch.GetTimestamp();
            double ms = (next - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            start = next;
            return ms;
        }

        SkinnedMeshRenderer sampler;
        Mesh baked;
        Mesh displayBaked;
        public int DisplayBakes { get; private set; }

        GameObject helper;
        Vector3[] outputPositions, outputNormals, baselineNormals;
        Vector4[] outputTangents, baselineTangents;
        Vector4[] staticTangents;
        V3[] staticPositions, staticNormals;
        V3[] bindOutput, pickBefore, pickAfter, fixedPosed;
        V3[] appliedFixed;
        int appliedFixedCapture = -1, sampledBasis = -1;
        Matrix4x4 sampledTransform;
        Matrix4x4[] sampledBones;
        SkinQuality sampledQuality;
        int sampledGlobalQuality;
        bool sampledInput;
        Mesh interopInput;
        Mesh interopDisplay;
        MeshInterop.Pose inputPose;
        BoneWeight[] interopWeights;
        int[][] poseBoneIndices;
        float[][] poseBoneWeights;
        Matrix4x4[][] postSkin;
        int sampledPoseEpoch, sampledPoseRevision;
        int presentedEpoch = -1, presentedRevision = -1, presentedDisplayVersion = -1;
        bool presentedForAuthor;
        Matrix4x4[] displayBones;
        float[] displayShapes;
        Mesh sampledDisplayMesh;
        Matrix4x4 displayTransform;
        int displayBasis = -1, displayPoseEpoch = -1, displayPoseRevision = -1;
        SkinQuality displayQuality;
        int displayGlobalQuality;
        public int SamplerBakes { get; private set; }
        public long ResidentMemoryEstimate => (Basis == null ? 0 : MeshData.MemoryBytes(Basis)) + (Output == null ? 0 : MeshData.MemoryBytes(Output)) + (baked == null ? 0 : MeshData.MemoryBytes(baked)) + (Rest == null ? 0 : Rest.Positions.Length * 512L + Rest.Triangles.Length * 96L);
        public V3[] ShadingReference { get; private set; }
        public double BoneApproximationMaximum { get; private set; }

        public string MeasureBoneApproximation()
        {
            if (!(Renderer is SkinnedMeshRenderer) || UnityMeshApi.BoneNotice(Basis).Length == 0)
                return null;
            Capture();
            PrepareCpuSkin();
            byte[] counts;
            BoneInfluence[] weights;
            UnityMeshApi.ReadBones(Basis, out counts, out weights);
            double square = 0, maximum = 0;
            int offset = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                var native = MeshData.V(Input.Positions[i]);
                var translation = Vector3.zero;
                float nativeSum = 0;
                for (int j = 0; j < Math.Min(InfluenceLimit, boneIndices[i].Length); j++)
                {
                    var matrix = matrices[boneIndices[i][j]];
                    float weight = boneWeights[i][j];
                    translation += new Vector3(matrix.m03, matrix.m13, matrix.m23) * weight;
                    nativeSum += weight;
                }
                if (nativeSum > 0) translation /= nativeSum;
                var bindInput = inverse[i].MultiplyVector(native - translation);
                var full = Vector3.zero;
                float sum = 0;
                for (int j = 0; j < counts[i]; j++)
                {
                    var w = weights[offset++];
                    if (w.boneIndex >= matrices.Length)
                        throw new InvalidOperationException("完整权重骨骼与当前 Renderer 不匹配");
                    full += matrices[w.boneIndex].MultiplyPoint3x4(bindInput) * w.weight;
                    sum += w.weight;
                }
                if (sum > 0) full /= sum;
                double error = Renderer.transform.TransformVector(full - native).magnitude;
                maximum = Math.Max(maximum, error);
                square += error * error;
            }
            BoneApproximationMaximum = maximum;
            return Renderer.name + "：当前姿态输入的最大世界位移差 " + maximum.ToString("G5") + "，RMS " + Math.Sqrt(square / Math.Max(1, counts.Length)).ToString("G5") + "（Unity 世界单位）。单次采样，不代表动画全程上界。";
        }

        bool staticDirty = true;
        V3[] displaced, geometricBefore, geometricAfter;
        Matrix4x4[] bindposes, matrices;
        readonly List<Vector3> sampledPositions = new List<Vector3>(), sampledNormals = new List<Vector3>();
        Matrix4x4[] skin, inverse;
        int[][] boneIndices;
        float[][] boneWeights;
        readonly Dictionary<string, float> bakedWeights = new Dictionary<string, float>();
        Bounds originalBounds, lastBounds;
        public MeshHandle(Renderer renderer)
        {
            Renderer = renderer;
            Original = MeshData.Get(renderer);
            if (Original == null || !Original.isReadable)
                throw new InvalidOperationException("Mesh unavailable or unreadable");
            Basis = MeshData.Clone(Original);
            Basis.name = Original.name + " [FleshSqueeze input]";
            OriginalSignature = MeshData.Signature(Original);
            Prepare();
            if (renderer is SkinnedMeshRenderer)
                originalBounds = ((SkinnedMeshRenderer)renderer).localBounds;
            if (renderer is SkinnedMeshRenderer)
            {
                helper = new GameObject("FleshSqueeze input sampler");
                helper.hideFlags = HideFlags.HideAndDontSave;
                helper.AddComponent<OwnedHelper>();
                sampler = helper.AddComponent<SkinnedMeshRenderer>();
                sampler.enabled = false;
#if !KK
                sampler.updateWhenOffscreen = true;
#endif
                baked = new Mesh();
            }
        }

        void Prepare(WeldMap inherited = null, PreparedGeometry prepared = null)
        {
            if (interopInput != null)
                MeshData.Destroy(interopInput);
            if (interopDisplay != null)
                MeshData.Destroy(interopDisplay);
            interopInput = null;
            interopDisplay = null;
            interopWeights = null;
            inputPose = null;
            PreviewPositions = null;
            sampledDisplayMesh = null;
            displayBasis = -1;
            presentedEpoch = -1;
            postSkin = null;
            poseBoneIndices = null;
            poseBoneWeights = null;
            long tick = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            if (gpu != null)
            {
                gpu.Dispose();
                gpu = null;
            }

            staticDirty = true;
            sampledInput = false;
            baseOutputDirty = true;
            if (prepared != null && (prepared.Mesh != Basis || prepared.Rest.Positions.Length != Basis.vertexCount))
                throw new InvalidOperationException("Prepared geometry does not match candidate");
            if (prepared == null)
                MeshData.Validate(Basis);
            Signature = prepared != null ? prepared.Signature : MeshData.Signature(Basis);
            BasisVersion++;
            string topology = prepared != null ? prepared.Topology : MeshData.TopologySignature(Basis);
            var neighbors = topology == TopologySignature && Rest != null ? Rest.Neighbors : null;
            if (topology != TopologySignature)
                TopologyVersion++;
            TopologySignature = topology;
            PrepareTimes[0] = Lap(ref tick);
            Rest = prepared != null ? prepared.Rest : MeshData.Surface(Basis, neighbors);
            if (inherited != null && inherited.Groups.Length != Basis.vertexCount)
                throw new InvalidOperationException("Weld lineage topology mismatch");
            Weld = inherited ?? MeshData.BuildWeld(Basis, Rest);
            weldToken = null;
            ConfigureWeld(weldSettings);
            Input = prepared != null ? prepared.Input : new Surface((V3[])Rest.Positions.Clone(), Rest.Triangles, (V3[])Rest.Normals.Clone(), Rest.Neighbors);
            InputVersion++;
            PrepareTimes[1] = Lap(ref tick);
            Bvh = prepared != null ? prepared.InputBvh : new Bvh(Input);
            bvhVersion = InputVersion;
            Regions = MeshData.Regions(Basis, Renderer as SkinnedMeshRenderer);
            DisplayPositions = prepared != null ? prepared.Pick.Positions : (V3[])Rest.Positions.Clone();
            Pick = prepared != null ? prepared.Pick : new Surface(DisplayPositions, Rest.Triangles, (V3[])Rest.Normals.Clone(), Rest.Neighbors);
            DisplayVersion++;
            PickBvh = prepared != null ? prepared.PickBvh : new Bvh(Pick);
            pickVersion = DisplayVersion;
            PrepareTimes[2] = Lap(ref tick);
            outputPositions = new Vector3[Basis.vertexCount];
            baselineNormals = Basis.normals;
            if (baselineNormals.Length != Basis.vertexCount)
                baselineNormals = MeshData.V(Rest.Normals);
            outputNormals = new Vector3[Basis.vertexCount];
            skin = new Matrix4x4[Basis.vertexCount];
            cpuSkinReady = false;
            inverse = new Matrix4x4[Basis.vertexCount];
            bindposes = Basis.bindposes;
            matrices = new Matrix4x4[bindposes.Length];
            baselineTangents = Basis.tangents;
            outputTangents = (Vector4[])baselineTangents.Clone();
            displaced = new V3[Basis.vertexCount];
            geometricBefore = new V3[Basis.vertexCount];
            geometricAfter = new V3[Basis.vertexCount];
            normalBuffer = prepared != null ? prepared.Normals : new NormalBuffer(Basis.vertexCount, Rest.Triangles);
            bindOutput = new V3[Basis.vertexCount];
            pickBefore = new V3[Basis.vertexCount];
            pickAfter = new V3[Basis.vertexCount];
            fixedPosed = new V3[Basis.vertexCount];
            ShadingReference = prepared != null ? prepared.Shading : new V3[Basis.vertexCount];
            if (prepared == null)
                normalBuffer.CalculateShading(Rest.Positions, ShadingReference, Workers);
            PrepareTimes[3] = Lap(ref tick);
            byte[] counts;
            BoneInfluence[] weights;
            // Skin/inverse-skin must match the weights actually drawn by the host.
            // Full logical weights are reserved for geometry and persistence.
            UnityMeshApi.ReadRuntimeBones(Basis, out counts, out weights);
            {
                boneIndices = new int[Basis.vertexCount][];
                boneWeights = new float[Basis.vertexCount][];
                int offset = 0;
                for (int i = 0; i < Basis.vertexCount; i++)
                {
                    int n = counts.Length == Basis.vertexCount ? counts[i] : 0;
                    boneIndices[i] = new int[n];
                    boneWeights[i] = new float[n];
                    for (int j = 0; j < n; j++)
                    {
                        boneIndices[i][j] = weights[offset + j].boneIndex;
                        boneWeights[i][j] = weights[offset + j].weight;
                    }

                    offset += n;
                }
            }

            PrepareTimes[4] = Lap(ref tick);
        }

        public bool Replaced
        {
            get
            {
                return Renderer == null || MeshData.Get(Renderer) != (Output != null ? Output : Original);
            }
        }

        public bool Visible
        {
            get
            {
                return MeshInterop.IsVisible(Renderer);
            }
        }

        void ConfigureInputPose()
        {
            var pose = MeshInterop.Resolve(Renderer);
            var weights = pose != null && pose.Weights != null ? pose.Weights(Basis) : null;
            // A topology callback may have replaced its registration while preparing weights.
            pose = MeshInterop.Resolve(Renderer);
            if (pose == null) weights = null;
            if (weights != null && weights.Length != Basis.vertexCount)
                throw new InvalidOperationException("External skin weights do not match the editing topology");
            if (!ReferenceEquals(pose, inputPose) || !ReferenceEquals(weights, interopWeights))
            {
                if (interopInput != null) MeshData.Destroy(interopInput);
                if (interopDisplay != null) MeshData.Destroy(interopDisplay);
                interopInput = null;
                interopDisplay = null;
                poseBoneIndices = null;
                poseBoneWeights = null;
                if (weights != null)
                {
                    interopInput = MeshData.Clone(Basis);
                    interopInput.name = "FleshSqueeze external pose sampler";
                    interopInput.boneWeights = weights;
                    poseBoneIndices = new int[weights.Length][];
                    poseBoneWeights = new float[weights.Length][];
                    for (int i = 0; i < weights.Length; i++)
                    {
                        var w = weights[i];
                        poseBoneIndices[i] = new[] { w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3 };
                        poseBoneWeights[i] = new[] { w.weight0, w.weight1, w.weight2, w.weight3 };
                    }
                }
                inputPose = pose;
                interopWeights = weights;
                sampledInput = false;
                cpuSkinReady = false;
            }
            postSkin = pose != null && pose.PostSkin != null ? pose.PostSkin(Basis) : null;
            if (postSkin != null && (postSkin.Length != 2 || postSkin[0] == null || postSkin[1] == null
                || postSkin[0].Length != Basis.vertexCount || postSkin[1].Length != Basis.vertexCount))
                throw new InvalidOperationException("External post-skin matrices do not match the editing topology");
        }

        public void Capture(bool cpu = true)
        {
            int inputBefore = InputVersion;
            long tick = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            if (Renderer == null)
                throw new InvalidOperationException("Renderer destroyed");
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr != null)
            {
                helper.transform.position = Renderer.transform.position;
                helper.transform.rotation = Renderer.transform.rotation;
                helper.transform.localScale = Vector3.one;
                ConfigureInputPose();
                sampler.sharedMesh = interopInput != null ? interopInput : Basis;
                var bonesNow = inputPose != null && inputPose.Bones != null ? inputPose.Bones() : null;
                if (bonesNow == null) bonesNow = smr.bones;
                sampler.bones = bonesNow;
                sampler.rootBone = smr.rootBone;
                sampler.quality = smr.quality;
                var actual = smr.sharedMesh;
                int poseEpoch = inputPose == null ? 0 : inputPose.Epoch;
                int poseRevision = postSkin == null || inputPose.Revision == null ? 0 : inputPose.Revision();
                bool unchanged = sampledInput && sampledPoseEpoch == poseEpoch && sampledPoseRevision == poseRevision && sampledBasis == BasisVersion && sampledTransform.Equals(Renderer.transform.localToWorldMatrix) && sampledQuality == smr.quality && sampledGlobalQuality == UnityMeshApi.GlobalInfluences && sampledBones != null && sampledBones.Length == bonesNow.Length;
                if (sampledBones == null || sampledBones.Length != bonesNow.Length)
                    sampledBones = new Matrix4x4[bonesNow.Length];
                for (int i = 0; i < bonesNow.Length; i++)
                {
                    var matrixNow = bonesNow[i] != null ? bonesNow[i].localToWorldMatrix : Matrix4x4.identity;
                    unchanged &= sampledBones[i].Equals(matrixNow);
                    sampledBones[i] = matrixNow;
                }

                for (int i = 0; i < Basis.blendShapeCount; i++)
                {
                    string name = Basis.GetBlendShapeName(i);
                    int index = actual.GetBlendShapeIndex(name);
                    float value = index >= 0 ? smr.GetBlendShapeWeight(index) : 0;
                    if (index < 0 && bakedWeights.ContainsKey(name))
                        value = bakedWeights[name];
                    unchanged &= sampler.GetBlendShapeWeight(i) == value;
                    sampler.SetBlendShapeWeight(i, value);
                }

                if (unchanged)
                {
                    if (Target && cpu)
                        PrepareCpuSkin();
                    if (cpu && bvhVersion != InputVersion)
                    {
                        Bvh.Refit();
                        InputBvhRefits++;
                        bvhVersion = InputVersion;
                    }

                    if (PickNeeded)
                        RefreshPick();
                    LastCapturedFrame = Time.frameCount;
                    Array.Clear(CaptureTimes, 0, CaptureTimes.Length);
                    return;
                }

                sampler.BakeMesh(baked);
                SamplerBakes++;
                sampledInput = true;
                sampledBasis = BasisVersion;
                sampledTransform = Renderer.transform.localToWorldMatrix;
                sampledQuality = smr.quality;
                sampledGlobalQuality = UnityMeshApi.GlobalInfluences;
                sampledPoseEpoch = poseEpoch;
                sampledPoseRevision = poseRevision;
                CaptureTimes[0] = Lap(ref tick);
                baked.GetVertices(sampledPositions);
                baked.GetNormals(sampledNormals);
                var positions = sampledPositions;
                var normals = sampledNormals;
                var matrix = Renderer.transform.worldToLocalMatrix * helper.transform.localToWorldMatrix;
                // Unity 2019 BakeMesh normals follow the renderer's skin linear transform.
                // Using inverse-transpose here double-corrects nonuniform renderer scale.
                var normalMatrix = matrix;
                int chunks = Input.Positions.Length >= 16384 ? Math.Max(1, Math.Min(64, Workers)) : 1;
                Action<int> copy = part =>
                {
                    bool changed = false;
                    for (int i = Input.Positions.Length * part / chunks; i < Input.Positions.Length * (part + 1) / chunks; i++)
                    {
                        var p = MeshData.V(matrix.MultiplyPoint3x4(positions[i]));
                        var n = MeshData.V(normalMatrix.MultiplyVector(normals[i]).normalized);
                        if (postSkin != null)
                        {
                            p = MeshData.V(postSkin[0][i].MultiplyPoint3x4(MeshData.V(p)));
                            n = MeshData.V(postSkin[1][i].MultiplyVector(MeshData.V(n)).normalized);
                        }
                        changed |= Different(Input.Positions[i], p) || Different(Input.Normals[i], n);
                        Input.Positions[i] = p;
                        Input.Normals[i] = n;
                    }

                    inputChanges[part] = changed;
                };
                if (chunks > 1)
                    Work.For(0, chunks, copy);
                else
                    copy(0);
                for (int part = 0; part < chunks; part++)
                    if (inputChanges[part])
                    {
                        InputVersion++;
                        break;
                    }

                CaptureTimes[1] = Lap(ref tick);
                var poses = bindposes;
                var bones = bonesNow;
                for (int b = 0; b < poses.Length; b++)
                    matrices[b] = b < bones.Length && bones[b] != null ? Renderer.transform.worldToLocalMatrix * bones[b].localToWorldMatrix * poses[b] : Matrix4x4.identity;
                int maxInfluences = smr.quality == SkinQuality.Bone1 ? 1 : smr.quality == SkinQuality.Bone2 ? 2 : smr.quality == SkinQuality.Bone4 ? 4 : UnityMeshApi.GlobalInfluences;
                InfluenceLimit = maxInfluences;
                CaptureTimes[2] = Lap(ref tick);
                cpuSkinReady = false;
                if (Target && cpu)
                    PrepareCpuSkin();
                CaptureTimes[3] = Lap(ref tick);
            }
            else
            {
                RefreshStatic();
                bool changed = false;
                for (int i = 0; i < Input.Positions.Length; i++)
                {
                    changed |= Different(Input.Positions[i], staticPositions[i]) || Different(Input.Normals[i], staticNormals[i]);
                    Input.Positions[i] = staticPositions[i];
                    Input.Normals[i] = staticNormals[i];
                }

                if (changed)
                    InputVersion++;
            }

            if (cpu && bvhVersion != InputVersion)
            {
                Bvh.Refit();
                InputBvhRefits++;
                bvhVersion = InputVersion;
            }

            if (!Target || Output == null || !liveOutput)
            {
                for (int i = 0; i < DisplayPositions.Length; i++)
                    if (Different(Input.Positions[i], DisplayPositions[i]) || Different(Input.Normals[i], Pick.Normals[i]))
                    {
                        DisplayVersion++;
                        break;
                    }

                Array.Copy(Input.Positions, DisplayPositions, DisplayPositions.Length);
                Array.Copy(Input.Normals, Pick.Normals, Pick.Normals.Length);
                displayInputVersion = InputVersion;
                if (PickNeeded)
                    RefreshPick();
            }

            CaptureTimes[4] = Lap(ref tick);
            LastCapturedFrame = Time.frameCount;
            if (smr != null || inputBefore != InputVersion || CaptureVersion == 0)
                CaptureVersion++;
            Error = null;
        }

        // Read only our published working buffer for rollback, never for a solve input.
        public bool CopyOwnBindDelta(V3[] destination)
        {
            if (Output == null || outputPositions == null || destination.Length != Rest.Positions.Length) return false;
            for (int i = 0; i < destination.Length; i++) destination[i] = MeshData.V(outputPositions[i]) - Rest.Positions[i];
            return true;
        }

        public void ApplyFixed(V3[] bindDelta)
        {
            if (bindDelta.Length != Rest.Positions.Length)
                throw new InvalidOperationException("Static topology mismatch");
            // Native skinning keeps animating the same owned mesh. No mesh writes
            // or shading rebuild are needed until intent changes or author picking.
            if (appliedFixed == bindDelta && Output != null && !baseOutputDirty)
            {
                if ((PickNeeded || RuntimeDisplayNeeded) && appliedFixedCapture != CaptureVersion)
                {
                    SampleFixedDisplay();
                    appliedFixedCapture = CaptureVersion;
                }

                return;
            }

            for (int i = 0; i < bindDelta.Length; i++)
                fixedPosed[i] = PoseDelta(i, bindDelta[i]);
            Apply(fixedPosed, bindDelta);
            appliedFixed = bindDelta;
            appliedFixedCapture = CaptureVersion;
        }

        void SampleFixedDisplay()
        {
            PreviewPositions = null;
            var shownMesh = MeshData.Get(Renderer);
            if (shownMesh == null || shownMesh.vertexCount != Rest.Positions.Length)
                throw new InvalidOperationException("Displayed mesh does not match the current topology");
            if (Renderer is SkinnedMeshRenderer)
            {
                if (displayBaked == null)
                    displayBaked = new Mesh
                    {
                        name = "FleshSqueeze fixed display"
                    };
                try
                {
                    // Final output is sampled only for display/picking, never as solve input.
                    if (interopWeights != null)
                    {
                        if (interopDisplay == null)
                        {
                            interopDisplay = MeshData.Clone(shownMesh);
                            interopDisplay.name = "FleshSqueeze external display sampler";
                            interopDisplay.boneWeights = interopWeights;
                        }
                        shownMesh.GetVertices(sampledPositions);
                        shownMesh.GetNormals(sampledNormals);
                        interopDisplay.SetVertices(sampledPositions);
                        interopDisplay.SetNormals(sampledNormals);
                    }
                    sampler.sharedMesh = interopDisplay != null ? interopDisplay : shownMesh;
                    var smr = (SkinnedMeshRenderer)Renderer;
                    for (int i = 0; i < shownMesh.blendShapeCount; i++)
                        sampler.SetBlendShapeWeight(i, smr.GetBlendShapeWeight(i));
                    sampler.BakeMesh(displayBaked);
                    DisplayBakes++;
                    displayBaked.GetVertices(sampledPositions);
                    displayBaked.GetNormals(sampledNormals);
                    var matrix = Renderer.transform.worldToLocalMatrix * helper.transform.localToWorldMatrix;
                    Rows(DisplayPositions.Length, i =>
                    {
                        DisplayPositions[i] = MeshData.V(matrix.MultiplyPoint3x4(sampledPositions[i]));
                        Pick.Normals[i] = MeshData.V(matrix.MultiplyVector(sampledNormals[i]).normalized);
                        if (postSkin != null)
                        {
                            DisplayPositions[i] = MeshData.V(postSkin[0][i].MultiplyPoint3x4(MeshData.V(DisplayPositions[i])));
                            Pick.Normals[i] = MeshData.V(postSkin[1][i].MultiplyVector(MeshData.V(Pick.Normals[i])).normalized);
                        }
                    });
                }
                finally
                {
                    sampler.sharedMesh = interopInput != null ? interopInput : Basis;
                    var smr = (SkinnedMeshRenderer)Renderer;
                    for (int i = 0; i < Basis.blendShapeCount; i++)
                        sampler.SetBlendShapeWeight(i, smr.GetBlendShapeWeight(i));
                }
            }
            else
            {
                shownMesh.GetVertices(sampledPositions);
                shownMesh.GetNormals(sampledNormals);
                for (int i = 0; i < DisplayPositions.Length; i++)
                {
                    DisplayPositions[i] = MeshData.V(sampledPositions[i]);
                    Pick.Normals[i] = sampledNormals.Count == sampledPositions.Count ? MeshData.V(sampledNormals[i]) : Rest.Normals[i];
                }
            }

            DisplayVersion++;
            displayInputVersion = InputVersion;
            if (PickNeeded)
                RefreshPick();
        }

        public void RefreshPresentation()
        {
            if (!PickNeeded && !DisplayNeeded && !RuntimeDisplayNeeded) return;
            var pose = MeshInterop.Resolve(Renderer);
            if (pose == null || pose.Presented == null)
            {
                CaptureDisplayOnly(true);
                return;
            }
            int revision = pose.Revision == null ? 0 : pose.Revision();
            bool author = PickNeeded || RuntimeDisplayNeeded;
            if (presentedEpoch == pose.Epoch && presentedRevision == revision && presentedDisplayVersion == DisplayVersion && presentedForAuthor == author) return;
            var positions = !author && pose.PresentedPositions != null ? pose.PresentedPositions() : null;
            var shown = positions != null ? null : pose.Presented();
            if (shown == null && positions == null)
            {
                CaptureDisplayOnly(true);
                return;
            }
            if (positions != null ? positions.Length != DisplayPositions.Length : shown.Length != 2 || shown[0] == null || shown[1] == null
                || shown[0].Length != DisplayPositions.Length || shown[1].Length != DisplayPositions.Length)
                throw new InvalidOperationException("Physical presentation does not match the editing topology");
            if (!author)
            {
                PreviewPositions = positions ?? shown[0];
                DisplayVersion++;
                presentedEpoch = pose.Epoch;
                presentedRevision = revision;
                presentedDisplayVersion = DisplayVersion;
                presentedForAuthor = false;
                return;
            }
            PreviewPositions = null;
            bool changed = false;
            for (int i = 0; i < DisplayPositions.Length; i++)
            {
                var p = MeshData.V(shown[0][i]);
                var n = MeshData.V(shown[1][i]).Normalized;
                changed |= Different(DisplayPositions[i], p) || Different(Pick.Normals[i], n);
                DisplayPositions[i] = p;
                Pick.Normals[i] = n;
            }
            if (changed) DisplayVersion++;
            if (PickNeeded) RefreshPick();
            presentedEpoch = pose.Epoch;
            presentedRevision = revision;
            presentedDisplayVersion = DisplayVersion;
            presentedForAuthor = true;
        }

        public void CaptureDisplayOnly(bool providerReady)
        {
            if (!DisplayNeeded || PickNeeded || RuntimeDisplayNeeded || Renderer == null) return;
            var pose = MeshInterop.Resolve(Renderer);
            if (pose != null && pose.Presented != null && !providerReady) return;
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr == null)
            {
                if (displayBasis == BasisVersion && sampledDisplayMesh == MeshData.Get(Renderer)) return;
                SampleFixedDisplay();
                displayBasis = BasisVersion;
                sampledDisplayMesh = MeshData.Get(Renderer);
                return;
            }

            ConfigureInputPose();
            helper.transform.position = Renderer.transform.position;
            helper.transform.rotation = Renderer.transform.rotation;
            helper.transform.localScale = Vector3.one;
            var bones = inputPose != null && inputPose.Bones != null ? inputPose.Bones() : null;
            if (bones == null) bones = smr.bones;
            sampler.bones = bones;
            sampler.rootBone = smr.rootBone;
            sampler.quality = smr.quality;
            var drawMesh = MeshData.Get(Renderer);
            if (drawMesh == null || drawMesh.vertexCount != Rest.Positions.Length)
                throw new InvalidOperationException("Preview topology no longer matches the current renderer");
            int epoch = pose == null ? 0 : pose.Epoch;
            int revision = postSkin == null || pose.Revision == null ? 0 : pose.Revision();
            bool unchanged = sampledDisplayMesh == drawMesh && displayBasis == BasisVersion
                && displayTransform.Equals(Renderer.transform.localToWorldMatrix)
                && displayPoseEpoch == epoch && displayPoseRevision == revision
                && displayQuality == smr.quality && displayGlobalQuality == UnityMeshApi.GlobalInfluences
                && displayBones != null && displayBones.Length == bones.Length
                && displayShapes != null && displayShapes.Length == drawMesh.blendShapeCount;
            if (displayBones == null || displayBones.Length != bones.Length) displayBones = new Matrix4x4[bones.Length];
            if (displayShapes == null || displayShapes.Length != drawMesh.blendShapeCount) displayShapes = new float[drawMesh.blendShapeCount];
            for (int i = 0; i < bones.Length; i++)
            {
                var next = bones[i] != null ? bones[i].localToWorldMatrix : Matrix4x4.identity;
                unchanged &= displayBones[i].Equals(next);
                displayBones[i] = next;
            }
            for (int i = 0; i < displayShapes.Length; i++)
            {
                float next = smr.GetBlendShapeWeight(i);
                unchanged &= displayShapes[i] == next;
                displayShapes[i] = next;
            }
            unchanged &= displayedOutputVersion == DisplayVersion;
            if (!unchanged) SampleFixedDisplay();
            sampledDisplayMesh = drawMesh;
            displayBasis = BasisVersion;
            displayTransform = Renderer.transform.localToWorldMatrix;
            displayPoseEpoch = epoch;
            displayPoseRevision = revision;
            displayQuality = smr.quality;
            displayGlobalQuality = UnityMeshApi.GlobalInfluences;
            displayedOutputVersion = DisplayVersion;
        }
        int displayedOutputVersion = -1;

        public void Apply(V3[] delta, V3[] bindDelta = null)
        {
            appliedFixed = null;
            PrepareCpuSkin();
            long tick = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            if (delta.Length != Basis.vertexCount)
                throw new InvalidOperationException("Output count mismatch");
            if (Output == null)
            {
                Output = MeshData.Clone(Basis);
                Output.name = Original.name + " [FleshSqueeze output]";
                Output.MarkDynamic();
                Swap(Output);
                ActivateBakes();
            }

            bool changed = false, displayChanged = displayInputVersion != InputVersion;
            for (int i = 0; i < delta.Length; i++)
            {
                if (delta[i].LengthSquared > 1e-24f)
                    changed = true;
                displaced[i] = Input.Positions[i] + delta[i];
                displayChanged |= (displaced[i] - DisplayPositions[i]).LengthSquared > 0;
                DisplayPositions[i] = displaced[i];
                outputPositions[i] = Renderer is SkinnedMeshRenderer ? MeshData.V(Rest.Positions[i]) + (bindDelta != null ? MeshData.V(bindDelta[i]) : inverse[i].MultiplyVector(MeshData.V(delta[i]))) : MeshData.V(Input.Positions[i] + delta[i]);
                bindOutput[i] = MeshData.V(outputPositions[i]);
            }

            if (displayChanged)
                DisplayVersion++;
            OutputTimes[0] = Lap(ref tick);
            if (changed)
            {
                if (!(Renderer is SkinnedMeshRenderer))
                    normalBuffer.CalculateShading(Input.Positions, geometricBefore, Workers);
                normalBuffer.CalculateShading(bindOutput, geometricAfter, Workers);
                var before = Renderer is SkinnedMeshRenderer ? ShadingReference : geometricBefore;
                var after = geometricAfter;
                if (PickNeeded)
                {
                    normalBuffer.CalculateShading(Input.Positions, pickBefore, Workers);
                    normalBuffer.CalculateShading(displaced, pickAfter, Workers);
                }

                Rows(delta.Length, i =>
                {
                    var original = Renderer is SkinnedMeshRenderer ? MeshData.V(baselineNormals[i]) : Input.Normals[i];
                    outputNormals[i] = MeshData.V(Shading.Rotate(original, before[i], after[i]).Normalized);
                    Pick.Normals[i] = PickNeeded ? Shading.Rotate(Input.Normals[i], pickBefore[i], pickAfter[i]).Normalized : Input.Normals[i];
                });
            }
            else
            {
                if (Renderer is SkinnedMeshRenderer)
                    Array.Copy(baselineNormals, outputNormals, baselineNormals.Length);
                else
                    for (int i = 0; i < outputNormals.Length; i++)
                        outputNormals[i] = MeshData.V(Input.Normals[i]);
                Array.Copy(Input.Normals, Pick.Normals, Pick.Normals.Length);
            }

            OutputTimes[1] = Lap(ref tick);
            if (changed)
                UnifyShading();
            if (PickNeeded)
                RefreshPick();
            OutputTimes[2] = Lap(ref tick);
            Output.vertices = outputPositions;
            Output.normals = outputNormals;
            if (baselineTangents.Length == outputNormals.Length)
            {
                for (int i = 0; i < baselineTangents.Length; i++)
                {
                    var v = Renderer is SkinnedMeshRenderer || staticTangents == null ? baselineTangents[i] : staticTangents[i];
                    if (!changed)
                    {
                        outputTangents[i] = v;
                        continue;
                    }

                    var from = Renderer is SkinnedMeshRenderer ? ShadingReference[i] : geometricBefore[i];
                    var transported = Shading.Rotate(new V3(v.x, v.y, v.z), from, geometricAfter[i]);
                    var t = MeshData.V(transported);
                    t = (t - outputNormals[i] * Vector3.Dot(outputNormals[i], t)).normalized;
                    outputTangents[i] = new Vector4(t.x, t.y, t.z, v.w);
                }

                Output.tangents = outputTangents;
            }

            Output.RecalculateBounds();
            MeshInterop.NotifyChanged(Renderer);
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr != null)
            {
                var lo = MeshData.V(originalBounds.min);
                var hi = MeshData.V(originalBounds.max);
                foreach (var point in DisplayPositions)
                {
                    lo = V3.Min(lo, point);
                    hi = V3.Max(hi, point);
                }

                lastBounds = new Bounds(MeshData.V((lo + hi) * .5f), MeshData.V(hi - lo));
                smr.localBounds = lastBounds;
            }

            OutputTimes[3] = Lap(ref tick);
            liveOutput = changed;
            baseOutputDirty = false;
            displayInputVersion = InputVersion;
        }

        public void ResetLive()
        {
            appliedFixed = null;
            if (Output == null || !liveOutput && !baseOutputDirty)
                return;
            if (!(Renderer is SkinnedMeshRenderer))
                RefreshStatic();
            Output.vertices = MeshData.V(Renderer is SkinnedMeshRenderer ? Rest.Positions : staticPositions);
            Output.normals = Renderer is SkinnedMeshRenderer ? baselineNormals : MeshData.V(staticNormals);
            if (baselineTangents.Length == Rest.Positions.Length)
                Output.tangents = Renderer is SkinnedMeshRenderer ? baselineTangents : staticTangents;
            Output.RecalculateBounds();
            MeshInterop.NotifyChanged(Renderer);
            liveOutput = false;
            baseOutputDirty = false;
            for (int i = 0; i < DisplayPositions.Length; i++)
                if (Different(DisplayPositions[i], Input.Positions[i]) || Different(Pick.Normals[i], Input.Normals[i]))
                {
                    DisplayVersion++;
                    break;
                }

            Array.Copy(Input.Positions, DisplayPositions, DisplayPositions.Length);
            Array.Copy(Input.Normals, Pick.Normals, Pick.Normals.Length);
            displayInputVersion = InputVersion;
            if (PickNeeded)
                RefreshPick();
        }

        public GpuMesh Gpu(ComputeShader asset)
        {
            if (gpu == null)
                gpu = new GpuMesh(asset, this, boneIndices, boneWeights, matrices);
            gpu.Target.Update(Input, InputVersion);
            if (!(Renderer is SkinnedMeshRenderer) && staticTangents != null)
                gpu.SetTangents(staticTangents);
            return gpu;
        }

        public void ApplyGpu(V3[] delta, ComputeShader asset)
        {
            if (delta.Length != Rest.Positions.Length)
                throw new InvalidOperationException("GPU output count mismatch");
            bool changed = false;
            for (int i = 0; i < delta.Length; i++)
                if (delta[i].LengthSquared > 1e-24f)
                {
                    changed = true;
                    break;
                }

            var result = Gpu(asset).Apply(delta, matrices, InfluenceLimit, changed);
            WriteGpu(result);
        }

        public void ApplyGpu(GpuAccumulator sum, ComputeShader asset)
        {
            SubmitGpu(sum, asset);
            CompleteGpu();
        }

        public void SubmitGpu(GpuAccumulator sum, ComputeShader asset)
        {
            Gpu(asset).Submit(sum.Final, sum.Changed, matrices, InfluenceLimit);
        }

        public void CompleteGpu(V3[] delta = null)
        {
            long tick = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var values = gpu.Read();
            GpuOutputTimes[0] = Lap(ref tick);
            if (delta != null)
                CopyGpuDelta(values, delta);
            WriteGpu(values);
        }

        public void ReadGpuDelta(V3[] delta)
        {
            var values = gpu.Read();
            CopyGpuDelta(values, delta);
        }

        void CopyGpuDelta(GpuVertex[] values, V3[] delta)
        {
            if (delta.Length != values.Length)
                throw new InvalidOperationException("GPU follow topology mismatch");
            for (int i = 0; i < delta.Length; i++)
            {
                if (!values[i].Delta.IsFinite)
                    throw new InvalidOperationException("Non-finite GPU final displacement");
                delta[i] = values[i].Delta;
            }
        }

        public void CacheFixedOutput(V3[] bindDelta)
        {
            appliedFixed = bindDelta;
            appliedFixedCapture = CaptureVersion;
        }

        public V3 PoseDelta(int vertex, V3 delta)
        {
            PrepareCpuSkin();
            return Renderer is SkinnedMeshRenderer ? MeshData.V(skin[vertex].MultiplyVector(MeshData.V(delta))) : delta;
        }

        public V3 BindDelta(int vertex, V3 delta)
        {
            PrepareCpuSkin();
            return Renderer is SkinnedMeshRenderer ? MeshData.V(inverse[vertex].MultiplyVector(MeshData.V(delta))) : delta;
        }

        void PrepareCpuSkin()
        {
            if (cpuSkinReady || !(Renderer is SkinnedMeshRenderer))
                return;
            SkinPreparations++;
            Rows(skin.Length, i =>
            {
                var m = new Matrix4x4();
                float total = 0;
                var indices = poseBoneIndices ?? boneIndices;
                var weights = poseBoneWeights ?? boneWeights;
                int length = Math.Min(InfluenceLimit, indices[i].Length);
                for (int b = 0; b < length; b++)
                {
                    int index = indices[i][b];
                    if (index < 0 || index >= matrices.Length)
                        throw new InvalidOperationException("Bone index outside bindposes");
                    float weight = weights[i][b];
                    total += weight;
                    var a = matrices[index];
                    m.m00 += a.m00 * weight;
                    m.m01 += a.m01 * weight;
                    m.m02 += a.m02 * weight;
                    m.m10 += a.m10 * weight;
                    m.m11 += a.m11 * weight;
                    m.m12 += a.m12 * weight;
                    m.m20 += a.m20 * weight;
                    m.m21 += a.m21 * weight;
                    m.m22 += a.m22 * weight;
                }

                if (total < 1e-8f)
                    m = Matrix4x4.identity;
                else
                {
                    float w = 1 / total;
                    m.m00 *= w;
                    m.m01 *= w;
                    m.m02 *= w;
                    m.m10 *= w;
                    m.m11 *= w;
                    m.m12 *= w;
                    m.m20 *= w;
                    m.m21 *= w;
                    m.m22 *= w;
                }

                m.m33 = 1;
                if (postSkin != null)
                    m = postSkin[0][i] * m;
                skin[i] = m;
                inverse[i] = MeshData.InverseLinear(m);
            });
            cpuSkinReady = true;
        }

        void WriteGpu(GpuVertex[] result)
        {
            appliedFixed = null;
            long tick = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            bool changed = result.Length > 0 && result[0].Changed != 0;
            int chunks = result.Length >= 16384 ? Math.Max(1, Math.Min(64, Workers)) : 1;
            if (chunks > 1)
                Work.For(0, chunks, part => CopyGpuRange(result, part, chunks));
            else
                CopyGpuRange(result, 0, 1);
            bool displayChanged = false;
            for (int part = 0; part < chunks; part++)
                displayChanged |= outputChanged[part];
            if (displayChanged)
                DisplayVersion++;
            if (changed)
                UnifyShading();
            GpuOutputTimes[1] = Lap(ref tick);
            if (Output == null)
            {
                Output = MeshData.Clone(Basis);
                Output.name = Original.name + " [FleshSqueeze output]";
                Output.MarkDynamic();
                Swap(Output);
                ActivateBakes();
            }

            Output.vertices = outputPositions;
            Output.normals = outputNormals;
            if (outputTangents.Length == result.Length)
                Output.tangents = outputTangents;
            Output.RecalculateBounds();
            MeshInterop.NotifyChanged(Renderer);
            if (PickNeeded)
                RefreshPick();
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr != null)
            {
                var lo = MeshData.V(originalBounds.min);
                var hi = MeshData.V(originalBounds.max);
                for (int part = 0; part < chunks; part++)
                {
                    lo = V3.Min(lo, displayMin[part]);
                    hi = V3.Max(hi, displayMax[part]);
                }

                lastBounds = new Bounds(MeshData.V((lo + hi) * .5f), MeshData.V(hi - lo));
                smr.localBounds = lastBounds;
            }

            GpuOutputTimes[2] = Lap(ref tick);
            liveOutput = changed;
            baseOutputDirty = false;
        }

        void CopyGpuRange(GpuVertex[] result, int part, int chunks)
        {
            int start = result.Length * part / chunks, end = result.Length * (part + 1) / chunks;
            bool changed = false;
            var lo = new V3(float.MaxValue, float.MaxValue, float.MaxValue);
            var hi = new V3(-float.MaxValue, -float.MaxValue, -float.MaxValue);
            for (int i = start; i < end; i++)
            {
                var v = result[i];
                if (!v.Position.IsFinite || !v.Normal.IsFinite || !v.Display.IsFinite || !v.PickNormal.IsFinite)
                    throw new InvalidOperationException("Invalid GPU skin output; CPU fallback required");
                outputPositions[i] = MeshData.V(v.Position);
                outputNormals[i] = MeshData.V(v.Normal);
                if (outputTangents.Length == result.Length)
                    outputTangents[i] = v.Tangent;
                changed |= Different(DisplayPositions[i], v.Display) || Different(Pick.Normals[i], v.PickNormal);
                DisplayPositions[i] = v.Display;
                Pick.Normals[i] = v.PickNormal;
                lo = V3.Min(lo, v.Display);
                hi = V3.Max(hi, v.Display);
            }

            outputChanged[part] = changed;
            displayMin[part] = lo;
            displayMax[part] = hi;
        }

        void UnifyShading()
        {
            foreach (var group in EditWeld.Joined)
            {
                var reference = baselineNormals[group[0]];
                bool smooth = true;
                foreach (int i in group)
                    if (Vector3.Dot(reference, baselineNormals[i]) < .999f)
                    {
                        smooth = false;
                        break;
                    }

                if (!smooth)
                    continue;
                Vector3 normal = Vector3.zero;
                V3 pick = V3.Zero;
                foreach (int i in group)
                {
                    normal += outputNormals[i];
                    pick += Pick.Normals[i];
                }

                normal.Normalize();
                pick = pick.Normalized;
                foreach (int i in group)
                {
                    outputNormals[i] = normal;
                    Pick.Normals[i] = pick;
                    if (outputTangents.Length == outputNormals.Length)
                    {
                        var t = outputTangents[i];
                        var direction = new Vector3(t.x, t.y, t.z);
                        direction = (direction - normal * Vector3.Dot(normal, direction)).normalized;
                        outputTangents[i] = new Vector4(direction.x, direction.y, direction.z, t.w);
                    }
                }
            }
        }

        public void RefreshPick()
        {
            if (pickVersion == DisplayVersion)
                return;
            PickBvh.Refit();
            PickBvhRefits++;
            pickVersion = DisplayVersion;
        }

        static bool Different(V3 a, V3 b)
        {
            return a.X != b.X || a.Y != b.Y || a.Z != b.Z;
        }

        public void SetBakeWeight(string name, float weight)
        {
            float old;
            if (bakedWeights.TryGetValue(name, out old) && old == weight)
            {
                var renderer = Renderer as SkinnedMeshRenderer;
                int shape = renderer != null && Output != null ? Output.GetBlendShapeIndex(name) : -1;
                if (shape >= 0 && renderer.GetBlendShapeWeight(shape) != weight)
                    renderer.SetBlendShapeWeight(shape, weight);
                return;
            }

            bakedWeights[name] = weight;
            staticDirty = true;
            if (!(Renderer is SkinnedMeshRenderer))
                baseOutputDirty = true;
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr != null && Output != null)
            {
                int index = Output.GetBlendShapeIndex(name);
                if (index >= 0)
                    smr.SetBlendShapeWeight(index, weight);
            }
        }

        public Surface ReferenceSurface()
        {
            var points = (V3[])Rest.Positions.Clone();
            var normals = (V3[])Rest.Normals.Clone();
            bool changedNormals = false;
            foreach (var activation in bakedWeights)
            {
                int shape = Basis.GetBlendShapeIndex(activation.Key);
                if (shape < 0)
                    continue;
                var p = new Vector3[points.Length];
                var n = new Vector3[points.Length];
                var t = new Vector3[points.Length];
                Basis.GetBlendShapeFrameVertices(shape, 0, p, n, t);
                float weight = activation.Value / 100;
                for (int i = 0; i < points.Length; i++)
                {
                    points[i] += MeshData.V(p[i]) * weight;
                    normals[i] += MeshData.V(n[i]) * weight;
                    changedNormals |= weight != 0 && n[i].sqrMagnitude > 0;
                }
            }

            if (changedNormals)
                for (int i = 0; i < normals.Length; i++)
                    normals[i] = normals[i].Normalized;
            return new Surface(points, Rest.Triangles, normals);
        }

        Matrix4x4[] ReferenceMatrices(MeshHandle anchor)
        {
            var source = Renderer as SkinnedMeshRenderer;
            var target = anchor != null ? anchor.Renderer as SkinnedMeshRenderer : null;
            int influences = source == null ? 0 : source.quality == SkinQuality.Bone1 ? 1 : source.quality == SkinQuality.Bone2 ? 2 : source.quality == SkinQuality.Bone4 ? 4 : UnityMeshApi.GlobalInfluences;
            Matrix4x4[] boneMaps = null;
            if (source != null && target != null)
            {
                var targetBones = target.bones;
                var sourceBones = source.bones;
                var byBone = new Dictionary<Transform, Matrix4x4>();
                for (int i = 0; i < targetBones.Length && i < anchor.bindposes.Length; i++)
                    if (targetBones[i] != null && !byBone.ContainsKey(targetBones[i]))
                        byBone.Add(targetBones[i], anchor.Renderer.transform.localToWorldMatrix * anchor.bindposes[i].inverse);
                Matrix4x4 fallback = Renderer.transform.localToWorldMatrix;
                bool shared = false;
                for (int i = 0; i < sourceBones.Length && i < bindposes.Length; i++)
                {
                    Matrix4x4 bone;
                    if (sourceBones[i] != null && byBone.TryGetValue(sourceBones[i], out bone))
                    {
                        fallback = bone * bindposes[i];
                        shared = true;
                        break;
                    }
                }

                if (shared)
                {
                    boneMaps = new Matrix4x4[bindposes.Length];
                    for (int i = 0; i < boneMaps.Length; i++)
                    {
                        Matrix4x4 bone;
                        boneMaps[i] = i < sourceBones.Length && sourceBones[i] != null && byBone.TryGetValue(sourceBones[i], out bone) ? bone * bindposes[i] : fallback;
                    }
                }
            }

            var result = new Matrix4x4[Rest.Positions.Length];
            for (int i = 0; i < result.Length; i++)
            {
                if (boneMaps == null)
                {
                    result[i] = Renderer.transform.localToWorldMatrix;
                    continue;
                }

                var m = new Matrix4x4();
                float total = 0;
                for (int b = 0; b < Math.Min(influences, boneIndices[i].Length); b++)
                {
                    int index = boneIndices[i][b];
                    if (index < 0 || index >= boneMaps.Length)
                        throw new InvalidOperationException("参考姿态骨骼索引越界");
                    float weight = boneWeights[i][b];
                    total += weight;
                    for (int row = 0; row < 3; row++)
                        for (int column = 0; column < 4; column++)
                            m[row, column] += boneMaps[index][row, column] * weight;
                }

                if (total < 1e-8f)
                    m = Renderer.transform.localToWorldMatrix;
                else
                    for (int row = 0; row < 3; row++)
                        for (int column = 0; column < 4; column++)
                            m[row, column] /= total;
                m.m33 = 1;
                result[i] = m;
            }

            return result;
        }

        // Shared skeleton bindposes define the reference frame, independent of animated renderer
        // transforms. Unrelated/static meshes retain their scene placement.
        public Surface ReferenceWorld(MeshHandle anchor, Surface surface = null)
        {
            surface = surface ?? ReferenceSurface();
            var maps = ReferenceMatrices(anchor);
            var points = new V3[maps.Length];
            var normals = new V3[maps.Length];
            for (int i = 0; i < maps.Length; i++)
            {
                points[i] = MeshData.V(maps[i].MultiplyPoint3x4(MeshData.V(surface.Positions[i])));
                normals[i] = MeshData.V(maps[i].inverse.transpose.MultiplyVector(MeshData.V(surface.Normals[i])).normalized);
            }

            return new Surface(points, surface.Triangles, normals);
        }

        public V3[] ReferenceDelta(MeshHandle anchor, V3[] values, bool toWorld)
        {
            var maps = ReferenceMatrices(anchor);
            var result = new V3[values.Length];
            if (maps.Length != values.Length)
                throw new InvalidOperationException("参考姿态位移拓扑不匹配");
            for (int i = 0; i < values.Length; i++)
                result[i] = MeshData.V((toWorld ? maps[i] : MeshData.InverseLinear(maps[i])).MultiplyVector(MeshData.V(values[i])));
            return result;
        }

        void RefreshStatic()
        {
            if (!staticDirty)
                return;
            var surface = ReferenceSurface();
            staticPositions = surface.Positions;
            staticNormals = surface.Normals;
            staticTangents = (Vector4[])baselineTangents.Clone();
            if (staticTangents.Length == Rest.Positions.Length)
                foreach (var activation in bakedWeights)
                {
                    int shape = Basis.GetBlendShapeIndex(activation.Key);
                    if (shape < 0)
                        continue;
                    var p = new Vector3[Rest.Positions.Length];
                    var n = new Vector3[p.Length];
                    var t = new Vector3[p.Length];
                    Basis.GetBlendShapeFrameVertices(shape, 0, p, n, t);
                    for (int i = 0; i < t.Length; i++)
                    {
                        var old = staticTangents[i];
                        var next = (new Vector3(old.x, old.y, old.z) + t[i] * (activation.Value / 100)).normalized;
                        staticTangents[i] = new Vector4(next.x, next.y, next.z, old.w);
                    }
                }

            staticDirty = false;
        }

        void Swap(Mesh next)
        {
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr == null)
            {
                MeshData.Set(Renderer, next);
                return;
            }

            var old = smr.sharedMesh;
            var weights = new Dictionary<string, float>();
            if (old != null)
                for (int i = 0; i < old.blendShapeCount; i++)
                    weights[old.GetBlendShapeName(i)] = smr.GetBlendShapeWeight(i);
            MeshData.Set(Renderer, next);
            for (int i = 0; i < next.blendShapeCount; i++)
            {
                float weight;
                if (weights.TryGetValue(next.GetBlendShapeName(i), out weight))
                    smr.SetBlendShapeWeight(i, weight);
            }
        }

        void ActivateBakes()
        {
            var smr = Renderer as SkinnedMeshRenderer;
            if (smr == null)
                return;
            foreach (var b in bakedWeights)
            {
                int index = Output.GetBlendShapeIndex(b.Key);
                if (index >= 0)
                    smr.SetBlendShapeWeight(index, b.Value);
            }
        }

        public void Commit(Mesh candidate, Dictionary<string, float> activations = null, WeldMap inherited = null, PreparedGeometry prepared = null)
        {
            if (prepared == null)
                MeshData.Validate(candidate);
            var old = Basis;
            var oldOutput = Output;
            var oldWeights = new Dictionary<string, float>(bakedWeights);
            var oldWeld = Weld;
            Basis = candidate;
            try
            {
                Prepare(inherited, prepared);
                Output = null;
                if (activations != null)
                {
                    bakedWeights.Clear();
                    foreach (var b in activations)
                        bakedWeights[b.Key] = b.Value;
                }

                if (Target)
                {
                    // Publish the validated topology before asking pose providers to sample it.
                    // Keep the old meshes alive until the transaction succeeds or rolls back.
                    Output = MeshData.Clone(Basis);
                    Output.name = Original.name + " [FleshSqueeze output]";
                    Output.MarkDynamic();
                    Swap(Output);
                    ActivateBakes();
                    Capture();
                    Apply(new V3[Basis.vertexCount]);
                }
                else if (oldOutput != null && Renderer != null && MeshData.Get(Renderer) == oldOutput)
                    MeshData.Set(Renderer, Original);
            }
            catch
            {
                bakedWeights.Clear();
                foreach (var pair in oldWeights)
                    bakedWeights[pair.Key] = pair.Value;
                var failed = Output;
                Basis = old;
                Output = oldOutput;
                if (Renderer != null && (failed != null && MeshData.Get(Renderer) == failed || oldOutput != null && MeshData.Get(Renderer) == oldOutput))
                    Swap(oldOutput != null ? oldOutput : Original);
                if (failed != null && failed != oldOutput)
                    MeshData.Destroy(failed);
                Prepare(oldWeld);
                MeshData.Destroy(candidate);
                throw;
            }

            if (oldOutput != null)
                MeshData.Destroy(oldOutput);
            MeshData.Destroy(old);
        }

        public void Replay(IEnumerable<MeshOperation> operations)
        {
            foreach (var step in ReplaySteps(operations))
                if (step.StartsWith("等待空间索引"))
                    System.Threading.Thread.Sleep(1);
        }

        public IEnumerable<string> ReplaySteps(IEnumerable<MeshOperation> operations)
        {
            var history = operations as MeshOperation[] ?? new List<MeshOperation>(operations).ToArray();
            // Mixed bake histories and older recipes still require full identity.
            bool subdivisionOnly = Renderer is SkinnedMeshRenderer &&
                Array.TrueForAll(history, MeshData.HasSubdivisionEvidence);
            var candidate = MeshData.Clone(Original);
            var activations = new Dictionary<string, float>();
            WeldMap lineage = null;
            bool transferred = false;
            try
            {
                int stepNumber = 0;
                string signature = OriginalSignature, previousOutput = null;
                foreach (var op in history)
                {
                    string context = Renderer.name + " #" + (++stepNumber) + " " + op.Kind + " v" + op.Algorithm + " " + op.Scope + " 槽 " + op.Coordinate + " id=" + op.Id;
                    yield return "检查操作 " + op.Kind;
                    if (previousOutput != null && previousOutput != op.InputSignature)
                        throw new InvalidOperationException("历史输入不匹配，操作链断开，原数据保留 " + context + " 上一步输出 " + previousOutput + " 本步输入 " + op.InputSignature);
                    bool inputMatches = signature == op.InputSignature;
                    if (stepNumber == 1 || (subdivisionOnly && !inputMatches))
                        inputMatches = MeshData.MatchesReplaySignature(candidate, op.InputSignature, subdivisionOnly ? op.InputParts : null, out signature);
                    if (!inputMatches)
                        throw new InvalidOperationException("历史输入不匹配，原数据保留 " + context + " " + MeshData.Difference(candidate, op.InputParts) + " 预期 " + op.InputSignature + " 实际 " + signature + " 当前索引 " + MeshData.TopologySignature(candidate));
                    if (op.Kind == "subdivide")
                    {
                        var plan = MeshData.ReplaySubdivision(candidate, op);
                        if (op.Algorithm >= 2)
                            lineage = (lineage ?? MeshData.BuildWeld(candidate, MeshData.Surface(candidate))).Expand(plan);
                        else
                            lineage = null;
                        Mesh next = null;
                        foreach (var step in MeshData.SubdivideSteps(candidate, plan, value => next = value, op.Algorithm >= 3))
                            yield return step;
                        MeshData.Destroy(candidate);
                        candidate = next;
                    }
                    else if (op.Kind == "basis")
                    {
                        lineage = null;
                        if (op.Delta == null || candidate.vertexCount != op.Delta.Length)
                            throw new InvalidOperationException("烘焙长度不匹配 " + context + " 网格 " + candidate.vertexCount + " 增量 " + (op.Delta == null ? -1 : op.Delta.Length));
                        MeshData.ApplyBasis(candidate, op.Delta, op.DeltaNormals, op.DeltaTangents);
                    }
                    else if (op.Kind == "blendshape")
                    {
                        lineage = null;
                        if (op.Delta == null || candidate.vertexCount != op.Delta.Length)
                            throw new InvalidOperationException("烘焙长度不匹配 " + context + " 网格 " + candidate.vertexCount + " 增量 " + (op.Delta == null ? -1 : op.Delta.Length));
                        candidate.AddBlendShapeFrame(op.Name, 100, MeshData.V(op.Delta), op.DeltaNormals != null ? MeshData.V(op.DeltaNormals) : new Vector3[candidate.vertexCount], op.DeltaTangents != null ? MeshData.V(op.DeltaTangents) : new Vector3[candidate.vertexCount]);
                        activations[op.Name] = op.Weight;
                    }
                    else
                        throw new InvalidOperationException("Unknown mesh operation");
                    yield return "核对网格签名";
                    if (!MeshData.MatchesReplaySignature(candidate, op.OutputSignature, subdivisionOnly ? op.OutputParts : null, out signature))
                        throw new InvalidOperationException("历史输出不匹配 " + context + " " + MeshData.Difference(candidate, op.OutputParts) + " 预期 " + op.OutputSignature + " 实际 " + signature);
                    previousOutput = op.OutputSignature;
                }

                // The verified saved output is the key used by paint fields, selections
                // and undo. Retain it so EnsureField never resamples identical vertices.
                var preparation = PrepareGeometry(candidate, previousOutput ?? signature, Workers);
                while (!preparation.IsCompleted)
                    yield return "等待空间索引";
                var geometry = preparation.GetResult();
                yield return "提交已校验网格";
                Commit(candidate, activations, lineage, geometry);
                transferred = true;
            }
            finally
            {
                if (!transferred)
                    MeshData.Destroy(candidate);
            }
        }

        public void Dispose()
        {
            if (interopInput != null)
                MeshData.Destroy(interopInput);
            if (interopDisplay != null)
                MeshData.Destroy(interopDisplay);
            interopInput = null;
            interopDisplay = null;
            if (gpu != null)
            {
                gpu.Dispose();
                gpu = null;
            }

            if (Renderer != null && Output != null && MeshData.Get(Renderer) == Output)
            {
                var smr = Renderer as SkinnedMeshRenderer;
                if (smr != null && smr.localBounds == lastBounds)
                    smr.localBounds = originalBounds;
                Swap(Original);
            }

            if (Output != null)
                MeshData.Destroy(Output);
            if (Basis != null)
                MeshData.Destroy(Basis);
            if (baked != null)
                MeshData.Destroy(baked);
            if (displayBaked != null)
                MeshData.Destroy(displayBaked);
            if (helper != null)
                MeshData.Destroy(helper);
        }
    }
}
