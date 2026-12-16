using System.Collections.Generic;

namespace FleshSqueeze.Geometry
{
    // Packed endpoint IDs need more mixing than Int64's high/low XOR on regular grids.
    internal sealed class EdgeKeyComparer : IEqualityComparer<long>
    {
        public static readonly EdgeKeyComparer Instance = new EdgeKeyComparer();
        public bool Equals(long a, long b) => a == b;
        public int GetHashCode(long value)
        {
            unchecked
            {
                ulong h = (ulong)value + 0x9e3779b97f4a7c15UL;
                h = (h ^ (h >> 30)) * 0xbf58476d1ce4e5b9UL;
                h = (h ^ (h >> 27)) * 0x94d049bb133111ebUL;
                return (int)(h ^ (h >> 31));
            }
        }
    }
}
