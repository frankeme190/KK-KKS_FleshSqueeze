using System;
using System.Collections.Generic;
using System.Threading;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed partial class Subdivision
    {
        public int OriginalCount;
        public int[] ParentA, ParentB, Triangles, FaceParents;
        public int[] ParentC;
        public float[] WeightA, WeightB, WeightC;
        static long Edge(int a, int b)
        {
            return ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
        }

        public static Subdivision Build(Surface mesh, int[] selected, WorkCancellation cancellation = default(WorkCancellation))
        {
            var edges = new OrderedSet<long>();
            foreach (int face in selected)
            {
                cancellation.ThrowIfCancellationRequested();
                if (face < 0 || face >= mesh.Triangles.Length / 3)
                    throw new ArgumentException("Subdivision selection out of bounds");
                int k = face * 3;
                for (int j = 0; j < 3; j++)
                    edges.Add(Edge(mesh.Triangles[k + j], mesh.Triangles[k + (j + 1) % 3]));
            }

            if (mesh.SeamGroups != null)
            {
                var physical = new HashSet<long>(EdgeKeyComparer.Instance);
                foreach (long e in edges)
                    physical.Add(Edge(mesh.SeamGroups[(int)(e >> 32)], mesh.SeamGroups[(int)e]));
                for (int k = 0; k < mesh.Triangles.Length; k += 3)
                {
                    if ((k & 4095) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    for (int j = 0; j < 3; j++)
                    {
                        int a = mesh.Triangles[k + j], b = mesh.Triangles[k + (j + 1) % 3];
                        if (physical.Contains(Edge(mesh.SeamGroups[a], mesh.SeamGroups[b])))
                            edges.Add(Edge(a, b));
                    }
                }
            }

            if (edges.Count == 0)
                throw new ArgumentException("No faces selected");
            int n = mesh.Positions.Length;
            var result = new Subdivision
            {
                OriginalCount = n,
                ParentA = new int[n + edges.Count],
                ParentB = new int[n + edges.Count]
            };
            for (int i = 0; i < n; i++)
                result.ParentA[i] = result.ParentB[i] = i;
            var map = new Dictionary<long, int>(EdgeKeyComparer.Instance);
            int next = n;
            foreach (long e in edges)
            {
                map.Add(e, next);
                result.ParentA[next] = (int)(e >> 32);
                result.ParentB[next] = (int)e;
                next++;
            }

            int capacity = (int)Math.Min((long)mesh.Triangles.Length * 4, (long)mesh.Triangles.Length + (long)edges.Count * 6);
            var tris = new List<int>(capacity);
            var parents = new List<int>(capacity / 3);
            Action<int, int, int, int> add = (a, b, c, f) =>
            {
                tris.Add(a);
                tris.Add(b);
                tris.Add(c);
                parents.Add(f);
            };
            for (int k = 0; k < mesh.Triangles.Length; k += 3)
            {
                if ((k & 4095) == 0)
                    cancellation.ThrowIfCancellationRequested();
                int a = mesh.Triangles[k], b = mesh.Triangles[k + 1], c = mesh.Triangles[k + 2], ab, bc, ca, f = k / 3;
                bool x = map.TryGetValue(Edge(a, b), out ab), y = map.TryGetValue(Edge(b, c), out bc), z = map.TryGetValue(Edge(c, a), out ca);
                int mask = (x ? 1 : 0) | (y ? 2 : 0) | (z ? 4 : 0);
                switch (mask)
                {
                    case 0:
                        add(a, b, c, f);
                        break;
                    case 1:
                        add(a, ab, c, f);
                        add(ab, b, c, f);
                        break;
                    case 2:
                        add(b, bc, a, f);
                        add(bc, c, a, f);
                        break;
                    case 4:
                        add(c, ca, b, f);
                        add(ca, a, b, f);
                        break;
                    case 3:
                        add(b, bc, ab, f);
                        add(a, ab, c, f);
                        add(ab, bc, c, f);
                        break;
                    case 6:
                        add(c, ca, bc, f);
                        add(b, bc, a, f);
                        add(bc, ca, a, f);
                        break;
                    case 5:
                        add(a, ab, ca, f);
                        add(c, ca, b, f);
                        add(ca, ab, b, f);
                        break;
                    case 7:
                        add(a, ab, ca, f);
                        add(ab, b, bc, f);
                        add(ca, bc, c, f);
                        add(ab, bc, ca, f);
                        break;
                }
            }

            result.Triangles = tris.ToArray();
            result.FaceParents = parents.ToArray();
            return result;
        }

        public V3[] Expand(V3[] values)
        {
            if (values.Length != OriginalCount)
                throw new ArgumentException();
            var output = new V3[ParentA.Length];
            for (int i = 0; i < output.Length; i++)
                output[i] = WeightA == null ? (values[ParentA[i]] + values[ParentB[i]]) * .5f
                    : values[ParentA[i]] * WeightA[i] + values[ParentB[i]] * WeightB[i] + values[ParentC[i]] * WeightC[i];
            return output;
        }

        public float[] Expand(float[] values)
        {
            if (values.Length != OriginalCount)
                throw new ArgumentException();
            var output = new float[ParentA.Length];
            for (int i = 0; i < output.Length; i++)
                output[i] = WeightA == null ? (values[ParentA[i]] + values[ParentB[i]]) * .5f
                    : values[ParentA[i]] * WeightA[i] + values[ParentB[i]] * WeightB[i] + values[ParentC[i]] * WeightC[i];
            return output;
        }

        // Least squares collapse of the midpoint interpolation operator, using conjugate gradients.
        public float[] Collapse(float[] values, out float error)
        {
            if (WeightA != null)
                return CollapseWeighted(values, out error);
            if (values.Length != ParentA.Length)
                throw new ArgumentException();
            int n = OriginalCount;
            float[] rhs = new float[n], x = new float[n];
            for (int i = 0; i < n; i++)
                x[i] = values[i];
            for (int i = 0; i < values.Length; i++)
            {
                rhs[ParentA[i]] += values[i] * .5f;
                rhs[ParentB[i]] += values[i] * .5f;
            }

            Func<float[], float[]> multiply = v =>
            {
                var q = new float[n];
                for (int i = 0; i < ParentA.Length; i++)
                {
                    float sample = (v[ParentA[i]] + v[ParentB[i]]) * .25f;
                    q[ParentA[i]] += sample;
                    q[ParentB[i]] += sample;
                }

                return q;
            };
            var ax = multiply(x);
            float[] residual = new float[n], direction = new float[n];
            double rr = 0;
            for (int i = 0; i < n; i++)
            {
                direction[i] = residual[i] = rhs[i] - ax[i];
                rr += residual[i] * residual[i];
            }

            for (int step = 0; step < 64 && rr > 1e-14; step++)
            {
                var ap = multiply(direction);
                double den = 0;
                for (int i = 0; i < n; i++)
                    den += direction[i] * ap[i];
                if (den < 1e-20)
                    break;
                float alpha = (float)(rr / den);
                double next = 0;
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * direction[i];
                    residual[i] -= alpha * ap[i];
                    next += residual[i] * residual[i];
                }

                float beta = (float)(next / rr);
                for (int i = 0; i < n; i++)
                    direction[i] = residual[i] + beta * direction[i];
                rr = next;
            }

            error = 0;
            for (int i = 0; i < values.Length; i++)
                error = Math.Max(error, Math.Abs((x[ParentA[i]] + x[ParentB[i]]) * .5f - values[i]));
            return x;
        }
    }
}
