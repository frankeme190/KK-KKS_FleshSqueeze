using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed class Surface
    {
        public V3[] Positions;
        public V3[] Normals;
        public int[] Triangles;
        public int[][] Neighbors;
        public int[] SeamGroups;
        public Surface(V3[] positions, int[] triangles, V3[] normals = null, int[][] neighbors = null)
        {
            Positions = positions;
            Triangles = triangles;
            Normals = normals ?? CalculateNormals(positions, triangles);
            Validate();
            if (neighbors != null && neighbors.Length != positions.Length)
                throw new ArgumentException("Adjacency count mismatch");
            Neighbors = neighbors ?? BuildNeighbors(positions.Length, triangles);
        }

        public void Validate()
        {
            if (Positions == null || Triangles == null || Triangles.Length % 3 != 0 || Normals == null || Normals.Length != Positions.Length)
                throw new ArgumentException("Invalid surface arrays");
            foreach (V3 p in Positions)
                if (!p.IsFinite)
                    throw new ArgumentException("Non-finite vertex");
            foreach (V3 n in Normals)
                if (!n.IsFinite)
                    throw new ArgumentException("Non-finite normal");
            foreach (int i in Triangles)
                if (i < 0 || i >= Positions.Length)
                    throw new ArgumentException("Triangle index outside surface");
        }

        public static V3[] CalculateNormals(V3[] positions, int[] triangles)
        {
            V3[] result = new V3[positions.Length];
            CalculateNormals(positions, triangles, result);
            return result;
        }

        public static void CalculateNormals(V3[] positions, int[] triangles, V3[] result)
        {
            if (result.Length != positions.Length)
                throw new ArgumentException("Normal buffer count mismatch");
            Array.Clear(result, 0, result.Length);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                V3 n = V3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                result[a] += n;
                result[b] += n;
                result[c] += n;
            }

            for (int i = 0; i < result.Length; i++)
                result[i] = result[i].Normalized;
        }

        public static int[][] BuildNeighbors(int count, int[] triangles)
        {
            List<int>[] lists = new List<int>[count];
            for (int i = 0; i < count; i++)
                lists[i] = new List<int>();
            HashSet<long> edges = new HashSet<long>(EdgeKeyComparer.Instance);
            for (int i = 0; i < triangles.Length; i += 3)
                for (int j = 0; j < 3; j++)
                {
                    int a = triangles[i + j], b = triangles[i + (j + 1) % 3];
                    if (a == b)
                        continue;
                    long key = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
                    if (edges.Add(key))
                    {
                        lists[a].Add(b);
                        lists[b].Add(a);
                    }
                }

            int[][] result = new int[count][];
            for (int i = 0; i < count; i++)
            {
                lists[i].Sort();
                result[i] = lists[i].ToArray();
            }

            return result;
        }

        public float Diagonal
        {
            get
            {
                if (Positions.Length == 0)
                    return 0;
                V3 lo = Positions[0], hi = lo;
                foreach (V3 p in Positions)
                {
                    lo = V3.Min(lo, p);
                    hi = V3.Max(hi, p);
                }

                return (hi - lo).Length;
            }
        }
    }

    public struct SurfaceHit
    {
        public int Face;
        public V3 Position, Barycentric;
        public float DistanceSquared;
        public bool Valid
        {
            get
            {
                return Face >= 0;
            }
        }
    }

    public static class TriangleMath
    {
        public static V3 Closest(V3 p, V3 a, V3 b, V3 c, out V3 bary)
        {
            V3 ab = b - a, ac = c - a;
            if (V3.Cross(ab, ac).LengthSquared <= 1e-24f)
            {
                V3 ba, bb, bc;
                V3 x = Segment(p, a, b, out ba, 0), y = Segment(p, b, c, out bb, 1), z = Segment(p, c, a, out bc, 2);
                float dx = (p - x).LengthSquared, dy = (p - y).LengthSquared, dz = (p - z).LengthSquared;
                if (dx <= dy && dx <= dz)
                {
                    bary = ba;
                    return x;
                }

                if (dy <= dz)
                {
                    bary = bb;
                    return y;
                }

                bary = bc;
                return z;
            }

            V3 ap = p - a;
            float d1 = V3.Dot(ab, ap), d2 = V3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0)
            {
                bary = new V3(1, 0, 0);
                return a;
            }

            V3 bp = p - b;
            float d3 = V3.Dot(ab, bp), d4 = V3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3)
            {
                bary = new V3(0, 1, 0);
                return b;
            }

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                float v = d1 / (d1 - d3);
                bary = new V3(1 - v, v, 0);
                return a + ab * v;
            }

            V3 cp = p - c;
            float d5 = V3.Dot(ab, cp), d6 = V3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6)
            {
                bary = new V3(0, 0, 1);
                return c;
            }

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                float w = d2 / (d2 - d6);
                bary = new V3(1 - w, 0, w);
                return a + ac * w;
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            {
                float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                bary = new V3(0, 1 - w, w);
                return b + (c - b) * w;
            }

            float inv = 1 / (va + vb + vc), v2 = vb * inv, w2 = vc * inv;
            bary = new V3(1 - v2 - w2, v2, w2);
            return a + ab * v2 + ac * w2;
        }

        private static V3 Segment(V3 p, V3 a, V3 b, out V3 bary, int edge)
        {
            V3 d = b - a;
            float den = d.LengthSquared, t = den > 1e-24f ? Numbers.Unit(V3.Dot(p - a, d) / den) : 0;
            bary = edge == 0 ? new V3(1 - t, t, 0) : edge == 1 ? new V3(0, 1 - t, t) : new V3(t, 0, 1 - t);
            return a + d * t;
        }

        public static bool Ray(V3 origin, V3 direction, V3 a, V3 b, V3 c, out float distance, out V3 bary, bool backFaces)
        {
            distance = 0;
            bary = V3.Zero;
            V3 e1 = b - a, e2 = c - a, h = V3.Cross(direction, e2);
            float det = V3.Dot(e1, h);
            if (backFaces ? Math.Abs(det) < 1e-12f : det < 1e-12f)
                return false;
            float inv = 1 / det;
            V3 s = origin - a;
            float u = V3.Dot(s, h) * inv;
            if (u < 0 || u > 1)
                return false;
            V3 q = V3.Cross(s, e1);
            float v = V3.Dot(direction, q) * inv;
            if (v < 0 || u + v > 1)
                return false;
            distance = V3.Dot(e2, q) * inv;
            bary = new V3(1 - u - v, u, v);
            return distance >= 0;
        }
    }
}
