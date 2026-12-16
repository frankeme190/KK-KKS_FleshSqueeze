using System;
using System.IO;
using System.Text.Json;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

class Program
{
    static int assertions;
    static void Assert(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new Exception(message);
    }

    static V3[] Vectors(JsonElement e)
    {
        var a = new V3[e.GetArrayLength()];
        int i = 0;
        foreach (var v in e.EnumerateArray())
            a[i++] = new V3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
        return a;
    }

    static int[] Indices(JsonElement e)
    {
        var a = new int[e.GetArrayLength()];
        int i = 0;
        foreach (var v in e.EnumerateArray())
            a[i++] = v.GetInt32();
        return a;
    }

    static float[] Floats(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Null)
            return null;
        var a = new float[e.GetArrayLength()];
        int i = 0;
        foreach (var v in e.EnumerateArray())
            a[i++] = v.GetSingle();
        return a;
    }

    static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "--shell-benchmark")
            {
                ShellComparison.Run(args.Length > 1 ? args[1] : "../docs/test-results/global-shell", 80, args.Length > 2 ? float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : -1, args.Length > 3 ? float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : -1);
                return 0;
            }
            if (args.Length > 0 && args[0] == "--benchmark")
            {
                Benchmark.Run();
                return 0;
            }

            Geometry();
            ParameterDefaultsTests.Run(Assert);
            Oracle();
            Persistence();
            Topology();
            CutSubdivisionTests.Run(Assert);
            Mirror();
            AuthorGeometryTests.Run(Assert);
            DocumentPatchTests.Run(Assert);
            SourceGroupTests.Run(Assert);
            ParameterEditTests.Run(Assert);
            TargetCorrectionTests.Run(Assert);
            FollowTests.Run(Assert);
            FollowDetailTests.Run(Assert);
            FollowQualityTests.Run(Assert);
            GlobalShellTests.Run(Assert);
            OptimizationTests.Run(Assert, "docs/test-results/optimization25");
            ShadingTests.Run(Assert);
            BoundaryFeatherTests.Run(Assert);
            ProjectionTests.Run(Assert);
            Console.WriteLine("PASS " + assertions + " assertions");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    static void Geometry()
    {
        Assert(!Numbers.Finite(float.NaN) && !Numbers.Finite(float.NegativeInfinity) && !Numbers.Finite(float.PositiveInfinity) && Numbers.Finite(float.MaxValue) && Numbers.Finite(-float.MaxValue) && Numbers.Finite(-0f), "finite checks include all IEEE boundaries");
        var s = new Surface(new[] { new V3(0, 0, 0), new V3(1, 0, 0), new V3(0, 1, 0) }, new[] { 0, 1, 2 });
        var b = new Bvh(s);
        var h = b.Nearest(new V3(.2f, .3f, 2));
        Assert(h.Valid && Math.Abs(h.DistanceSquared - 4) < 1e-6, "triangle distance");
        Assert((h.Barycentric - new V3(.5f, .2f, .3f)).Length < 1e-6, "barycentric");
        Assert(b.Ray(new V3(.2f, .3f, 1), new V3(0, 0, -1)).Valid, "ray");
        s.Positions[0].Z = 1;
        s.Positions[1].Z = 1;
        s.Positions[2].Z = 1;
        b.Refit();
        Assert(b.Nearest(new V3(.2f, .3f, 2)).DistanceSquared == 1, "BVH refit");
        var random = new Random(71);
        V3[] p = new V3[120];
        int[] t = new int[120];
        for (int i = 0; i < p.Length; i++)
        {
            p[i] = new V3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            t[i] = i;
        }

        var many = new Surface(p, t);
        b = new Bvh(many);
        var layout = b.Export();
        int leaves = 0;
        for (int node = 0; node < layout.Nodes.Length;)
        {
            var item = layout.Nodes[node];
            Assert(item.Padding > node && item.Padding <= layout.Nodes.Length, "GPU escape index advances within bounds");
            if (item.Count > 0)
            {
                leaves += item.Count;
                node = item.Padding;
            }
            else
            {
                Assert(item.Left == node + 1 && item.Right < item.Padding, "GPU preorder child layout");
                node = item.Left;
            }
        }

        Assert(leaves == t.Length / 3, "GPU traversal reaches each face exactly once");
        for (int i = 0; i < 100; i++)
        {
            V3 q = new V3((float)random.NextDouble() * 2, (float)random.NextDouble() * 2, (float)random.NextDouble() * 2), bar;
            float minimum = float.PositiveInfinity;
            for (int k = 0; k < t.Length; k += 3)
                minimum = Math.Min(minimum, (q - TriangleMath.Closest(q, p[k], p[k + 1], p[k + 2], out bar)).LengthSquared);
            Assert(Math.Abs(b.Nearest(q).DistanceSquared - minimum) < 1e-6, "BVH brute force");
        }

        V3 bary;
        Assert(TriangleMath.Closest(new V3(.5f, 1, 0), V3.Zero, V3.Zero, new V3(1, 0, 0), out bary).IsFinite, "degenerate");
        Assert(Numbers.Limit(new V3(3, 4, 0), 2).Length < 2.00001, "vector cap");
        var large = new V3[5000];
        var indices = new int[15000];
        for (int i = 0; i < large.Length; i++)
        {
            large[i] = new V3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            indices[i * 3] = i;
            indices[i * 3 + 1] = (i + 1) % large.Length;
            indices[i * 3 + 2] = i % 7 == 0 ? i : (i + 17) % large.Length;
        }

        var reference = Surface.CalculateNormals(large, indices);
        var buffered = new V3[large.Length];
        new NormalBuffer(large.Length, indices).Calculate(large, buffered, 6);
        bool identical = true;
        for (int i = 0; i < large.Length; i++)
            if ((reference[i] - buffered[i]).LengthSquared != 0)
                identical = false;
        Assert(identical, "parallel normal buffer agrees with ordered area-weighted normals including degenerates");
    }

    static void Oracle()
    {
        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures/blender-oracle.json"))))
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var target = new Surface(Vectors(e.GetProperty("positions")), Indices(e.GetProperty("triangles")), Vectors(e.GetProperty("normals")));
                var source = new Surface(Vectors(e.GetProperty("source")), Indices(e.GetProperty("sourceTriangles")));
                var p = new Parameters
                {
                    OuterFeather = 0
                };
                var j = e.GetProperty("parameters");
                foreach (var f in typeof(Parameters).GetFields())
                {
                    JsonElement optional;
                    if ((f.Name == nameof(Parameters.OuterFeather) || f.Name == nameof(Parameters.PressureProjection)) && !j.TryGetProperty(f.Name, out optional))
                        continue;
                    if (f.FieldType == typeof(float))
                        f.SetValue(p, j.GetProperty(f.Name).GetSingle());
                    else if (f.FieldType == typeof(int))
                        f.SetValue(p, j.GetProperty(f.Name).GetInt32());
                    else
                        f.SetValue(p, j.GetProperty(f.Name).GetBoolean());
                }

                var result = new Solver().Evaluate(target, new Bvh(target), source, p, Floats(e.GetProperty("pressure")), Floats(e.GetProperty("protection")));
                var expected = Vectors(e.GetProperty("expected"));
                float max = 0;
                for (int i = 0; i < expected.Length; i++)
                    max = Math.Max(max, (target.Positions[i] + result.Delta[i] - expected[i]).Length);
                var parallel = new Solver
                {
                    MaxWorkers = 6,
                    WorkThreshold = 1
                }.Evaluate(target, new Bvh(target), source, p, Floats(e.GetProperty("pressure")), Floats(e.GetProperty("protection")));
                float difference = 0;
                for (int i = 0; i < result.Delta.Length; i++)
                    difference = Math.Max(difference, (result.Delta[i] - parallel.Delta[i]).Length);
                Assert(difference == 0, "parallel deterministic: " + e.GetProperty("name").GetString());
                Console.WriteLine(e.GetProperty("name").GetString() + " max error=" + max.ToString("G9"));
                Assert(max < 2e-7f, "Blender mismatch: " + e.GetProperty("name").GetString());
            }
    }

    static void Persistence()
    {
        var d = new DocumentState();
        var target = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "self",
                Path = "body",
                Signature = "a"
            }
        };
        d.Targets.Add(target);
        d.Bindings.Add(new BindingRecord { TargetId = target.Id, Source = new MeshLocator { Owner = "self", Path = "cloth" } });
        var c = DocumentCodec.Clone(d);
        Assert(c.Bindings[0].Id == d.Bindings[0].Id, "stable ID round trip");
        Assert(c.Bindings[0].Parameters.Width == .01f, "parameter round trip");
        c.Bindings.Add(c.Bindings[0]);
        bool rejected = false;
        try
        {
            DocumentCodec.Encode(c);
        }
        catch
        {
            rejected = true;
        }

        Assert(rejected, "duplicate IDs rejected");
        rejected = false;
        try
        {
            DocumentCodec.Decode(new byte[4]);
        }
        catch
        {
            rejected = true;
        }

        Assert(rejected, "corrupt payload rejected");
    }

    static void Topology()
    {
        var input = new Surface(new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0), new V3(1, 1, 0) }, new[] { 0, 1, 2, 2, 1, 3 });
        var plan = Subdivision.Build(input, new[] { 0 });
        Assert(plan.ParentA.Length == 7, "subdivision vertex count");
        Assert(plan.Triangles.Length == 18, "conforming face count");
        var expanded = plan.Expand(input.Positions);
        float area = 0;
        for (int k = 0; k < plan.Triangles.Length; k += 3)
        {
            float a = V3.Cross(expanded[plan.Triangles[k + 1]] - expanded[plan.Triangles[k]], expanded[plan.Triangles[k + 2]] - expanded[plan.Triangles[k]]).Length * .5f;
            Assert(a > 0, "subdivision nondegenerate");
            area += a;
        }

        Assert(Math.Abs(area - 1) < 1e-6, "area conserved");
        var values = new[]
        {
            .1f,
            .3f,
            .7f,
            .9f
        };
        var fine = plan.Expand(values);
        float error;
        var restored = plan.Collapse(fine, out error);
        Assert(error < 1e-6, "lossless interpolated restore");
        for (int i = 0; i < values.Length; i++)
            Assert(Math.Abs(restored[i] - values[i]) < 1e-6, "restored original weights");
        fine[4] = 1;
        plan.Collapse(fine, out error);
        Assert(error > .05f, "nonrepresentable fine paint detected");
        float confidence;
        var projected = FieldTransfer.Project(input, values, new Surface(expanded, plan.Triangles), out confidence);
        Assert(confidence == 1, "exact surface reprojection");
        for (int i = 0; i < projected.Length; i++)
            Assert(Math.Abs(projected[i] - plan.Expand(values)[i]) < 1e-6, "barycentric weight preservation");
        var distant = new Surface(new[] { new V3(0, 0, 10), new V3(1, 0, 10), new V3(0, 1, 10) }, new[] { 0, 1, 2 });
        FieldTransfer.Project(input, values, distant, out confidence);
        Assert(confidence == 0, "unreliable reprojection detected");
        bool rejected = false;
        try
        {
            Subdivision.Build(input, new[] { 20 });
        }
        catch
        {
            rejected = true;
        }

        Assert(rejected, "invalid selection rejected");
        var empty = new Surface(new V3[0], new int[0]);
        Assert(!new Bvh(empty).Nearest(V3.Zero).Valid, "empty BVH");
    }

    static void Mirror()
    {
        var positions = new[]
        {
            new V3(-1, 0, 0),
            new V3(1, 0, 0),
            V3.Zero,
            new V3(1, 0, 0),
            new V3(2, 0, 0)
        };
        var normals = new[]
        {
            new V3(0, 0, 1),
            new V3(0, 0, 1),
            new V3(0, 0, 1),
            new V3(0, 0, 1),
            new V3(0, 0, 1)
        };
        float confidence;
        var map = MirrorMap.Build(positions, normals, .0001f, out confidence);
        Assert(map[0].Length == 2 && map[0][0] == 1 && map[0][1] == 3, "mirror seam duplicates");
        Assert(map[1][0] == 0, "mirror reciprocal");
        Assert(map[2].Length == 1 && map[2][0] == 2, "mirror center unique");
        Assert(map[4].Length == 0 && confidence == .8f, "unmatched mirror detected");
        var surface = new Surface(new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0) }, new[] { 0, 1, 2 });
        FieldTransfer.Project(surface, new[] { 0f, 1f, .5f }, surface, out confidence, new[] { "left", "left", "left" }, new[] { "right", "right", "right" });
        Assert(confidence == 0, "bone region mismatch lowers confidence");
        var source = new Surface(new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0) }, new[] { 0, 1, 2 });
        var r = new Solver().Evaluate(surface, new Bvh(surface), source, new Parameters { Pressure = true }, null, null);
        Assert(r.Delta[0].LengthSquared == 0, "missing pressure disables coverage");
        r = new Solver().Evaluate(surface, new Bvh(surface), source, new Parameters { Protection = true, InvertProtection = true }, null, null);
        Assert(r.Delta[0].Z < 0, "missing inverted protection passes through");
        var p = new Parameters
        {
            Transition = 0,
            Width = 0,
            Depth = 200,
            Projection = 4
        };
        p.Validate();
        Assert(p.Transition == 0 && p.Depth == 200 && p.Projection == 1, "original parameter limits");
        Assert(p.Curve(0) == -200, "zero width epsilon semantics");
    }
}
