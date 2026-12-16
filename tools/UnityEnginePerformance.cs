using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using UnityEngine;
using UnityEditor;
using Object = UnityEngine.Object;

public static class UnityEnginePerformance
{
    public static void Run(string directory)
    {
        var lines = new List<string>
        {
            "Isolated Unity 2019.4.9f1 Engine GPU benchmark; W1=1 target/2 bindings, W2=2 targets/4 bindings.",
            "Each target: 40401 vertices, 4 bones. Each source: 4141 vertices. Shared source input per target. 64 warmup + 512 samples.",
            "Baseline is BakeMesh only (same target/source); excludes game animation and rendering. Delta is Engine frame mean minus baseline mean, not a game FPS measurement.",
            "Stage timings are CPU wall time, including synchronization waits. GPU execution time is NOT inferred from dispatch submission time."
        };
        for (int count = 1; count <= 2; count++)
            Measure(count, lines);
        File.WriteAllLines(Path.Combine(directory, "unity-engine-performance.txt"), lines.ToArray());
        lines = new List<string>
        {
            "Source follow enabled. Same W1/W2 grids, animated four-bone input and 64 warmup + 512 measured frames as base Engine test.",
            "Both bindings drive the same source once. 256 node budget, 6 iterations, soft preserve 0.35, thickness 1, volume 0.",
            "Synthetic isolated host; baseline BakeMesh only. Engine values include follow. This is not game frame rate."
        };
        for (int count = 1; count <= 2; count++)
            Measure(count, lines, true);
        File.WriteAllLines(Path.Combine(directory, "unity-follow-performance.txt"), lines.ToArray());
    }

    public static void FollowProfile(string directory)
    {
        var lines = new List<string>
        {
            "Reliability polish diagnostic profile: 16 warmup + 64 measured frames each, W1/W2, legacy vs stable contact/balanced material constraints.",
            "40k body vertices and 4k source vertices per actor; CPU timings include GPU waits, original polynomial and source material defaults enabled. Isolated synthetic host, not game FPS."
        };
        foreach (bool enhanced in new[] { false, true })
            for (int count = 1; count <= 2; count++)
            {
                lines.Add("Follow policy " + (enhanced ? "stable / balanced" : "legacy"));
                Measure(count, lines, true, true, enhanced);
            }
        File.WriteAllLines(Path.Combine(directory, "unity-follow-profile.txt"), lines.ToArray());
    }

    static void Measure(int count, List<string> lines, bool follow = false, bool quick = false, bool enhanced = false)
    {
        UnityEngine.Debug.Log("Engine benchmark W" + count + " constructing");
        var root = new GameObject("Engine performance fixture");
        var e = new Engine
        {
            GpuEnabled = true,
            Workers = 6
        };
        e.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
        var meshes = new List<Mesh>();
        var renderers = new List<SkinnedMeshRenderer>();
        var boneSets = new List<Transform[]>();
        var scratch = new Mesh();
        try
        {
            for (int actor = 0; actor < count; actor++)
            {
                var bones = new Transform[4];
                boneSets.Add(bones);
                for (int i = 0; i < 4; i++)
                {
                    bones[i] = new GameObject("bone").transform;
                    bones[i].SetParent(root.transform);
                }

                for (int part = 0; part < 2; part++)
                {
                    var mesh = part == 0 ? UnityHostPerformance.Grid(200, 200, -.5f, 1, 0, bones) : UnityHostPerformance.Grid(100, 40, -.04f, .08f, .003f, bones);
                    meshes.Add(mesh);
                    var go = new GameObject("actor" + actor + "part" + part);
                    go.transform.SetParent(root.transform);
                    var r = go.AddComponent<SkinnedMeshRenderer>();
                    r.sharedMesh = mesh;
                    r.bones = bones;
                    r.rootBone = bones[0];
                    r.quality = SkinQuality.Bone4;
                    r.enabled = false;
                    renderers.Add(r);
                }
            }

            int scans = 0;
            while (e.Catalog.Busy && scans++ < 10000)
                e.Catalog.Tick();
            if (e.Catalog.Busy)
                throw new Exception("Performance catalog did not finish");
            UnityEngine.Debug.Log("Engine benchmark W" + count + " binding");
            for (int actor = 0; actor < count; actor++)
            {
                var t = new TargetRecord
                {
                    Static = false,
                    Mesh = e.Catalog.Entries.Single(x => x.Renderer == renderers[actor * 2]).Locator.Copy()
                };
                e.State.Targets.Add(t);
                for (int source = 0; source < 2; source++)
                    e.State.Bindings.Add(new BindingRecord { TargetId = t.Id, Owner = t.Mesh.Owner, Source = e.Catalog.Entries.Single(x => x.Renderer == renderers[actor * 2 + 1]).Locator.Copy(), Scope = "scene", IgnoreVisibility = true, Parameters = new Parameters { Transition = .015f, Width = .02f }, Follow = new FollowSettings { Enabled = follow, StableContact = enhanced, BalancedConstraints = enhanced } });
            }

            var baseTiming = new SampleWindow();
            var timing = new SampleWindow();
            var following = new SampleWindow();
            var followStages = Enumerable.Range(0, 10).Select(i => new SampleWindow()).ToArray();
            var stages = Enumerable.Range(0, 5).Select(i => new SampleWindow()).ToArray();
            var outputStages = Enumerable.Range(0, 3).Select(i => new SampleWindow()).ToArray();
            var watch = new Stopwatch();
            int gc = 0;
            long peak = 0, nativePeak = 0;
            double baseline = 0, total = 0;
            int warmup = quick ? 16 : 64, samples = quick ? 64 : 512;
            for (int frame = 0; frame < warmup + samples; frame++)
            {
                if (frame % 128 == 0)
                    UnityEngine.Debug.Log("Engine benchmark W" + count + " frame " + frame);
                if (frame == warmup)
                    gc = GC.CollectionCount(0);
                foreach (var bones in boneSets)
                    for (int i = 0; i < 4; i++)
                        bones[i].localRotation = Quaternion.Euler(Mathf.Sin(frame * .03f + i) * 2, 0, 0);
                watch.Restart();
                foreach (var r in renderers)
                    r.BakeMesh(scratch);
                double before = watch.Elapsed.TotalMilliseconds;
                e.Frame();
                if (e.LastError != null)
                    throw new Exception("Engine benchmark: " + e.LastError);
                if (frame >= warmup)
                {
                    baseTiming.Add(before);
                    timing.Add(e.LastMilliseconds);
                    following.Add(e.Follow.Milliseconds);
                    for (int stage = 0; stage < followStages.Length; stage++)
                        followStages[stage].Add(e.Follow.StageMilliseconds[stage]);
                    for (int stage = 0; stage < stages.Length; stage++)
                        stages[stage].Add(e.StageMilliseconds[stage]);
                    for (int stage = 0; stage < outputStages.Length; stage++)
                        outputStages[stage].Add(e.State.Targets.Sum(t => e.Target(t).GpuOutputTimes[stage]));
                    baseline += before;
                    total += e.LastMilliseconds;
                    peak = Math.Max(peak, GC.GetTotalMemory(false));
                    nativePeak = Math.Max(nativePeak, UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
                }
            }

            lines.Add("W" + count + " baseline: " + baseTiming.Report());
            lines.Add("W" + count + " Engine: " + timing.Report() + "; incremental mean " + ((total - baseline) / samples).ToString("F3") + " ms; solve readbacks " + e.SolveReadbacks + "; follow contact readbacks " + e.Follow.QueryReadbacks + "; final output readbacks " + e.OutputReadbacks + "; measured process GC0 " + (GC.CollectionCount(0) - gc) + "; managed peak " + peak + " bytes; Unity allocated peak " + nativePeak + " bytes");
            if (follow)
                lines.Add("W" + count + " follow stage: " + following.Report() + "; receivers " + e.Follow.Count + "; actual nodes " + e.Follow.Metrics.Sum(m => m.Nodes));
            if (follow)
            {
                string[] followNames =
                {
                    "body snapshots",
                    "source world",
                    "graph/fields",
                    "contacts",
                    "deform",
                    "source output",
                    "node solve",
                    "vertex expansion",
                    "material constraints",
                    "validation/metrics"
                };
                for (int i = 0; i < followStages.Length; i++)
                    lines.Add("W" + count + " follow " + followNames[i] + ": " + followStages[i].Report());
            }

            string[] names =
            {
                "resolve",
                "capture",
                "source preparation",
                "solve submission",
                "final output / synchronization"
            };
            for (int stage = 0; stage < stages.Length; stage++)
                lines.Add("W" + count + " " + names[stage] + ": " + stages[stage].Report());
            string[] outputNames =
            {
                "readback wait (includes preceding GPU work)",
                "CPU unpack/shading",
                "native Mesh write/bounds/picking"
            };
            for (int stage = 0; stage < outputStages.Length; stage++)
                lines.Add("W" + count + " " + outputNames[stage] + ": " + outputStages[stage].Report());
            e.Enabled = false;
            e.Frame();
            var disabled = new SampleWindow();
            for (int frame = 0; frame < 512; frame++)
            {
                e.Frame();
                disabled.Add(e.LastMilliseconds);
            }

            lines.Add("W" + count + " disabled idle: " + disabled.Report() + "; readbacks " + (e.SolveReadbacks + e.OutputReadbacks));
        }
        finally
        {
            e.Dispose();
            Object.DestroyImmediate(root);
            foreach (var mesh in meshes)
                Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(scratch);
        }
    }
}
