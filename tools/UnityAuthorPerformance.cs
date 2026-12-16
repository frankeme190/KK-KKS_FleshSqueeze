using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Persistence;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityAuthorPerformance
{
    public static void Run(string directory)
    {
        var lines = new List<string>
        {
            "Isolated Unity author workload: 20x20, " + UnityMeshApi.UvChannels + " UV channels, 12 native shape frames, 2 subdivision levels; 16 warmup + 96 idle/edit samples. CPU wall times, excludes game animation/rendering; not game FPS."
        };
        var root = new GameObject("author performance");
        var mesh = UnityHostPerformance.Grid(20, 20, -.5f, 1, 0, new Transform[0]);
        var source = UnityHostPerformance.Grid(20, 8, -.04f, .08f, .003f, new Transform[0]);
        for (int uv = 0; uv < UnityMeshApi.UvChannels; uv++)
            mesh.SetUVs(uv, mesh.vertices.Select(p => new Vector4(p.x, p.y, uv, .5f)).ToList());
        for (int shape = 0; shape < 12; shape++)
            mesh.AddBlendShapeFrame("native" + shape, 100, new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount]);
        var e = new Engine
        {
            GpuEnabled = false
        };
        var history = new History();
        var editor = new MeshEditor(e, history);
        var paint = new PaintSession(e, history, editor.Selections);
        var overlay = new Overlay();
        var cameraGo = new GameObject("author performance camera");
        cameraGo.tag = "MainCamera";
        var camera = cameraGo.AddComponent<Camera>();
        var rt = new RenderTexture(256, 256, 16);
        camera.targetTexture = rt;
        camera.transform.position = new Vector3(0, 0, -2);
        cameraGo.AddComponent<AuthorOverlayProbe>().View = overlay;
        try
        {
            var target = Part(root, "body", mesh);
            var cloth = Part(root, "cloth", source);
            e.Catalog.Refresh();
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var b = e.Add(e.Catalog.Entries.Single(x => x.Renderer == target), e.Catalog.Entries.Single(x => x.Renderer == cloth));
            b.IgnoreVisibility = true;
            var t = e.State.Targets.Single();
            if (MeshData.Signature(mesh) != UnityLegacySignature.Signature(mesh))
                throw new Exception("input signature changed");
            t.Static = true;
            e.Frame();
            var watch = Stopwatch.StartNew();
            editor.StartSubdivision(t, Enumerable.Range(0, mesh.triangles.Length / 3).ToArray(), 2);
            var ticks = new SampleWindow();
            while (editor.Building)
            {
                var tick = Stopwatch.StartNew();
                editor.TickSubdivision();
                ticks.Add(tick.Elapsed.TotalMilliseconds);
                System.Threading.Thread.Sleep(1);
            }

            lines.Add("candidate wall " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms; tick " + ticks.Report());
            watch.Restart();
            editor.CommitSubdivision();
            t = e.State.Targets.Single();
            b = e.State.Bindings.Single();
            lines.Add("commit " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms; vertices " + e.Target(t).Rest.Positions.Length);
            lines.Add("prepare stages ms: validate/signatures, surfaces/weld, BVH/regions, buffers/shading, bones = " + string.Join(" / ", e.Target(t).PrepareTimes.Select(v => v.ToString("F3")).ToArray()));
            if (e.Target(t).Signature != UnityLegacySignature.Signature(e.Target(t).Basis))
                throw new Exception("subdivision signature changed");
            paint.Begin(b, false, true);
            overlay.Handle = paint.Handle;
            overlay.Values = paint.Field.Values;
            overlay.Paint = paint;
            var idle = new SampleWindow();
            var edit = new SampleWindow();
            int gc = GC.CollectionCount(0);
            for (int i = 0; i < 112; i++)
            {
                watch.Restart();
                e.Frame();
                camera.Render();
                if (i >= 16)
                    idle.Add(watch.Elapsed.TotalMilliseconds);
            }

            for (int i = 0; i < 112; i++)
            {
                watch.Restart();
                paint.Fill(i % 2 == 0 ? .5f : .6f);
                e.Frame();
                camera.Render();
                if (i >= 16)
                    edit.Add(watch.Elapsed.TotalMilliseconds);
            }

            lines.Add("painting idle " + idle.Report() + "; field edit " + edit.Report() + "; GC0 " + (GC.CollectionCount(0) - gc));
            paint.Dispose();
            var copied = new GameObject("copy");
            copied.transform.SetParent(root.transform);
            var copyRenderer = Part(copied, "body", mesh);
            Part(copied, "cloth", source);
            var store = new Store(e);
            var data = store.Select(x => true, x => true, x => true);
            e.Catalog.Refresh();
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            data.Targets[0].Mesh = e.Catalog.Entries.Single(x => x.Renderer == copyRenderer).Locator.Copy();
            data.Bindings[0].Owner = data.Targets[0].Mesh.Owner;
            data.Bindings[0].Source = e.Catalog.Entries.Single(x => x.Renderer.transform.parent == copied.transform && x.Renderer.name == "cloth").Locator.Copy();
            watch.Restart();
            store.LoadScene(data, false, new[] { data.Targets[0].Mesh.Owner });
            double load = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            e.Frame();
            double first = watch.Elapsed.TotalMilliseconds;
            var restoration = new SampleWindow();
            restoration.Add(first);
            int frames = 1;
            while (e.State.Targets.Any(x => MeshData.Get(e.Catalog.Resolve(x.Mesh).Renderer).vertexCount != 6561) && frames < 10000)
            {
                var tick = Stopwatch.StartNew();
                e.Frame();
                frames++;
                restoration.Add(tick.Elapsed.TotalMilliseconds);
            }

            lines.Add("copy merge " + load.ToString("F3") + " ms; first frame " + first.ToString("F3") + " ms; restore wall " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms / " + frames + " frames; managed " + GC.GetTotalMemory(false));
            lines.Add("copy restore slices " + restoration.Report());
            var saved = store.Pack(e.State);
            e.Release();
            var cleared = new DocumentState();
            e.State = cleared;
            watch.Restart();
            store.QueueScene(saved, new Dictionary<string, string>(), false);
            double queue = watch.Elapsed.TotalMilliseconds;
            var commits = new SampleWindow();
            while (store.Loading)
            {
                var tick = Stopwatch.StartNew();
                store.TickLoads();
                commits.Add(tick.Elapsed.TotalMilliseconds);
                System.Threading.Thread.Sleep(1);
            }

            double decode = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            UnityRebuildTests.Ready(e);
            lines.Add("saved scene: queue " + queue.ToString("F3") + " ms; decode/commit wall " + decode.ToString("F3") + " ms; main load ticks " + commits.Report() + "; rebuild wall " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms; rebuild slices " + e.RebuildTiming.Report());
            if (frames >= 10000 || e.LastError != null)
                throw new Exception("copy rebuild: " + e.LastError);
        }
        finally
        {
            paint.Dispose();
            overlay.Dispose();
            editor.CancelSubdivision();
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(cameraGo);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(source);
        }

        string[] args = Environment.GetCommandLineArgs();
        int label = Array.IndexOf(args, "-fleshProfileLabel");
        File.WriteAllLines(Path.Combine(directory, "unity-author-performance-" + (label >= 0 ? args[label + 1] : "current") + ".txt"), lines.ToArray());
    }

    static Renderer Part(GameObject parent, string name, Mesh mesh)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        return go.AddComponent<MeshRenderer>();
    }
}

public sealed class AuthorOverlayProbe : MonoBehaviour
{
    public Overlay View;
    void OnPostRender()
    {
        View.Render(GetComponent<Camera>());
    }
}
