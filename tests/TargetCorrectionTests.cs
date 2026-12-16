using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class TargetCorrectionTests
{
    public static Surface Grid(int size)
    {
        var p = new V3[size * size];
        var f = new List<int>();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                p[i] = new V3(x, y, x * x * .01f);
                if (x < size - 1 && y < size - 1)
                    f.AddRange(new[] { i, i + 1, i + size + 1, i, i + size + 1, i + size });
            }
        return new Surface(p, f.ToArray());
    }

    public static void Run(Action<bool, string> check)
    {
        var s = Grid(9);
        var correction = new TargetCorrection(s.Neighbors, WeldMap.Build(s));
        var zero = new V3[s.Positions.Length];
        correction.Apply(zero, 1);
        check(zero.All(d => d.LengthSquared == 0), "correction never moves a zero-effect target");
        var constant = Enumerable.Repeat(new V3(.1f, -.2f, .3f), zero.Length).ToArray();
        var original = (V3[])constant.Clone();
        correction.Apply(constant, 1);
        check(constant.Zip(original, (a, b) => (a - b).Length).Max() < 1e-7f, "uniform displacement retains the broad deformation including mesh boundaries");
        var spike = new V3[zero.Length];
        spike[40] = new V3(0, 0, 1);
        var disabled = (V3[])spike.Clone();
        correction.Apply(disabled, 0);
        check(disabled.SequenceEqual(spike), "zero correction bypasses all displacement changes exactly");
        var half = (V3[])spike.Clone();
        correction.Apply(half, .5f);
        var full = (V3[])spike.Clone();
        correction.Apply(full, 1);
        check(full[40].Z < .65f && full[40].Z >= .2f && full.Where((d, i) => i != 40).All(d => d.LengthSquared == 0), "sharp protrusion is reduced while zero support/protection stays locked");
        check((half[40] - (spike[40] + full[40]) * .5f).Length < 1e-7f, "the one slider interpolates continuously with a bounded correction");
        foreach (float scale in new[] { .00001f, .001f, 100f })
        {
            var value = spike.Select(d => d * scale).ToArray();
            correction.Apply(value, 1);
            check((value[40] / scale - full[40]).Length < 1e-6f, "correction amplitude is consistent under uniform scaling: " + scale);
        }
        var fine = Enumerable.Range(0, zero.Length).Select(i => new V3(0, 0, .1f + (i % 2 == 0 ? .05f : -.05f))).ToArray();
        float before = Roughness(fine, s.Neighbors);
        correction.Apply(fine, 1);
        check(Roughness(fine, s.Neighbors) < before * .3f, "high-frequency edge variation decreases without smoothing original body positions");
        var seam = new Surface(new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0), V3.Zero, new V3(1, 0, 0), new V3(1, -1, 0) }, new[] { 0, 1, 2, 4, 3, 5 });
        var weld = new WeldMap(new[] { 0, 1, 2, 0, 1, 5 });
        var joined = new TargetCorrection(seam.Neighbors, weld);
        var delta = new[] { new V3(0, 0, 1), new V3(0, 0, .2f), new V3(0, 0, .1f), new V3(0, 0, -.1f), new V3(0, 0, .3f), V3.Zero };
        weld.Average(delta);
        joined.Apply(delta, 1);
        check(delta[0].Equals(delta[3]) && delta[1].Equals(delta[4]) && joined.Neighbors[0].SequenceEqual(new[] { 1, 2, 5 }), "logical seam adjacency includes both sides once and keeps seam positions continuous");
        var separate = new TargetCorrection(seam.Neighbors, new WeldMap(new[] { 0, 1, 2, 3, 4, 5 }));
        var first = new[] { new V3(0, 0, 1), V3.Zero, V3.Zero, V3.Zero, V3.Zero, V3.Zero };
        separate.Apply(first, 1);
        check(first.Skip(3).All(d => d.LengthSquared == 0), "overlapping disconnected shells are not blended by proximity");
        foreach (float strength in new[] { .1f, .5f, 1f })
        {
            var random = Enumerable.Range(0, zero.Length).Select(i => new V3((float)Math.Sin(i) * .001f, (float)Math.Cos(i) * .002f, i % 7 == 0 ? 0 : .004f)).ToArray();
            var input = (V3[])random.Clone();
            correction.Apply(random, strength);
            check(random.Select((d, i) => d.IsFinite && (d - input[i]).Length <= input[i].Length * TargetCorrection.MaximumChange * strength + 1e-8f && V3.Dot(d, input[i]) >= 0).All(v => v), "bounded correction cannot flip the original squeeze direction: " + strength);
        }
        foreach (float invalid in new[] { -.01f, 1.01f, float.NaN, float.PositiveInfinity })
        {
            var state = new DocumentState();
            state.Targets.Add(new TargetRecord { Mesh = new MeshLocator { Owner = "self", Path = "body" }, CorrectiveSmoothing = invalid });
            bool rejected = false;
            try { DocumentCodec.Encode(state); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected, "invalid corrective parameter is rejected before persistence: " + invalid);
        }
    }

    static float Roughness(V3[] values, int[][] neighbors)
    {
        return values.Select((v, i) => neighbors[i].Sum(j => (v - values[j]).LengthSquared)).Sum();
    }
}
