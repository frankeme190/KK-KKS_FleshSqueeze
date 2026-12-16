using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class ProjectionTests
{
    static Surface Body()
    {
        var p = new V3[17 * 17];
        var t = new List<int>();
        for (int y = 0; y < 17; y++)
            for (int x = 0; x < 17; x++)
            {
                int i = y * 17 + x;
                p[i] = new V3((x - 8) * .01f, (y - 8) * .01f, 0);
                if (x < 16 && y < 16)
                    t.AddRange(new[] { i, i + 1, i + 18, i, i + 18, i + 17 });
            }

        return new Surface(p, t.ToArray());
    }

    public static void Run(Action<bool, string> check)
    {
        var body = Body();
        var a = new V3(-.04f, -.04f, .004f);
        var b = new V3(.04f, -.04f, .004f);
        var c = new V3(-.04f, .04f, .004f);
        var source = new Surface(new[] { a, b, c }, new[] { 0, 1, 2 });
        var p = new Parameters
        {
            Pressure = true,
            PressureProjection = true,
            Depth = .003f,
            Transition = .009f,
            Width = .018f,
            Projection = .02f,
            Smoothing = 0,
            Iterations = 0,
            OuterFeather = .003f
        };
        var solver = new Solver();
        for (int mask = 0; mask < 8; mask++)
        {
            var weights = new[]
            {
                (mask & 1) != 0 ? .000000001f : 0,
                (mask & 2) != 0 ? .25f : 0,
                (mask & 4) != 0 ? 1f : 0
            };
            var region = ProjectionRegion.Clip(a, b, c, weights[0], weights[1], weights[2]);
            int positive = weights.Count(v => v > 0);
            check(region.Count == (positive == 0 ? 0 : positive == 2 ? 4 : 3), "zero/positive clipping has correct polygon for mask " + mask);
            var actual = solver.Evaluate(body, new Bvh(body), source, p, weights, null);
            var clippedPoints = Enumerable.Range(0, region.Count).Select(region.Point).ToArray();
            int[] clippedTriangles = region.Count == 0 ? new int[0] : region.Count == 3 ? new[]
            {
                0,
                1,
                2
            }

            : new[]
            {
                0,
                1,
                2,
                0,
                2,
                3
            };
            var legacy = p.Copy();
            legacy.PressureProjection = false;
            var expected = new Solver().Evaluate(body, new Bvh(body), new Surface(clippedPoints, clippedTriangles), legacy, Enumerable.Repeat(1f, region.Count).ToArray(), null);
            check(actual.CoveredFaces == (positive > 0 ? 1 : 0), "covered count refers to original source faces " + mask);
            check(actual.Delta.Zip(expected.Delta, (x, y) => (x - y).Length).Max() < 2e-7f && actual.Preview.Zip(expected.Preview, (x, y) => Math.Abs(x - y)).Max() < 2e-5f, "projection clip matches explicitly cropped geometry " + mask);
            var binary = weights.Select(v => v > 0 ? 1f : 0).ToArray();
            var reference = new Solver().Evaluate(body, new Bvh(body), source, p, binary, null);
            check(actual.Delta.SequenceEqual(reference.Delta), "all positive magnitudes participate equally " + mask);
            var parallel = new Solver
            {
                MaxWorkers = 6,
                WorkThreshold = 1
            }.Evaluate(body, new Bvh(body), source, p, weights, null);
            check(actual.Delta.SequenceEqual(parallel.Delta), "clipped projection remains deterministic across workers " + mask);
        }

        var overlap = new Surface(new[] { a, b, c, a, b, c }, new[] { 0, 1, 2, 3, 4, 5 });
        float[] overlapWeights =
        {
            1,
            0,
            0,
            1,
            1,
            1
        };
        int underZeroTail = Array.FindIndex(body.Positions, v => (v - new V3(.04f, -.04f, 0)).Length < 1e-6f);
        p.PressureProjection = false;
        var old = new Solver().Evaluate(body, new Bvh(body), overlap, p, overlapWeights, null);
        check(Math.Abs(old.Scalar[underZeroTail]) < 1e-8f, "old nearest mixed-pressure tail reproduces zero effect over active coat");
        p.PressureProjection = true;
        var fixedResult = new Solver().Evaluate(body, new Bvh(body), overlap, p, overlapWeights, null);
        check(Math.Abs(fixedResult.Scalar[underZeroTail] + p.Depth) < 2e-7f && fixedResult.Preview[underZeroTail] > .99f, "excluded zero tail cannot shadow valid overlapping cloth projection");
        var allPositive = solver.Evaluate(body, new Bvh(body), source, p, new[] { .1f, .25f, .000000001f }, null);
        var strong = (V3[])allPositive.Delta.Clone();
        p.PressureProjection = false;
        var originalFull = solver.Evaluate(body, new Bvh(body), source, p, new[] { 1f, 1f, 1f }, null);
        check(strong.SequenceEqual(originalFull.Delta), "full positive crop preserves original curve and smoothing path");
        p.PressureProjection = true;
        var missing = solver.Evaluate(body, new Bvh(body), source, p, null, null);
        check(missing.CoveredFaces == 0 && missing.Delta.All(v => v.LengthSquared == 0), "missing crop field has no pressure domain");
        p.Pressure = false;
        var disabled = solver.Evaluate(body, new Bvh(body), source, p, new float[3], null);
        check(disabled.Delta.SequenceEqual(strong), "disabling pressure bypasses crop without retaining old masks");
        CurvedProjection(check, body);
    }

    static void CurvedProjection(Action<bool, string> check, Surface flat)
    {
        var body = new Surface(flat.Positions.Select(v => new V3(v.X, v.Y, 4 * v.X * v.X + 2 * v.Y * v.Y)).ToArray(), flat.Triangles);
        var bvh = new Bvh(body);
        var a = new V3(-.04f, -.04f, .018f);
        var b = new V3(.04f, -.04f, .026f);
        var c = new V3(-.04f, .04f, .004f);
        var source = new Surface(new[] { a, b, c }, new[] { 0, 1, 2 });
        var p = new Parameters
        {
            Pressure = true,
            PressureProjection = true,
            Projection = .08f,
            Smoothing = .35f,
            Iterations = 3,
            Protection = true
        };
        var protection = Enumerable.Range(0, body.Positions.Length).Select(i => (i % 17) / 16f).ToArray();
        check((bvh.Nearest((a + b) * .5f).Position - (bvh.Nearest(a).Position + bvh.Nearest(b).Position) * .5f).Length > 1e-4f, "curved fixture distinguishes source clipping from interpolating projected endpoints");
        for (int mask = 0; mask < 8; mask++)
        {
            var weights = new[]
            {
                (mask & 1) != 0 ? .25f : 0,
                (mask & 2) != 0 ? .000000001f : 0,
                (mask & 4) != 0 ? 1f : 0
            };
            var region = ProjectionRegion.Clip(a, b, c, weights[0], weights[1], weights[2]);
            var points = Enumerable.Range(0, region.Count).Select(region.Point).ToArray();
            int[] faces = region.Count == 0 ? new int[0] : region.Count == 3 ? new[]
            {
                0,
                1,
                2
            }

            : new[]
            {
                0,
                1,
                2,
                0,
                2,
                3
            };
            p.Polynomial = (mask & 1) != 0;
            p.InvertProtection = (mask & 2) != 0;
            var actual = new Solver().Evaluate(body, bvh, source, p, weights, protection);
            var legacy = p.Copy();
            legacy.PressureProjection = false;
            var expected = new Solver().Evaluate(body, bvh, new Surface(points, faces), legacy, Enumerable.Repeat(1f, points.Length).ToArray(), protection);
            check(actual.Delta.Zip(expected.Delta, (x, y) => (x - y).Length).Max() < 2e-7f && actual.Preview.Zip(expected.Preview, (x, y) => Math.Abs(x - y)).Max() < 2e-5f, "curved source-space crop matches independent mesh with smoothing and protection " + mask);
        }
    }
}
