using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    // Positive vertices participate fully; zero vertices are outside. Reconstruct
    // their boundary at edge midpoints, then project the actual source intersections.
    // This is query geometry only; the source renderer and its topology stay owned by the host.
    public struct ProjectionRegion
    {
        public V3 A, B, C, D;
        public int Count;
        public V3 Point(int i)
        {
            return i == 0 ? A : i == 1 ? B : i == 2 ? C : D;
        }

        void Add(V3 p)
        {
            if (Count > 0 && (Point(Count - 1) - p).LengthSquared == 0)
                return;
            if (Count == 0)
                A = p;
            else if (Count == 1)
                B = p;
            else if (Count == 2)
                C = p;
            else
                D = p;
            Count++;
        }

        void Edge(V3 from, V3 to, bool insideBefore, bool insideAfter)
        {
            if (insideBefore != insideAfter)
                Add((from + to) * .5f);
            if (insideAfter)
                Add(to);
        }

        public static ProjectionRegion Clip(V3 a, V3 b, V3 c, float wa, float wb, float wc)
        {
            var region = new ProjectionRegion();
            bool ia = wa > 0, ib = wb > 0, ic = wc > 0;
            if (ia && ib && ic)
                return new ProjectionRegion
                {
                    A = a,
                    B = b,
                    C = c,
                    Count = 3
                };
            region.Edge(c, a, ic, ia);
            region.Edge(a, b, ia, ib);
            region.Edge(b, c, ib, ic);
            if (region.Count > 1 && (region.Point(region.Count - 1) - region.A).LengthSquared == 0)
                region.Count--;
            if (region.Count < 3)
                region.Count = 0;
            return region;
        }
    }
}
