using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    public static class MeshData
    {
        public static void Destroy(UnityEngine.Object value)
        {
            if (value == null)
                return;
            var mesh = value as Mesh;
            if (mesh != null)
                UnityMeshApi.ReleaseBones(mesh);
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }

        public static Mesh Clone(Mesh input)
        {
            var output = UnityEngine.Object.Instantiate(input);
            try
            {
                UnityMeshApi.CopyBones(input, output);
                return output;
            }
            catch
            {
                Destroy(output);
                throw;
            }
        }

        public static long MemoryBytes(Mesh mesh)
        {
            return mesh == null ? 0 : UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh) + UnityMeshApi.LogicalBoneBytes(mesh);
        }

        public static V3 V(Vector3 p)
        {
            return new V3(p.x, p.y, p.z);
        }

        public static Vector3 V(V3 p)
        {
            return new Vector3(p.X, p.Y, p.Z);
        }

        public static V3[] V(Vector3[] p)
        {
            var v = new V3[p.Length];
            for (int i = 0; i < v.Length; i++)
                v[i] = V(p[i]);
            return v;
        }

        public static Vector3[] V(V3[] p)
        {
            var v = new Vector3[p.Length];
            for (int i = 0; i < v.Length; i++)
                v[i] = V(p[i]);
            return v;
        }

        public static Matrix4x4 InverseLinear(Matrix4x4 m)
        {
            float c00 = m.m11 * m.m22 - m.m12 * m.m21, c01 = m.m12 * m.m20 - m.m10 * m.m22, c02 = m.m10 * m.m21 - m.m11 * m.m20;
            float det = m.m00 * c00 + m.m01 * c01 + m.m02 * c02;
            if (!Numbers.Finite(det) || Math.Abs(det) < 1e-8f)
                throw new InvalidOperationException("Singular blended skin matrix");
            float r = 1 / det;
            var v = new Matrix4x4();
            v.m00 = c00 * r;
            v.m10 = c01 * r;
            v.m20 = c02 * r;
            v.m01 = (m.m02 * m.m21 - m.m01 * m.m22) * r;
            v.m11 = (m.m00 * m.m22 - m.m02 * m.m20) * r;
            v.m21 = (m.m01 * m.m20 - m.m00 * m.m21) * r;
            v.m02 = (m.m01 * m.m12 - m.m02 * m.m11) * r;
            v.m12 = (m.m02 * m.m10 - m.m00 * m.m12) * r;
            v.m22 = (m.m00 * m.m11 - m.m01 * m.m10) * r;
            v.m33 = 1;
            return v;
        }

        public static Surface Surface(Mesh m, int[][] neighbors = null, bool adjacency = true, bool seamAnalysis = true)
        {
            var normals = m.normals;
            var surface = new Surface(V(m.vertices), m.triangles, normals.Length == m.vertexCount ? V(normals) : null, neighbors ?? (adjacency ? null : new int[m.vertexCount][]));
            if (seamAnalysis)
                surface.SeamGroups = Seams(m);
            return surface;
        }

        static int[] Seams(Mesh m)
        {
            var positions = m.vertices;
            var groups = new int[positions.Length];
            var map = new Dictionary<string, int>();
            byte[] counts;
            BoneInfluence[] weights;
            UnityMeshApi.ReadBones(m, out counts, out weights);
            {
                int offset = 0;
                for (int i = 0; i < positions.Length; i++)
                {
                    var p = positions[i];
                    string key = p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + p.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + p.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    int length = counts.Length == positions.Length ? counts[i] : 0;
                    for (int j = 0; j < length; j++)
                        key += "|" + weights[offset + j].boneIndex + ":" + weights[offset + j].weight.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    offset += length;
                    int group;
                    if (!map.TryGetValue(key, out group))
                    {
                        group = map.Count;
                        map.Add(key, group);
                    }

                    groups[i] = group;
                }
            }

            return groups;
        }

        public static WeldMap BuildWeld(Mesh mesh, Surface surface)
        {
            byte[] counts;
            BoneInfluence[] weights;
            UnityMeshApi.ReadBones(mesh, out counts, out weights);
            var bones = new Dictionary<int, float>[mesh.vertexCount];
            int offset = 0;
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new Dictionary<int, float>();
                int count = counts.Length == bones.Length ? counts[i] : 0;
                for (int j = 0; j < count; j++)
                {
                    var w = weights[offset++];
                    float prior;
                    bones[i].TryGetValue(w.boneIndex, out prior);
                    if (w.weight > 0)
                        bones[i][w.boneIndex] = prior + w.weight;
                }
            }

            Func<int, int, bool> compatible = (a, b) =>
            {
                if (bones[a].Count != bones[b].Count)
                    return false;
                foreach (var w in bones[a])
                {
                    float other;
                    if (!bones[b].TryGetValue(w.Key, out other) || Math.Abs(w.Value - other) > 1e-5f)
                        return false;
                }

                return true;
            };
            var map = WeldMap.Build(surface, compatible);
            if (map.Count == 0 || mesh.blendShapeCount == 0)
                return map;
            var bad = new HashSet<int>();
            var p = new Vector3[mesh.vertexCount];
            var n = new Vector3[p.Length];
            var t = new Vector3[p.Length];
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                {
                    mesh.GetBlendShapeFrameVertices(shape, frame, p, n, t);
                    for (int g = 0; g < map.Members.Length; g++)
                        foreach (int i in map.Members[g])
                            if ((p[i] - p[g]).sqrMagnitude > map.Tolerance * map.Tolerance)
                                bad.Add(g);
                }

            if (bad.Count == 0)
                return map;
            return WeldMap.Build(surface, (a, b) => compatible(a, b) && !bad.Contains(map.Groups[a]) && !bad.Contains(map.Groups[b]));
        }

        public static Subdivision ReplaySubdivision(Mesh mesh, MeshOperation operation)
        {
            var surface = Surface(mesh, adjacency: false, seamAnalysis: operation.Algorithm < 2);
            if (operation.Algorithm >= 2)
            {
                if (operation.WeldGroups == null || operation.WeldGroups.Length != mesh.vertexCount)
                    throw new InvalidOperationException("Saved weld topology mismatch");
                surface.SeamGroups = new WeldMap(operation.WeldGroups).Groups;
            }

            return operation.Algorithm == 4 ? Subdivision.BuildCuts(surface, operation.Faces, operation.Cuts)
                : Subdivision.Build(surface, operation.Faces);
        }

        static void WriteVectors(BinaryWriter writer, Vector3[] values)
        {
            writer.Write(values.Length);
            WriteRaw(writer, values);
        }

        static void WriteRaw<T>(BinaryWriter writer, T[] values)
            where T : struct
        {
            if (values.Length == 0)
                return;
            if (!BitConverter.IsLittleEndian)
                throw new NotSupportedException("KKS signatures require little-endian host");
            var handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            try
            {
                int bytes = checked(values.Length * Marshal.SizeOf(typeof(T)));
                var buffer = new byte[Math.Min(bytes, 65536)];
                var address = handle.AddrOfPinnedObject();
                for (int offset = 0; offset < bytes; offset += buffer.Length)
                {
                    int count = Math.Min(buffer.Length, bytes - offset);
                    Marshal.Copy(new IntPtr(address.ToInt64() + offset), buffer, 0, count);
                    writer.Write(buffer, 0, count);
                }
            }
            finally
            {
                handle.Free();
            }
        }

        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)]
            public float Value;
            [FieldOffset(0)]
            public int Bits;
        }

        static void WriteFloat(BinaryWriter writer, float value)
        {
            writer.Write(new FloatBits { Value = value }.Bits);
        }

        public static string[] Regions(Mesh mesh, SkinnedMeshRenderer renderer)
        {
            if (renderer == null)
                return null;
            var output = new string[mesh.vertexCount];
            byte[] counts;
            BoneInfluence[] weights;
            UnityMeshApi.ReadBones(mesh, out counts, out weights);
            {
                int offset = 0;
                var bones = renderer.bones;
                var boneNames = new string[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                    boneNames[b] = bones[b] != null ? bones[b].name : "missing bone";
                for (int i = 0; i < output.Length; i++)
                {
                    int length = counts.Length == output.Length ? counts[i] : 0, best = -1;
                    float maximum = -1;
                    for (int j = 0; j < length; j++)
                        if (weights[offset + j].weight > maximum)
                        {
                            maximum = weights[offset + j].weight;
                            best = weights[offset + j].boneIndex;
                        }

                    if (best >= 0)
                        output[i] = best < boneNames.Length ? boneNames[best] : "missing bone";
                    offset += length;
                }
            }

            return output;
        }

        public static Mesh Get(Renderer r)
        {
            var smr = r as SkinnedMeshRenderer;
            return smr != null ? smr.sharedMesh : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
        }

        public static void Set(Renderer r, Mesh m)
        {
            var smr = r as SkinnedMeshRenderer;
            if (smr != null)
                smr.sharedMesh = m;
            else
                r.GetComponent<MeshFilter>().sharedMesh = m;
            MeshInterop.NotifyChanged(r);
        }

        public static string Signature(Mesh mesh)
        {
            return HashSignature(SignatureBytes(mesh));
        }

        public static WorkItem<string> PrepareSignature(Mesh mesh, WorkCancellation cancellation = default(WorkCancellation))
        {
            // Snapshot Unity data on the host thread; hashing never reads the native mesh.
            var snapshot = SignatureBytes(mesh);
            return Work.Start(() => HashSignature(snapshot), cancellation);
        }

        sealed class SignatureSnapshot
        {
            public byte[] Bytes;
            public int Length;
        }

        static string HashSignature(SignatureSnapshot snapshot)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(snapshot.Bytes, 0, snapshot.Length)).Replace("-", "");
        }

        public static WorkItem<string[]> PrepareSignatureAndParts(Mesh mesh, WorkCancellation token)
        {
            var offsets = new int[7];
            var snapshot = SignatureBytes(mesh, offsets);
            return Work.Start(() => new[] { HashSignature(snapshot), Parts(snapshot, offsets) }, token);
        }

        public static WorkItem<string> PrepareParts(Mesh mesh, WorkCancellation token = default(WorkCancellation))
        {
            var offsets = new int[7];
            var snapshot = SignatureBytes(mesh, offsets);
            return Work.Start(() => Parts(snapshot, offsets), token);
        }

        static string Parts(SignatureSnapshot snapshot, int[] offsets)
        {
            var parts = new string[6];
            using (var hash = SHA256.Create())
                for (int i = 0; i < parts.Length; i++)
                    parts[i] = BitConverter.ToString(hash.ComputeHash(snapshot.Bytes, offsets[i], offsets[i + 1] - offsets[i]), 0, 8).Replace("-", "");
            return string.Join(".", parts);
        }

        static bool IsDigest(string value, int length)
        {
            if (value == null || value.Length != length) return false;
            foreach (char c in value)
                if (!(c >= '0' && c <= '9') && !(c >= 'A' && c <= 'F')) return false;
            return true;
        }

        static bool HasParts(string value)
        {
            if (value == null || value.Length != 6 * 16 + 5) return false;
            var parts = value.Split('.');
            return parts.Length == 6 && Array.TrueForAll(parts, p => IsDigest(p, 16));
        }

        // v3/v4 store the weld decisions. Replay expands the live skin, normals and
        // blend shapes; no saved delta is being applied to those attributes.
        internal static bool HasSubdivisionEvidence(MeshOperation op)
        {
            return op.Kind == "subdivide" && (op.Algorithm == 3 || op.Algorithm == 4) &&
                !op.Paused && op.Bake == null && op.WeldGroups != null && op.Faces != null && op.Faces.Length > 0 &&
                IsDigest(op.InputSignature, 64) && IsDigest(op.OutputSignature, 64) &&
                HasParts(op.InputParts) && HasParts(op.OutputParts);
        }

        // Hash the actual replay candidate. Other plugins can finish editing the
        // original mesh between handle creation and the first replay frame.
        internal static bool MatchesReplaySignature(Mesh mesh, string expected, string subdivisionParts, out string actual)
        {
            var offsets = subdivisionParts == null ? null : new int[7];
            var snapshot = SignatureBytes(mesh, offsets);
            actual = HashSignature(snapshot);
            if (actual == expected) return true;
            if (offsets == null) return false;
            var current = Parts(snapshot, offsets).Split('.');
            var saved = subdivisionParts.Split('.');
            // Positions and counts, ordered submesh indices, and all UV channels.
            return current[0] == saved[0] && current[1] == saved[1] && current[2] == saved[2];
        }

        public static string Difference(Mesh mesh, string saved)
        {
            if (string.IsNullOrEmpty(saved)) return "旧记录无分项摘要";
            var offsets = new int[7];
            var current = Parts(SignatureBytes(mesh, offsets), offsets).Split('.');
            var prior = saved.Split('.');
            var names = new[] { "顶点/数量", "索引", "UV", "蒙皮", "法线/切线/颜色", "形态键" };
            var changes = new List<string>();
            for (int i = 0; i < names.Length; i++)
                if (i >= prior.Length || prior[i] != current[i]) changes.Add(names[i]);
            return changes.Count == 0 ? "分项一致，总签名不匹配" : "差异 " + string.Join("/", changes.ToArray());
        }

        static SignatureSnapshot SignatureBytes(Mesh mesh, int[] offsets = null)
        {
            using (var bytes = new MemoryStream())
            using (var writer = new BinaryWriter(bytes))
            {
                writer.Write(mesh.vertexCount);
                writer.Write(mesh.subMeshCount);
                WriteRaw(writer, mesh.vertices);
                if (offsets != null) offsets[1] = (int)bytes.Position;
                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    writer.Write((int)mesh.GetTopology(i));
                    var indices = mesh.GetIndices(i);
                    writer.Write(indices.Length);
                    WriteRaw(writer, indices);
                }

                if (offsets != null) offsets[2] = (int)bytes.Position;
                for (int c = 0; c < 8; c++)
                {
                    var uv = new List<Vector4>();
                    UnityMeshApi.GetUVs(mesh, c, uv);
                    writer.Write(uv.Count);
                    WriteRaw(writer, uv.ToArray());
                }

                if (offsets != null) offsets[3] = (int)bytes.Position;
                byte[] counts;
                BoneInfluence[] bones;
                UnityMeshApi.ReadBones(mesh, out counts, out bones);
                {
                    writer.Write(bones.Length);
                    writer.Write(counts);
                    WriteRaw(writer, bones);
                }

                foreach (var b in mesh.bindposes)
                    for (int i = 0; i < 16; i++)
                        WriteFloat(writer, b[i]);
                if (offsets != null) offsets[4] = (int)bytes.Position;
                WriteVectors(writer, mesh.normals);
                var tangents = mesh.tangents;
                writer.Write(tangents.Length);
                WriteRaw(writer, tangents);
                var colors = mesh.colors;
                writer.Write(colors.Length);
                WriteRaw(writer, colors);
                if (offsets != null) offsets[5] = (int)bytes.Position;
                writer.Write(mesh.blendShapeCount);
                for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                {
                    writer.Write(mesh.GetBlendShapeName(shape));
                    writer.Write(mesh.GetBlendShapeFrameCount(shape));
                    for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                    {
                        WriteFloat(writer, mesh.GetBlendShapeFrameWeight(shape, frame));
                        var p = new Vector3[mesh.vertexCount];
                        var n = new Vector3[p.Length];
                        var t = new Vector3[p.Length];
                        mesh.GetBlendShapeFrameVertices(shape, frame, p, n, t);
                        WriteVectors(writer, p);
                        WriteVectors(writer, n);
                        WriteVectors(writer, t);
                    }
                }

                writer.Flush();
                if (offsets != null) offsets[6] = (int)bytes.Position;
                return new SignatureSnapshot { Bytes = bytes.GetBuffer(), Length = (int)bytes.Length };
            }
        }

        public static string TopologySignature(Mesh mesh)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(mesh.vertexCount);
                WriteRaw(writer, mesh.triangles);
                writer.Flush();
                using (var hash = SHA256.Create())
                    return BitConverter.ToString(hash.ComputeHash(stream.ToArray())).Replace("-", "");
            }
        }

        public static Mesh Subdivide(Mesh input, Subdivision plan, bool preserveLogicalBones = false)
        {
            Mesh result = null;
            foreach (var stage in SubdivideSteps(input, plan, value => result = value, preserveLogicalBones))
            {
            }

            return result;
        }

        public static IEnumerable<string> SubdivideSteps(Mesh input, Subdivision plan, Action<Mesh> complete, bool preserveLogicalBones = false)
        {
            UnityMeshApi.EnsureCapacity(plan.ParentA.Length);
            var result = new Mesh
            {
                name = input.name + " [FleshSqueeze]"
            };
            UnityMeshApi.IndexCapacity(result, plan.ParentA.Length, input);
            bool transferred = false;
            try
            {
                yield return "顶点与法线";
                result.vertices = V(plan.Expand(V(input.vertices)));
                var n = input.normals;
                if (n.Length == input.vertexCount)
                {
                    var nn = V(plan.Expand(V(n)));
                    for (int i = 0; i < nn.Length; i++)
                        nn[i] = UnityMeshApi.Normalize(nn[i]);
                    result.normals = nn;
                }

                yield return "切线与颜色";
                var tangents = input.tangents;
                if (tangents.Length == input.vertexCount)
                {
                    var values = new Vector4[plan.ParentA.Length];
                    for (int i = 0; i < values.Length; i++)
                    {
                        Vector4 a = tangents[plan.ParentA[i]], b = tangents[plan.ParentB[i]];
                        Vector3 xyz;
                        if (plan.WeightA == null)
                            xyz = UnityMeshApi.Normalize(new Vector3(a.x, a.y, a.z) + new Vector3(b.x, b.y, b.z));
                        else
                        {
                            Vector4 c = tangents[plan.ParentC[i]];
                            xyz = UnityMeshApi.Normalize(new Vector3(a.x, a.y, a.z) * plan.WeightA[i]
                                + new Vector3(b.x, b.y, b.z) * plan.WeightB[i] + new Vector3(c.x, c.y, c.z) * plan.WeightC[i]);
                        }
                        values[i] = new Vector4(xyz.x, xyz.y, xyz.z, a.w);
                    }

                    result.tangents = values;
                }

                var colors = input.colors;
                if (colors.Length == input.vertexCount)
                {
                    var values = new Color[plan.ParentA.Length];
                    for (int i = 0; i < values.Length; i++)
                        values[i] = plan.WeightA == null ? (colors[plan.ParentA[i]] + colors[plan.ParentB[i]]) * .5f
                            : colors[plan.ParentA[i]] * plan.WeightA[i] + colors[plan.ParentB[i]] * plan.WeightB[i] + colors[plan.ParentC[i]] * plan.WeightC[i];
                    result.colors = values;
                }

                for (int c = 0; c < 8; c++)
                {
                    yield return "UV " + c;
                    var uv = new List<Vector4>();
                    UnityMeshApi.GetUVs(input, c, uv);
                    if (uv.Count == 0)
                        continue;
                    var values = new List<Vector4>(plan.ParentA.Length);
                    for (int i = 0; i < plan.ParentA.Length; i++)
                        values.Add(plan.WeightA == null ? (uv[plan.ParentA[i]] + uv[plan.ParentB[i]]) * .5f
                            : uv[plan.ParentA[i]] * plan.WeightA[i] + uv[plan.ParentB[i]] * plan.WeightB[i] + uv[plan.ParentC[i]] * plan.WeightC[i]);
                    int dim = UnityMeshApi.UvDimension(input, c);
                    if (dim == 2)
                        result.SetUVs(c, values.ConvertAll(v => new Vector2(v.x, v.y)));
                    else if (dim == 3)
                        result.SetUVs(c, values.ConvertAll(v => new Vector3(v.x, v.y, v.z)));
                    else
                        result.SetUVs(c, values);
                }

                yield return "子网格与完整骨骼权重";
                var faceSlots = new List<int>();
                for (int s = 0; s < input.subMeshCount; s++)
                {
                    if (input.GetTopology(s) != MeshTopology.Triangles)
                        throw new InvalidOperationException("Only triangle meshes support subdivision");
                    int count = input.GetIndices(s).Length / 3;
                    for (int i = 0; i < count; i++)
                        faceSlots.Add(s);
                }

                var lists = new List<int>[input.subMeshCount];
                for (int s = 0; s < lists.Length; s++)
                    lists[s] = new List<int>();
                for (int f = 0; f < plan.FaceParents.Length; f++)
                {
                    var list = lists[faceSlots[plan.FaceParents[f]]];
                    for (int j = 0; j < 3; j++)
                        list.Add(plan.Triangles[f * 3 + j]);
                }

                result.subMeshCount = lists.Length;
                for (int s = 0; s < lists.Length; s++)
                    result.SetTriangles(lists[s], s, false);
                result.bindposes = input.bindposes;
                foreach (var stage in ExpandBonesSteps(input, result, plan, preserveLogicalBones)) yield return stage;
                var dp = input.blendShapeCount > 0 ? new Vector3[input.vertexCount] : null;
                var dn = dp != null ? new Vector3[dp.Length] : null;
                var dt = dp != null ? new Vector3[dp.Length] : null;
                for (int shape = 0; shape < input.blendShapeCount; shape++)
                    for (int frame = 0; frame < input.GetBlendShapeFrameCount(shape); frame++)
                    {
                        yield return "形态键 " + (shape + 1) + " / 帧 " + (frame + 1);
                        Array.Clear(dp, 0, dp.Length); Array.Clear(dn, 0, dn.Length); Array.Clear(dt, 0, dt.Length);
                        input.GetBlendShapeFrameVertices(shape, frame, dp, dn, dt);
                        result.AddBlendShapeFrame(input.GetBlendShapeName(shape), input.GetBlendShapeFrameWeight(shape, frame), V(plan.Expand(V(dp))), V(plan.Expand(V(dn))), V(plan.Expand(V(dt))));
                    }

                yield return "完整性校验";
                if (result.normals.Length == 0)
                    result.RecalculateNormals();
                result.RecalculateBounds();
                Validate(result);
                complete(result);
                transferred = true;
            }
            finally
            {
                if (!transferred)
                    MeshData.Destroy(result);
            }
        }

        static IEnumerable<string> ExpandBonesSteps(Mesh input, Mesh output, Subdivision plan, bool preserveLogicalBones)
        {
            byte[] counts;
            BoneInfluence[] weights;
            UnityMeshApi.ReadBones(input, out counts, out weights);
            {
                if (weights.Length == 0)
                    yield break;
                int[] offsets = new int[counts.Length + 1];
                for (int i = 0; i < counts.Length; i++)
                    offsets[i + 1] = offsets[i] + counts[i];
                var list = new List<BoneInfluence>();
                var per = new byte[plan.ParentA.Length];
                var merged = new Dictionary<int, float>();
                var sorted = new List<BoneInfluence>();
                Comparison<BoneInfluence> compare = (x, y) => preserveLogicalBones && x.weight == y.weight ? x.boneIndex.CompareTo(y.boneIndex) : y.weight.CompareTo(x.weight);
                for (int i = 0; i < per.Length; i++)
                {
                    if (i % 2048 == 0) yield return "骨骼权重 " + i + " / " + per.Length;
                    merged.Clear(); sorted.Clear();
                    for (int parent = 0; parent < plan.ParentCount; parent++)
                    {
                        int v = plan.Parent(i, parent);
                        float contribution = plan.Weight(i, parent);
                        if (contribution == 0) continue;
                        for (int j = offsets[v]; j < offsets[v + 1]; j++)
                        {
                            var w = weights[j];
                            float old;
                            merged.TryGetValue(w.boneIndex, out old);
                            merged[w.boneIndex] = old + w.weight * contribution;
                        }
                    }
                    foreach (var kv in merged)
                        sorted.Add(new BoneInfluence { boneIndex = kv.Key, weight = kv.Value });
                    sorted.Sort(compare);
                    if (sorted.Count > 255)
                        throw new InvalidOperationException("Bone influence count exceeds 255");
                    per[i] = (byte)sorted.Count;
                    list.AddRange(sorted);
                }

                UnityMeshApi.WriteBones(output, per, list.ToArray(), preserveLogicalBones);
            }
        }

        public static void Validate(Mesh mesh)
        {
            var positions = mesh.vertices;
            var normals = mesh.normals;
            var triangles = mesh.triangles;
            if (triangles.Length % 3 != 0 || normals.Length != 0 && normals.Length != positions.Length)
                throw new InvalidOperationException("Invalid mesh arrays");
            foreach (var p in positions)
                if (!Numbers.Finite(p.x) || !Numbers.Finite(p.y) || !Numbers.Finite(p.z))
                    throw new InvalidOperationException("Non-finite mesh position");
            foreach (int i in triangles)
                if (i < 0 || i >= positions.Length)
                    throw new InvalidOperationException("Triangle index outside mesh");
            foreach (var n in normals)
                if (!Numbers.Finite(n.x) || !Numbers.Finite(n.y) || !Numbers.Finite(n.z))
                    throw new InvalidOperationException("Non-finite mesh normal");
        }

        public static void ApplyBasis(Mesh mesh, V3[] delta, V3[] normals = null, V3[] tangents = null)
        {
            var positions = mesh.vertices;
            for (int i = 0; i < positions.Length; i++)
                positions[i] += V(delta[i]);
            mesh.vertices = positions;
            if (normals != null)
            {
                var n = mesh.normals;
                for (int i = 0; i < n.Length; i++)
                    n[i] = UnityMeshApi.Normalize(n[i] + V(normals[i]));
                mesh.normals = n;
            }

            if (tangents != null)
            {
                var t = mesh.tangents;
                for (int i = 0; i < t.Length; i++)
                {
                    var xyz = UnityMeshApi.Normalize(new Vector3(t[i].x, t[i].y, t[i].z) + V(tangents[i]));
                    t[i] = new Vector4(xyz.x, xyz.y, xyz.z, t[i].w);
                }

                mesh.tangents = t;
            }

            mesh.RecalculateBounds();
        }

        public static void ShadingDelta(Mesh mesh, V3[] delta, out V3[] normals, out V3[] tangents, WeldMap weld = null)
        {
            var surface = Surface(mesh);
            var after = new V3[delta.Length];
            for (int i = 0; i < after.Length; i++)
                after[i] = surface.Positions[i] + delta[i];
            var beforeNormals = new V3[delta.Length];
            var afterNormals = new V3[delta.Length];
            var buffer = new NormalBuffer(delta.Length, surface.Triangles);
            buffer.CalculateShading(surface.Positions, beforeNormals);
            buffer.CalculateShading(after, afterNormals);
            normals = new V3[delta.Length];
            tangents = new V3[delta.Length];
            var original = mesh.tangents;
            var updated = new V3[delta.Length];
            for (int i = 0; i < updated.Length; i++)
                updated[i] = Shading.Rotate(surface.Normals[i], beforeNormals[i], afterNormals[i]).Normalized;
            if (weld != null)
                foreach (var group in weld.Joined)
                {
                    bool smooth = true;
                    V3 sum = V3.Zero;
                    foreach (int i in group)
                    {
                        if (V3.Dot(surface.Normals[group[0]], surface.Normals[i]) < .999f)
                            smooth = false;
                        sum += updated[i];
                    }

                    if (smooth)
                        foreach (int i in group)
                            updated[i] = sum.Normalized;
                }

            for (int i = 0; i < delta.Length; i++)
            {
                var n = updated[i];
                normals[i] = n - surface.Normals[i];
                if (original.Length == delta.Length)
                {
                    var t = new V3(original[i].x, original[i].y, original[i].z);
                    var transported = Shading.Rotate(t, beforeNormals[i], afterNormals[i]);
                    tangents[i] = (transported - n * V3.Dot(n, transported)).Normalized - t;
                }
            }
        }
    }
}
