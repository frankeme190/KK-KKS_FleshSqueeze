using System;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct BvhNodeData
    {
        public V3 Min;
        public int Start;
        public V3 Max;
        public int Count;
        public int Left, Right, Depth, Padding;
    }

    public sealed class BvhLayout
    {
        public BvhNodeData[] Nodes;
        public int[] Faces;
        public int MaxDepth;
    }

    public sealed class Bvh
    {
        struct Node
        {
            public V3 Min, Max;
            public int Start, Count, Left, Right;
        }

        Surface surface;
        int[] faces;
        [ThreadStatic]
        static int[] threadStack;
        Node[] nodes;
        int count;
        V3[] centers, faceMin, faceMax;
        readonly System.Collections.Generic.IComparer<int>[] comparers = new System.Collections.Generic.IComparer<int>[3];
        public Bvh(Surface value)
        {
            Rebuild(value);
        }

        Bvh()
        {
        }

        public Bvh CloneFor(Surface value)
        {
            if (value.Triangles.Length != surface.Triangles.Length || value.Positions.Length != surface.Positions.Length)
                throw new ArgumentException("BVH clone topology mismatch");
            return new Bvh
            {
                surface = value,
                faces = (int[])faces.Clone(),
                nodes = (Node[])nodes.Clone(),
                count = count,
                centers = (V3[])centers.Clone(),
                faceMin = (V3[])faceMin.Clone(),
                faceMax = (V3[])faceMax.Clone()
            };
        }

        public void Rebuild(Surface value)
        {
            surface = value;
            faces = new int[value.Triangles.Length / 3];
            centers = new V3[faces.Length];
            faceMin = new V3[faces.Length];
            faceMax = new V3[faces.Length];
            UpdateFaces(true);
            for (int axis = 0; axis < 3; axis++)
                if (comparers[axis] == null)
                {
                    int coordinate = axis;
                    comparers[axis] = new ComparisonComparer<int>((a, b) =>
                    {
                        int c = centers[a].Axis(coordinate).CompareTo(centers[b].Axis(coordinate));
                        return c == 0 ? a.CompareTo(b) : c;
                    });
                }

            for (int i = 0; i < faces.Length; i++)
                faces[i] = i;
            nodes = new Node[Math.Max(1, faces.Length * 2)];
            count = 0;
            if (faces.Length > 0)
                Build(0, faces.Length);
        }

        void UpdateFaces(bool centroid)
        {
            var t = surface.Triangles;
            var p = surface.Positions;
            for (int face = 0; face < faceMin.Length; face++)
            {
                int k = face * 3;
                var a = p[t[k]];
                var b = p[t[k + 1]];
                var c = p[t[k + 2]];
                if (centroid)
                    centers[face] = (a + b + c) / 3;
                faceMin[face] = new V3(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Min(a.Z, Math.Min(b.Z, c.Z)));
                faceMax[face] = new V3(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), Math.Max(a.Z, Math.Max(b.Z, c.Z)));
            }
        }

        int Build(int start, int length)
        {
            int id = count++;
            Node n = new Node
            {
                Start = start,
                Count = length,
                Left = -1,
                Right = -1
            };
            Bounds(ref n);
            nodes[id] = n;
            if (length > 8)
            {
                V3 span = n.Max - n.Min;
                int axis = span.X >= span.Y && span.X >= span.Z ? 0 : span.Y >= span.Z ? 1 : 2;
                Array.Sort(faces, start, length, comparers[axis]);
                int half = length / 2;
                n.Left = Build(start, half);
                n.Right = Build(start + half, length - half);
                n.Count = 0;
                nodes[id] = n;
            }

            return id;
        }

        void Bounds(ref Node n)
        {
            float lx = float.PositiveInfinity, ly = lx, lz = lx, hx = float.NegativeInfinity, hy = hx, hz = hx;
            for (int i = n.Start; i < n.Start + n.Count; i++)
            {
                var p = faceMin[faces[i]];
                if (p.X < lx)
                    lx = p.X;
                if (p.Y < ly)
                    ly = p.Y;
                if (p.Z < lz)
                    lz = p.Z;
                p = faceMax[faces[i]];
                if (p.X > hx)
                    hx = p.X;
                if (p.Y > hy)
                    hy = p.Y;
                if (p.Z > hz)
                    hz = p.Z;
            }

            n.Min = new V3(lx, ly, lz);
            n.Max = new V3(hx, hy, hz);
        }

        public void Refit()
        {
            UpdateFaces(false);
            for (int i = count - 1; i >= 0; i--)
            {
                Node n = nodes[i];
                if (n.Count > 0)
                    Bounds(ref n);
                else
                {
                    var a = nodes[n.Left].Min;
                    var b = nodes[n.Right].Min;
                    n.Min = new V3(a.X < b.X ? a.X : b.X, a.Y < b.Y ? a.Y : b.Y, a.Z < b.Z ? a.Z : b.Z);
                    a = nodes[n.Left].Max;
                    b = nodes[n.Right].Max;
                    n.Max = new V3(a.X > b.X ? a.X : b.X, a.Y > b.Y ? a.Y : b.Y, a.Z > b.Z ? a.Z : b.Z);
                }

                nodes[i] = n;
            }
        }

        public BvhLayout Export()
        {
            var result = new BvhLayout
            {
                Nodes = new BvhNodeData[count],
                Faces = (int[])faces.Clone()
            };
            if (count > 0)
                ExportNode(0, 0, result);
            return result;
        }

        int ExportNode(int index, int depth, BvhLayout layout)
        {
            var n = nodes[index];
            int escape = index + 1;
            layout.MaxDepth = Math.Max(layout.MaxDepth, depth);
            if (n.Count == 0)
            {
                ExportNode(n.Left, depth + 1, layout);
                escape = ExportNode(n.Right, depth + 1, layout);
            }

            layout.Nodes[index] = new BvhNodeData
            {
                Min = n.Min,
                Max = n.Max,
                Start = n.Start,
                Count = n.Count,
                Left = n.Left,
                Right = n.Right,
                Depth = depth,
                Padding = escape
            };
            return escape;
        }

        static float Distance(V3 p, Node n)
        {
            float x = p.X < n.Min.X ? n.Min.X - p.X : p.X > n.Max.X ? p.X - n.Max.X : 0;
            float y = p.Y < n.Min.Y ? n.Min.Y - p.Y : p.Y > n.Max.Y ? p.Y - n.Max.Y : 0;
            float z = p.Z < n.Min.Z ? n.Min.Z - p.Z : p.Z > n.Max.Z ? p.Z - n.Max.Z : 0;
            return x * x + y * y + z * z;
        }

        public SurfaceHit Nearest(V3 point, float maxDistance = float.PositiveInfinity, int seed = -1)
        {
            var best = new SurfaceHit
            {
                Face = -1,
                DistanceSquared = maxDistance * maxDistance
            };
            if (count == 0)
                return best;
            if (seed >= 0 && seed < surface.Triangles.Length / 3)
            {
                int k = seed * 3;
                V3 bary;
                var t = surface.Triangles;
                var p = surface.Positions;
                var closest = TriangleMath.Closest(point, p[t[k]], p[t[k + 1]], p[t[k + 2]], out bary);
                float d = (point - closest).LengthSquared;
                if (d <= best.DistanceSquared)
                    best = new SurfaceHit
                    {
                        Face = seed,
                        Position = closest,
                        Barycentric = bary,
                        DistanceSquared = d
                    };
            }

            int[] stack = threadStack ?? (threadStack = new int[128]);
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                Node n = nodes[stack[--top]];
                if (Distance(point, n) > best.DistanceSquared)
                    continue;
                if (n.Count == 0)
                {
                    float a = Distance(point, nodes[n.Left]), b = Distance(point, nodes[n.Right]);
                    if (a < b)
                    {
                        stack[top++] = n.Right;
                        stack[top++] = n.Left;
                    }
                    else
                    {
                        stack[top++] = n.Left;
                        stack[top++] = n.Right;
                    }

                    continue;
                }

                for (int i = n.Start; i < n.Start + n.Count; i++)
                {
                    int face = faces[i], k = face * 3;
                    var t = surface.Triangles;
                    var p = surface.Positions;
                    V3 bary;
                    V3 closest = TriangleMath.Closest(point, p[t[k]], p[t[k + 1]], p[t[k + 2]], out bary);
                    float d = (point - closest).LengthSquared;
                    if (d < best.DistanceSquared || (d == best.DistanceSquared && (best.Face < 0 || face < best.Face)))
                        best = new SurfaceHit
                        {
                            Face = face,
                            Position = closest,
                            Barycentric = bary,
                            DistanceSquared = d
                        };
                }
            }

            return best;
        }

        static bool RayBox(V3 origin, V3 direction, Node n, float max)
        {
            float lo = 0, hi = max;
            for (int i = 0; i < 3; i++)
            {
                float d = direction.Axis(i), o = origin.Axis(i);
                if (Math.Abs(d) < 1e-12f)
                {
                    if (o < n.Min.Axis(i) || o > n.Max.Axis(i))
                        return false;
                    continue;
                }

                float a = (n.Min.Axis(i) - o) / d, b = (n.Max.Axis(i) - o) / d;
                if (a > b)
                {
                    float c = a;
                    a = b;
                    b = c;
                }

                lo = Math.Max(lo, a);
                hi = Math.Min(hi, b);
                if (lo > hi)
                    return false;
            }

            return true;
        }

        public SurfaceHit Ray(V3 origin, V3 direction, bool backFaces = false)
        {
            var best = new SurfaceHit
            {
                Face = -1,
                DistanceSquared = float.PositiveInfinity
            };
            if (count == 0)
                return best;
            int[] stack = threadStack ?? (threadStack = new int[128]);
            int top = 0;
            stack[top++] = 0;
            float distance = float.PositiveInfinity;
            while (top > 0)
            {
                Node n = nodes[stack[--top]];
                if (!RayBox(origin, direction, n, distance))
                    continue;
                if (n.Count == 0)
                {
                    stack[top++] = n.Left;
                    stack[top++] = n.Right;
                    continue;
                }

                for (int i = n.Start; i < n.Start + n.Count; i++)
                {
                    int face = faces[i], k = face * 3;
                    var t = surface.Triangles;
                    var p = surface.Positions;
                    float d;
                    V3 bary;
                    if (TriangleMath.Ray(origin, direction, p[t[k]], p[t[k + 1]], p[t[k + 2]], out d, out bary, backFaces) && d < distance)
                    {
                        distance = d;
                        best = new SurfaceHit
                        {
                            Face = face,
                            Position = origin + direction * d,
                            Barycentric = bary,
                            DistanceSquared = d * d
                        };
                    }
                }
            }

            return best;
        }
    }
}
