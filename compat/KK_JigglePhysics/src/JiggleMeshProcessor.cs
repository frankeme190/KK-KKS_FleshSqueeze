using System;
using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleProcessedMesh
    {
        public Mesh Mesh;
        public JiggleVertexSource[] Sources;
        public int SourceVertexCount;
        public int SourceTriangleCount;
        public int ResultTriangleCount;
        public JiggleWeightSmoothingStats SmoothingStats;

        public Vector3 Evaluate(Vector3[] sourceValues, int vertex)
        {
            return Sources != null && vertex >= 0 && vertex < Sources.Length
                ? Sources[vertex].Evaluate(sourceValues)
                : Vector3.zero;
        }

        public Vector3 Evaluate(List<Vector3> sourceValues, int vertex)
        {
            return Sources != null && vertex >= 0 && vertex < Sources.Length
                ? Sources[vertex].Evaluate(sourceValues)
                : Vector3.zero;
        }

        public Vector4 Evaluate(List<Vector4> sourceValues, int vertex)
        {
            return Sources != null && vertex >= 0 && vertex < Sources.Length
                ? Sources[vertex].Evaluate(sourceValues)
                : Vector4.zero;
        }
    }

    internal struct JiggleVertexSource
    {
        public int Index0;
        public int Index1;
        public int Index2;
        public int Index3;
        public float Weight0;
        public float Weight1;
        public float Weight2;
        public float Weight3;

        public static JiggleVertexSource Single(int index)
        {
            return new JiggleVertexSource { Index0 = index, Index1 = -1, Index2 = -1, Index3 = -1, Weight0 = 1f };
        }

        public static JiggleVertexSource Midpoint(JiggleVertexSource a, JiggleVertexSource b)
        {
            InfluenceBuffer buffer = new InfluenceBuffer();
            buffer.Add(a.Index0, a.Weight0 * 0.5f); buffer.Add(a.Index1, a.Weight1 * 0.5f);
            buffer.Add(a.Index2, a.Weight2 * 0.5f); buffer.Add(a.Index3, a.Weight3 * 0.5f);
            buffer.Add(b.Index0, b.Weight0 * 0.5f); buffer.Add(b.Index1, b.Weight1 * 0.5f);
            buffer.Add(b.Index2, b.Weight2 * 0.5f); buffer.Add(b.Index3, b.Weight3 * 0.5f);
            return buffer.ToSource();
        }

        public Vector3 Evaluate(Vector3[] values)
        {
            if (values == null || values.Length == 0)
                return Vector3.zero;
            Vector3 result = Vector3.zero;
            if (Index0 >= 0 && Index0 < values.Length) result += values[Index0] * Weight0;
            if (Index1 >= 0 && Index1 < values.Length) result += values[Index1] * Weight1;
            if (Index2 >= 0 && Index2 < values.Length) result += values[Index2] * Weight2;
            if (Index3 >= 0 && Index3 < values.Length) result += values[Index3] * Weight3;
            return result;
        }

        public Vector3 Evaluate(List<Vector3> values)
        {
            if (values == null || values.Count == 0)
                return Vector3.zero;
            Vector3 result = Vector3.zero;
            if (Index0 >= 0 && Index0 < values.Count) result += values[Index0] * Weight0;
            if (Index1 >= 0 && Index1 < values.Count) result += values[Index1] * Weight1;
            if (Index2 >= 0 && Index2 < values.Count) result += values[Index2] * Weight2;
            if (Index3 >= 0 && Index3 < values.Count) result += values[Index3] * Weight3;
            return result;
        }

        public Vector4 Evaluate(List<Vector4> values)
        {
            if (values == null || values.Count == 0)
                return Vector4.zero;
            Vector4 result = Vector4.zero;
            if (Index0 >= 0 && Index0 < values.Count) result += values[Index0] * Weight0;
            if (Index1 >= 0 && Index1 < values.Count) result += values[Index1] * Weight1;
            if (Index2 >= 0 && Index2 < values.Count) result += values[Index2] * Weight2;
            if (Index3 >= 0 && Index3 < values.Count) result += values[Index3] * Weight3;
            return result;
        }
    }

    internal static class JiggleMeshProcessor
    {
        public static JiggleProcessedMesh Process(
            Mesh source,
            bool[] jiggleBones,
            JiggleRendererSettings settings,
            string name)
        {
            if (source == null)
                return null;
            settings.Normalize();
            JiggleMeshCompat.RequireVertices(source.vertexCount, JiggleMeshCompat.MaximumVertices);
            Vector3[] sourcePositions = source.vertices;
            if (sourcePositions == null || sourcePositions.Length == 0)
                return null;
            int sourceVertexCount = sourcePositions.Length;
            Vector3[] sourceNormals = source.normals;
            Vector4[] sourceTangents = source.tangents;
            Vector2[] sourceUv = source.uv;
            Vector2[] sourceUv2 = source.uv2;
            Vector2[] sourceUv3 = source.uv3;
            Vector2[] sourceUv4 = source.uv4;
            Color[] sourceColors = source.colors;
            BoneWeight[] sourceWeights = source.boneWeights;
            bool hasNormals = sourceNormals != null && sourceNormals.Length == sourceVertexCount;
            bool hasTangents = sourceTangents != null && sourceTangents.Length == sourceVertexCount;
            bool hasUv = sourceUv != null && sourceUv.Length == sourceVertexCount;
            bool hasUv2 = sourceUv2 != null && sourceUv2.Length == sourceVertexCount;
            bool hasUv3 = sourceUv3 != null && sourceUv3.Length == sourceVertexCount;
            bool hasUv4 = sourceUv4 != null && sourceUv4.Length == sourceVertexCount;
            bool hasColors = sourceColors != null && sourceColors.Length == sourceVertexCount;
            bool hasWeights = sourceWeights != null && sourceWeights.Length == sourceVertexCount;

            List<Vector3> positions = new List<Vector3>(sourcePositions);
            List<Vector3> normals = CreateList(sourceNormals, sourceVertexCount, Vector3.up);
            List<Vector4> tangents = CreateList(sourceTangents, sourceVertexCount, new Vector4(1f, 0f, 0f, 1f));
            List<Vector2> uv = CreateList(sourceUv, sourceVertexCount, Vector2.zero);
            List<Vector2> uv2 = CreateList(sourceUv2, sourceVertexCount, Vector2.zero);
            List<Vector2> uv3 = CreateList(sourceUv3, sourceVertexCount, Vector2.zero);
            List<Vector2> uv4 = CreateList(sourceUv4, sourceVertexCount, Vector2.zero);
            List<Color> colors = CreateList(sourceColors, sourceVertexCount, Color.white);
            List<BoneWeight> weights = new List<BoneWeight>(sourceVertexCount);
            List<JiggleVertexSource> sources = new List<JiggleVertexSource>(sourceVertexCount);
            for (int i = 0; i < sourceVertexCount; i++)
            {
                weights.Add(hasWeights ? sourceWeights[i] : new BoneWeight { boneIndex0 = 0, weight0 = 1f });
                sources.Add(JiggleVertexSource.Single(i));
            }
            int[][] submeshes = new int[source.subMeshCount][];
            int sourceTriangleCount = 0;
            for (int i = 0; i < submeshes.Length; i++)
            {
                if (source.GetTopology(i) != MeshTopology.Triangles)
                    throw new InvalidOperationException("Only triangle submeshes can be subdivided.");
                submeshes[i] = source.GetTriangles(i);
                sourceTriangleCount += submeshes[i].Length / 3;
            }

            int levels = Mathf.Clamp(settings.SubdivisionLevel, 0, 2);
            for (int level = 0; level < levels; level++)
            {
                submeshes = JiggleSubdivision.SubdivideOneLevel(
                    submeshes,
                    delegate(int a, int b)
                    {
                        JiggleMeshCompat.RequireVertices(positions.Count + 1, settings.MaxProcessedVertices);
                        return CreateMidpoint(a, b, positions, normals, tangents, uv, uv2, uv3, uv4, colors, weights, sources);
                    });
                if (positions.Count > settings.MaxProcessedVertices)
                    throw new InvalidOperationException("Processed mesh exceeds the configured vertex budget (" + settings.MaxProcessedVertices + ").");
            }

            Vector3[] resultPositions = positions.ToArray();
            BoneWeight[] resultWeights = weights.ToArray();
            float extent = Mathf.Max(source.bounds.size.x, Mathf.Max(source.bounds.size.y, source.bounds.size.z));
            float seamTolerance = Mathf.Max(0.000001f, extent * 0.00001f);
            JiggleWeightSmoothingStats smoothingStats = JiggleWeightSmoothing.Process(
                resultPositions,
                resultWeights,
                submeshes,
                jiggleBones ?? new bool[0],
                settings,
                seamTolerance);

            Mesh result = new Mesh();
            result.name = string.IsNullOrEmpty(name) ? source.name + " Jiggle Processed" : name;
            result.hideFlags = HideFlags.HideAndDontSave;
            JiggleMeshCompat.RequireVertices(resultPositions.Length, settings.MaxProcessedVertices);
            result.vertices = resultPositions;
            if (hasNormals) result.normals = normals.ToArray();
            if (hasTangents) result.tangents = tangents.ToArray();
            if (hasUv) result.uv = uv.ToArray();
            if (hasUv2) result.uv2 = uv2.ToArray();
            if (hasUv3) result.uv3 = uv3.ToArray();
            if (hasUv4) result.uv4 = uv4.ToArray();
            if (hasColors) result.colors = colors.ToArray();
            result.boneWeights = resultWeights;
            result.bindposes = source.bindposes;
            result.subMeshCount = submeshes.Length;
            int resultTriangleCount = 0;
            for (int i = 0; i < submeshes.Length; i++)
            {
                result.SetTriangles(submeshes[i], i, false);
                resultTriangleCount += submeshes[i].Length / 3;
            }
            TransferBlendShapes(source, result, sources.ToArray());
            if (!hasNormals)
                result.RecalculateNormals();
            result.RecalculateBounds();
            return new JiggleProcessedMesh
            {
                Mesh = result,
                Sources = sources.ToArray(),
                SourceVertexCount = sourceVertexCount,
                SourceTriangleCount = sourceTriangleCount,
                ResultTriangleCount = resultTriangleCount,
                SmoothingStats = smoothingStats
            };
        }

        private static int CreateMidpoint(
            int a,
            int b,
            List<Vector3> positions,
            List<Vector3> normals,
            List<Vector4> tangents,
            List<Vector2> uv,
            List<Vector2> uv2,
            List<Vector2> uv3,
            List<Vector2> uv4,
            List<Color> colors,
            List<BoneWeight> weights,
            List<JiggleVertexSource> sources)
        {
            int index = positions.Count;
            positions.Add((positions[a] + positions[b]) * 0.5f);
            normals.Add((normals[a] + normals[b]).normalized);
            Vector4 tangent = (tangents[a] + tangents[b]) * 0.5f;
            Vector3 tangentDirection = new Vector3(tangent.x, tangent.y, tangent.z).normalized;
            tangents.Add(new Vector4(tangentDirection.x, tangentDirection.y, tangentDirection.z, tangent.w >= 0f ? 1f : -1f));
            uv.Add((uv[a] + uv[b]) * 0.5f);
            uv2.Add((uv2[a] + uv2[b]) * 0.5f);
            uv3.Add((uv3[a] + uv3[b]) * 0.5f);
            uv4.Add((uv4[a] + uv4[b]) * 0.5f);
            colors.Add((colors[a] + colors[b]) * 0.5f);
            weights.Add(BlendBoneWeights(weights[a], weights[b]));
            sources.Add(JiggleVertexSource.Midpoint(sources[a], sources[b]));
            return index;
        }

        private static BoneWeight BlendBoneWeights(BoneWeight a, BoneWeight b)
        {
            InfluenceBuffer buffer = new InfluenceBuffer();
            buffer.Add(a.boneIndex0, a.weight0 * 0.5f); buffer.Add(a.boneIndex1, a.weight1 * 0.5f);
            buffer.Add(a.boneIndex2, a.weight2 * 0.5f); buffer.Add(a.boneIndex3, a.weight3 * 0.5f);
            buffer.Add(b.boneIndex0, b.weight0 * 0.5f); buffer.Add(b.boneIndex1, b.weight1 * 0.5f);
            buffer.Add(b.boneIndex2, b.weight2 * 0.5f); buffer.Add(b.boneIndex3, b.weight3 * 0.5f);
            return buffer.ToBoneWeight();
        }

        private static void TransferBlendShapes(Mesh source, Mesh destination, JiggleVertexSource[] sources)
        {
            if (source.blendShapeCount == 0)
                return;
            int sourceCount = source.vertexCount;
            Vector3[] sourceDeltaVertices = new Vector3[sourceCount];
            Vector3[] sourceDeltaNormals = new Vector3[sourceCount];
            Vector3[] sourceDeltaTangents = new Vector3[sourceCount];
            Vector3[] deltaVertices = new Vector3[sources.Length];
            Vector3[] deltaNormals = new Vector3[sources.Length];
            Vector3[] deltaTangents = new Vector3[sources.Length];
            for (int shape = 0; shape < source.blendShapeCount; shape++)
            {
                int frameCount = source.GetBlendShapeFrameCount(shape);
                string shapeName = source.GetBlendShapeName(shape);
                for (int frame = 0; frame < frameCount; frame++)
                {
                    Array.Clear(sourceDeltaVertices, 0, sourceCount);
                    Array.Clear(sourceDeltaNormals, 0, sourceCount);
                    Array.Clear(sourceDeltaTangents, 0, sourceCount);
                    source.GetBlendShapeFrameVertices(shape, frame, sourceDeltaVertices, sourceDeltaNormals, sourceDeltaTangents);
                    for (int vertex = 0; vertex < sources.Length; vertex++)
                    {
                        deltaVertices[vertex] = sources[vertex].Evaluate(sourceDeltaVertices);
                        deltaNormals[vertex] = sources[vertex].Evaluate(sourceDeltaNormals);
                        deltaTangents[vertex] = sources[vertex].Evaluate(sourceDeltaTangents);
                    }
                    destination.AddBlendShapeFrame(
                        shapeName,
                        source.GetBlendShapeFrameWeight(shape, frame),
                        deltaVertices,
                        deltaNormals,
                        deltaTangents);
                }
            }
        }

        private static List<T> CreateList<T>(T[] values, int count, T fallback)
        {
            if (values != null && values.Length == count)
                return new List<T>(values);
            List<T> result = new List<T>(count);
            for (int i = 0; i < count; i++) result.Add(fallback);
            return result;
        }

    }

    internal struct InfluenceBuffer
    {
        private int _count;
        private int _i0, _i1, _i2, _i3, _i4, _i5, _i6, _i7;
        private float _w0, _w1, _w2, _w3, _w4, _w5, _w6, _w7;

        public void Add(int index, float weight)
        {
            if (index < 0 || weight <= 0f)
                return;
            for (int i = 0; i < _count; i++)
            {
                if (GetIndex(i) == index)
                {
                    SetWeight(i, GetWeight(i) + weight);
                    return;
                }
            }
            if (_count >= 8)
                return;
            SetIndex(_count, index);
            SetWeight(_count, weight);
            _count++;
        }

        public BoneWeight ToBoneWeight()
        {
            int i0, i1, i2, i3;
            float w0, w1, w2, w3;
            SelectTopFour(out i0, out w0, out i1, out w1, out i2, out w2, out i3, out w3);
            float total = w0 + w1 + w2 + w3;
            if (total <= 0.000001f) { i0 = 0; w0 = 1f; total = 1f; }
            return new BoneWeight
            {
                boneIndex0 = i0, weight0 = w0 / total,
                boneIndex1 = i1, weight1 = w1 / total,
                boneIndex2 = i2, weight2 = w2 / total,
                boneIndex3 = i3, weight3 = w3 / total
            };
        }

        public JiggleVertexSource ToSource()
        {
            int i0, i1, i2, i3;
            float w0, w1, w2, w3;
            SelectTopFour(out i0, out w0, out i1, out w1, out i2, out w2, out i3, out w3);
            float total = w0 + w1 + w2 + w3;
            if (total <= 0.000001f) { i0 = 0; w0 = 1f; total = 1f; }
            return new JiggleVertexSource
            {
                Index0 = i0, Weight0 = w0 / total,
                Index1 = w1 > 0f ? i1 : -1, Weight1 = w1 / total,
                Index2 = w2 > 0f ? i2 : -1, Weight2 = w2 / total,
                Index3 = w3 > 0f ? i3 : -1, Weight3 = w3 / total
            };
        }

        private void SelectTopFour(out int i0, out float w0, out int i1, out float w1, out int i2, out float w2, out int i3, out float w3)
        {
            i0 = i1 = i2 = i3 = 0; w0 = w1 = w2 = w3 = 0f;
            for (int i = 0; i < _count; i++)
            {
                int index = GetIndex(i); float weight = GetWeight(i);
                if (weight > w0) { w3=w2;i3=i2; w2=w1;i2=i1; w1=w0;i1=i0; w0=weight;i0=index; }
                else if (weight > w1) { w3=w2;i3=i2; w2=w1;i2=i1; w1=weight;i1=index; }
                else if (weight > w2) { w3=w2;i3=i2; w2=weight;i2=index; }
                else if (weight > w3) { w3=weight;i3=index; }
            }
        }

        private int GetIndex(int slot)
        {
            switch (slot) { case 0:return _i0; case 1:return _i1; case 2:return _i2; case 3:return _i3; case 4:return _i4; case 5:return _i5; case 6:return _i6; default:return _i7; }
        }
        private float GetWeight(int slot)
        {
            switch (slot) { case 0:return _w0; case 1:return _w1; case 2:return _w2; case 3:return _w3; case 4:return _w4; case 5:return _w5; case 6:return _w6; default:return _w7; }
        }
        private void SetIndex(int slot, int value)
        {
            switch (slot) { case 0:_i0=value;break; case 1:_i1=value;break; case 2:_i2=value;break; case 3:_i3=value;break; case 4:_i4=value;break; case 5:_i5=value;break; case 6:_i6=value;break; default:_i7=value;break; }
        }
        private void SetWeight(int slot, float value)
        {
            switch (slot) { case 0:_w0=value;break; case 1:_w1=value;break; case 2:_w2=value;break; case 3:_w3=value;break; case 4:_w4=value;break; case 5:_w5=value;break; case 6:_w6=value;break; default:_w7=value;break; }
        }
    }
}
