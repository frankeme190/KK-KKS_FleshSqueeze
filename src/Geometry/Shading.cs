using System;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public static class Shading
    {
        // Shortest-arc transport keeps the authored normal/tangent frame instead of
        // adding a difference of unit normals. Degenerate faces retain the input.
        public static V3 Rotate(V3 value, V3 from, V3 to)
        {
            if (from.LengthSquared < 1e-20f || to.LengthSquared < 1e-20f)
                return value;
            from = from.Normalized;
            to = to.Normalized;
            float dot = Numbers.Clamp(V3.Dot(from, to), -1, 1);
            if (dot > .999999f)
                return value;
            if (dot < -.99999f)
            {
                var axis = V3.Cross(from, Math.Abs(from.X) < .9f ? new V3(1, 0, 0) : new V3(0, 1, 0)).Normalized;
                return axis * (2 * V3.Dot(axis, value)) - value;
            }

            var cross = V3.Cross(from, to);
            return value + V3.Cross(cross, value) + V3.Cross(cross, V3.Cross(cross, value)) / (1 + dot);
        }

        public static V3 Corner(V3 a, V3 b, V3 c)
        {
            var u = b - a;
            var v = c - a;
            var cross = V3.Cross(u, v);
            float length = cross.Length;
            return length > 1e-20f ? cross * ((float)Math.Atan2(length, V3.Dot(u, v)) / length) : V3.Zero;
        }
    }
}
