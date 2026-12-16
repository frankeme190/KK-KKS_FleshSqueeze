using System;
using System.Collections.Generic;
using UnityEngine;
#if !KK
using Unity.Collections;
using UnityEngine.Rendering;

#endif
namespace FleshSqueeze.Runtime
{
    // Platform boundaries live here. Shared geometry and its serialized indices
    // remain unchanged; unsupported attributes are never silently discarded.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct BoneInfluence
    {
        public int boneIndex;
        public float weight;
    }

    public static class UnityMeshApi
    {
        sealed class LogicalBones
        {
            public Mesh Owner;
            public byte[] Counts;
            public BoneInfluence[] Influences;
            public string Notice;
        }

        // Native storage is a display adapter: four slots in 5.6 and quantized
        // expanded weights in 2019. Immutable logical data drives new topology replay.
        static readonly Dictionary<int, LogicalBones> logicalBones = new Dictionary<int, LogicalBones>();

        static LogicalBones Logical(Mesh mesh)
        {
            LogicalBones value;
            if (mesh != null && logicalBones.TryGetValue(mesh.GetInstanceID(), out value) && value.Owner == mesh)
            {
                if (value.Counts.Length != mesh.vertexCount)
                    throw new InvalidOperationException("完整骨骼权重与拓扑不匹配，保留编辑数据并暂停");
                return value;
            }
            return null;
        }

        public static void CopyBones(Mesh input, Mesh output)
        {
            var value = Logical(input);
            if (value != null)
                logicalBones[output.GetInstanceID()] = new LogicalBones { Owner = output, Counts = value.Counts, Influences = value.Influences, Notice = value.Notice };
        }

        public static void ReleaseBones(Mesh mesh)
        {
            if (mesh != null)
                logicalBones.Remove(mesh.GetInstanceID());
        }

        public static long LogicalBoneBytes(Mesh mesh)
        {
            var value = Logical(mesh);
            return value == null ? 0 : value.Counts.LongLength + value.Influences.LongLength * 8 + 128;
        }

        public static string BoneNotice(Mesh mesh)
        {
            var value = Logical(mesh);
            return value == null ? "" : value.Notice;
        }

        public static long SubdivisionBoneBytes(Mesh input, int vertices)
        {
#if KK
            var value = Logical(input);
            int maximum = 4;
            if (value != null)
                foreach (byte count in value.Counts)
                    maximum = Math.Max(maximum, count);
            // A midpoint merges both parents; include candidate and commit copies.
            return (long)vertices * (1 + 8 * Math.Min(255, maximum * 2)) * 2;
#else
            return 0;
#endif
        }

        public static Vector3 Normalize(Vector3 value)
        {
#if KK
            // Unity 5.6 rounds the squared length through Mathf.Sqrt(float).
            // Unity 2019 converts the expression straight to Math.Sqrt(double).
            // Keep its existing output bits for persisted normal/tangent replay.
            float length = (float)Math.Sqrt((double)value.x * value.x + (double)value.y * value.y + (double)value.z * value.z);
            return length > 1e-5f ? new Vector3(value.x / length, value.y / length, value.z / length) : Vector3.zero;
#else
            return value.normalized;
#endif
        }

#if KK
        public const int UvChannels = 4;
        public const int MaximumVertices = 65535;
#else
        public const int UvChannels = 8;
        public const int MaximumVertices = int.MaxValue;
#endif
        public static void EnsureCapacity(int vertices)
        {
            if (vertices > MaximumVertices)
                throw new InvalidOperationException("KK / Unity 5.6 单网格最多 65535 顶点；此候选需要分块输出支持。保留原网格及全部编辑数据，请缩小选区或减少级数。");
        }

        public static void IndexCapacity(Mesh mesh, int vertices, Mesh input = null)
        {
            EnsureCapacity(vertices);
#if !KK
            mesh.indexFormat = vertices > 65535 ? IndexFormat.UInt32 : input != null ? input.indexFormat : IndexFormat.UInt32;
#endif
        }

        public static void GetUVs(Mesh mesh, int channel, List<Vector4> values)
        {
            values.Clear();
            if (channel < UvChannels)
                mesh.GetUVs(channel, values);
        }

        public static int UvDimension(Mesh mesh, int channel)
        {
#if KK
            // 5.6 exposes no dimension query. Keeping all four components also
            // preserves channels authored with three/four components.
            return 4;
#else
            return mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0 + channel);
#endif
        }

        public static void ReadBones(Mesh mesh, out byte[] counts, out BoneInfluence[] influences)
        {
            var logical = Logical(mesh);
            if (logical != null)
            {
                counts = (byte[])logical.Counts.Clone();
                influences = (BoneInfluence[])logical.Influences.Clone();
                return;
            }
            ReadRuntimeBones(mesh, out counts, out influences);
        }

        public static void ReadRuntimeBones(Mesh mesh, out byte[] counts, out BoneInfluence[] influences)
        {
#if KK
            var values = mesh.boneWeights;
            if (values.Length == 0)
            {
                counts = new byte[0];
                influences = new BoneInfluence[0];
                return;
            }
            counts = new byte[values.Length];
            var flattened = new List<BoneInfluence>(values.Length * 4);
            for (int i = 0; i < values.Length; i++)
            {
                var value = values[i];
                Append(flattened, ref counts[i], value.boneIndex0, value.weight0);
                Append(flattened, ref counts[i], value.boneIndex1, value.weight1);
                Append(flattened, ref counts[i], value.boneIndex2, value.weight2);
                Append(flattened, ref counts[i], value.boneIndex3, value.weight3);
            }
            influences = flattened.ToArray();
#else
            var nativeCounts = mesh.GetBonesPerVertex();
            var nativeWeights = mesh.GetAllBoneWeights();
            counts = nativeCounts.ToArray();
            influences = new BoneInfluence[nativeWeights.Length];
            for (int i = 0; i < influences.Length; i++)
                influences[i] = new BoneInfluence
                {
                    boneIndex = nativeWeights[i].boneIndex,
                    weight = nativeWeights[i].weight
                };
#endif
        }

#if KK
        static void Append(List<BoneInfluence> values, ref byte count, int index, float weight)
        {
            if (weight == 0)
                return;
            values.Add(new BoneInfluence { boneIndex = index, weight = weight });
            count++;
        }
#endif
        public static void WriteBones(Mesh mesh, byte[] counts, BoneInfluence[] influences, bool preserveLogical = false)
        {
#if KK
            if (counts == null || influences == null || counts.Length != 0 && counts.Length != mesh.vertexCount)
                throw new InvalidOperationException("Bone influence layout mismatch");
            var output = new BoneWeight[counts.Length];
            int offset = 0;
            int adapted = 0, maximum = 0;
            double omittedMax = 0, omittedSum = 0;
            for (int i = 0; i < output.Length; i++)
            {
                int count = counts[i];
                if (offset + count > influences.Length)
                    throw new InvalidOperationException("Bone influence layout mismatch");
                double total = 0;
                for (int j = 0; j < count; j++)
                {
                    var w = influences[offset + j];
                    if (w.boneIndex < 0 || float.IsNaN(w.weight) || float.IsInfinity(w.weight) || w.weight < 0)
                        throw new InvalidOperationException("Invalid bone influence");
                    total += w.weight;
                }
                if (count > 0 && total <= 0)
                    throw new InvalidOperationException("Bone influence sum must be positive");
                maximum = Math.Max(maximum, count);
                var selected = influences;
                int start = offset;
                double scale = 1;
                if (count > 4)
                {
                    var sorted = new BoneInfluence[count];
                    Array.Copy(influences, offset, sorted, 0, count);
                    Array.Sort(sorted, (a, b) => a.weight != b.weight ? b.weight.CompareTo(a.weight) : a.boneIndex.CompareTo(b.boneIndex));
                    double retained = 0;
                    for (int j = 0; j < 4; j++)
                        retained += sorted[j].weight;
                    scale = 1 / retained;
                    double omitted = Math.Max(0, (total - retained) / total);
                    omittedMax = Math.Max(omittedMax, omitted);
                    omittedSum += omitted;
                    adapted++;
                    selected = sorted;
                    start = 0;
                }
                var value = new BoneWeight();
                for (int j = 0; j < Math.Min(count, 4); j++)
                {
                    var influence = selected[start + j];
                    influence.weight = (float)(influence.weight * scale);
                    switch (j)
                    {
                        case 0: value.boneIndex0 = influence.boneIndex; value.weight0 = influence.weight; break;
                        case 1: value.boneIndex1 = influence.boneIndex; value.weight1 = influence.weight; break;
                        case 2: value.boneIndex2 = influence.boneIndex; value.weight2 = influence.weight; break;
                        case 3: value.boneIndex3 = influence.boneIndex; value.weight3 = influence.weight; break;
                    }
                }
                output[i] = value;
                offset += count;
            }
            if (offset != influences.Length)
                throw new InvalidOperationException("Bone influence layout mismatch");
            // Prepare the record before uploading. Invalid layouts leave both the
            // previous native weights and the authoritative logical data untouched.
            var record = adapted == 0 && !preserveLogical ? null : new LogicalBones
            {
                Owner = mesh,
                Counts = (byte[])counts.Clone(),
                Influences = (BoneInfluence[])influences.Clone(),
                Notice = adapted == 0 ? "" : "KK 四骨近似显示：" + adapted.ToString("N0") + " 顶点（完整最多 " + maximum + " 骨）；未参与渲染权重最大 " + (omittedMax * 100).ToString("F2") + "%、受影响顶点平均 " + (omittedSum * 100 / adapted).ToString("F2") + "%。完整权重保留；该比例不是位置误差。"
            };
            mesh.boneWeights = output;
            ReleaseBones(mesh);
            if (record != null)
            {
                var dead = new List<int>();
                foreach (var pair in logicalBones)
                    if (pair.Value.Owner == null)
                        dead.Add(pair.Key);
                foreach (int key in dead)
                    logicalBones.Remove(key);
                logicalBones[mesh.GetInstanceID()] = record;
            }
#else
            var values = new BoneWeight1[influences.Length];
            for (int i = 0; i < values.Length; i++)
                values[i] = new BoneWeight1
                {
                    boneIndex = influences[i].boneIndex,
                    weight = influences[i].weight
                };
            var nativeCounts = new NativeArray<byte>(counts, Allocator.Temp);
            var nativeWeights = new NativeArray<BoneWeight1>(values, Allocator.Temp);
            var record = preserveLogical ? new LogicalBones { Owner = mesh, Counts = (byte[])counts.Clone(), Influences = (BoneInfluence[])influences.Clone(), Notice = "" } : null;
            try
            {
                mesh.SetBoneWeights(nativeCounts, nativeWeights);
            }
            finally
            {
                nativeCounts.Dispose();
                nativeWeights.Dispose();
            }
            ReleaseBones(mesh);
            if (record != null)
                logicalBones[mesh.GetInstanceID()] = record;
#endif
        }

        public static int GlobalInfluences
        {
            get
            {
#if KK
                return QualitySettings.blendWeights == BlendWeights.OneBone ? 1 : QualitySettings.blendWeights == BlendWeights.TwoBones ? 2 : 4;
#else
                return QualitySettings.skinWeights == SkinWeights.OneBone ? 1 : QualitySettings.skinWeights == SkinWeights.TwoBones ? 2 : QualitySettings.skinWeights == SkinWeights.FourBones ? 4 : int.MaxValue;
#endif
            }
        }
    }
}
