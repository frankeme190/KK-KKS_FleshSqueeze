using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityStaticPerformance
{
#if KK
    const int BodyGrid = 254;
#else
    const int BodyGrid = 256;
#endif
    public static void Run(string directory, string label)
    {
        var lines = new List<string>
        {
            "Static animated host benchmark: " + ((BodyGrid + 1) * (BodyGrid + 1)) + " body / 16,641 source vertices per actor, four bones; 32 warmup + 128 measured frames. Engine CPU wall time only, not game FPS."
        };
        foreach (int count in new[]
        {
            1,
            2
        }

        )
            foreach (bool follow in new[]
            {
                false,
                true
            }

            )
            {
                Measure(count, follow, lines);
                File.WriteAllLines(Path.Combine(directory, "unity-static-performance-" + label + ".txt"), lines.ToArray());
            }

        File.WriteAllLines(Path.Combine(directory, "unity-static-performance-" + label + ".txt"), lines.ToArray());
    }

    static void Measure(int count, bool follow, List<string> lines)
    {
        UnityEngine.Debug.Log("Static benchmark W" + count + " follow=" + follow + " constructing");
        var root = new GameObject("static animation workload");
        var meshes = new List<Mesh>();
        var bones = new List<Transform[]>();
        var e = new Engine
        {
            GpuEnabled = true,
            Workers = 6,
            GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute")
        };
        try
        {
            var renderers = new List<Renderer>();
            for (int actor = 0; actor < count; actor++)
            {
                var set = new Transform[4];
                bones.Add(set);
                for (int i = 0; i < set.Length; i++)
                {
                    set[i] = new GameObject("bone").transform;
                    set[i].SetParent(root.transform);
                }

                for (int part = 0; part < 2; part++)
                {
                    var mesh = part == 0 ? UnityHostPerformance.Grid(BodyGrid, BodyGrid, -.5f, 1, 0, set) : UnityHostPerformance.Grid(128, 128, -.5f, 1, .003f, set);
                    meshes.Add(mesh);
                    var go = new GameObject("actor" + actor + "part" + part);
                    go.transform.SetParent(root.transform);
                    var r = go.AddComponent<SkinnedMeshRenderer>();
                    r.sharedMesh = mesh;
                    r.bones = set;
                    r.rootBone = set[0];
                    r.quality = SkinQuality.Bone4;
                    renderers.Add(r);
                }
            }

            e.Catalog.Refresh();
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var handles = new List<MeshHandle>();
            UnityEngine.Debug.Log("Static benchmark binding");
            for (int actor = 0; actor < count; actor++)
            {
                var b = e.Add(e.Catalog.Entries.Single(x => x.Renderer == renderers[actor * 2]), e.Catalog.Entries.Single(x => x.Renderer == renderers[actor * 2 + 1]));
                b.IgnoreVisibility = true;
                b.Parameters.Smoothing = 0;
                b.Parameters.Iterations = 0;
                b.Parameters.Width = .02f;
                b.Follow.Enabled = follow;
                b.Follow.Nodes = 128;
                b.Follow.Thickness = 0;
                e.State.Targets.Single(t => t.Id == b.TargetId).Static = true;
                handles.Add(e.Target(e.State.Targets.Single(t => t.Id == b.TargetId)));
                handles.Add(e.Handle(e.Catalog.Resolve(b.Source)));
            }

            var timing = new SampleWindow();
            int startBakes = 0, solves = 0, followSolves = 0, reads = 0, gc = 0;
            long peak = 0;
            UnityEngine.Debug.Log("Static benchmark starting frames");
            for (int frame = 0; frame < 160; frame++)
            {
                foreach (var set in bones)
                    for (int i = 0; i < set.Length; i++)
                    {
                        set[i].localPosition = new Vector3(Mathf.Sin(frame * .07f + i) * .015f, 0, 0);
                        set[i].localRotation = Quaternion.Euler(i * 3, Mathf.Sin(frame * .03f + i) * 20, 0);
                    }

                if (frame == 32)
                {
                    startBakes = handles.Sum(h => h.SamplerBakes);
                    gc = GC.CollectionCount(0);
                }

                var watch = Stopwatch.StartNew();
                e.Frame();
                if (frame % 32 == 0)
                    UnityEngine.Debug.Log("Static benchmark frame " + frame + " / refreshes=" + e.Static.Refreshes + " / solves=" + e.BodySolves + " / sampler=" + handles.Sum(h => h.SamplerBakes));
                if (e.LastError != null || e.Follow.Error != null)
                    throw new Exception(e.LastError ?? e.Follow.Error);
                if (frame >= 32)
                {
                    timing.Add(watch.Elapsed.TotalMilliseconds);
                    solves += e.BodySolves;
                    followSolves += e.Follow.Solves;
                    reads += e.OutputReadbacks + e.SolveReadbacks + e.Follow.QueryReadbacks;
                    peak = Math.Max(peak, GC.GetTotalMemory(false));
                }
            }

            lines.Add("W" + count + " / follow=" + follow + ": " + timing.Report() + "; extra sampler bakes " + (handles.Sum(h => h.SamplerBakes) - startBakes) + "; body solves " + solves + "; follow solves " + followSolves + "; readbacks " + reads + "; GC0 " + (GC.CollectionCount(0) - gc) + "; managed peak " + peak);
        }
        finally
        {
            e.Dispose();
            Object.DestroyImmediate(root);
            foreach (var mesh in meshes)
                Object.DestroyImmediate(mesh);
        }
    }
}
