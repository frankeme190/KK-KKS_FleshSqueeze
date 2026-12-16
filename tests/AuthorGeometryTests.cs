using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class AuthorGeometryTests
{
    public static void Run(Action<bool, string> check)
    {
        var timing = new SampleWindow();
        for (int i = 1; i <= 100; i++)
            timing.Add(i);
        check(timing.Report().Contains("95.000") && timing.Report().Contains("99.000"), "performance percentiles");
        for (int i = 0; i < 1000; i++)
            timing.Add(1);
        check(timing.Count == 600 && timing.Report().Contains("均值 1.000"), "performance fixed-size window");
        var p = new[]
        {
            new V3(0, 0, 0),
            new V3(1, 0, 0),
            new V3(0, 1, 0),
            new V3(1, 0, 0),
            new V3(1, 1, 0),
            new V3(0, 1, 0)
        };
        var surface = new Surface(p, new[] { 0, 1, 2, 3, 4, 5 });
        var weld = WeldMap.Build(surface);
        var shells = new[]
        {
            p[0],
            p[1],
            p[2],
            p[0],
            p[1],
            p[2]
        };
        var rejectedShell = WeldMap.Build(new Surface(shells, new[] { 0, 1, 2, 3, 5, 4 }));
        check(rejectedShell.Count == 0 && rejectedShell.Rejected.Count > 0, "oppositely wound overlapping shells are not welded");
        check(weld.Count == 2 && weld.Groups[1] == weld.Groups[3] && weld.Groups[2] == weld.Groups[5], "paired UV boundary edges weld");
        var delta = new[]
        {
            V3.Zero,
            new V3(0, 0, 2),
            new V3(1, 0, 0),
            new V3(0, 0, 4),
            V3.Zero,
            new V3(3, 0, 0)
        };
        weld.Average(delta);
        check(delta[1].Z == 3 && delta[3].Z == 3 && delta[2].X == 2 && delta[5].X == 2, "old mismatched seam deltas average");
        check(p[1].Z == 0 && p[3].Z == 0, "weld never snaps baseline input");
        var incompatible = WeldMap.Build(surface, (a, b) => false);
        check(incompatible.Count == 0 && incompatible.RejectedEdges > 0, "incompatible seam rejected");
        var duplicate = new Surface(p.Take(3).Concat(p.Take(3)).ToArray(), new[] { 0, 1, 2, 3, 4, 5 });
        check(WeldMap.Build(duplicate).Count == 0, "coincident same-winding shells not welded");
        var ambiguous = new Surface(p.Concat(p.Skip(3)).ToArray(), new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        check(WeldMap.Build(ambiguous).Count == 0, "multiple seam candidates not guessed");
        var shifted = (V3[])p.Clone();
        shifted[3].X += weld.Tolerance * .25f;
        shifted[5].X += weld.Tolerance * .25f;
        check(WeldMap.Build(new Surface(shifted, surface.Triangles)).Count == 2, "adjacent spatial cells match within tolerance");
        surface.SeamGroups = weld.Groups;
        var faceMask = new SelectionMask
        {
            Faces = true
        };
        faceMask.Indices.Add(0);
        var vertexMask = new SelectionMask();
        vertexMask.Indices.UnionWith(new[] { 0, 1, 2 });
        for (int level = 1; level <= 3; level++)
        {
            int oldFaces = surface.Triangles.Length / 3;
            var split = Subdivision.Build(surface, faceMask.FaceIndices(surface.Triangles));
            faceMask = faceMask.Map(split);
            vertexMask = vertexMask.Map(split);
            check(faceMask.Indices.Count == (int)Math.Pow(4, level), "selected children at level " + level);
            check(split.FaceParents.Length > oldFaces, "subdivision increases actual topology");
            check(faceMask.Indices.All(f => split.FaceParents[f] < oldFaces), "valid child face lineage");
            surface = new Surface(split.Expand(surface.Positions), split.Triangles);
            surface.SeamGroups = WeldMap.Build(surface).Groups;
            foreach (var g in WeldMap.Build(surface).Joined)
                check(g.All(i => (surface.Positions[i] - surface.Positions[g[0]]).Length < 1e-7f), "midpoint seams coincide");
            check(vertexMask.Indices.All(i => i < surface.Positions.Length), "selected vertex lineage in range");
        }

        check(vertexMask.Indices.Count > 3, "selected midpoint vertices inherited");
        var normal = new V3(0, 0, 1);
        check(Math.Abs(BrushFootprint.Weight(new V3(.5f, 0, .9f), V3.Zero, normal, 1, 1, 1, false) - .5f) < 1e-6f, "normal disk uses tangent distance");
        check(BrushFootprint.Weight(new V3(.5f, 0, 1.1f), V3.Zero, normal, 1, 1, 1, false) == 0, "normal depth clips rear layer");
        check(BrushFootprint.Weight(new V3(.5f, 0, .9f), V3.Zero, normal, 1, 1, 1, true) == 0, "sphere remains distinct");
        var points = Enumerable.Range(0, 1000).Select(i => new V3(i % 10, (i / 10) % 10, i / 100)).ToArray();
        var index = new PointIndex(points, .5f);
        var mutable = Enumerable.Range(0, 64).Select(i => new V3(i % 8 * .25f, i / 8 * .25f, 0)).ToArray();
        var refittable = new PointIndex(mutable, .2f);
        var reusedResult = new System.Collections.Generic.List<int>();
        var freshResult = new System.Collections.Generic.List<int>();
        for (int frame = 0; frame < 24; frame++)
        {
            for (int i = 0; i < mutable.Length; i++)
                mutable[i] = new V3((i % 8 - 4) * .25f + frame * 2, (i / 8 - 4) * .25f, (float)Math.Sin(i + frame) * .1f);
            refittable.Refit();
            var fresh = new PointIndex(mutable, .2f);
            var center = new V3(frame * 2, 0, 0);
            refittable.Query(center, frame % 2 == 0 ? .3f : 20, reusedResult);
            fresh.Query(center, frame % 2 == 0 ? .3f : 20, freshResult);
            check(new System.Collections.Generic.HashSet<int>(reusedResult).SetEquals(freshResult), "spatial refit matches fresh index after translation and cell crossings " + frame);
        }

        var found = new List<int>();
        foreach (float radius in new[]
        {
            .1f,
            1.1f,
            5f,
            100f
        }

        )
        {
            var center = new V3(2.5f, 3.2f, 1.5f);
            index.Query(center, radius, found);
            check(found.OrderBy(i => i).SequenceEqual(Enumerable.Range(0, points.Length).Where(i => (points[i] - center).LengthSquared <= radius * radius)), "candidate index equals brute force " + radius);
        }

        var legacy = new DocumentState
        {
            Schema = 1
        };
        var migrated = DocumentCodec.Decode(DocumentCodec.Encode(legacy));
        check(migrated.Schema == 3 && migrated.Recoveries.Count == 1, "schema 1 migration preserves original payload");
        check(DocumentCodec.Clone(migrated).Recoveries.Count == 1, "migration is idempotent");
    }
}
