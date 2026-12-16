using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class FollowDetailTests
{
    public static void Run(Action<bool, string> check)
    {
        var vertices = new List<V3>();
        var faces = new List<int>();
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 5; x++)
            {
                vertices.Add(new V3(x * .05f, y * .05f, 0));
                if (x < 4 && y < 4)
                {
                    int i = y * 5 + x;
                    faces.AddRange(new[] { i, i + 1, i + 6, i, i + 6, i + 5 });
                }
            }

        var source = new Surface(vertices.ToArray(), faces.ToArray());
        for (int level = 1; level <= 3; level++)
        {
            var subdivision = Subdivision.Build(source, Enumerable.Range(0, source.Triangles.Length / 3).ToArray());
            source = new Surface(subdivision.Expand(source.Positions), subdivision.Triangles);
            var final = source.Positions.Select(p => p + new V3(0, 0, (float)(-.00125 * (1 - Math.Cos(p.X * Math.PI * 40)) * (1 - Math.Cos(p.Y * Math.PI * 40))))).ToArray();
            foreach (int budget in new[]
            {
                16,
                256
            }

            )
            {
                var graph = new FollowGraph(source, new WeldMap(Enumerable.Range(0, source.Positions.Length).ToArray()), budget, 0);
                graph.Begin(source.Positions);
                graph.AddFields(null, null, null, 1);
                new FollowAttachment(graph.Nodes.Length).Project(graph, source, new Bvh(source), final, new FollowSettings { Range = .01f, MaxMove = .02f }, null);
                graph.SetRigidGroups(new float[0][]);
                var result = graph.Solve(0, 0, 0, 1, .02f);
                float error = result.Zip(final, (a, b) => (a - b).Length).Max();
                Console.WriteLine("FOLLOW DETAIL level=" + level + " vertices=" + source.Positions.Length + " budget=" + budget + " error=" + error.ToString("G9", System.Globalization.CultureInfo.InvariantCulture));
                check(error < 1e-5f, "subdivided soft source follows local body deformation at actual vertex resolution, level=" + level + " budget=" + budget);
            }
        }

        Constraints(source, check);
    }

    sealed class BatchQuery : IFollowQuery
    {
        readonly Bvh bvh;
        public int Calls, Points;
        public BatchQuery(Surface body)
        {
            bvh = new Bvh(body);
        }

        public void Nearest(V3[] points, float range, SurfaceHit[] hits)
        {
            Calls++;
            Points = points.Length;
            for (int i = 0; i < points.Length; i++)
                hits[i] = bvh.Nearest(points[i], range);
        }
    }

    static void Constraints(Surface source, Action<bool, string> check)
    {
        int n = source.Positions.Length;
        var graph = new FollowGraph(source, new WeldMap(Enumerable.Range(0, n).ToArray()), 16, 0);
        var attachment = new FollowAttachment(graph.Nodes.Length);
        var final = source.Positions.Select(p => p + new V3(0, 0, (float)(-.0025 * (1 - Math.Cos(p.X * Math.PI * 40))))).ToArray();
        var settings = new FollowSettings
        {
            Range = .01f,
            MaxMove = .02f
        };
        var bvh = new Bvh(source);
        Action<float[], float[], float[]> prepare = (follow, rigidity, pins) =>
        {
            graph.Begin(source.Positions);
            graph.AddFields(follow, rigidity, pins, 1);
            attachment.Project(graph, source, bvh, final, settings, follow);
            graph.SetRigidGroups(new float[0][]);
        };
        prepare(null, null, null);
        var exact = (V3[])graph.Solve(0, 0, 0, 1, .02f).Clone();
        check(graph.Metrics.DetailContacts == n, "reduced graph contacts every logical vertex instead of only cluster centers");
        graph.MaxWorkers = attachment.MaxWorkers = 4;
        prepare(null, null, null);
        check(exact.SequenceEqual(graph.Solve(0, 0, 0, 1, .02f)), "fine follow is deterministic across worker counts");
        var followValues = Enumerable.Range(0, n).Select(i => i % 3 == 0 ? 0f : .5f).ToArray();
        var fixedValues = Enumerable.Range(0, n).Select(i => i % 7 == 0 ? 1f : 0f).ToArray();
        prepare(followValues, null, fixedValues);
        var weighted = graph.Solve(0, 0, 0, 1, .02f);
        check(Enumerable.Range(0, n).All(i => (weighted[i] - source.Positions[i] - (final[i] - source.Positions[i]) * followValues[i] * (1 - fixedValues[i])).Length < 1e-6f), "fine follow respects per-vertex follow and fixed masks");
        prepare(null, null, null);
        var limited = graph.Solve(.35f, 0, 0, 6, .001f, .35f);
        check(limited.Select((p, i) => (p - source.Positions[i]).Length).Max() <= .001001f, "fine contacts retain the final displacement cap and detail correction");
        prepare(null, Enumerable.Repeat(1f, n).ToArray(), null);
        var rigid = graph.Solve(.35f, 0, 0, 6, .02f, .35f);
        check(graph.Metrics.RigidGroups == 1 && Math.Abs((rigid[0] - rigid[n - 1]).Length - (source.Positions[0] - source.Positions[n - 1]).Length) < 1e-6f, "full-resolution contacts preserve exact hard-region shape");
        prepare(null, Enumerable.Repeat(1f, n).ToArray(), Enumerable.Range(0, n).Select(i => i == 0 ? 1f : 0f).ToArray());
        check(graph.Solve(.35f, 0, 0, 6, .02f, .35f).SequenceEqual(source.Positions), "fixed point still anchors the complete rigid region after fine contact");
        prepare(new float[n], null, null);
        check(graph.Solve(.35f, 0, 0, 6, .02f, .35f).SequenceEqual(source.Positions), "zero follow remains an exact no-op on a subdivided source");
        graph.Begin(source.Positions);
        graph.AddFields(null, null, null, 1);
        settings.SetGap = true;
        attachment.Project(graph, source, bvh, source.Positions, settings, null);
        graph.SetRigidGroups(new float[0][]);
        check(graph.Solve(.35f, 0, 0, 6, .02f, .35f).SequenceEqual(source.Positions), "unchanged body remains exact input with fine contact and gap enabled");
        settings.SetGap = false;
        var query = new BatchQuery(source);
        var frame = new FollowSurface
        {
            Input = source,
            Final = final,
            Query = query
        };
        graph.Begin(source.Positions);
        graph.AddFields(null, null, null, 1);
        attachment.Project(graph, frame, settings, null);
        attachment.Project(graph, frame, settings, null);
        graph.SetRigidGroups(new float[0][]);
        check(query.Calls == 1 && query.Points == graph.Nodes.Length + n, "coarse and fine contact use one shared query batch per frozen body");
        check(exact.SequenceEqual(graph.Solve(0, 0, 0, 1, .02f)), "multiple bindings combine fine contacts without doubled motion");
        var firstMask = Enumerable.Range(0, n).Select(i => i % 2 == 0 ? 0f : 1f).ToArray();
        var secondMask = firstMask.Select(v => 1 - v).ToArray();
        graph.Begin(source.Positions);
        graph.AddFields(firstMask, null, null, 1);
        graph.AddFields(secondMask, null, null, 1);
        attachment.Project(graph, frame, settings, firstMask);
        attachment.Project(graph, frame, settings, secondMask);
        graph.SetRigidGroups(new float[0][]);
        check(query.Calls == 2 && exact.Zip(graph.Solve(0, 0, 0, 1, .02f), (a, b) => (a - b).Length).Max() < 1e-6f, "shared contact cache supports complementary binding masks without stale inactive samples");
        var physical = new Surface(source.Positions.Concat(source.Positions).ToArray(), source.Triangles.Concat(source.Triangles.Select(i => i + n)).ToArray());
        var welded = new FollowGraph(physical, new WeldMap(Enumerable.Range(0, n).Concat(Enumerable.Range(0, n)).ToArray()), 16, 0);
        var seamFollow = Enumerable.Repeat(1f, n).Concat(new float[n]).ToArray();
        welded.Begin(physical.Positions);
        welded.AddFields(seamFollow, null, null, 1);
        new FollowAttachment(welded.Nodes.Length).Project(welded, source, bvh, final, settings, seamFollow);
        welded.SetRigidGroups(new float[0][]);
        var seam = welded.Solve(0, 0, 0, 1, .02f);
        check(welded.Metrics.DetailContacts == n && Enumerable.Range(0, n).All(i => welded.Logical[i] == welded.Logical[i + n]), "fine contacts sample each virtual seam group once");
        check(Enumerable.Range(0, n).All(i => (seam[welded.Logical[i]] - source.Positions[i] - (final[i] - source.Positions[i]) * .5f).Length < 1e-6f), "seam members share the averaged independent weights without new cracks");
        var solid = new Surface(new[] { V3.Zero, new V3(.05f, 0, 0), new V3(0, .05f, 0), new V3(0, 0, .05f) }, new[] { 0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3 });
        for (int level = 0; level < 2; level++)
        {
            var plan = Subdivision.Build(solid, Enumerable.Range(0, solid.Triangles.Length / 3).ToArray());
            solid = new Surface(plan.Expand(solid.Positions), plan.Triangles);
        }

        var material = new FollowGraph(solid, new WeldMap(Enumerable.Range(0, solid.Positions.Length).ToArray()), 16, .1f);
        var materialAttachment = new FollowAttachment(material.Nodes.Length);
        Action beginMaterial = () =>
        {
            material.Begin(solid.Positions);
            material.AddFields(null, null, null, 1);
            materialAttachment.Project(material, solid, new Bvh(solid), solid.Positions.Select(p => p * .85f).ToArray(), new FollowSettings { Range = .1f }, null);
            material.SetRigidGroups(new float[0][]);
        };
        beginMaterial();
        material.Solve(0, 0, 0, 1, .1f);
        float volumeLoss = material.Metrics.VolumeError;
        float thicknessLoss = material.Metrics.ThicknessError;
        beginMaterial();
        material.Solve(0, 0, 1, 1, .1f);
        check(material.Metrics.Closed && material.Metrics.DetailContacts == solid.Positions.Length && material.Metrics.VolumeError < volumeLoss * .02f, "closed subdivided source retains volume constraints after fine contact");
        beginMaterial();
        material.Solve(0, 1, 0, 1, .1f);
        check(material.Metrics.ThicknessPairs > 0 && material.Metrics.ThicknessError < thicknessLoss, "subdivided material thickness still corrects full-resolution contact deformation");
    }
}
