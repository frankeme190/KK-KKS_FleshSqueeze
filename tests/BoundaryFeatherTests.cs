using System;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class BoundaryFeatherTests
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool polynomial in new[]
        {
            false,
            true
        }

        )
            foreach (float exponent in new[]
            {
                1.1f,
                4,
                12,
                13,
                18,
                24
            }

            )
            {
                var original = new Parameters
                {
                    OuterFeather = 0,
                    Polynomial = polynomial,
                    Exponent = exponent,
                    Depth = .004f,
                    Bulge = .003f,
                    Transition = .008f,
                    Width = .016f
                };
                var widened = original.Copy();
                widened.OuterFeather = .016f;
                float peak = original.FeatherStart, oldEnd = original.DistanceRange, end = widened.DistanceRange;
                check(widened.Curve(0) == original.Curve(0) && widened.Curve(peak) == original.Curve(peak) && widened.Curve(peak * .6f) == original.Curve(peak * .6f), "outer feather preserves original dent and lobe peak");
                check(widened.Curve(oldEnd) > 1e-5f && widened.Range(oldEnd) > 0 && widened.Curve(end) == 0 && widened.Range(end) == 0, "outer feather creates an actual wider support and preview");
                float prior = widened.Curve(peak);
                bool monotone = true;
                for (int i = 1; i <= 256; i++)
                {
                    float d = peak + (end - peak) * i / 256, q = widened.Curve(d);
                    monotone &= Numbers.Finite(q) && q >= -1e-9f && q <= prior + 2e-8f;
                    prior = q;
                }

                check(monotone, "extended outer lobe falls monotonically without extra peaks or negative dents");
                float epsilon = (end - peak) * .001f;
                check(widened.Curve(end - epsilon) < widened.Bulge * 1e-7f && widened.Curve(end + epsilon) == 0, "outer edge has a smooth zero slope/curvature tail");
                epsilon = Math.Min(epsilon, (oldEnd - peak) * .001f);
                check(Math.Abs(widened.Curve(peak + epsilon) - widened.Curve(peak - epsilon)) < widened.Bulge * 1e-4f, "outer transition joins the unchanged peak continuously");
            }

        var positions = new V3[441];
        var indices = new System.Collections.Generic.List<int>();
        for (int y = 0; y < 21; y++)
            for (int x = 0; x < 21; x++)
            {
                int i = y * 21 + x;
                positions[i] = new V3((x - 10) * .005f, (y - 10) * .005f, 0);
                if (x < 20 && y < 20)
                    indices.AddRange(new[] { i, i + 1, i + 22, i, i + 22, i + 21 });
            }

        var target = new Surface(positions, indices.ToArray());
        var source = new Surface(new[] { new V3(-.01f, -.01f, .003f), new V3(.01f, -.01f, .003f), new V3(.01f, .01f, .003f), new V3(-.01f, .01f, .003f) }, new[] { 0, 1, 2, 0, 2, 3 });
        var p = new Parameters
        {
            Depth = .004f,
            Bulge = .003f,
            Transition = .003f,
            Width = .01f,
            OuterFeather = .012f,
            Pressure = true,
            Smoothing = 0,
            Iterations = 0
        };
        var solver = new Solver();
        var bvh = new Bvh(target);
        var result = solver.Evaluate(target, bvh, source, p, Enumerable.Repeat(1f, 4).ToArray(), null);
        int probe = 10 * 21 + 16;
        check(result.Distance[probe] > p.Transition + p.Width && result.Delta[probe].Length > 1e-5f && result.Preview[probe] > 0, "real triangle query includes points beyond the old outer range");
        p.Protection = true;
        result = solver.Evaluate(target, bvh, source, p, Enumerable.Repeat(1f, 4).ToArray(), Enumerable.Repeat(1f, target.Positions.Length).ToArray());
        check(result.Delta.All(d => d.Length == 0), "widening still obeys full body protection");
        p.Protection = false;
        result = solver.Evaluate(target, bvh, source, p, new float[4], null);
        check(result.Delta.All(d => d.Length == 0), "widening cannot bypass zero pressure or source face filtering");
    }
}
