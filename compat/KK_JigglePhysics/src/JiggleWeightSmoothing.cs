using System;
using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal struct JiggleWeightSmoothingStats
    {
        public int SeamGroups;
        public int SeamVertices;
    }

    internal static class JiggleWeightSmoothing
    {
        public static JiggleWeightSmoothingStats Process(
            Vector3[] positions,
            BoneWeight[] weights,
            int[][] submeshTriangles,
            bool[] jiggleBones,
            JiggleRendererSettings settings,
            float seamTolerance)
        {
            JiggleWeightSmoothingStats stats = new JiggleWeightSmoothingStats();
            if (positions == null || weights == null || positions.Length != weights.Length || positions.Length == 0)
                return stats;
            List<int[]> seamGroups = BuildSeamGroups(positions, weights, settings.SeamMode, seamTolerance);
            stats.SeamGroups = seamGroups.Count;
            for (int i = 0; i < seamGroups.Count; i++)
                stats.SeamVertices += seamGroups[i].Length;
            SynchronizeSeams(weights, seamGroups, DetermineBoneCount(weights, jiggleBones));

            if (settings.WeightSmoothing == JiggleWeightSmoothingMode.InterpolateOnly)
                return stats;
            List<int>[] adjacency = BuildAdjacency(positions.Length, submeshTriangles);
            int boneCount = DetermineBoneCount(weights, jiggleBones);
            BoneWeight[] current = weights;
            BoneWeight[] next = new BoneWeight[weights.Length];
            float[] accumulated = new float[boneCount];
            int[] touched = new int[boneCount];
            int iterations = Mathf.Clamp(settings.SmoothingIterations, 1, 4);
            float strength = Mathf.Clamp01(settings.SmoothingStrength);
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                for (int vertex = 0; vertex < current.Length; vertex++)
                {
                    int touchedCount = 0;
                    Accumulate(current[vertex], 1f, accumulated, touched, ref touchedCount);
                    List<int> neighbors = adjacency[vertex];
                    for (int neighbor = 0; neighbor < neighbors.Count; neighbor++)
                        Accumulate(current[neighbors[neighbor]], 1f, accumulated, touched, ref touchedCount);
                    float divisor = 1f / (neighbors.Count + 1f);
                    for (int i = 0; i < touchedCount; i++)
                    {
                        int bone = touched[i];
                        float original = GetWeight(current[vertex], bone);
                        float average = accumulated[bone] * divisor;
                        if (settings.WeightSmoothing == JiggleWeightSmoothingMode.FullWeights
                            || bone < jiggleBones.Length && jiggleBones[bone])
                            accumulated[bone] = Mathf.Lerp(original, average, strength);
                        else
                            accumulated[bone] = original;
                    }
                    if (settings.PreserveDominantBone)
                    {
                        int dominant = DominantBone(current[vertex]);
                        int slot = EnsureTouched(dominant, accumulated, touched, ref touchedCount);
                        accumulated[slot] = Mathf.Max(accumulated[slot], GetWeight(current[vertex], slot) * (1f - strength * 0.5f));
                    }
                    next[vertex] = SelectTopFour(accumulated, touched, touchedCount);
                    Clear(accumulated, touched, touchedCount);
                }
                SynchronizeSeams(next, seamGroups, boneCount);
                BoneWeight[] swap = current;
                current = next;
                next = swap;
            }
            if (!ReferenceEquals(current, weights))
                Array.Copy(current, weights, weights.Length);
            return stats;
        }

        private static List<int[]> BuildSeamGroups(Vector3[] positions, BoneWeight[] weights, JiggleSeamMode mode, float tolerance)
        {
            List<int[]> result = new List<int[]>();
            if (mode == JiggleSeamMode.Off)
                return result;
            tolerance = Mathf.Max(0.0000001f, tolerance);
            float inverse = 1f / tolerance;
            Dictionary<PositionKey, List<int>> buckets = new Dictionary<PositionKey, List<int>>();
            for (int i = 0; i < positions.Length; i++)
            {
                PositionKey key = new PositionKey(positions[i], inverse);
                List<int> bucket;
                if (!buckets.TryGetValue(key, out bucket))
                {
                    bucket = new List<int>();
                    buckets[key] = bucket;
                }
                bucket.Add(i);
            }
            foreach (KeyValuePair<PositionKey, List<int>> pair in buckets)
            {
                List<int> bucket = pair.Value;
                if (bucket.Count < 2)
                    continue;
                if (mode == JiggleSeamMode.Strict)
                {
                    result.Add(bucket.ToArray());
                    continue;
                }
                List<List<int>> compatibleGroups = new List<List<int>>();
                for (int i = 0; i < bucket.Count; i++)
                {
                    int vertex = bucket[i];
                    List<int> destination = null;
                    for (int group = 0; group < compatibleGroups.Count; group++)
                    {
                        if (WeightsCompatible(weights[vertex], weights[compatibleGroups[group][0]]))
                        {
                            destination = compatibleGroups[group];
                            break;
                        }
                    }
                    if (destination == null)
                    {
                        destination = new List<int>();
                        compatibleGroups.Add(destination);
                    }
                    destination.Add(vertex);
                }
                for (int group = 0; group < compatibleGroups.Count; group++)
                    if (compatibleGroups[group].Count > 1)
                        result.Add(compatibleGroups[group].ToArray());
            }
            return result;
        }

        private static bool WeightsCompatible(BoneWeight a, BoneWeight b)
        {
            if (DominantBone(a) == DominantBone(b))
                return true;
            float overlap = 0f;
            overlap += Mathf.Min(a.weight0, GetWeight(b, a.boneIndex0));
            overlap += Mathf.Min(a.weight1, GetWeight(b, a.boneIndex1));
            overlap += Mathf.Min(a.weight2, GetWeight(b, a.boneIndex2));
            overlap += Mathf.Min(a.weight3, GetWeight(b, a.boneIndex3));
            return overlap >= 0.25f;
        }

        private static List<int>[] BuildAdjacency(int vertexCount, int[][] submeshTriangles)
        {
            List<int>[] adjacency = new List<int>[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                adjacency[i] = new List<int>(6);
            if (submeshTriangles == null)
                return adjacency;
            for (int submesh = 0; submesh < submeshTriangles.Length; submesh++)
            {
                int[] triangles = submeshTriangles[submesh];
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    AddNeighbor(adjacency, triangles[i], triangles[i + 1]);
                    AddNeighbor(adjacency, triangles[i + 1], triangles[i + 2]);
                    AddNeighbor(adjacency, triangles[i + 2], triangles[i]);
                }
            }
            return adjacency;
        }

        private static void AddNeighbor(List<int>[] adjacency, int a, int b)
        {
            if (a < 0 || b < 0 || a >= adjacency.Length || b >= adjacency.Length || a == b)
                return;
            if (!adjacency[a].Contains(b)) adjacency[a].Add(b);
            if (!adjacency[b].Contains(a)) adjacency[b].Add(a);
        }

        private static void SynchronizeSeams(BoneWeight[] weights, List<int[]> groups, int boneCount)
        {
            if (groups.Count == 0)
                return;
            float[] accumulated = new float[boneCount];
            int[] touched = new int[boneCount];
            for (int group = 0; group < groups.Count; group++)
            {
                int touchedCount = 0;
                int[] vertices = groups[group];
                for (int i = 0; i < vertices.Length; i++)
                    Accumulate(weights[vertices[i]], 1f / vertices.Length, accumulated, touched, ref touchedCount);
                BoneWeight synchronized = SelectTopFour(accumulated, touched, touchedCount);
                for (int i = 0; i < vertices.Length; i++)
                    weights[vertices[i]] = synchronized;
                Clear(accumulated, touched, touchedCount);
            }
        }

        private static void Accumulate(BoneWeight weight, float scale, float[] values, int[] touched, ref int count)
        {
            Add(weight.boneIndex0, weight.weight0 * scale, values, touched, ref count);
            Add(weight.boneIndex1, weight.weight1 * scale, values, touched, ref count);
            Add(weight.boneIndex2, weight.weight2 * scale, values, touched, ref count);
            Add(weight.boneIndex3, weight.weight3 * scale, values, touched, ref count);
        }

        private static void Add(int bone, float weight, float[] values, int[] touched, ref int count)
        {
            if (weight <= 0f || bone < 0 || bone >= values.Length)
                return;
            if (values[bone] == 0f)
                touched[count++] = bone;
            values[bone] += weight;
        }

        private static int EnsureTouched(int bone, float[] values, int[] touched, ref int count)
        {
            if (bone < 0 || bone >= values.Length)
                return 0;
            bool found = false;
            for (int i = 0; i < count; i++)
                if (touched[i] == bone) { found = true; break; }
            if (!found)
                touched[count++] = bone;
            return bone;
        }

        private static BoneWeight SelectTopFour(float[] values, int[] touched, int count)
        {
            int bone0 = 0, bone1 = 0, bone2 = 0, bone3 = 0;
            float weight0 = 0f, weight1 = 0f, weight2 = 0f, weight3 = 0f;
            for (int i = 0; i < count; i++)
            {
                int bone = touched[i];
                float value = Mathf.Max(0f, values[bone]);
                if (value > weight0)
                {
                    weight3 = weight2; bone3 = bone2;
                    weight2 = weight1; bone2 = bone1;
                    weight1 = weight0; bone1 = bone0;
                    weight0 = value; bone0 = bone;
                }
                else if (value > weight1) { weight3 = weight2; bone3 = bone2; weight2 = weight1; bone2 = bone1; weight1 = value; bone1 = bone; }
                else if (value > weight2) { weight3 = weight2; bone3 = bone2; weight2 = value; bone2 = bone; }
                else if (value > weight3) { weight3 = value; bone3 = bone; }
            }
            float total = weight0 + weight1 + weight2 + weight3;
            if (total <= 0.000001f)
            {
                weight0 = 1f;
                total = 1f;
            }
            return new BoneWeight
            {
                boneIndex0 = bone0, weight0 = weight0 / total,
                boneIndex1 = bone1, weight1 = weight1 / total,
                boneIndex2 = bone2, weight2 = weight2 / total,
                boneIndex3 = bone3, weight3 = weight3 / total
            };
        }

        private static void Clear(float[] values, int[] touched, int count)
        {
            for (int i = 0; i < count; i++)
                values[touched[i]] = 0f;
        }

        private static int DetermineBoneCount(BoneWeight[] weights, bool[] jiggleBones)
        {
            int count = jiggleBones != null ? jiggleBones.Length : 0;
            for (int i = 0; i < weights.Length; i++)
            {
                count = Mathf.Max(count, weights[i].boneIndex0 + 1);
                count = Mathf.Max(count, weights[i].boneIndex1 + 1);
                count = Mathf.Max(count, weights[i].boneIndex2 + 1);
                count = Mathf.Max(count, weights[i].boneIndex3 + 1);
            }
            return Mathf.Max(1, count);
        }

        private static int DominantBone(BoneWeight weight)
        {
            int bone = weight.boneIndex0;
            float value = weight.weight0;
            if (weight.weight1 > value) { bone = weight.boneIndex1; value = weight.weight1; }
            if (weight.weight2 > value) { bone = weight.boneIndex2; value = weight.weight2; }
            if (weight.weight3 > value) bone = weight.boneIndex3;
            return bone;
        }

        private static float GetWeight(BoneWeight weight, int bone)
        {
            float value = 0f;
            if (weight.boneIndex0 == bone) value += weight.weight0;
            if (weight.boneIndex1 == bone) value += weight.weight1;
            if (weight.boneIndex2 == bone) value += weight.weight2;
            if (weight.boneIndex3 == bone) value += weight.weight3;
            return value;
        }

        private struct PositionKey : IEquatable<PositionKey>
        {
            private readonly long _x;
            private readonly long _y;
            private readonly long _z;

            public PositionKey(Vector3 value, float inverseTolerance)
            {
                _x = (long)Math.Round(value.x * inverseTolerance);
                _y = (long)Math.Round(value.y * inverseTolerance);
                _z = (long)Math.Round(value.z * inverseTolerance);
            }

            public bool Equals(PositionKey other) { return _x == other._x && _y == other._y && _z == other._z; }
            public override bool Equals(object value) { return value is PositionKey && Equals((PositionKey)value); }
            public override int GetHashCode()
            {
                unchecked { return ((_x.GetHashCode() * 397) ^ _y.GetHashCode()) * 397 ^ _z.GetHashCode(); }
            }
        }
    }
}
