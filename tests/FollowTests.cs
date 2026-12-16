using System;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class FollowTests
{
    public static void Run(Action<bool, string> check)
    {
        var points = new[]
        {
            new V3(-1, -1, 0),
            new V3(1, -1, 0),
            new V3(1, 1, 0),
            new V3(-1, 1, 0),
            new V3(0, 0, .2f)
        };
        var rotation = new Rotation(.5f, .5f, .5f, .5f);
        var goal = points.Select(p => rotation.Apply(p) + new V3(2, -3, .5f)).ToArray();
        var fit = new RigidFit().Fit(points, goal, Enumerable.Range(0, points.Length).ToArray());
        check(points.Select((p, i) => (fit.Apply(p) - goal[i]).Length).Max() < 1e-5f, "proper rotation fit recovers rotation and translation");
        var reflected = points.Select(p => new V3(-p.X, p.Y, p.Z)).ToArray();
        var reflection = new RigidFit().Fit(points, reflected, Enumerable.Range(0, points.Length).ToArray());
        check(Math.Abs(Rotation.Dot(reflection.R, reflection.R) - 1) < 1e-5f, "rigid fit always returns unit proper rotation");
        var transforms = new[]
        {
            fit,
            new RigidTransform
            {
                R = fit.R * -1,
                T = fit.T
            }
        };
        check((RigidTransform.Blend(points[4], transforms, new[] { 0, 1 }, new[] { .5f, .5f }) - goal[4]).Length < 1e-5f, "dual quaternion blend handles opposite quaternion signs without shrinkage");
        var body = new Surface(new[] { new V3(-2, -2, 0), new V3(2, -2, 0), new V3(2, 2, 0), new V3(-2, 2, 0) }, new[] { 0, 1, 2, 0, 2, 3 });
        var source = new Surface(points, new[] { 0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4 });
        var graph = new FollowGraph(source, new WeldMap(Enumerable.Range(0, points.Length).ToArray()), 32, .05f);
        var settings = new FollowSettings
        {
            Range = 1,
            MaxMove = 1
        };
        var attachment = new FollowAttachment(graph.Nodes.Length);
        var displaced = body.Positions.Select(p => p + new V3(0, 0, -.1f)).ToArray();
        var bvh = new Bvh(body);
        Action<float[], float[], float[]> prepare = (f, r, p) =>
        {
            graph.Begin(source.Positions);
            graph.AddFields(f, r, p, 1);
            attachment.Project(graph, body, bvh, displaced, settings, f);
            graph.SetRigidGroups(new float[0][]);
        };
        prepare(null, null, null);
        var result = graph.Solve(.35f, 1, 0, 6, 1);
        check(result.Select((p, i) => (p - source.Positions[i] - new V3(0, 0, -.1f)).Length).Max() < 2e-5f, "soft follow preserves folds under uniform body displacement");
        check(Math.Abs((result[4] - result[0]).Length - (points[4] - points[0]).Length) < 2e-5f, "source geometric detail height and edge length retained");
        graph.Begin(points);
        graph.AddFields(null, null, null, 1);
        attachment.Project(graph, body, bvh, body.Positions, settings, null);
        graph.SetRigidGroups(new float[0][]);
        check(graph.Solve(.35f, 1, 1, 6, 1).SequenceEqual(points), "zero body deformation is exact no-op including explicit volume constraints");
        var fixedValues = new float[5];
        fixedValues[0] = 1;
        prepare(null, null, fixedValues);
        result = graph.Solve(.35f, 0, 0, 6, 1);
        check((result[0] - points[0]).Length == 0 && (result[2] - points[2]).Length > .01f, "fixed mask locks selected source vertices");
        var zeroFollow = Enumerable.Repeat(1f, points.Length).ToArray();
        zeroFollow[0] = 0;
        prepare(zeroFollow, null, null);
        var withoutAnchor = (V3[])graph.Solve(.35f, 0, 0, 6, 1).Clone();
        prepare(null, null, fixedValues);
        var withAnchor = graph.Solve(.35f, 0, 0, 6, 1);
        check(withoutAnchor[0].Equals(points[0]) && withAnchor[0].Equals(points[0]), "zero follow and full fixed both preserve that vertex input");
        check(withoutAnchor.Zip(withAnchor, (a, b) => (a - b).Length).Max() > 1e-5f, "fixed graph anchor and zero follow have distinct neighbor responses");
        prepare(null, Enumerable.Repeat(1f, 5).ToArray(), null);
        result = graph.Solve(1, 1, 1, 6, .025f);
        check(graph.Metrics.RigidGroups == 1 && result.Select((p, i) => (p - points[i]).Length).Max() <= .02501f, "connected hard region moves as a single bounded rigid group");
        check(Math.Abs((result[0] - result[4]).Length - (points[0] - points[4]).Length) < 1e-5f, "hard group preserves exact pairwise distance after displacement limit");
        prepare(new float[5], null, null);
        check(graph.Solve(.35f, 1, 1, 6, 1).SequenceEqual(points), "zero follow mask does not move source");
        prepare(null, null, null);
        graph.SetRigidGroups(new[] { Enumerable.Repeat(1f, 5).ToArray() });
        check(graph.Metrics.RigidGroups == 1, "manual rigid region independent of painted hardness");
        graph.Begin(points);
        graph.AddFields(null, null, null, 1);
        attachment.Project(graph, body, bvh, displaced, settings, null);
        attachment.Project(graph, body, bvh, displaced, settings, null);
        graph.SetRigidGroups(new float[0][]);
        result = graph.Solve(.35f, 0, 0, 6, 1);
        check(Math.Abs(result[0].Z + .1f) < 2e-5f, "shared source constraints are combined without doubled motion");
        settings.Range = .00001f;
        graph.Begin(points);
        graph.AddFields(null, null, null, 1);
        attachment.Project(graph, new Surface(body.Positions.Select(p => p + new V3(0, 0, 2)).ToArray(), body.Triangles), new Bvh(new Surface(body.Positions.Select(p => p + new V3(0, 0, 2)).ToArray(), body.Triangles)), displaced, settings, null);
        graph.SetRigidGroups(new float[0][]);
        check(graph.Solve(.35f, 0, 0, 6, 1).SequenceEqual(points), "body outside attachment range leaves source unchanged");
        settings.Range = 1;
        settings.SetGap = true;
        settings.Gap = .03f;
        prepare(null, null, null);
        result = graph.Solve(0, 0, 0, 6, 1);
        check(Math.Abs(result[4].Z - result[0].Z - .2f) < 1e-5f && Math.Abs(result[0].Z + .07f) < 1e-5f, "explicit shared gap preserves protruding detail instead of per-vertex flattening");
        prepare(null, Enumerable.Repeat(1f, 5).ToArray(), fixedValues);
        result = graph.Solve(1, 1, 1, 6, 1);
        check(result.SequenceEqual(points), "a fully fixed point anchors the complete rigid region");
        var tetra = new[]
        {
            V3.Zero,
            new V3(1, 0, 0),
            new V3(0, 1, 0),
            new V3(0, 0, 1)
        };
        var tetraFaces = new[]
        {
            0,
            2,
            1,
            0,
            1,
            3,
            0,
            3,
            2,
            1,
            2,
            3
        };
        var separate = tetra.Concat(tetra.Select(p => p + new V3(3, 0, 0))).ToArray();
        var solid = new Surface(separate, tetraFaces.Concat(tetraFaces.Select(i => i + 4)).ToArray());
        var solidGraph = new FollowGraph(solid, new WeldMap(Enumerable.Range(0, 8).ToArray()), 32, 2);
        Action beginSolid = () =>
        {
            solidGraph.Begin(separate);
            solidGraph.AddFields(null, null, null, 1);
            solidGraph.SetRigidGroups(new float[0][]);
            for (int node = 0; node < solidGraph.Nodes.Length; node++)
                if (solidGraph.Nodes[node][0] < 4)
                    solidGraph.AddContact(node, solidGraph.Centers[node] * .75f, Rotation.Identity, 1);
        };
        beginSolid();
        solidGraph.Solve(0, 0, 0, 6, 0);
        float volumeLoss = solidGraph.Metrics.VolumeError;
        beginSolid();
        solidGraph.Solve(0, 0, 1, 6, 0);
        check(solidGraph.Metrics.Closed && solidGraph.Metrics.VolumeError < volumeLoss * .02f, "closed component volume projection reduces loss");
        check(Enumerable.Range(4, 4).All(i => (solidGraph.Output[i] - separate[i]).Length < 1e-7f), "volume constraint does not inflate a disconnected untouched solid");
        check(solidGraph.Metrics.ThicknessPairs > 0, "closed solid finds same-component opposing thickness samples");
        beginSolid();
        solidGraph.Solve(0, 0, 0, 6, 0);
        float thicknessLoss = solidGraph.Metrics.ThicknessError;
        beginSolid();
        solidGraph.Solve(0, 1, 0, 6, 0);
        check(solidGraph.Metrics.ThicknessError < thicknessLoss, "thickness constraints reduce compression of material cross-section");
        check(!graph.Metrics.Closed, "open cloth has no enclosed volume constraint");
        var gridPoints = new V3[41 * 41];
        var gridFaces = new System.Collections.Generic.List<int>();
        for (int y = 0; y < 41; y++)
            for (int x = 0; x < 41; x++)
            {
                int i = y * 41 + x;
                gridPoints[i] = new V3(x * .01f, y * .01f, (float)Math.Sin(x * .1) * .01f);
                if (x < 40 && y < 40)
                    gridFaces.AddRange(new[] { i, i + 1, i + 42, i, i + 42, i + 41 });
            }

        var grid = new Surface(gridPoints, gridFaces.ToArray());
        var parallelGraph = new FollowGraph(grid, new WeldMap(Enumerable.Range(0, gridPoints.Length).ToArray()), 256, 0);
        Action seedGraph = () =>
        {
            parallelGraph.Begin(gridPoints);
            parallelGraph.AddFields(null, null, null, 1);
            parallelGraph.SetRigidGroups(new float[0][]);
            for (int i = 0; i < parallelGraph.Nodes.Length; i++)
            {
                var center = parallelGraph.Centers[i];
                parallelGraph.AddContact(i, center + new V3(0, 0, (float)Math.Sin(center.X * 10) * .008f), Rotation.Identity, 1);
            }
        };
        seedGraph();
        var serialOutput = (V3[])parallelGraph.Solve(.35f, 1, 0, 6, .05f).Clone();
        parallelGraph.MaxWorkers = 4;
        seedGraph();
        var parallelOutput = parallelGraph.Solve(.35f, 1, 0, 6, .05f);
        check(serialOutput.SequenceEqual(parallelOutput), "parallel control graph and vertex expansion preserve serial numerical results");
        seedGraph();
        var correctedSerial = (V3[])parallelGraph.Solve(.35f, 0, 0, 6, .05f, .6f).Clone();
        parallelGraph.MaxWorkers = 1;
        seedGraph();
        check(correctedSerial.SequenceEqual(parallelGraph.Solve(.35f, 0, 0, 6, .05f, .6f)), "detail correction is deterministic across worker counts");
        var detailGraph = new FollowGraph(source, new WeldMap(Enumerable.Range(0, points.Length).ToArray()), 32, 0);
        detailGraph.Begin(points);
        detailGraph.AddFields(null, null, null, 1);
        detailGraph.SetRigidGroups(new float[0][]);
        for (int i = 0; i < detailGraph.Nodes.Length; i++)
            detailGraph.AddContact(i, rotation.Apply(detailGraph.Centers[i]) + new V3(2, -3, .5f), rotation, 1);
        var detailOutput = detailGraph.Solve(0, 0, 0, 0, 0, 1);
        check(detailOutput.Select((p, i) => (p - goal[i]).Length).Max() < 1e-5f, "rotated differential correction preserves folded geometry under rigid motion");
        detailGraph.Begin(points);
        detailGraph.AddFields(null, null, null, 1);
        detailGraph.SetRigidGroups(new float[0][]);
        for (int i = 0; i < detailGraph.Nodes.Length; i++)
            detailGraph.AddContact(i, detailGraph.Centers[i] + new V3(0, 0, i == 4 ? .25f : 0), Rotation.Identity, 1);
        detailGraph.Solve(0, 0, 0, 0, 0, 0);
        float stretchBeforeCorrection = detailGraph.Metrics.MaxStretch;
        detailGraph.Begin(points);
        detailGraph.AddFields(null, null, null, 1);
        detailGraph.SetRigidGroups(new float[0][]);
        for (int i = 0; i < detailGraph.Nodes.Length; i++)
            detailGraph.AddContact(i, detailGraph.Centers[i] + new V3(0, 0, i == 4 ? .25f : 0), Rotation.Identity, 1);
        detailGraph.Solve(0, 0, 0, 0, 0, 1);
        check(detailGraph.Metrics.MaxStretch < stretchBeforeCorrection * .8f && detailGraph.Output[4].Z > points[4].Z, "local shape correction reduces follow-induced distortion without flattening the original fold");
        detailGraph.Begin(points);
        detailGraph.AddFields(null, null, fixedValues, 1);
        detailGraph.SetRigidGroups(new float[0][]);
        for (int i = 0; i < detailGraph.Nodes.Length; i++)
            detailGraph.AddContact(i, detailGraph.Centers[i] + new V3(0, 0, -.1f), Rotation.Identity, 1);
        detailGraph.Solve(.35f, 0, 0, 6, .05f, 1);
        check(detailGraph.Output[0].Equals(points[0]) && detailGraph.Output.Select((p, i) => (p - points[i]).Length).Max() <= .050001f, "correction respects fixed vertices and final displacement limit");
        detailGraph.Begin(points);
        detailGraph.AddFields(null, Enumerable.Repeat(1f, points.Length).ToArray(), null, 1);
        detailGraph.SetRigidGroups(new float[0][]);
        for (int i = 0; i < detailGraph.Nodes.Length; i++)
            detailGraph.AddContact(i, detailGraph.Centers[i] + new V3(0, 0, i == 4 ? .25f : -.1f), Rotation.Identity, 1);
        detailGraph.Solve(.35f, 1, 1, 6, .05f, 1);
        check(Math.Abs((detailGraph.Output[0] - detailGraph.Output[4]).Length - (points[0] - points[4]).Length) < 1e-5f, "correction preserves exact rigid group shape");
        var state = new DocumentState();
        var target = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "a",
                Path = "body"
            }
        };
        state.Targets.Add(target);
        var binding = new BindingRecord
        {
            TargetId = target.Id,
            Owner = "a",
            Source = new MeshLocator
            {
                Owner = "a",
                Path = "cloth"
            }
        };
        state.Bindings.Add(binding);
        binding.Follow.Enabled = true;
        foreach (var kind in new[]
        {
            PaintField.Follow,
            PaintField.Rigidity,
            PaintField.Fixed
        }

        )
        {
            var field = new WeightField
            {
                Reference = points,
                Triangles = source.Triangles,
                Signature = "cloth",
                Values = new float[5]
            };
            state.Fields.Add(field);
            binding.SetField(kind, 0, field.Id);
        }

        var loaded = DocumentCodec.Clone(state);
        check(loaded.Schema == 3 && loaded.Bindings[0].Follow.Enabled && loaded.Bindings[0].FieldIds().Count() == 3, "schema 3 stores independent follow fields");
        var op = new MeshOperation
        {
            Kind = "basis",
            InputSignature = "body",
            OutputSignature = "baked",
            Delta = new V3[5]
        };
        target.Operations.Add(op);
        state.SourceBakes.Add(new FollowBake { TargetId = target.Id, Mesh = binding.Source.Copy(), BodyOperationId = op.Id, Signature = "cloth", Delta = points });
        var snapshot = DocumentSnapshot.Capture(state, binding.Source.Key);
        var changedState = snapshot.EditableCopy(state);
        changedState.SourceBakes[0].Delta[0] = new V3(7, 8, 9);
        var patch = new DocumentPatch(snapshot, snapshot.Recapture(changedState));
        check(patch.Apply(state, true).SourceBakes[0].Delta[0].X == 7 && patch.Apply(changedState, false).SourceBakes[0].Delta[0].X == -1, "source bake layers participate in scoped topology undo and redo");
        check(DocumentCodec.Clone(changedState).SourceBakes[0].BodyOperationId == op.Id, "source bake activation identity survives save roundtrip");
        state.Schema = 2;
        binding.Follow = null;
        state.Fields.Clear();
        loaded = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(loaded.Schema == 3 && !loaded.Bindings[0].Follow.Enabled && loaded.Recoveries.Count == 1, "legacy schema 2 upgrades with follow disabled and original payload backup");
    }
}
