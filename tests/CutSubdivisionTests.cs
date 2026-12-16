using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class CutSubdivisionTests
{
    static bool Fails(Action action)
    {
        try { action(); return false; }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
    }

    static void Geometry(Action<bool, string> check, Surface input, Subdivision plan)
    {
        var p = plan.Expand(input.Positions);
        double before = 0, after = 0;
        for (int i = 0; i < input.Triangles.Length; i += 3)
            before += V3.Cross(input.Positions[input.Triangles[i + 1]] - input.Positions[input.Triangles[i]], input.Positions[input.Triangles[i + 2]] - input.Positions[input.Triangles[i]]).Z;
        var used = new HashSet<int>();
        for (int i = 0; i < plan.Triangles.Length; i += 3)
        {
            int a = plan.Triangles[i], b = plan.Triangles[i + 1], c = plan.Triangles[i + 2];
            float area = V3.Cross(p[b] - p[a], p[c] - p[a]).Z;
            check(area > 1e-7f, "cut subdivision preserves winding and positive area");
            after += area; used.Add(a); used.Add(b); used.Add(c);
            // A conforming triangulation cannot skip another point on any of its edges.
            foreach (var edge in new[] { new[] { a, b }, new[] { b, c }, new[] { c, a } })
            {
                var d = p[edge[1]] - p[edge[0]];
                for (int v = 0; v < p.Length; v++)
                {
                    float t = V3.Dot(p[v] - p[edge[0]], d) / d.LengthSquared;
                    check(t <= 1e-5f || t >= 1 - 1e-5f || V3.Cross(p[v] - p[edge[0]], d).Length > 1e-6f,
                        "cut boundary has no skipped collinear vertex / T junction");
                }
            }
        }
        check(Math.Abs(before - after) < 2e-5, "cut triangulation preserves the complete input surface area");
        check(used.Count == p.Length, "every cut vertex is used by the render topology");
        for (int v = 0; v < input.Positions.Length; v++)
            check((p[v] - input.Positions[v]).Length == 0, "linear cuts retain original vertex positions and indices");
    }

    public static void Run(Action<bool, string> check)
    {
        var triangle = new Surface(new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0) }, new[] { 0, 1, 2 });
        for (int cuts = 1; cuts <= 3; cuts++)
        {
            int n = cuts + 1;
            var plan = Subdivision.BuildCuts(triangle, new[] { 0 }, cuts);
            check(plan.Triangles.Length == n * n * 3 && plan.ParentA.Length == (n + 1) * (n + 2) / 2,
                "cut count " + cuts + " means " + n * n + " children, not recursive subdivision");
            Geometry(check, triangle, plan);
            var field = new[] { .2f, .7f, .9f };
            var expanded = plan.Expand(field);
            float error;
            var collapsed = plan.Collapse(expanded, out error);
            check(error < 2e-6 && collapsed.Zip(field, (a, b) => Math.Abs(a - b)).Max() < 2e-6, "barycentric fields restore without loss when edits are representable");
            var mapped = new SelectionMask { Faces = true }; mapped.Indices.Add(0);
            check(mapped.Map(plan).Indices.Count == n * n, "all selected parent children inherit face selection");
            var vertices = new SelectionMask(); vertices.Indices.UnionWith(new[] { 0, 1 });
            var vertexSelection = vertices.Map(plan);
            check(vertexSelection.Indices.Count == n + 1, "vertex selection inherits only points whose contributing parents are selected");
            foreach (int v in vertexSelection.Indices)
                check(Math.Abs(plan.Expand(triangle.Positions)[v].Y) < 1e-7, "interior vertices do not inherit incomplete parent selection");
            if (cuts == 1)
            {
                var old = Subdivision.Build(triangle, new[] { 0 });
                check(plan.ParentA.SequenceEqual(old.ParentA) && plan.ParentB.SequenceEqual(old.ParentB)
                    && plan.Triangles.SequenceEqual(old.Triangles) && plan.FaceParents.SequenceEqual(old.FaceParents), "one cut preserves the exact legacy midpoint topology");
            }
            else
                for (int v = 0; v < plan.ParentA.Length; v++)
                    check(Math.Abs(plan.WeightA[v] + plan.WeightB[v] + plan.WeightC[v] - 1) < 1e-7,
                        "all cut attribute recipes have unit barycentric weight");
            var again = Subdivision.BuildCuts(triangle, new[] { 0, 0 }, cuts);
            check(again.Triangles.SequenceEqual(plan.Triangles) && again.ParentA.SequenceEqual(plan.ParentA), "duplicate selection is deterministic and does not multiply cuts");
        }
        // Every one/two/three-edge boundary mask and all cyclic rotations.
        for (int cuts = 1; cuts <= 3; cuts++) for (int mask = 1; mask < 8; mask++) for (int rotation = 0; rotation < 3; rotation++)
        {
            var positions = new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0), new V3(0, -1, 0), new V3(1, 1, 0), new V3(-1, 0, 0) };
            var triangles = new[] { rotation, (rotation + 1) % 3, (rotation + 2) % 3, 1, 0, 3, 2, 1, 4, 0, 2, 5 };
            var surface = new Surface(positions, triangles);
            int[] selected = Enumerable.Range(0, 3).Where(i => (mask & (1 << i)) != 0).Select(i => i + 1).ToArray();
            var plan = Subdivision.BuildCuts(surface, selected, cuts);
            int boundary = mask == 7 ? (cuts + 1) * (cuts + 1) : 1 + selected.Length * cuts;
            check(plan.FaceParents.Count(p => p == 0) == boundary, "partial boundary is repaired only along split edges");
            var selection = new SelectionMask { Faces = true }; selection.Indices.UnionWith(selected);
            check(selection.Map(plan).Indices.Count == selected.Length * (cuts + 1) * (cuts + 1), "boundary repair never expands the selected face set");
            Geometry(check, surface, plan);
        }
        Seams(check);
        Persistence(check);
        var oldHashes = new HashSet<int>(); var newHashes = new HashSet<int>();
        for (int a = 0; a < 65536; a++)
        {
            long edge = ((long)a << 32) | (uint)(a + 1);
            oldHashes.Add(edge.GetHashCode()); newHashes.Add(EdgeKeyComparer.Instance.GetHashCode(edge));
        }
        check(oldHashes.Count <= 20 && newHashes.Count > 65000, "packed consecutive edges no longer collapse into a handful of hash buckets");
        check(Fails(() => Subdivision.BuildCuts(triangle, new[] { 0 }, 0)) && Fails(() => Subdivision.BuildCuts(triangle, new[] { 0 }, 4)), "invalid cut counts reject before building");
        check(Fails(() => Subdivision.BuildCuts(triangle, new[] { 1 }, 2)) && Fails(() => Subdivision.BuildCuts(triangle, new int[0], 2)), "invalid or empty selection rejects cuts");
        using (var cancellation = new WorkCancellationSource())
        {
            cancellation.Cancel();
            check(Fails(() => Subdivision.BuildCuts(triangle, new[] { 0 }, 3, cancellation.Token)), "cancelled cut topology never completes");
        }
    }

    static void Seams(Action<bool, string> check)
    {
        var p = new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0), V3.Zero, new V3(1, 0, 0), new V3(1, -1, 0) };
        var surface = new Surface(p, new[] { 0, 1, 2, 4, 3, 5 }) { SeamGroups = new[] { 0, 1, 2, 0, 1, 5 } };
        for (int cuts = 1; cuts <= 3; cuts++)
        {
            var plan = Subdivision.BuildCuts(surface, new[] { 0 }, cuts);
            var output = plan.Expand(p);
            var weld = new WeldMap(surface.SeamGroups).Expand(plan);
            check(plan.FaceParents.Count(f => f == 1) == cuts + 1, "paired seam edge splits even on unselected side");
            var seamGroups = new HashSet<int>();
            for (int v = p.Length; v < output.Length; v++)
                if (output[v].Y == 0)
                {
                    check(weld.Members[weld.Groups[v]].Length == 2, "matching seam samples share edit/displacement identity");
                    foreach (int mate in weld.Members[weld.Groups[v]])
                        check((output[v] - output[mate]).Length < 1e-7, "seam interpolation is continuous across reversed edge orientation");
                    seamGroups.Add(weld.Groups[v]);
                }
            check(seamGroups.Count == cuts, "seam samples at different edge fractions are never welded together");
        }
    }

    static void Persistence(Action<bool, string> check)
    {
        var state = new DocumentState();
        var target = new TargetRecord { Mesh = new MeshLocator { Owner = "self", Path = "body" } };
        state.Targets.Add(target);
        for (int algorithm = 0; algorithm <= 3; algorithm++)
            target.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = algorithm, InputSignature = "old input", OutputSignature = "old output", Faces = new[] { 0 }, WeldGroups = algorithm >= 2 ? new[] { 0, 1, 2 } : null });
        for (int cuts = 1; cuts <= 3; cuts++)
            target.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 4, Cuts = cuts, InputSignature = "new input", OutputSignature = "new output", Faces = new[] { 0 }, WeldGroups = new[] { 0, 1, 2 } });
        var bytes = DocumentCodec.Encode(state);
        var copy = DocumentCodec.Decode(bytes);
        check(copy.Targets[0].Operations.Take(4).All(o => o.Cuts == 0), "old operation records keep recursive replay semantics");
        check(copy.Targets[0].Operations.Skip(4).Select(o => o.Cuts).SequenceEqual(new[] { 1, 2, 3 }), "cut counts survive common KK/KKS payload roundtrip");
        check(DocumentCodec.Encode(copy).SequenceEqual(bytes), "old and new operations have deterministic payload roundtrip");
        var clone = DocumentCodec.Clone(copy);
        check(clone.Targets[0].Operations.Last().Cuts == 3, "fast document copy retains cut metadata");
        clone.Targets[0].Operations.Last().Cuts = 0;
        check(Fails(() => clone.Validate()), "new cut record with missing count cannot replay silently");
        clone.Targets[0].Operations.Last().Cuts = 3; clone.Targets[0].Operations[0].Cuts = 1;
        check(Fails(() => clone.Validate()), "legacy operation cannot be reinterpreted as a cut record");
    }
}
