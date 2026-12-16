using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

public static class GlobalShellTests
{
    static readonly float[][] EmptyMasks = new float[0][];
    public static Surface Grid(int x = 12, int y = 8, bool folded = false)
    {
        var p = new V3[(x + 1) * (y + 1)]; var t = new List<int>();
        for (int j = 0; j <= y; j++) for (int i = 0; i <= x; i++)
        {
            float u = .2f * i / x - .1f, v = .12f * j / y - .06f;
            p[j * (x + 1) + i] = new V3(u, v, folded ? .008f * (float)Math.Cos(u * 40) : 0);
        }
        for (int j = 0; j < y; j++) for (int i = 0; i < x; i++)
        {
            int a = j * (x + 1) + i, b = a + 1, c = a + x + 1, d = c + 1;
            t.AddRange(new[] { a, b, d, a, d, c });
        }
        return new Surface(p, t.ToArray());
    }
    public static GlobalShell Shell(Surface mesh, WeldMap weld = null)
    {
        return new GlobalShell(mesh, weld ?? new WeldMap(Enumerable.Range(0, mesh.Positions.Length).ToArray()), 256, .02f);
    }
    public static V3[] Solve(GlobalShell shell, Surface input, V3[] goals, float[] fixedValues = null, float[] rigid = null, ShellSettings settings = null, float bend = .35f, float maxMove = 0, int iterations = 16)
    {
        shell.Begin(input.Positions); shell.AddFields(null, rigid, fixedValues, 1, settings ?? new ShellSettings());
        shell.SetRigidGroups(EmptyMasks);
        for (int i = 0; i < goals.Length; i++) shell.AddContact(i, goals[i], Rotation.Identity, 1);
        return shell.Solve(.35f, 1, 0, iterations, maxMove, bend);
    }
    static void Legal(GlobalShell shell, Action<bool, string> check, string label)
    {
        check(shell.Output.All(p => p.IsFinite) && shell.Quality.FlippedTriangles == 0 && shell.Quality.MinimumSignedAreaRatio >= .019999f && shell.Quality.MinimumArea > 0, label + " finite legal continuous path, zero inversion");
        check(shell.Quality.AttachmentMean < .1f && shell.Quality.MaximumSingular < 5 && shell.Quality.MinimumSingular > 0, label + " bounded attachment and strain");
    }
    public static void Run(Action<bool, string> check)
    {
        V3 p, q; float low, high, shear;
        ShellMath.Strain(new V3(2, 0, 0), new V3(1, .1f, 0), .9f, 1.1f, out p, out q, out low, out high, out shear);
        V3 u, v; float l, h, s;
        ShellMath.Strain(p, q, .9f, 1.1f, out u, out v, out l, out h, out s);
        check(l >= .89999f && h <= 1.10001f && shear > .99f, "3x2 strain projection bounds both singular values under large shear");
        check((p - u).Length < 1e-5f && (q - v).Length < 1e-5f, "strain projection idempotent for legal matrices");
        ShellMath.Spectrum(new V3(1, 0, 0), new V3(1, 1e-8f, 0), out low, out high, out shear);
        check(low > 7e-9f && low < 8e-9f && high > 1.4f, "near-singular spectrum uses cross-product determinant without Gram subtraction cancellation");
        double crossing = ShellMath.AreaStep(V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0), V3.Zero, new V3(-2, 0, 0), new V3(0, -2, 0), 1, .02);
        check(crossing > .4 && crossing < .5, "continuous guard finds interior collapse despite two positive endpoint areas");
        check(Math.Abs(ShellMath.FirstRoot(1, -1, .16) - .2) < 1e-10, "quadratic guard takes first positive root");
        double q2, q1, q0;
        ShellMath.AreaEndpoints(V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0), V3.Zero, new V3(-1, 0, 0), new V3(0, -1, 0), out q2, out q1, out q0);
        check(ShellMath.PathMinimum(q2, q1, q0, 1) == 0, "actual float endpoint path checks interior collapse despite equal positive endpoint areas");
        ShellMath.AreaEndpoints(V3.Zero, new V3(.1f, 0, 0), new V3(0, .1f, 0), new V3(1e7f, 1e7f, 0), new V3(1e7f, 1e7f + 1, 0), new V3(1e7f + 1, 1e7f, 0), out q2, out q1, out q0);
        check(q0 > 0 && ShellMath.PathMinimum(q2, q1, q0, 1) < 0, "rounded distant-origin candidate orientation is checked from actual positions rather than intended increments");
        var ordered = new[] { .5f, .1f, .1f, 1f, .7f, .2f, .9f };
        foreach (int index in Enumerable.Range(0, ordered.Length)) check(ShellMath.Select((float[])ordered.Clone(), ordered.Length, index) == ordered.OrderBy(x => x).ElementAt(index), "nonallocating percentile matches exact sorting including repeated values");
        V3 legal0 = new V3(1, 0, 0), legal1 = new V3(0, 1, 0);
        ShellMath.Strain(legal0, legal1, .9f, 1.1f, out p, out q, out low, out high, out shear);
        check(p.Equals(legal0) && q.Equals(legal1), "already legal strain is exact identity without decomposition drift");
        var flat = Grid(); var shell = Shell(flat); var translation = new V3(.003f, .002f, .004f);
        var targets = flat.Positions.Select(a => a + translation).ToArray();
        var result = Solve(shell, flat, targets);
        check(result.Select((a, i) => (a - targets[i]).Length).Max() < 2e-6f, "soft attachment plus all shell constraints recovers uniform translation");
        Legal(shell, check, "translation");
        int updates = shell.Quality.SystemUpdates;
        Solve(shell, flat, targets);
        check(shell.Quality.SystemUpdates == updates, "unchanged topology, rest metric and stiffness reuse sparse values and preconditioner");
        Solve(shell, flat, flat.Positions);
        check(shell.Output.SequenceEqual(shell.Input), "zero motion exact no-op, no material correction drift");
        var bump = flat.Positions.Select(a => a + new V3(0, 0, .012f * (float)Math.Exp(-(a.X * a.X + a.Y * a.Y) / .001))).ToArray();
        Solve(shell, flat, bump); Legal(shell, check, "local bump");
        check(shell.Output.Max(a => a.Z) > .006f, "local bump remains attached instead of preserving an unmoved sheet");
        var folded = Grid(20, 4, true); var belt = Shell(folded);
        var curved = folded.Positions.Select(a => new V3((float)Math.Sin(a.X * 8) / 8, a.Y, a.Z + .1f * (1 - (float)Math.Cos(a.X * 8)))).ToArray();
        Solve(belt, folded, curved); Legal(belt, check, "curved belt");
        var compressed = folded.Positions.Select(a => new V3(a.X * .55f, a.Y, a.Z)).ToArray();
        var noBend = Shell(folded); Solve(noBend, folded, compressed, bend: 0);
        var withBend = Shell(folded); Solve(withBend, folded, compressed, settings: new ShellSettings { Bending = 64 }, bend: 1, iterations: 24);
        Legal(withBend, check, "compressed folded sheet");
        check(withBend.Quality.MeanBendingError < noBend.Quality.MeanBendingError, "rest-curvature term reduces fold-angle deviation compared with disabled bending");
        var rigidValues = Enumerable.Repeat(1f, folded.Positions.Length).ToArray(); var rigidShell = Shell(folded);
        Solve(rigidShell, folded, compressed, rigid: rigidValues, settings: new ShellSettings { Rigid = 2048 }); Legal(rigidShell, check, "high follow and rigid conflict");
        check(rigidShell.Metrics.RigidGroups == 1 && rigidShell.Quality.RigidError < .002f && rigidShell.Quality.AttachmentMean > .001f, "rigid component retains common proper shape and exposes unavoidable attachment residual");
        var pivot = folded.Positions[0]; var pivotRotation = new Rotation((float)Math.Cos(.2), 0, (float)Math.Sin(.2), 0);
        var pivotGoals = folded.Positions.Select(a => pivot + pivotRotation.Apply(a - pivot)).ToArray();
        var pivotPins = new float[folded.Positions.Length]; pivotPins[0] = 1;
        Solve(rigidShell, folded, pivotGoals, pivotPins, rigidValues, iterations: 16);
        check(rigidShell.Output[0].Equals(pivot) && rigidShell.Output.Select((a, i) => (a - pivotGoals[i]).Length).Max() < 2e-5f, "one rigid fixed point anchors pivot instead of freezing physically valid group rotation");
        pivotPins[1] = 1;
        var axis = (folded.Positions[1] - pivot).Normalized;
        var aroundAxis = folded.Positions.Select(a => pivot + ShellMath.Rotate(a - pivot, axis, .5)).ToArray();
        Solve(rigidShell, folded, aroundAxis, pivotPins, rigidValues);
        check(rigidShell.Output[0].Equals(pivot) && rigidShell.Output[1].Equals(folded.Positions[1]) && rigidShell.Output.Select((a, i) => (a - aroundAxis[i]).Length).Max() < 3e-5f, "two rigid anchors permit only rotation around their line");
        pivotPins[folded.Positions.Length - 1] = 1;
        Solve(rigidShell, folded, pivotGoals, pivotPins, rigidValues);
        check(rigidShell.Output.Where((a, i) => pivotPins[i] == 1).SequenceEqual(folded.Positions.Where((a, i) => pivotPins[i] == 1)) && rigidShell.Quality.RigidError < .002f, "three noncollinear anchors constrain rigid region without overriding final vertices");
        var pins = flat.Positions.Select(a => a.X < -.099f ? 1f : 0f).ToArray();
        Solve(shell, flat, bump, pins); Legal(shell, check, "one side fixed");
        check(flat.Positions.Select((a, i) => pins[i] < 1 || shell.Output[i].Equals(a)).All(a => a), "full fixed points are eliminated in global system, exact input anchors");
        Solve(shell, flat, bump, maxMove: .003f);
        check(shell.Output.Select((a, i) => (a - flat.Positions[i]).Length).Max() <= .003001f, "move domain limits entire accepted step without per-vertex clipping");
        var tri = new Surface(new[] { V3.Zero, new V3(.1f, 0, 0), new V3(0, .1f, 0) }, new[] { 0, 1, 2 });
        var pinnedQuad = new Surface(new[] { tri.Positions[0], tri.Positions[1], tri.Positions[2], new V3(.1f, .1f, 0) }, new[] { 0, 1, 2, 1, 3, 2 });
        var flip = Shell(pinnedQuad); var flipGoals = new[] { tri.Positions[0], tri.Positions[1], new V3(0, -.1f, 0), pinnedQuad.Positions[3] };
        Solve(flip, pinnedQuad, flipGoals, new[] { 1f, 1f, 0f, 1f }, settings: new ShellSettings { Strain = 0 }, bend: 0);
        Legal(flip, check, "forced flip");
        check(flip.Output[2].Y > 0 && flip.Quality.RejectedSteps > 0, "incompatible planar attachment stops before zero area instead of flipping and fixing");
        var rotation = new Rotation(0, 0, 0, 1); var rotate = Shell(folded);
        var rotateGoals = folded.Positions.Select(a => rotation.Apply(a) + translation).ToArray();
        Solve(rotate, folded, rotateGoals); Legal(rotate, check, "180 degree proper rotation");
        check(rotate.Output.Select((a, i) => (a - rotateGoals[i]).Length).Max() < 5e-6f, "strong proper rotation follows a feasible path, world normal sign is not an inversion criterion");
        var fresh = Shell(flat); var replay = Shell(flat);
        var expected = (V3[])Solve(fresh, flat, bump, iterations: 6).Clone();
        Solve(replay, flat, targets, iterations: 6); Solve(replay, flat, bump, iterations: 6);
        check(replay.Output.SequenceEqual(expected), "finite iteration solve independent of prior pose, algorithm A/B or reload history");
        var conflicting = Shell(tri); conflicting.Begin(tri.Positions); conflicting.AddFields(null, null, null, 1, new ShellSettings()); conflicting.SetRigidGroups(EmptyMasks);
        for (int i = 0; i < 3; i++) { conflicting.AddContact(i, tri.Positions[i] + new V3(0, 0, .01f), Rotation.Identity, 1, 8); conflicting.AddContact(i, tri.Positions[i] - new V3(0, 0, .01f), Rotation.Identity, 1, 24); }
        conflicting.Solve(0, 0, 0, 6, 0, 0);
        check(Math.Abs(conflicting.Output[0].Z + .005f) < 1e-6f && conflicting.Quality.AttachmentMean > .00999f, "per-binding attachment stiffness respected; residual reports original targets instead of hiding conflicts in their mean");
        var duplicate = new Surface(tri.Positions.Concat(tri.Positions).ToArray(), new[] { 0, 1, 2, 3, 4, 5 });
        var seam = Shell(duplicate, new WeldMap(new[] { 0, 1, 2, 0, 1, 2 }));
        Solve(seam, duplicate, seam.Input.Select(a => a + translation).ToArray());
        check(seam.Logical[0] == seam.Logical[3] && seam.Output.Length == 3, "solver logical seams shared while six render vertices remain unchanged");
        var tiny = new Surface(new[] { V3.Zero, new V3(.1f, 0, 0), new V3(.099f, .000001f, 0) }, new[] { 0, 1, 2 });
        var near = Shell(tiny); Solve(near, tiny, tiny.Positions.Select(a => a + new V3(0, 0, .001f)).ToArray()); Legal(near, check, "near degeneracy");
        var broken = new Surface(new[] { V3.Zero, new V3(.1f, 0, 0), new V3(.2f, 0, 0) }, new[] { 0, 1, 2 });
        var bad = Shell(broken); bool rejected = false;
        try { Solve(bad, broken, broken.Positions); } catch (InvalidOperationException) { rejected = true; }
        check(rejected && bad.Quality.BadFace == 0 && broken.Positions[2].X == .2f, "invalid initial face paused with exact index and original mesh untouched");
        var animated = Grid(); var animatedShell = Shell(animated);
        for (int frame = 0; frame < 40; frame++)
        {
            var pose = new Surface(animated.Positions.Select(a => new V3(a.X, a.Y, .01f * (float)Math.Sin(frame * .08 + a.X * 20))).ToArray(), animated.Triangles);
            Solve(animatedShell, pose, pose.Positions.Select(a => a + new V3(0, 0, .002f)).ToArray(), iterations: 6);
            Legal(animatedShell, check, "pose " + frame);
        }
        check(animatedShell.Quality.AttachmentMax < 2e-5f, "independent animated source rest preserves native pose without feedback");
        var one = Shell(Grid(30, 20)); var four = Shell(Grid(30, 20)); four.MaxWorkers = 4;
        var dense = Grid(30, 20); var denseGoal = dense.Positions.Select(a => a + new V3(0, 0, .008f * (float)Math.Cos(a.X * 20))).ToArray();
        Solve(one, dense, denseGoal); Solve(four, dense, denseGoal);
        check(one.Output.SequenceEqual(four.Output), "parallel local steps and ordered global assembly yield deterministic output");
        // Warmed changing soft targets exercise allocation reuse, not just a cached no-op.
        var material = new ShellSettings();
#if SHELL_ALLOCATION_CHECK
        Solve(one, dense, denseGoal, settings: material); long allocationBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8; i++) { denseGoal[i].Z += .00001f; Solve(one, dense, denseGoal, settings: material); }
        check(GC.GetAllocatedBytesForCurrentThread() - allocationBefore == 0, "warmed sequential shell solve has no managed per-solve allocation");
#endif
        var tetra = new Surface(new[] { V3.Zero, new V3(.02f, 0, 0), new V3(0, .024f, 0), new V3(0, 0, .016f) }, new[] { 0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3 });
        var closed = Shell(tetra); var withoutVolume = Shell(tetra); var compressedSolid = tetra.Positions.Select(a => a * .8f + translation).ToArray();
        var volumeSettings = new ShellSettings { Strain = 0, Bending = 0, Volume = 512 };
        withoutVolume.Begin(tetra.Positions); withoutVolume.AddFields(null, null, null, 1, volumeSettings); withoutVolume.SetRigidGroups(EmptyMasks);
        closed.Begin(tetra.Positions); closed.AddFields(null, null, null, 1, volumeSettings); closed.SetRigidGroups(EmptyMasks);
        for (int i = 0; i < 4; i++) { closed.AddContact(i, compressedSolid[i], Rotation.Identity, 1); withoutVolume.AddContact(i, compressedSolid[i], Rotation.Identity, 1); }
        withoutVolume.Solve(0, 0, 0, 24, 0, 0); closed.Solve(0, 0, 1, 24, 0, 0);
        Legal(closed, check, "closed volume");
        check(closed.Metrics.Closed && closed.Metrics.VolumeError < withoutVolume.Metrics.VolumeError * .2f, "closed oriented component volume target reduces compression inside global solver");
        var shellPairs = Shell(tetra); var noPairs = Shell(tetra);
        var pairSettings = new ShellSettings { Strain = 0, Bending = 0, Thickness = 1024 };
        foreach (var candidateShell in new[] { shellPairs, noPairs })
        {
            candidateShell.Begin(tetra.Positions); candidateShell.AddFields(null, null, null, 1, pairSettings); candidateShell.SetRigidGroups(EmptyMasks);
            for (int i = 0; i < 4; i++) candidateShell.AddContact(i, compressedSolid[i], Rotation.Identity, 1);
            candidateShell.Solve(0, candidateShell == shellPairs ? 1 : 0, 0, 24, 0, 0);
        }
        check(shellPairs.Metrics.ThicknessPairs > 0 && shellPairs.Metrics.ThicknessError < noPairs.Metrics.ThicknessError, "reliable opposite-surface pair targets preserve thickness jointly with attachment");
        var config = new FollowSettings(); var clone = config.Copy(); clone.Shell.SoftMin = .8f;
        check(config.Algorithm == FollowAlgorithm.GlobalShell && config.Shell.SoftMin == .9f, "all bindings default new solver; configuration copies own material parameters");
        check(Shell(Grid()).Metrics.Closed == false, "open sheet never receives volume constraints");
    }
}
