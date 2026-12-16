using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed partial class Subdivision
    {
        public int ParentCount => WeightA == null ? 2 : 3;
        public int Parent(int vertex, int slot) => slot == 0 ? ParentA[vertex] : slot == 1 ? ParentB[vertex] : ParentC[vertex];
        public float Weight(int vertex, int slot) => WeightA == null ? (slot < 2 ? .5f : 0)
            : slot == 0 ? WeightA[vertex] : slot == 1 ? WeightB[vertex] : WeightC[vertex];

        public bool AllParents(int vertex, Func<int, bool> predicate)
        {
            for (int slot = 0; slot < ParentCount; slot++)
                if (Weight(vertex, slot) > 0 && !predicate(Parent(vertex, slot))) return false;
            return true;
        }

        internal struct WeldRecipeKey : IEquatable<WeldRecipeKey>
        {
            int a, b, c;
            float wa, wb, wc;
            public WeldRecipeKey(Subdivision plan, int[] groups, int vertex)
            {
                a = groups[plan.ParentA[vertex]]; b = groups[plan.ParentB[vertex]]; c = groups[plan.ParentC[vertex]];
                wa = plan.WeightA[vertex]; wb = plan.WeightB[vertex]; wc = plan.WeightC[vertex];
                if (a == b) { wa += wb; wb = 0; }
                if (a == c) { wa += wc; wc = 0; }
                if (b == c) { wb += wc; wc = 0; }
                if (wa == 0) a = int.MaxValue;
                if (wb == 0) b = int.MaxValue;
                if (wc == 0) c = int.MaxValue;
                if (a > b) Swap(ref a, ref b, ref wa, ref wb);
                if (b > c) Swap(ref b, ref c, ref wb, ref wc);
                if (a > b) Swap(ref a, ref b, ref wa, ref wb);
            }
            static void Swap(ref int a, ref int b, ref float wa, ref float wb)
            {
                int group = a; a = b; b = group; float weight = wa; wa = wb; wb = weight;
            }
            public bool Equals(WeldRecipeKey value) => a == value.a && b == value.b && c == value.c && wa == value.wa && wb == value.wb && wc == value.wc;
            public override bool Equals(object value) => value is WeldRecipeKey && Equals((WeldRecipeKey)value);
            public override int GetHashCode() { unchecked { return (((a * 397 ^ b) * 397 ^ c) * 397 ^ wa.GetHashCode()) * 397 ^ wb.GetHashCode() * 397 ^ wc.GetHashCode(); } }
        }

        struct CutCorner
        {
            public int Vertex, U, V;
            public CutCorner(int vertex, int u, int v) { Vertex = vertex; U = u; V = v; }
        }

        sealed class CutBuilder
        {
            public readonly List<int> A = new List<int>(), B = new List<int>(), C = new List<int>();
            public readonly List<float> Wa = new List<float>(), Wb = new List<float>(), Wc = new List<float>();
            public readonly List<int> Triangles = new List<int>(), Parents = new List<int>();
            public readonly Dictionary<long, int[]> Edges = new Dictionary<long, int[]>(EdgeKeyComparer.Instance);
            public readonly int Segments;
            public CutBuilder(int segments) { Segments = segments; }
            public int Vertex(int a, int b, int c, int wa, int wb, int wc)
            {
                int result = A.Count;
                A.Add(a); B.Add(b); C.Add(c);
                Wa.Add((float)wa / Segments); Wb.Add((float)wb / Segments); Wc.Add((float)wc / Segments);
                return result;
            }
            public int EdgePoint(int a, int b, int step)
            {
                return Edges[Edge(a, b)][a <= b ? step - 1 : Segments - step - 1];
            }
            public void Triangle(int a, int b, int c, int parent)
            {
                Triangles.Add(a); Triangles.Add(b); Triangles.Add(c); Parents.Add(parent);
            }
            public void FullFace(int a, int b, int c, int face)
            {
                int n = Segments;
                var grid = new int[n + 1, n + 1];
                for (int v = 0; v <= n; v++) for (int u = 0; u + v <= n; u++)
                {
                    int vertex;
                    if (u == 0 && v == 0) vertex = a;
                    else if (u == n) vertex = b;
                    else if (v == n) vertex = c;
                    else if (v == 0) vertex = EdgePoint(a, b, u);
                    else if (u == 0) vertex = EdgePoint(a, c, v);
                    else if (u + v == n) vertex = EdgePoint(b, c, v);
                    else vertex = Vertex(a, b, c, n - u - v, u, v);
                    grid[u, v] = vertex;
                }
                for (int v = 0; v < n; v++) for (int u = 0; u + v < n; u++)
                {
                    Triangle(grid[u, v], grid[u + 1, v], grid[u, v + 1], face);
                    if (u + v < n - 1) Triangle(grid[u + 1, v], grid[u + 1, v + 1], grid[u, v + 1], face);
                }
            }
            static int Cross(CutCorner a, CutCorner b, CutCorner c) => (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);
            public void BoundaryFace(int a, int b, int c, int face)
            {
                int n = Segments;
                var corners = new List<CutCorner> { new CutCorner(a, 0, 0) };
                if (Edges.ContainsKey(Edge(a, b))) for (int s = 1; s < n; s++) corners.Add(new CutCorner(EdgePoint(a, b, s), s, 0));
                corners.Add(new CutCorner(b, n, 0));
                if (Edges.ContainsKey(Edge(b, c))) for (int s = 1; s < n; s++) corners.Add(new CutCorner(EdgePoint(b, c, s), n - s, s));
                corners.Add(new CutCorner(c, 0, n));
                if (Edges.ContainsKey(Edge(c, a))) for (int s = 1; s < n; s++) corners.Add(new CutCorner(EdgePoint(c, a, s), 0, n - s));
                // Convex reference triangle, with collinear boundary vertices. Never bypass a split edge vertex.
                while (corners.Count > 3)
                {
                    bool removed = false;
                    for (int i = 0; i < corners.Count; i++)
                    {
                        int before = (i + corners.Count - 1) % corners.Count, after = (i + 1) % corners.Count;
                        var p = corners[before]; var q = corners[i]; var r = corners[after];
                        if (Cross(p, q, r) <= 0) continue;
                        bool contains = false;
                        for (int j = 0; j < corners.Count; j++)
                            if (j != before && j != i && j != after && Cross(p, q, corners[j]) >= 0
                                && Cross(q, r, corners[j]) >= 0 && Cross(r, p, corners[j]) >= 0) { contains = true; break; }
                        if (contains) continue;
                        Triangle(p.Vertex, q.Vertex, r.Vertex, face); corners.RemoveAt(i); removed = true; break;
                    }
                    if (!removed) throw new InvalidOperationException("Cut boundary cannot be triangulated safely");
                }
                if (Cross(corners[0], corners[1], corners[2]) <= 0) throw new InvalidOperationException("Degenerate cut boundary");
                Triangle(corners[0].Vertex, corners[1].Vertex, corners[2].Vertex, face);
            }
        }

        public static Subdivision BuildCuts(Surface mesh, int[] selected, int cuts, WorkCancellation cancellation = default(WorkCancellation))
        {
            if (cuts < 1 || cuts > 3) throw new ArgumentOutOfRangeException("cuts");
            if (cuts == 1) return Build(mesh, selected, cancellation);
            var edges = new OrderedSet<long>();
            foreach (int face in selected)
            {
                cancellation.ThrowIfCancellationRequested();
                if (face < 0 || face >= mesh.Triangles.Length / 3) throw new ArgumentException("Subdivision selection out of bounds");
                for (int j = 0; j < 3; j++) edges.Add(Edge(mesh.Triangles[face * 3 + j], mesh.Triangles[face * 3 + (j + 1) % 3]));
            }
            if (edges.Count == 0) throw new ArgumentException("No faces selected");
            if (mesh.SeamGroups != null)
            {
                var logicalEdges = new HashSet<long>(EdgeKeyComparer.Instance);
                foreach (long e in edges) logicalEdges.Add(Edge(mesh.SeamGroups[(int)(e >> 32)], mesh.SeamGroups[(int)e]));
                for (int k = 0; k < mesh.Triangles.Length; k += 3)
                {
                    if ((k & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                    for (int j = 0; j < 3; j++)
                    {
                        int a = mesh.Triangles[k + j], b = mesh.Triangles[k + (j + 1) % 3];
                        if (logicalEdges.Contains(Edge(mesh.SeamGroups[a], mesh.SeamGroups[b]))) edges.Add(Edge(a, b));
                    }
                }
            }
            var builder = new CutBuilder(cuts + 1);
            for (int i = 0; i < mesh.Positions.Length; i++) builder.Vertex(i, i, i, cuts + 1, 0, 0);
            foreach (long edge in edges)
            {
                cancellation.ThrowIfCancellationRequested();
                int a = (int)(edge >> 32), b = (int)edge;
                var vertices = new int[cuts];
                for (int s = 1; s <= cuts; s++) vertices[s - 1] = builder.Vertex(a, b, a, cuts + 1 - s, s, 0);
                builder.Edges.Add(edge, vertices);
            }
            for (int k = 0; k < mesh.Triangles.Length; k += 3)
            {
                if ((k & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                int a = mesh.Triangles[k], b = mesh.Triangles[k + 1], c = mesh.Triangles[k + 2];
                int mask = (builder.Edges.ContainsKey(Edge(a, b)) ? 1 : 0) | (builder.Edges.ContainsKey(Edge(b, c)) ? 2 : 0) | (builder.Edges.ContainsKey(Edge(c, a)) ? 4 : 0);
                if (mask == 0) builder.Triangle(a, b, c, k / 3);
                else if (mask == 7) builder.FullFace(a, b, c, k / 3);
                else builder.BoundaryFace(a, b, c, k / 3);
            }
            return new Subdivision { OriginalCount = mesh.Positions.Length, ParentA = builder.A.ToArray(), ParentB = builder.B.ToArray(), ParentC = builder.C.ToArray(),
                WeightA = builder.Wa.ToArray(), WeightB = builder.Wb.ToArray(), WeightC = builder.Wc.ToArray(), Triangles = builder.Triangles.ToArray(), FaceParents = builder.Parents.ToArray() };
        }

        float[] CollapseWeighted(float[] values, out float error)
        {
            if (values.Length != ParentA.Length) throw new ArgumentException();
            int n = OriginalCount;
            var rhs = new float[n]; var x = new float[n];
            Array.Copy(values, x, n);
            for (int i = 0; i < values.Length; i++) for (int s = 0; s < 3; s++) rhs[Parent(i, s)] += values[i] * Weight(i, s);
            Func<float[], float[]> multiply = v =>
            {
                var result = new float[n];
                for (int i = 0; i < values.Length; i++)
                {
                    float sample = v[ParentA[i]] * WeightA[i] + v[ParentB[i]] * WeightB[i] + v[ParentC[i]] * WeightC[i];
                    for (int s = 0; s < 3; s++) result[Parent(i, s)] += sample * Weight(i, s);
                }
                return result;
            };
            var ax = multiply(x); var r = new float[n]; var d = new float[n];
            double rr = 0;
            for (int i = 0; i < n; i++) { r[i] = d[i] = rhs[i] - ax[i]; rr += r[i] * r[i]; }
            for (int step = 0; step < 64 && rr > 1e-14; step++)
            {
                var ap = multiply(d); double denominator = 0;
                for (int i = 0; i < n; i++) denominator += d[i] * ap[i];
                if (denominator < 1e-20) break;
                float alpha = (float)(rr / denominator); double next = 0;
                for (int i = 0; i < n; i++) { x[i] += alpha * d[i]; r[i] -= alpha * ap[i]; next += r[i] * r[i]; }
                float beta = (float)(next / rr);
                for (int i = 0; i < n; i++) d[i] = r[i] + beta * d[i];
                rr = next;
            }
            error = 0;
            for (int i = 0; i < values.Length; i++) error = Math.Max(error, Math.Abs(x[ParentA[i]] * WeightA[i] + x[ParentB[i]] * WeightB[i] + x[ParentC[i]] * WeightC[i] - values[i]));
            return x;
        }
    }
}
