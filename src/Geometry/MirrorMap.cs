using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public static class MirrorMap
    {
        struct Cell : IEquatable<Cell>
        {
            public long X, Y, Z;
            public bool Equals(Cell c)
            {
                return X == c.X && Y == c.Y && Z == c.Z;
            }

            public override bool Equals(object o)
            {
                return o is Cell && Equals((Cell)o);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return X.GetHashCode() * 73856093 ^ Y.GetHashCode() * 19349663 ^ Z.GetHashCode() * 83492791;
                }
            }
        }

        static Cell Key(V3 p, float size)
        {
            return new Cell
            {
                X = (long)Math.Floor(p.X / size),
                Y = (long)Math.Floor(p.Y / size),
                Z = (long)Math.Floor(p.Z / size)
            };
        }

        public static int[][] Build(V3[] positions, V3[] normals, float tolerance, out float confidence)
        {
            var grid = new Dictionary<Cell, List<int>>();
            for (int i = 0; i < positions.Length; i++)
            {
                var cell = Key(positions[i], tolerance);
                List<int> list;
                if (!grid.TryGetValue(cell, out list))
                {
                    list = new List<int>();
                    grid.Add(cell, list);
                }

                list.Add(i);
            }

            var output = new int[positions.Length][];
            int found = 0;
            for (int i = 0; i < output.Length; i++)
            {
                var p = positions[i];
                p.X = -p.X;
                var normal = normals[i];
                normal.X = -normal.X;
                var cell = Key(p, tolerance);
                var matches = new List<int>();
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                        {
                            List<int> list;
                            if (!grid.TryGetValue(new Cell { X = cell.X + x, Y = cell.Y + y, Z = cell.Z + z }, out list))
                                continue;
                            foreach (int index in list)
                                if ((positions[index] - p).LengthSquared <= tolerance * tolerance && V3.Dot(normals[index], normal) > .5f)
                                    matches.Add(index);
                        }

                matches.Sort();
                output[i] = matches.ToArray();
                if (matches.Count > 0)
                    found++;
            }

            confidence = output.Length == 0 ? 0 : (float)found / output.Length;
            return output;
        }
    }
}
