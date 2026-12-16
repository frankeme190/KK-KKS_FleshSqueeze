using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    // The render vertices remain independent; only edit identity and displacement are shared.
    public sealed class WeldMap
    {
        public readonly int[] Groups;
        public readonly int[][] Members;
        public readonly int[][] Joined;
        public readonly float Tolerance;
        public int RejectedEdges { get; private set; }

        public readonly Dictionary<int, string> Rejected = new Dictionary<int, string>();
        struct Edge
        {
            public int A, B, Third;
        }

        static long Key(int a, int b)
        {
            return ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
        }

        public WeldMap(int[] groups, float tolerance = 0)
        {
            Groups = (int[])groups.Clone();
            Tolerance = tolerance;
            var counts = new int[groups.Length];
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i] < 0 || groups[i] >= groups.Length)
                    throw new ArgumentException("Invalid weld group");
                if (groups[groups[i]] != groups[i])
                    throw new ArgumentException("Noncanonical weld identity");
                counts[groups[i]]++;
            }

            Members = new int[groups.Length][];
            var joined = new List<int[]>();
            for (int i = 0; i < groups.Length; i++)
            {
                Members[i] = counts[i] == 0 ? EmptyMembers : new int[counts[i]];
                if (Members[i].Length > 1)
                    joined.Add(Members[i]);
            }

            for (int i = 0; i < groups.Length; i++)
            {
                int group = groups[i];
                Members[group][Members[group].Length - counts[group]--] = i;
            }
            Joined = joined.ToArray();
        }
        static readonly int[] EmptyMembers = new int[0];

        public static WeldMap Build(Surface surface, Func<int, int, bool> compatible = null)
        {
            int n = surface.Positions.Length;
            float eps = Math.Max(1e-7f, Math.Min(2e-4f, surface.Diagonal * 1e-5f));
            var counts = new Dictionary<long, int>(EdgeKeyComparer.Instance);
            var edges = new Dictionary<long, Edge>(EdgeKeyComparer.Instance);
            var p = surface.Positions;
            for (int f = 0; f < surface.Triangles.Length; f += 3)
                for (int j = 0; j < 3; j++)
                {
                    int a = surface.Triangles[f + j], b = surface.Triangles[f + (j + 1) % 3];
                    long key = Key(a, b);
                    int count;
                    counts.TryGetValue(key, out count);
                    counts[key] = count + 1;
                    edges[key] = new Edge
                    {
                        A = a,
                        B = b,
                        Third = surface.Triangles[f + (j + 2) % 3]
                    };
                }

            var boundary = new List<Edge>();
            foreach (var pair in edges)
                if (counts[pair.Key] == 1)
                    boundary.Add(pair.Value);
            var starts = new V3[boundary.Count];
            for (int i = 0; i < starts.Length; i++)
                starts[i] = p[boundary[i].A];
            var index = new PointIndex(starts, eps);
            var candidates = new List<int>();
            var matches = new int[boundary.Count];
            int rejected = 0;
            var reasons = new Dictionary<int, string>();
            Action<Edge, string> reject = (edge, reason) =>
            {
                reasons[edge.A] = reason;
                reasons[edge.B] = reason;
            };
            for (int i = 0; i < matches.Length; i++)
            {
                matches[i] = -1;
                int count = 0;
                Edge a = boundary[i];
                index.Query(p[a.B], eps, candidates);
                foreach (int j in candidates)
                {
                    Edge b = boundary[j];
                    if (i == j || a.A == b.B || a.B == b.A || (p[a.A] - p[b.B]).LengthSquared > eps * eps)
                        continue;
                    count++;
                    matches[i] = j;
                }

                if (count != 1)
                {
                    if (count > 1)
                    {
                        rejected++;
                        reject(a, "多义配对 / 重叠壳层");
                    }

                    matches[i] = -1;
                }
            }

            int[] groups = new int[n];
            for (int i = 0; i < n; i++)
                groups[i] = i;
            Func<int, int> root = v =>
            {
                while (groups[v] != v)
                    v = groups[v];
                return v;
            };
            Action<int, int> join = (a, b) =>
            {
                a = root(a);
                b = root(b);
                groups[Math.Max(a, b)] = Math.Min(a, b);
            };
            for (int i = 0; i < matches.Length; i++)
            {
                int j = matches[i];
                if (j <= i || matches[j] != i)
                    continue;
                Edge a = boundary[i], b = boundary[j];
                var axis = (p[a.B] - p[a.A]).Normalized;
                var sideA = p[a.Third] - p[a.A];
                sideA -= axis * V3.Dot(axis, sideA);
                var sideB = p[b.Third] - p[a.A];
                sideB -= axis * V3.Dot(axis, sideB);
                if (axis.LengthSquared < .5f || sideA.LengthSquared <= eps * eps || sideB.LengthSquared <= eps * eps || V3.Dot(sideA.Normalized, sideB.Normalized) > .9999f)
                {
                    rejected++;
                    reject(a, "重叠薄壳或退化边界面");
                    reject(b, "重叠薄壳或退化边界面");
                    continue;
                }

                if (compatible != null && (!compatible(a.A, b.B) || !compatible(a.B, b.A)))
                {
                    rejected++;
                    reject(a, "骨骼或形态位置不相容");
                    reject(b, "骨骼或形态位置不相容");
                    continue;
                }

                join(a.A, b.B);
                join(a.B, b.A);
            }

            for (int i = 0; i < n; i++)
                groups[i] = root(i);
            var result = new WeldMap(groups, eps)
            {
                RejectedEdges = rejected
            };
            foreach (var pair in reasons)
                result.Rejected.Add(pair.Key, pair.Value);
            return result;
        }

        public int Count
        {
            get
            {
                return Joined.Length;
            }
        }

        public void Average(V3[] values, ICollection<int> excluded = null)
        {
            if (values.Length != Groups.Length)
                throw new ArgumentException("Weld topology mismatch");
            foreach (var members in Joined)
            {
                if (excluded != null && excluded.Contains(Groups[members[0]]))
                    continue;
                V3 sum = V3.Zero;
                foreach (int i in members)
                    sum += values[i];
                sum *= 1f / members.Length;
                foreach (int i in members)
                    values[i] = sum;
            }
        }

        public void Close(HashSet<int> vertices)
        {
            var copy = new int[vertices.Count];
            vertices.CopyTo(copy);
            foreach (int i in copy)
                if (i >= 0 && i < Groups.Length)
                    foreach (int v in Members[Groups[i]])
                        vertices.Add(v);
        }

        public WeldMap Expand(Subdivision plan)
        {
            var groups = new int[plan.ParentA.Length];
            Array.Copy(Groups, groups, Groups.Length);
            var edges = new Dictionary<long, int>(EdgeKeyComparer.Instance);
            var weighted = plan.WeightA != null ? new Dictionary<Subdivision.WeldRecipeKey, int>() : null;
            for (int i = plan.OriginalCount; i < groups.Length; i++)
            {
                int root;
                if (weighted != null)
                {
                    var key = new Subdivision.WeldRecipeKey(plan, Groups, i);
                    if (!weighted.TryGetValue(key, out root)) weighted[key] = root = i;
                }
                else
                {
                    long key = Key(Groups[plan.ParentA[i]], Groups[plan.ParentB[i]]);
                    if (!edges.TryGetValue(key, out root)) edges[key] = root = i;
                }
                groups[i] = root;
            }

            var result = new WeldMap(groups, Tolerance)
            {
                RejectedEdges = RejectedEdges
            };
            foreach (var pair in Rejected)
                result.Rejected[pair.Key] = pair.Value;
            for (int i = plan.OriginalCount; i < groups.Length; i++)
            {
                string reason;
                if (Rejected.TryGetValue(plan.ParentA[i], out reason) || Rejected.TryGetValue(plan.ParentB[i], out reason)
                    || plan.WeightA != null && plan.WeightC[i] > 0 && Rejected.TryGetValue(plan.ParentC[i], out reason))
                    result.Rejected[i] = "继承未连接边：" + reason;
            }

            return result;
        }
    }

    public sealed class PointIndex
    {
        struct Cell : IEquatable<Cell>
        {
            public int X, Y, Z;
            public bool Equals(Cell v)
            {
                return X == v.X && Y == v.Y && Z == v.Z;
            }

            public override bool Equals(object o)
            {
                return o is Cell && Equals((Cell)o);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return X * 73856093 ^ Y * 19349663 ^ Z * 83492791;
                }
            }
        }

        readonly Dictionary<Cell, List<int>> cells = new Dictionary<Cell, List<int>>();
        readonly List<List<int>> storage = new List<List<int>>();
        readonly V3[] positions;
        readonly float size;
        Cell Key(V3 p)
        {
            return new Cell
            {
                X = (int)Math.Floor(p.X / size),
                Y = (int)Math.Floor(p.Y / size),
                Z = (int)Math.Floor(p.Z / size)
            };
        }

        public PointIndex(V3[] points, float cellSize)
        {
            positions = points;
            size = Math.Max(cellSize, 1e-7f);
            Refit();
        }

        public void Refit()
        {
            cells.Clear();
            foreach (var list in storage)
                list.Clear();
            int used = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                var key = Key(positions[i]);
                List<int> list;
                if (!cells.TryGetValue(key, out list))
                {
                    if (used == storage.Count)
                        storage.Add(new List<int>());
                    cells[key] = list = storage[used++];
                }

                list.Add(i);
            }
        }

        public void Query(V3 center, float radius, List<int> result)
        {
            result.Clear();
            var lo = Key(center - new V3(radius, radius, radius));
            var hi = Key(center + new V3(radius, radius, radius));
            float r2 = radius * radius;
            // Huge brushes iterate occupied cells rather than an unbounded empty lattice.
            if ((double)(hi.X - lo.X + 1) * (hi.Y - lo.Y + 1) * (hi.Z - lo.Z + 1) > cells.Count * 4.0)
            {
                foreach (var cell in cells.Values)
                    foreach (int i in cell)
                        if ((positions[i] - center).LengthSquared <= r2)
                            result.Add(i);
                return;
            }

            for (int x = lo.X; x <= hi.X; x++)
                for (int y = lo.Y; y <= hi.Y; y++)
                    for (int z = lo.Z; z <= hi.Z; z++)
                    {
                        List<int> cell;
                        if (cells.TryGetValue(new Cell { X = x, Y = y, Z = z }, out cell))
                            foreach (int i in cell)
                                if ((positions[i] - center).LengthSquared <= r2)
                                    result.Add(i);
                    }
        }
    }

    public static class BrushFootprint
    {
        public static float Weight(V3 point, V3 center, V3 normal, float radius, float depth, float falloff, bool sphere)
        {
            if (!(radius > 0) || !(depth > 0))
                return 0;
            V3 d = point - center;
            float along = V3.Dot(d, normal);
            if (!sphere && Math.Abs(along) > depth)
                return 0;
            float distance = sphere ? d.LengthSquared : Math.Max(0, d.LengthSquared - along * along);
            if (distance >= radius * radius)
                return 0;
            return (float)Math.Pow(1 - Math.Sqrt(distance) / radius, falloff);
        }
    }

    public sealed class SelectionMask
    {
        public bool Faces;
        public readonly HashSet<int> Indices = new HashSet<int>();
        public SelectionMask Copy()
        {
            var v = new SelectionMask
            {
                Faces = Faces
            };
            v.Indices.UnionWith(Indices);
            return v;
        }

        public HashSet<int> Vertices(int[] triangles)
        {
            var result = new HashSet<int>();
            foreach (int i in Indices)
                if (!Faces)
                    result.Add(i);
                else if (i >= 0 && i * 3 + 2 < triangles.Length)
                    for (int j = 0; j < 3; j++)
                        result.Add(triangles[i * 3 + j]);
            return result;
        }

        public int[] FaceIndices(int[] triangles)
        {
            var result = new List<int>();
            if (Faces)
                result.AddRange(Indices);
            else
                for (int f = 0; f < triangles.Length / 3; f++)
                    if (Indices.Contains(triangles[f * 3]) && Indices.Contains(triangles[f * 3 + 1]) && Indices.Contains(triangles[f * 3 + 2]))
                        result.Add(f);
            result.Sort();
            return result.ToArray();
        }

        public SelectionMask Map(Subdivision plan)
        {
            var result = new SelectionMask
            {
                Faces = Faces
            };
            if (Faces)
            {
                for (int f = 0; f < plan.FaceParents.Length; f++)
                    if (Indices.Contains(plan.FaceParents[f]))
                        result.Indices.Add(f);
            }
            else
            {
                Func<int, bool> selected = Indices.Contains;
                for (int i = 0; i < plan.ParentA.Length; i++)
                    if (plan.AllParents(i, selected))
                        result.Indices.Add(i);
            }
            return result;
        }
    }
}
