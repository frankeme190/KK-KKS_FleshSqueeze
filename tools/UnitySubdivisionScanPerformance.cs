using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class UnitySubdivisionScanPerformance
{
    static readonly List<string> Rows = new List<string>();
    static readonly List<string> Phases = new List<string>(), SlowSlices = new List<string>();
    sealed class Phase
    {
        public double Main, Wall, Peak;
        public int Calls;
    }
    static string Csv(string value) { return "\"" + value.Replace("\"", "\"\"") + "\""; }
    static UnitySubdivisionScanPerformance()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("Subdivision26.Pending", false)) return;
            SessionState.SetBool("Subdivision26.Pending", false);
            EditorApplication.delayCall += Execute;
        };
    }
    public static void Run() { SessionState.SetBool("Subdivision26.Pending", true); EditorApplication.isPlaying = true; }
    static string Number(double value) { return value.ToString("F3", CultureInfo.InvariantCulture); }
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Execute()
    {
        var args = Environment.GetCommandLineArgs();
        string report = args[Array.IndexOf(args, "-subdivisionReport") + 1];
        Directory.CreateDirectory(report);
        try
        {
            Rows.Add("kind,iteration,level,input_vertices,input_faces,selected_faces,output_vertices,output_faces,total_ms,main_ms,peak_slice_ms,ticks,signature");
            Phases.Add("kind,parameter,status,main_ms,wall_ms,peak_ms,calls");
            SlowSlices.Add("kind,parameter,before_status,after_status,main_ms");
            Scan();
            bool commit = Array.IndexOf(args, "-subdivisionCommit") >= 0;
            bool newOnly = Array.IndexOf(args, "-subdivisionNewOnly") >= 0;
            bool defaultHistory = Array.IndexOf(args, "-subdivisionDefaultHistory") >= 0;
            if (!newOnly) for (int level = 1; level <= 3; level++) Build(level, false, commit, defaultHistory);
            if (typeof(MeshEditor).GetMethod("StartSubdivisionCuts") != null)
                for (int cuts = 1; cuts <= 3; cuts++) Build(cuts, true, commit, defaultHistory);
            File.WriteAllLines(Path.Combine(report, "performance.csv"), Rows.ToArray());
            File.WriteAllLines(Path.Combine(report, "phases.csv"), Phases.ToArray());
            File.WriteAllLines(Path.Combine(report, "slow-slices.csv"), SlowSlices.ToArray());
            File.WriteAllText(Path.Combine(report, "performance.txt"), "PASS Unity " + Application.unityVersion
                + " native subdivision/candidate and scoped catalog benchmark.\nSame 128x61 grid, 15616 input faces, 8937 selected faces, UV/normal/tangent/color/4 bones/2 shape frames/protection field; commit/undo/redo " + commit + "; new cuts only " + newOnly + "; history " + (defaultHistory ? "default 256" : "comparison 1024") + " MiB.\n");
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            File.WriteAllLines(Path.Combine(report, "performance.csv"), Rows.ToArray());
            File.WriteAllText(Path.Combine(report, "performance.txt"), "FAIL " + error);
            UnityEngine.Debug.LogException(error); EditorApplication.Exit(1);
        }
    }
    static void Scan()
    {
        var root = new GameObject("scoped scan benchmark");
        root.AddComponent<ChaControl>();
        var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.up, Vector3.right }, triangles = new[] { 0, 1, 2 } };
        try
        {
            for (int i = 0; i < 10000; i++)
            {
                var child = new GameObject("bone or empty " + i); child.transform.SetParent(root.transform, false);
                if (i < 300) { child.AddComponent<MeshFilter>().sharedMesh = mesh; child.AddComponent<MeshRenderer>(); }
            }
            var helper = new GameObject("helper"); helper.transform.SetParent(root.transform, false); helper.AddComponent<OwnedHelper>();
            helper.AddComponent<MeshFilter>().sharedMesh = mesh; helper.AddComponent<MeshRenderer>();
            var catalog = new Catalog(); catalog.SetDiscovery(new[] { root.transform });
            for (int pass = 0; pass < 6; pass++)
            {
                catalog.Refresh(); int ticks = 0; double main = 0, peak = 0;
                var total = Stopwatch.StartNew();
                while (catalog.Busy && ticks++ < 10000)
                {
                    var slice = Stopwatch.StartNew(); catalog.Tick(); main += slice.Elapsed.TotalMilliseconds;
                    peak = Math.Max(peak, slice.Elapsed.TotalMilliseconds);
                }
                Assert(!catalog.Busy && catalog.Entries.Count == 300, "Scope catalog must find exactly 300 non-helper meshes");
                Rows.Add("scan," + pass + ",0,0,0,0,300,0," + Number(total.Elapsed.TotalMilliseconds) + "," + Number(main) + "," + Number(peak) + "," + ticks + ",-");
            }
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
    }
    static Mesh Grid(Transform[] bones)
    {
        const int nx = 128, ny = 61;
        var p = new Vector3[(nx + 1) * (ny + 1)]; var uv = new Vector2[p.Length];
        var w = new BoneWeight[p.Length]; var t = new int[nx * ny * 6];
        for (int y = 0; y <= ny; y++) for (int x = 0; x <= nx; x++)
        {
            int i = y * (nx + 1) + x;
            p[i] = new Vector3(x * .003f, y * .003f, .005f * Mathf.Sin(x * .02f));
            uv[i] = new Vector2((float)x / nx, (float)y / ny);
            w[i] = new BoneWeight { boneIndex0 = 0, boneIndex1 = 1, boneIndex2 = 2, boneIndex3 = 3, weight0 = .4f, weight1 = .3f, weight2 = .2f, weight3 = .1f };
        }
        int k = 0;
        for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++)
        {
            int a = y * (nx + 1) + x;
            t[k++] = a; t[k++] = a + 1; t[k++] = a + nx + 1;
            t[k++] = a + 1; t[k++] = a + nx + 2; t[k++] = a + nx + 1;
        }
        var mesh = new Mesh { name = "15616 face regression fixture", vertices = p, triangles = t, uv = uv, uv2 = uv, boneWeights = w };
        mesh.bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray(); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), p.Length).ToArray();
        mesh.colors = Enumerable.Repeat(Color.cyan, p.Length).ToArray();
        var shape = p.Select(v => new Vector3(0, 0, .001f * v.x)).ToArray();
        mesh.AddBlendShapeFrame("native", 40, shape, new Vector3[p.Length], new Vector3[p.Length]);
        mesh.AddBlendShapeFrame("native", 100, shape, new Vector3[p.Length], new Vector3[p.Length]);
        return mesh;
    }
    static void Build(int level, bool cuts = false, bool commit = false, bool defaultHistory = false)
    {
        var root = new GameObject("subdivision performance fixture");
        var bones = new Transform[4];
        for (int i = 0; i < 4; i++) { bones[i] = new GameObject("bone" + i).transform; bones[i].SetParent(root.transform, false); }
        var mesh = Grid(bones);
        var sourceMesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } }; sourceMesh.RecalculateNormals();
        var body = root.AddComponent<SkinnedMeshRenderer>(); body.sharedMesh = mesh; body.bones = bones; body.rootBone = bones[0];
        var cloth = new GameObject("ct_cloth"); cloth.transform.SetParent(root.transform, false);
        cloth.AddComponent<MeshFilter>().sharedMesh = sourceMesh; var source = cloth.AddComponent<MeshRenderer>();
        var engine = new Engine { GpuEnabled = false }; var history = new History();
        if (!defaultHistory) history.MaxBytes = 1024L * 1024 * 1024;
        var editor = new MeshEditor(engine, history);
        try
        {
            engine.Catalog.SetDiscovery(new[] { root.transform }); while (engine.Catalog.Busy) engine.Catalog.Tick();
            var binding = engine.Add(engine.Catalog.Entries.Single(e => e.Renderer == body), engine.Catalog.Entries.Single(e => e.Renderer == source));
            binding.Enabled = false;
            var target = engine.State.Targets.Single(); var handle = engine.Target(target);
            binding.ProtectionId = engine.EnsureField(null, handle, 0).Id;
            var liveMesh = body.sharedMesh;
            var total = Stopwatch.StartNew();
            if (cuts)
                typeof(MeshEditor).GetMethod("StartSubdivisionCuts").Invoke(editor, new object[] { new[] { new MeshEditor.SubdivisionRequest { Mesh = target.Mesh, Faces = Enumerable.Range(0, 8937).ToArray() } }, level, "cut-benchmark" });
            else editor.StartSubdivision(target, Enumerable.Range(0, 8937).ToArray(), level);
            double main = total.Elapsed.TotalMilliseconds, peak = main; int ticks = 0;
            string kind = cuts ? "cuts" : "candidate";
            var phases = new Dictionary<string, Phase>();
            while (editor.Building && ticks++ < 120000)
            {
                string before = editor.Status;
                var slice = Stopwatch.StartNew(); editor.TickSubdivision();
                double ms = slice.Elapsed.TotalMilliseconds; main += ms; peak = Math.Max(peak, ms);
                Phase phase;
                if (!phases.TryGetValue(before, out phase)) phases.Add(before, phase = new Phase());
                phase.Main += ms; phase.Peak = Math.Max(phase.Peak, ms); phase.Calls++;
                if (ms >= 3) SlowSlices.Add(kind + "," + level + "," + Csv(before) + "," + Csv(editor.Status) + "," + Number(ms));
                System.Threading.Thread.Sleep(1);
                phase.Wall += slice.Elapsed.TotalMilliseconds;
            }
            Assert(editor.Prepared, "Candidate must complete: " + editor.Status);
            var historyBytes = typeof(MeshEditor).GetProperty("CandidateHistoryBytes");
            if (historyBytes != null)
            {
                long bytes = (long)historyBytes.GetValue(editor, null);
                Assert(bytes > 0 && bytes <= history.MaxBytes, "exact candidate history must fit configured budget before commit");
                Phases.Add("history," + level + "," + Csv(kind + "; bytes=" + bytes + "; budget=" + history.MaxBytes) + ",0,0,0,1");
            }
            double elapsed = total.Elapsed.TotalMilliseconds;
            object draft = typeof(MeshEditor).GetField("draft", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor);
            var items = (IList)draft.GetType().GetField("Items").GetValue(draft);
            var candidate = (Mesh)items[0].GetType().GetField("Mesh").GetValue(items[0]);
            var geometry = items[0].GetType().GetField("Geometry").GetValue(items[0]);
            var preparationTimes = geometry.GetType().GetField("PreparationMilliseconds");
            if (preparationTimes != null)
            {
                var times = (double[])preparationTimes.GetValue(geometry);
                var names = new[] { "adjacency/surfaces", "normal-incidence", "rest-shading", "BVH/clone" };
                for (int stage = 0; stage < times.Length; stage++)
                    Phases.Add((cuts ? "cuts-worker" : "candidate-worker") + "," + level + "," + Csv(names[stage]) + ",0," + Number(times[stage]) + ",0,1");
            }
            int faces = candidate.triangles.Length / 3;
            Assert(faces >= 6679 + 8937 * (cuts ? (level + 1) * (level + 1) : 1 << (level * 2)), "Candidate cannot omit selected children");
            Assert(body.sharedMesh == liveMesh, "Candidate does not replace the live renderer input");
            Rows.Add(kind + ",0," + level + "," + mesh.vertexCount + ",15616,8937," + candidate.vertexCount + "," + faces + "," + Number(elapsed)
                + "," + Number(main) + "," + Number(peak) + "," + ticks + "," + MeshData.Signature(candidate));
            foreach (var phase in phases)
                Phases.Add(kind + "," + level + "," + Csv(phase.Key) + "," + Number(phase.Value.Main) + "," + Number(phase.Value.Wall) + "," + Number(phase.Value.Peak) + "," + phase.Value.Calls);
            if (commit)
            {
                string signature = MeshData.Signature(candidate);
                CommitMeasure(kind + "-commit", level, () => editor.CommitSubdivision(), Rows);
                Assert(!editor.Prepared && engine.Target(engine.State.Targets.Single()).Signature == signature, "high density commit publishes the exact prepared mesh");
                CommitMeasure(kind + "-frame", level, () => { binding.Enabled = true; engine.Frame(); }, Rows);
                Assert(engine.LastError == null, "first post-commit frame must succeed: " + engine.LastError);
                Assert(engine.BodySolves == 1 && engine.Bindings.Values.All(b => b.Error == null), "post-commit measurement includes a successful live body solve");
                CommitMeasure(kind + "-undo", level, history.Undo, Rows);
                Assert(engine.Target(engine.State.Targets.Single()).Basis.vertexCount == mesh.vertexCount, "high density undo restores original topology");
                CommitMeasure(kind + "-redo", level, history.Redo, Rows);
                Assert(engine.Target(engine.State.Targets.Single()).Signature == signature, "high density redo preserves every attribute and signature");
            }
        }
        finally
        {
            editor.CancelSubdivision(); history.Clear(); engine.Dispose();
            Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); Object.DestroyImmediate(sourceMesh);
        }
    }
    static void CommitMeasure(string kind, int level, Action action, List<string> rows)
    {
        var watch = Stopwatch.StartNew(); action(); double ms = watch.Elapsed.TotalMilliseconds;
        rows.Add(kind + ",0," + level + ",0,0,0,0,0," + Number(ms) + "," + Number(ms) + "," + Number(ms) + ",1,-");
    }
}
