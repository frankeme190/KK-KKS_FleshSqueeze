using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using FleshSqueeze.Backends;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using UnityEditor;
using UnityEngine;

public static class UnityGpuTests
{
#if KK
    const string GpuReport = "kk-gpu.txt", Platform = "KK";
#else
    const string GpuReport = "unity-gpu.txt", Platform = "KKS";
#endif
    [DataContract]
    public class Case
    {
        [DataMember]
        public string name;
        [DataMember]
        public float[][] positions, normals, source, expected;
        [DataMember]
        public int[] triangles, sourceTriangles;
        [DataMember]
        public float[] pressure, protection;
        [DataMember]
        public Parameters parameters;
    }

    static V3[] V(float[][] a)
    {
        var result = new V3[a.Length];
        for (int i = 0; i < a.Length; i++)
            result[i] = new V3(a[i][0], a[i][1], a[i][2]);
        return result;
    }

    public static ComputeShader Run()
    {
        if (!SystemInfo.supportsComputeShaders)
            throw new InvalidOperationException("Compute shaders unavailable: " + SystemInfo.graphicsDeviceType);
        var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.."));
        Case[] cases;
        using (var file = File.OpenRead(Path.Combine(root, "tests/fixtures/blender-oracle.json")))
            cases = (Case[])new DataContractJsonSerializer(typeof(Case[])).ReadObject(file);
        int fallbackCount = 0;
        float maximum = 0;
        float maximumFeather = 0;
        int featherCount = 0;
        foreach (var c in cases)
        {
            var input = new Surface(V(c.positions), c.triangles, V(c.normals));
            var source = new Surface(V(c.source), c.sourceTriangles);
            using (var target = new GpuTarget(shader, input, new Bvh(input)))
            using (var binding = new GpuBinding(shader, target, source))
            using (var accumulation = new GpuAccumulator(shader, input.Positions.Length))
            {
                target.Update(input, 1);
                var result = binding.Evaluate(source, c.parameters, c.pressure, c.protection);
                if (binding.UsedCpuFallback)
                    fallbackCount++;
                var cpu = new Solver().Evaluate(input, new Bvh(input), source, c.parameters, c.pressure, c.protection);
                float error = 0;
                for (int i = 0; i < input.Positions.Length; i++)
                {
                    error = Math.Max(error, (result.Delta[i] - cpu.Delta[i]).Length);
                    if (Math.Abs(result.Preview[i] - cpu.Preview[i]) > 2e-5)
                        throw new Exception(c.name + " GPU preview mismatch");
                }

                if (error > 2e-7 || result.CoveredFaces != cpu.CoveredFaces)
                    throw new Exception(c.name + " GPU mismatch " + error + " faces " + result.CoveredFaces + "/" + cpu.CoveredFaces);
                maximum = Math.Max(maximum, error);
                accumulation.Clear();
                var deferred = binding.Evaluate(source, c.parameters, c.pressure, c.protection, false);
                if (binding.UsedCpuFallback)
                    accumulation.Add(deferred.Delta);
                else
                    accumulation.Add(binding.ResultBuffer);
                accumulation.Add(cpu.Delta);
                var total = new V3[input.Positions.Length];
                accumulation.Read(total);
                for (int i = 0; i < total.Length; i++)
                    if ((total[i] - cpu.Delta[i] * 2).Length > 4e-7f)
                        throw new Exception(c.name + " batched GPU / CPU accumulation mismatch");
                var weld = WeldMap.Build(input);
                weld.Average(total);
                for (int i = 0; i < total.Length; i++)
                    total[i] = Numbers.Limit(total[i], .001f);
                accumulation.Finish(weld, .001f);
                var final = new V3[total.Length];
                accumulation.Read(final, true);
                for (int i = 0; i < total.Length; i++)
                    if ((final[i] - total[i]).Length > 4e-7f)
                        throw new Exception(c.name + " device weld/limit differs from CPU after mixed accumulation");
                foreach (float width in new[]
                {
                    .008f,
                    .025f
                }

                )
                {
                    var feather = c.parameters.Copy();
                    feather.OuterFeather = width;
                    var featherGpu = binding.Evaluate(source, feather, c.pressure, c.protection);
                    var featherCpu = new Solver().Evaluate(input, new Bvh(input), source, feather, c.pressure, c.protection);
                    for (int i = 0; i < total.Length; i++)
                    {
                        float difference = (featherGpu.Delta[i] - featherCpu.Delta[i]).Length;
                        maximumFeather = Math.Max(maximumFeather, difference);
                        if (difference > 3e-7f || Math.Abs(featherGpu.Preview[i] - featherCpu.Preview[i]) > 3e-5f)
                            throw new Exception(c.name + " outer feather CPU/GPU mismatch");
                    }

                    featherCount++;
                }

                for (int frame = 0; frame < 3; frame++)
                {
                    for (int i = 0; i < source.Positions.Length; i++)
                        source.Positions[i] += new V3(frame == 1 ? -.013f : .007f, .001f * frame, 0);
                    for (int i = 0; i < input.Positions.Length; i++)
                        input.Positions[i] += new V3(0, .0003f * (i % 3), 0);
                    target.Update(input, frame + 2);
                    var weights = new float[source.Positions.Length];
                    for (int i = 0; i < weights.Length; i++)
                        weights[i] = frame == 1 ? 0 : (i % 3) * .5f;
                    var moving = c.parameters.Copy();
                    moving.Pressure = true;
                    var expected = new Solver().Evaluate(input, new Bvh(input), source, moving, weights, c.protection);
                    var actual = binding.Evaluate(source, moving, weights, c.protection);
                    if (expected.CoveredFaces != actual.CoveredFaces)
                        throw new Exception(c.name + " cached query retained a filtered face");
                    for (int i = 0; i < expected.Delta.Length; i++)
                        if ((expected.Delta[i] - actual.Delta[i]).Length > 2e-7f)
                            throw new Exception(c.name + " temporal exact query mismatch frame " + frame);
                }
            }
        }

        string projectionChecks = ProjectionRegions(shader);
        string followChecks = ParameterRange(shader) + "\n" + projectionChecks + "\n" + FollowQueries(shader) + "\n" + CorrectiveTargets(shader);
        followChecks = featherCount + " outer-feather comparisons; maximum displacement error " + maximumFeather.ToString("G9") + "\n" + followChecks;
        File.WriteAllText(Path.Combine(root, "docs/test-results/" + GpuReport), "PASS compute backend " + SystemInfo.graphicsDeviceName + " / " + SystemInfo.graphicsDeviceType + " / Unity " + Application.unityVersion + "\n" + cases.Length + " Blender fixtures (" + (cases.Length - fallbackCount) + " GPU, " + fallbackCount + " CPU precision fallback); maximum displacement error " + maximum.ToString("G9") + "\nMixed accumulation / device weld / cap; 90 temporal checks with moving input and pressure mask removal/reappearance.\n" + followChecks);
        string output = Path.Combine(root, "dist/" + Platform);
        Directory.CreateDirectory(output);
        if (BuildPipeline.BuildAssetBundles(output, new[] { new AssetBundleBuild { assetBundleName = "FleshSqueeze.assets", assetNames = new[] { "Assets/FleshSqueezeChecks/FleshSqueeze.compute", "Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader" } } }, BuildAssetBundleOptions.UncompressedAssetBundle | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64) == null)
            throw new Exception("Compute asset bundle build failed");
        var bundle = AssetBundle.LoadFromFile(Path.Combine(output, "FleshSqueeze.assets"));
        if (bundle == null)
            throw new Exception("Built compute bundle cannot be loaded");
        try
        {
            var weightShader = bundle.LoadAsset<Shader>("Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader");
            if (weightShader == null || !weightShader.isSupported)
                throw new Exception("Packaged weight overlay shader missing or unsupported");
            var weightMaterial = new Material(weightShader);
            try
            {
                if (!weightMaterial.HasProperty("_BinaryMask"))
                    throw new Exception("Packaged weight shader lacks current pressure projection region support");
                if (!weightMaterial.HasProperty("_AuthorThrough") || weightMaterial.passCount < 3)
                    throw new Exception("Packaged weight shader lacks author-only occlusion passes");
            }
            finally { UnityEngine.Object.DestroyImmediate(weightMaterial); }
            var bundled = bundle.LoadAsset<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            GpuCheck.Run(bundled);
            File.AppendAllText(Path.Combine(root, "docs/test-results/" + GpuReport), "\nPackaged " + CorrectiveTargets(bundled));
            File.AppendAllText(Path.Combine(root, "docs/test-results/" + GpuReport), "\n" + FleshSqueeze.UI.HostChecks.Run(bundled));
        }
        finally
        {
            bundle.Unload(true);
        }

        return shader;
    }

    static string CorrectiveTargets(ComputeShader shader)
    {
        const int size = 9, sheet = size * size;
        var positions = new V3[sheet * 2];
        var triangles = new List<int>();
        for (int layer = 0; layer < 2; layer++)
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = layer * sheet + y * size + x;
                    positions[i] = new V3(x * .01f, y * .01f, x * x * .0001f);
                    if (x < size - 1 && y < size - 1)
                        triangles.AddRange(new[] { i, i + 1, i + size + 1, i, i + size + 1, i + size });
                }
        var surface = new Surface(positions, triangles.ToArray());
        var input = Enumerable.Range(0, positions.Length).Select(i => i % 7 == 0 ? V3.Zero : new V3((float)Math.Sin(i) * .003f, (float)Math.Cos(i) * .001f, i == 40 ? .012f : .002f)).ToArray();
        float maximum = 0;
        int checks = 0;
        using (var accumulator = new GpuAccumulator(shader, positions.Length))
            foreach (bool joined in new[] { false, true, false })
            {
                var weld = new WeldMap(Enumerable.Range(0, positions.Length).Select(i => joined ? i % sheet : i).ToArray());
                var correction = new TargetCorrection(surface.Neighbors, weld);
                foreach (float strength in new[] { 0f, .15f, .5f, 1f })
                    foreach (float cap in new[] { 0f, .001f })
                    {
                        var expected = (V3[])input.Clone();
                        weld.Average(expected);
                        correction.Apply(expected, strength);
                        for (int i = 0; i < expected.Length; i++)
                            expected[i] = Numbers.Limit(expected[i], cap);
                        accumulator.Clear();
                        accumulator.Add(input.Select(d => d * .25f).ToArray());
                        accumulator.Add(input.Select(d => d * .75f).ToArray());
                        accumulator.Finish(weld, cap, correction, strength);
                        var actual = new V3[expected.Length];
                        accumulator.Read(actual, true);
                        for (int i = 0; i < actual.Length; i++)
                        {
                            float error = (actual[i] - expected[i]).Length;
                            maximum = Math.Max(maximum, error);
                            if (error > 2e-7f || !actual[i].IsFinite || (cap > 0 && actual[i].Length > cap + 1e-7f) || (joined && (actual[i] - actual[i % sheet]).Length > 1e-7f))
                                throw new Exception("target correction CPU/GPU support/seam/cap mismatch: " + error);
                        }
                        checks++;
                    }
            }
        return checks + " target correction CPU/GPU mixed-source/seam/support/cap comparisons, maximum error " + maximum.ToString("G9");
    }

    static string ParameterRange(ComputeShader shader)
    {
        var vertices = new V3[21 * 21];
        var triangles = new List<int>();
        for (int y = 0; y < 21; y++)
            for (int x = 0; x < 21; x++)
            {
                int i = y * 21 + x;
                float u = (x - 10) * .004f, v = (y - 10) * .004f;
                vertices[i] = new V3(u, v, u * u * 2 + v * v);
                if (x < 20 && y < 20)
                    triangles.AddRange(new[] { i, i + 1, i + 22, i, i + 22, i + 21 });
            }

        var input = new Surface(vertices, triangles.ToArray());
        var source = new Surface(new[] { new V3(-.01f, -.01f, .003f), new V3(.01f, -.01f, .003f), new V3(.01f, .01f, .003f), new V3(-.01f, .01f, .003f) }, new[] { 0, 1, 2, 0, 2, 3 });
        var solver = new Solver();
        float maximum = 0;
        int checks = 0;
        using (var target = new GpuTarget(shader, input, new Bvh(input)))
        using (var binding = new GpuBinding(shader, target, source))
        {
            target.Update(input, 1);
            foreach (float exponent in new[]
            {
                12f,
                13f,
                18f,
                24f
            }

            )
                foreach (float feather in new[]
                {
                    0,
                    .003f,
                    .025f
                }

                )
                    foreach (bool smooth in new[]
                    {
                        false,
                        true
                    }

                    )
                    {
                        var p = new Parameters
                        {
                            Exponent = exponent,
                            OuterFeather = feather,
                            Smoothing = smooth ? .5f : 0,
                            Iterations = smooth ? 6 : 0
                        };
                        p.Validate();
                        var expected = solver.Evaluate(input, new Bvh(input), source, p, null, null);
                        var actual = binding.Evaluate(source, p, null, null);
                        if (binding.UsedCpuFallback || p.Exponent != exponent || !expected.Delta.Any(v => v.Length > 1e-5f))
                            throw new Exception("extended exponent test must exercise nonzero native GPU output");
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            float error = (expected.Delta[i] - actual.Delta[i]).Length;
                            maximum = Math.Max(maximum, error);
                            if (error > 2e-7f || Math.Abs(expected.Preview[i] - actual.Preview[i]) > 2e-5f)
                                throw new Exception("extended exponent CPU/GPU mismatch: " + exponent + " feather=" + feather + " smooth=" + smooth);
                        }

                        checks++;
                    }
        }

        return checks + " exponent 12/13/18/24 CPU/GPU comparisons (outer feather 0/.003/.025, no smoothing or .5 x 6); maximum displacement error " + maximum.ToString("G9");
    }

    static string ProjectionRegions(ComputeShader shader)
    {
        var vertices = new V3[17 * 17];
        var triangles = new List<int>();
        for (int y = 0; y < 17; y++)
            for (int x = 0; x < 17; x++)
            {
                int i = y * 17 + x;
                vertices[i] = new V3((x - 8) * .01f, (y - 8) * .01f, 0);
                if (x < 16 && y < 16)
                    triangles.AddRange(new[] { i, i + 1, i + 18, i, i + 18, i + 17 });
            }

        var input = new Surface(vertices, triangles.ToArray());
        V3 a = new V3(-.04f, -.04f, .004f), b = new V3(.04f, -.04f, .004f), c = new V3(-.04f, .04f, .004f);
        var source = new Surface(new[] { a, b, c, a, b, c }, new[] { 0, 1, 2, 3, 4, 5 });
        var solver = new Solver();
        float maximum = 0;
        int checks = 0;
        using (var target = new GpuTarget(shader, input, new Bvh(input)))
        using (var binding = new GpuBinding(shader, target, source))
        {
            target.Update(input, 1);
            foreach (bool polynomial in new[]
            {
                false,
                true
            }

            )
                for (int step = 0; step < 19; step++)
                {
                    int mask = step % 8;
                    var weights = new[]
                    {
                        (mask & 1) != 0 ? .000000001f : 0,
                        (mask & 2) != 0 ? .25f : 0,
                        (mask & 4) != 0 ? 1f : 0,
                        step < 8 ? 0 : 1f,
                        step < 8 ? 0 : 1f,
                        step < 8 ? 0 : 1f
                    };
                    var p = new Parameters
                    {
                        Pressure = true,
                        PressureProjection = step != 18,
                        Polynomial = polynomial,
                        Projection = .02f,
                        Smoothing = .2f,
                        Iterations = 2,
                        OuterFeather = .003f
                    };
                    var expected = solver.Evaluate(input, new Bvh(input), source, p, weights, null);
                    var actual = binding.Evaluate(source, p, weights, null);
                    if (actual.CoveredFaces != expected.CoveredFaces)
                        throw new Exception("clipped GPU coverage face count mismatch");
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        float error = (expected.Delta[i] - actual.Delta[i]).Length;
                        maximum = Math.Max(maximum, error);
                        if (error > 2e-7f || Math.Abs(expected.Preview[i] - actual.Preview[i]) > 2e-5f)
                            throw new Exception("clipped GPU/CPU mismatch mask " + mask + " step " + step + " at vertex " + i);
                    }

                    checks++;
                }

            var binary = new Parameters
            {
                Pressure = true,
                PressureProjection = true,
                Smoothing = 0,
                Iterations = 0
            };
            var corrected = binding.Evaluate(source, binary, new[] { 1f, 0f, 0f, 1f, 1f, 1f }, null);
            int point = Array.FindIndex(input.Positions, v => (v - new V3(.04f, -.04f, 0)).Length < 1e-6f);
            if (Math.Abs(corrected.Scalar[point] + binary.Depth) > 2e-7f)
                throw new Exception("zero tail still shadows active coat on GPU");
        }

        var curved = new Surface(vertices.Select(v => new V3(v.X, v.Y, 4 * v.X * v.X + 2 * v.Y * v.Y)).ToArray(), input.Triangles);
        var curvedSource = new Surface(new[] { new V3(-.04f, -.04f, .018f), new V3(.04f, -.04f, .026f), new V3(-.04f, .04f, .004f) }, new[] { 0, 1, 2 });
        var protection = Enumerable.Range(0, vertices.Length).Select(i => (i % 17) / 16f).ToArray();
        using (var target = new GpuTarget(shader, curved, new Bvh(curved)))
        using (var binding = new GpuBinding(shader, target, curvedSource))
        {
            target.Update(curved, 1);
            foreach (bool polynomial in new[]
            {
                false,
                true
            }

            )
                for (int mask = 0; mask < 8; mask++)
                {
                    var weights = new[]
                    {
                        (mask & 1) != 0 ? .25f : 0,
                        (mask & 2) != 0 ? .000000001f : 0,
                        (mask & 4) != 0 ? 1f : 0
                    };
                    var p = new Parameters
                    {
                        Pressure = true,
                        PressureProjection = true,
                        Polynomial = polynomial,
                        Projection = .08f,
                        Smoothing = .35f,
                        Iterations = 3,
                        Protection = true,
                        InvertProtection = (mask & 2) != 0
                    };
                    var expected = solver.Evaluate(curved, new Bvh(curved), curvedSource, p, weights, protection);
                    var actual = binding.Evaluate(curvedSource, p, weights, protection);
                    if (actual.CoveredFaces != expected.CoveredFaces)
                        throw new Exception("curved crop GPU coverage mismatch");
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        float error = (expected.Delta[i] - actual.Delta[i]).Length;
                        maximum = Math.Max(maximum, error);
                        if (error > 2e-7f || Math.Abs(expected.Preview[i] - actual.Preview[i]) > 2e-5f)
                            throw new Exception("curved crop GPU/CPU mismatch mask " + mask + " at vertex " + i);
                    }

                    checks++;
                }
        }

        return checks + " binary projection crop checks, flat/curved triangle/quad/empty, positive magnitude, smoothing/two curves/protection, cached mask and legacy switch; max displacement error " + maximum.ToString("G9") + "; excluded tail preserves active coat.";
    }

    static string FollowQueries(ComputeShader shader)
    {
        var vertices = new V3[17 * 17];
        var triangles = new List<int>();
        for (int y = 0; y < 17; y++)
            for (int x = 0; x < 17; x++)
            {
                float a = (x - 8) * .01f, b = (y - 8) * .01f;
                vertices[y * 17 + x] = new V3(a, b, (float)Math.Sin(x * .25) * .015f);
                if (x < 16 && y < 16)
                {
                    int i = y * 17 + x;
                    triangles.AddRange(new[] { i, i + 1, i + 18, i, i + 18, i + 17 });
                }
            }

        var input = new Surface(vertices, triangles.ToArray());
        var matrices = new[]
        {
            Matrix4x4.identity,
            Matrix4x4.TRS(new Vector3(.2f, -.1f, .3f), Quaternion.Euler(31, 19, -7), new Vector3(-1.7f, .4f, 2.1f)),
            Matrix4x4.Scale(new Vector3(.5f, 1.8f, -.9f)) * Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(17, -25, 40), Vector3.one)
        };
        float maximum = 0;
        int checkedHits = 0;
        using (var target = new GpuTarget(shader, input, new Bvh(input)))
        using (var query = new GpuFollowQuery(shader, target, 73))
        {
            for (int frame = 0; frame < 4; frame++)
            {
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i].Z += (float)Math.Sin(i * .16 + frame) * .001f;
                target.Update(input, frame);
                foreach (var matrix in matrices)
                {
                    var world = new Surface(vertices.Select(p => FleshSqueeze.Runtime.MeshData.V(matrix.MultiplyPoint3x4(FleshSqueeze.Runtime.MeshData.V(p)))).ToArray(), input.Triangles);
                    var bvh = new Bvh(world);
                    var points = new V3[73];
                    var hits = new SurfaceHit[73];
                    for (int i = 0; i < points.Length; i++)
                        points[i] = world.Positions[(i * 43) % vertices.Length] + new V3(.0031f, -.0017f, i % 5 == 0 ? .2f : .013f);
                    query.Nearest(points, matrix, .06f, hits);
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var expected = bvh.Nearest(points[i], .06f);
                        var actual = hits[i];
                        checkedHits++;
                        if (expected.Valid != actual.Valid)
                            throw new Exception("GPU follow range mismatch under transformed BVH");
                        if (!expected.Valid)
                            continue;
                        maximum = Math.Max(maximum, (actual.Position - expected.Position).Length);
                        if ((actual.Position - expected.Position).Length > 2e-6f || Math.Abs(actual.DistanceSquared - expected.DistanceSquared) > 2e-7f)
                            throw new Exception("GPU world follow query differs from exact CPU triangle query");
                    }
                }
            }
        }

        var degenerate = new Surface(new[] { V3.Zero, new V3(.1f, 0, 0), new V3(.2f, 0, 0) }, new[] { 0, 1, 2, 0, 1, 2 });
        using (var target = new GpuTarget(shader, degenerate, new Bvh(degenerate)))
        using (var query = new GpuFollowQuery(shader, target, 1))
        {
            var hits = new SurfaceHit[1];
            var points = new[]
            {
                new V3(.075f, .01f, 0)
            };
            target.Update(degenerate, 0);
            for (int frame = 0; frame < 3; frame++)
            {
                query.Nearest(points, Matrix4x4.identity, .05f, hits);
                if (hits[0].Face != 0 || (hits[0].Position - new V3(.075f, 0, 0)).Length > 1e-7f)
                    throw new Exception("GPU follow degenerate face / deterministic tie mismatch");
            }
        }

        return checkedHits + " world-space follow queries (curved, moving, negative/nonuniform/sheared transforms, range misses); max contact error " + maximum.ToString("G9") + "; degenerate/tie checks passed.";
    }
}
