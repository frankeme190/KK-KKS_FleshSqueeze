using System.Collections.Generic;
using System.Linq;

namespace FleshSqueeze.Core
{
    public static class ReferenceGeometry
    {
        // Only immutable reference arrays are shared. Values and backup weights remain independent.
        public static void Share(DocumentState state, ICollection<string> changed = null)
        {
            if (changed != null && changed.Count == 0)
                return;
            var known = new Dictionary<string, List<WeightField>>();
            var fields = changed == null ? state.Fields : state.Fields.OrderBy(f => changed.Contains(f.Id) ? 1 : 0).ToList();
            foreach (var field in fields)
            {
                if (string.IsNullOrEmpty(field.Signature))
                    continue;
                List<WeightField> candidates;
                if (!known.TryGetValue(field.Signature, out candidates))
                    known[field.Signature] = candidates = new List<WeightField>();
                var match = candidates.Find(f => Same(f.Reference, field.Reference) && Same(f.Normals, field.Normals) && Same(f.Triangles, field.Triangles) && Same(f.Regions, field.Regions));
                if (match == null)
                    candidates.Add(field);
                else if (changed == null || changed.Contains(field.Id))
                {
                    field.Reference = match.Reference;
                    field.Normals = match.Normals;
                    field.Triangles = match.Triangles;
                    field.Regions = match.Regions;
                }
            }
        }

        static bool Same<T>(T[] a, T[] b)
        {
            return ReferenceEquals(a, b) || a != null && b != null && a.SequenceEqual(b);
        }

        static bool Same(V3[] a, V3[] b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null || a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Z != b[i].Z)
                    return false;
            return true;
        }
    }
}
