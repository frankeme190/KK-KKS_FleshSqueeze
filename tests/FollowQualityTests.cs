using System;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class FollowQualityTests
{
    public static void Run(Action<bool, string> check)
    {
        StableLayers(check);
        AnalyticRigidMotion(check);
        MaterialConflict(check);
    }

    static void StableLayers(Action<bool, string> check)
    {
        var lower = new[] { new V3(-.02f, -.02f, 0), new V3(.02f, -.02f, 0), new V3(.02f, .02f, 0), new V3(-.02f, .02f, 0) };
        var body = new Surface(lower.Concat(lower.Select(p => p + new V3(0, 0, .002f))).ToArray(), new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 });
        var final = body.Positions.Select((p, i) => p + new V3(0, 0, i < 4 ? .004f : -.004f)).ToArray();
        var source = new Surface(lower.Select(p => p * .25f + new V3(0, 0, .0009f)).ToArray(), new[] { 0, 1, 2, 0, 2, 3 });
        var graph = new FollowGraph(source, new WeldMap(new[] { 0, 1, 2, 3 }), 16, 0);
        var query = new FollowAttachment(graph.Nodes.Length);
        var settings = new FollowSettings { Range = .01f, StableContact = true };
        var frame = new FollowSurface { Input = body, Final = final, Bvh = new Bvh(body) };
        Action<V3[]> refresh = points =>
        {
            graph.Begin(points);
            graph.AddFields(null, null, null, 1);
            query.Project(graph, frame, settings, null);
            graph.SetRigidGroups(new float[0][]);
            graph.Solve(0, 0, 0, 1, .05f);
        };
        refresh(source.Positions);
        check(graph.Output.All(p => Math.Abs(p.Z - .0049f) < 1e-6f), "analytic layer fixture initially follows the nearest lower surface");
        var crossed = source.Positions.Select(p => new V3(p.X, p.Y, .0011f)).ToArray();
        refresh(crossed);
        check(graph.Output.All(p => Math.Abs(p.Z - .0051f) < 1e-6f) && query.RetainedContacts == 4, "stable correspondence prevents a small motion from jumping to an independent nearby shell");
        settings.Range = .0005f;
        var outside = crossed.Select(p => new V3(p.X, p.Y, .0019f)).ToArray();
        refresh(outside);
        check(graph.Output.SequenceEqual(outside) && query.RejectedContacts == 4, "out-of-range correspondence pauses contact instead of silently driving from another shell");
        query.ResetCorrespondence();
        refresh(outside);
        check(graph.Output.All(p => Math.Abs(p.Z + .0021f) < 1e-6f), "explicit rematch permits a new shell at the current pose");
        settings.StableContact = false;
        settings.Range = .01f;
        refresh(crossed);
        check(graph.Output.All(p => Math.Abs(p.Z + .0029f) < 1e-6f), "legacy nearest-surface mode remains available without temporal locking");
        frame.SeamGroups = new[] { 0, 1, 2, 3, 0, 1, 2, 3 };
        check(frame.Component(0) == frame.Component(2), "declared virtual seams connect contact components without changing actual vertices");
        check(!new FollowSettings().StableContact && !new FollowSettings().BalancedConstraints, "missing optional fields retain legacy source follow algorithms");
    }

    static void AnalyticRigidMotion(Action<bool, string> check)
    {
        float angle = .15f, c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
        Func<V3, V3> transform = p => new V3(c * p.X - s * p.Y + .004f, s * p.X + c * p.Y - .002f, p.Z + .003f);
        var body = new Surface(new[] { new V3(-.1f, -.1f, 0), new V3(.1f, -.1f, 0), new V3(.1f, .1f, 0), new V3(-.1f, .1f, 0) }, new[] { 0, 1, 2, 0, 2, 3 });
        int side = 5;
        var points = Enumerable.Range(0, side * side).Select(i => new V3((i % side - 2) * .006f, (i / side - 2) * .006f, .003f)).ToArray();
        var faces = Enumerable.Range(0, (side - 1) * (side - 1)).SelectMany(i => { int a = i % (side - 1) + i / (side - 1) * side; return new[] { a, a + 1, a + side, a + 1, a + side + 1, a + side }; }).ToArray();
        var source = new Surface(points, faces);
        var results = new System.Collections.Generic.List<V3[]>();
        foreach (int budget in new[] { 16, 24, 25, 26, 256 })
        {
            var settings = new FollowSettings { StableContact = true, BalancedConstraints = true };
            var graph = new FollowGraph(source, new WeldMap(Enumerable.Range(0, points.Length).ToArray()), budget, settings.ThicknessRange);
            graph.Begin(points);
            graph.AddFields(null, null, null, 1);
            new FollowAttachment(graph.Nodes.Length).Project(graph, new FollowSurface { Input = body, Final = body.Positions.Select(transform).ToArray(), Bvh = new Bvh(body) }, settings, null);
            graph.SetRigidGroups(new float[0][]);
            var output = graph.Solve(settings.Preserve, settings.Thickness, settings.Volume, settings.Iterations, settings.MaxMove, settings.Correction, true);
            float error = output.Select((p, i) => (p - transform(points[i])).Length).Max();
            Console.WriteLine("FOLLOW ANALYTIC budget=" + budget + " error=" + error.ToString("G9"));
            check(error < 1e-4f && graph.Metrics.MaxStretch < .01f, "default material settings preserve independently calculated rigid motion and edge lengths, budget=" + budget);
            results.Add((V3[])output.Clone());
        }
        check(results[1].Zip(results[2], (a, b) => (a - b).Length).Max() < 1e-4f, "crossing the full-resolution budget boundary does not change a rigid-motion result");
    }

    static void MaterialConflict(Action<bool, string> check)
    {
        var points = Enumerable.Range(0, 8).Select(i => new V3((i & 1) == 0 ? -.01f : .01f, (i & 2) == 0 ? -.01f : .01f, (i & 4) == 0 ? -.01f : .01f)).ToArray();
        var faces = new[] { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
        var surface = new Surface(points, faces);
        FollowGraph legacy = null, balanced = null;
        foreach (bool coupled in new[] { false, true })
        {
            var graph = new FollowGraph(surface, new WeldMap(Enumerable.Range(0, 8).ToArray()), 16, 0);
            graph.Begin(points);
            graph.AddFields(null, null, null, 1);
            for (int i = 0; i < graph.Nodes.Length; i++)
            {
                var p = graph.Centers[i];
                graph.AddContact(i, new V3(p.X * 1.4f, p.Y * 1.2f, p.Z * .8f), Rotation.Identity, 1);
            }
            graph.SetRigidGroups(new float[0][]);
            graph.Solve(.35f, 0, 1, 6, .05f, .35f, coupled);
            if (coupled) balanced = graph; else legacy = graph;
        }
        Console.WriteLine("FOLLOW CONFLICT closed=" + balanced.Metrics.Closed + " old contact=" + legacy.Metrics.ContactError + " balanced=" + balanced.Metrics.ContactError + " old volume=" + legacy.Metrics.VolumeError + " volume=" + balanced.Metrics.VolumeError);
        check(balanced.Metrics.Closed && balanced.Metrics.VolumeError < .01f, "bounded coupled material projection retains closed-solid volume under conflicting contact");
        check(balanced.Output.All(p => p.IsFinite) && balanced.Metrics.ConstraintIterations == 4 && Numbers.Finite(balanced.Metrics.ConstraintScore), "coupled refinement has a fixed four-pass bound and finite residual");
        check(balanced.Metrics.ContactError <= legacy.Metrics.ContactError * 1.05f, "balanced projection improves contact without an unbounded solve or large regression");
    }
}
