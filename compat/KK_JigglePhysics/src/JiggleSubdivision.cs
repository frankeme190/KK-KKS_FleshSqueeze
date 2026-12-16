using System;
using System.Collections.Generic;

namespace KksJigglePhysics
{
    internal static class JiggleSubdivision
    {
        public static int[][] SubdivideOneLevel(int[][] submeshes, Func<int, int, int> createMidpoint)
        {
            if (submeshes == null)
                return new int[0][];
            Dictionary<EdgeKey, int> edgeMidpoints = new Dictionary<EdgeKey, int>();
            int[][] result = new int[submeshes.Length][];
            for (int submesh = 0; submesh < submeshes.Length; submesh++)
            {
                int[] triangles = submeshes[submesh] ?? new int[0];
                int[] output = new int[triangles.Length * 4];
                int outputIndex = 0;
                for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
                {
                    int a = triangles[triangle];
                    int b = triangles[triangle + 1];
                    int c = triangles[triangle + 2];
                    int ab = GetMidpoint(a, b, edgeMidpoints, createMidpoint);
                    int bc = GetMidpoint(b, c, edgeMidpoints, createMidpoint);
                    int ca = GetMidpoint(c, a, edgeMidpoints, createMidpoint);
                    output[outputIndex++] = a; output[outputIndex++] = ab; output[outputIndex++] = ca;
                    output[outputIndex++] = ab; output[outputIndex++] = b; output[outputIndex++] = bc;
                    output[outputIndex++] = ca; output[outputIndex++] = bc; output[outputIndex++] = c;
                    output[outputIndex++] = ab; output[outputIndex++] = bc; output[outputIndex++] = ca;
                }
                result[submesh] = output;
            }
            return result;
        }

        private static int GetMidpoint(int a, int b, Dictionary<EdgeKey, int> cache, Func<int, int, int> create)
        {
            EdgeKey key = new EdgeKey(a, b);
            int midpoint;
            if (!cache.TryGetValue(key, out midpoint))
            {
                midpoint = create(a, b);
                cache[key] = midpoint;
            }
            return midpoint;
        }

        private struct EdgeKey : IEquatable<EdgeKey>
        {
            private readonly int _a;
            private readonly int _b;
            public EdgeKey(int a, int b) { _a = Math.Min(a, b); _b = Math.Max(a, b); }
            public bool Equals(EdgeKey other) { return _a == other._a && _b == other._b; }
            public override bool Equals(object value) { return value is EdgeKey && Equals((EdgeKey)value); }
            public override int GetHashCode() { unchecked { return (_a * 397) ^ _b; } }
        }
    }
}
