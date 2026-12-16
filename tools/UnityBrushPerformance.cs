using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityBrushPerformance
{
    public static void Run(string directory, string label)
    {
        var lines = new List<string>
        {
            "Isolated Unity 2019.4 brush workload; 66,049 body vertices / 16,641 source vertices; 16 warmup + 80 samples. CPU exact, static target; camera.Render measures submission and CPU, not game FPS."
        };
        var root = new GameObject("brush profile");
        var body = UnityHostPerformance.Grid(256, 256, -.5f, 1, 0, new Transform[0]);
        var source = UnityHostPerformance.Grid(128, 128, -.5f, 1, .003f, new Transform[0]);
        var cameraGo = new GameObject("brush profile camera");
        var camera = cameraGo.AddComponent<Camera>();
        var rt = new RenderTexture(512, 512, 24);
        rt.Create();
        camera.targetTexture = rt;
        camera.rect = new Rect(0, 0, 1, 1);
        camera.aspect = 1;
        camera.orthographic = true;
        camera.orthographicSize = .6f;
        camera.transform.position = new Vector3(0, 0, 2);
        camera.transform.rotation = Quaternion.Euler(0, 180, 0);
        cameraGo.tag = "MainCamera";
        bool gpu = label.EndsWith("gpu");
        lines[0] = lines[0].Replace("CPU exact", gpu ? "GPU enabled, same-frame CPU readback" : "CPU exact");
        var engine = new Engine
        {
            GpuEnabled = gpu,
            GpuShader = gpu ? AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute") : null,
            BackendStatus = gpu ? "GPU enabled by isolated fixture; see actual solve counters" : "CPU 精确"
        };
        var paint = new PaintSession(engine, new History())
        {
            Radius = .12f,
            Falloff = 2,
            Strength = .5f
        };
        var overlay = new Overlay
        {
            Paint = paint,
            WeightShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader")
        };
        Camera.onPostRender += overlay.Render;
        try
        {
            var targetRenderer = Part(root, "body", body);
            var sourceRenderer = Part(root, "source", source);
            engine.Catalog.Refresh();
            while (engine.Catalog.Busy)
                engine.Catalog.Tick();
            var binding = engine.Add(engine.Catalog.Entries.Single(e => e.Renderer == targetRenderer), engine.Catalog.Entries.Single(e => e.Renderer == sourceRenderer));
            binding.IgnoreVisibility = true;
            binding.Parameters.Smoothing = 0;
            binding.Parameters.Iterations = 0;
            binding.Parameters.Width = .015f;
            binding.Parameters.Transition = .012f;
            binding.Parameters.Projection = .05f;
            lines.Add("Pressure purpose: " + (binding.Parameters.PressureProjection ? "binary projection crop" : "legacy attenuation") + "; realtime deformation toggle " + paint.RealtimeUpdates + "; release commit when off.");
            var target = engine.State.Targets.Single();
            target.Static = true;
            foreach (var kind in new[]
            {
                PaintField.Protection,
                PaintField.Pressure
            }

            )
            {
                paint.Begin(binding, kind, true);
                overlay.Handle = paint.Handle;
                overlay.Values = paint.Values;
                foreach (string mode in new[]
                {
                    "hover stationary",
                    "hover moving",
                    "held stationary",
                    "held moving"
                }

                )
                {
                    paint.ReleasePointer();
                    paint.Tool = 2;
                    paint.SetValue = .5f;
                    var total = new SampleWindow();
                    var author = new SampleWindow();
                    var solver = new SampleWindow();
                    var render = new SampleWindow();
                    long footprint = 0;
                    int gc = GC.CollectionCount(0), colors = overlay.ColorUploads, queries = paint.VisibilityQueries, spatial = paint.SpatialRebuilds, gpuSolves = 0;
                    for (int i = 0; i < 96; i++)
                    {
                        var watch = Stopwatch.StartNew();
                        engine.Frame();
                        gpuSolves += engine.GpuBodySolves;
                        paint.Handle.Capture();
                        double frameMs = watch.Elapsed.TotalMilliseconds;
                        bool moving = mode.EndsWith("moving");
                        float x = moving ? -.3f + i % 17 * .035f : 0;
                        Vector2 position = camera.WorldToScreenPoint(new Vector3(x, 0, 0));
                        bool held = mode.StartsWith("held");
                        paint.SetValue = moving ? (i % 2 == 0 ? .25f : .75f) : .5f;
                        var part = Stopwatch.StartNew();
                        paint.Process(camera, new AuthorInput { Position = position, Down = held && i == 0, Held = held });
                        overlay.Values = paint.Values;
                        double authorMs = part.Elapsed.TotalMilliseconds;
                        part.Restart();
                        camera.Render();
                        double renderMs = part.Elapsed.TotalMilliseconds;
                        if (!paint.HasHit)
                            throw new Exception("profile ray misses active mesh: " + kind + " / " + mode);
                        if (i >= 16)
                        {
                            total.Add(watch.Elapsed.TotalMilliseconds);
                            solver.Add(frameMs);
                            author.Add(authorMs);
                            render.Add(renderMs);
                            footprint += paint.Preview.Count;
                        }
                    }

                    lines.Add(kind + " / " + mode + ": total " + total.Report() + "; author " + author.Report() + "; engine/capture " + solver.Report() + "; render " + render.Report() + "; footprint vertices " + (footprint / 80.0).ToString("F0") + "; colors " + (overlay.ColorUploads - colors) + "; visibility rays " + (paint.VisibilityQueries - queries) + "; spatial rebuilds " + (paint.SpatialRebuilds - spatial) + "; GPU body solves " + gpuSolves + "; GC0 " + (GC.CollectionCount(0) - gc));
                }

                paint.Dispose();
            }

            lines.Add(("backend status: " + engine.BackendStatus + "; last error: " + engine.LastError).TrimEnd());
            File.WriteAllLines(Path.Combine(directory, "unity-brush-performance-" + label + ".txt"), lines.ToArray());
        }
        finally
        {
            Camera.onPostRender -= overlay.Render;
            paint.Dispose();
            overlay.Dispose();
            engine.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(cameraGo);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(body);
            Object.DestroyImmediate(source);
        }
    }

    static Renderer Part(GameObject root, string name, Mesh mesh)
    {
        var part = new GameObject(name);
        part.transform.SetParent(root.transform);
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        return part.AddComponent<MeshRenderer>();
    }
}
