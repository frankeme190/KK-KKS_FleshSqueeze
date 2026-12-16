using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace KksJigglePhysics
{
    public static class JigglePerformanceChecks
    {
        const int WarmupFrames = 36, MeasuredFrames = 600;
        public static string Run(string directory)
        {
            var lines = new List<string>();
            lines.Add("Unity " + Application.unityVersion + "; isolated native CPU pipeline, not game FPS or GPU rendering time");
            lines.Add("68015 input/display vertices; 13231 influenced vertices before smoothing; static FleshSqueeze; no author picking/debug; " + WarmupFrames + " warmup + " + MeasuredFrames + " measured frames");
            lines.Add("source follow algorithm=" + Algorithm());
            foreach (bool smooth in new[] { false, true }) RunCase(directory, smooth, false, lines);
            RunCase(directory, false, true, lines);
            return string.Join("\n", lines.ToArray()) + "\n";
        }

        static FollowAlgorithm Algorithm()
        {
            string value = Environment.GetEnvironmentVariable("FS_JIGGLE_FOLLOW_ALGORITHM");
            if (string.IsNullOrEmpty(value) || value == "GlobalShell") return FollowAlgorithm.GlobalShell;
            if (value == "LegacyGraph") return FollowAlgorithm.LegacyGraph;
            throw new ArgumentException("Unknown performance fixture follow algorithm: " + value);
        }

        static void RunCase(string directory, bool smooth, bool fragmented, List<string> lines)
        {
            var priorStudio = Studio.Studio.Instance;
            var studio = new Studio.Studio(); Studio.Studio.Instance = studio;
            var priorPlugin = JigglePhysicsPlugin.Instance;
            var plugin = new JigglePhysicsPlugin(); JigglePhysicsPlugin.Instance = plugin;
            var root = new GameObject("performance character");
            var active = new GameObject("active bone").transform; active.SetParent(root.transform, false);
            var tip = new GameObject("active tip").transform; tip.SetParent(active, false); tip.localPosition = Vector3.up * .4f;
            var inactive = new GameObject("animated bone").transform; inactive.SetParent(root.transform, false);
            var body = root.AddComponent<SkinnedMeshRenderer>();
            Mesh original = Grid(root.transform, active, inactive, fragmented);
            var sourceMesh = new Mesh();
            sourceMesh.vertices = new[] { new Vector3(-1,-1,.008f), new Vector3(1,-1,.008f), new Vector3(0,2,.008f) };
            sourceMesh.triangles = new[] { 0,1,2 }; sourceMesh.RecalculateNormals(); sourceMesh.RecalculateBounds();
            var sourceObject = new GameObject("pressure source"); sourceObject.transform.SetParent(root.transform, false);
            sourceObject.AddComponent<MeshFilter>().sharedMesh = sourceMesh;
            var source = sourceObject.AddComponent<MeshRenderer>();
            body.sharedMesh = original; body.bones = new[] { active, inactive }; body.rootBone = active;
            body.quality = SkinQuality.Bone4;
            var cha = root.AddComponent<ChaControl>();
            studio.dicObjectCtrl.Add(40, new Studio.OCIChar { charInfo = cha, objectInfo = new Studio.ObjectInfo { dicKey = 40 }, treeNodeObject = root.AddComponent<Studio.TreeNodeObject>() });
            Engine engine = null;
            string name = fragmented ? "fragmented" : smooth ? "weight-smoothed" : "unprocessed";
            try
            {
                plugin.Runtime.ScanSelected();
                var character = plugin.Runtime.Characters[0];
                character.GetBoneSettings(JiggleTransformPath.Get(root.transform, active)).Enabled = true;
                var binding = character.Renderers.Single(r => r.SourceVertexCount == 68015);
                binding.Settings.RenderMode = JiggleRenderMode.PostSkinProxy;
                binding.Settings.WeightSmoothing = smooth ? JiggleWeightSmoothingMode.JiggleBones : JiggleWeightSmoothingMode.InterpolateOnly;
                binding.Settings.SmoothingIterations = 1;
                character.Rebuild();
                engine = new Engine { GpuEnabled = false, Workers = 1 };
                engine.Catalog.SetDiscovery(new[] { root.transform });
                while (engine.Catalog.Busy) engine.Catalog.Tick();
                var bodyEntry = engine.Catalog.Entries.Single(e => e.Renderer == body);
                var sourceEntry = engine.Catalog.Entries.Single(e => e.Renderer == source);
                var target = new TargetRecord { Static = true, Mesh = bodyEntry.Locator.Copy() };
                var link = new BindingRecord { TargetId = target.Id, Owner = target.Mesh.Owner, Scope = "scene", Source = sourceEntry.Locator.Copy(),
                    Parameters = new Parameters { Depth = .008f, Transition = .08f, Width = .2f, Projection = .5f, Iterations = 0, Smoothing = 0 },
                    Follow = new FollowSettings { Enabled = true, Algorithm = Algorithm(), Nodes = 16, Range = 5, Thickness = 0 } };
                engine.State.Targets.Add(target); engine.State.Bindings.Add(link);
                MeshInterop.EvaluateFrame = engine.Frame;
                MeshInterop.PresentationComplete = engine.RefreshPresentation;
                for (int f = 0; f < WarmupFrames; f++) Frame(plugin.Runtime, active, inactive, f);
                var handle = engine.Handle(bodyEntry);
                handle.PickNeeded = false; handle.DisplayNeeded = false;
                int refreshes = engine.Static.Refreshes, inputBakes = handle.SamplerBakes, displayBakes = handle.DisplayBakes;
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                int gen0 = GC.CollectionCount(0);
                var timings = new double[MeasuredFrames];
                double bake = 0, vertex = 0, upload = 0, surface = 0, fused = 0;
                double physics = 0, input = 0, flesh = 0, renderer = 0, snapshot = 0;
                int parallelPasses = 0, fusedVertices = 0;
                var watch = new Stopwatch();
                long heapBefore = GC.GetTotalMemory(false), peakHeap = heapBefore;
                for (int f = 0; f < timings.Length; f++)
                {
                    watch.Restart(); Frame(plugin.Runtime, active, inactive, f + WarmupFrames); watch.Stop();
                    timings[f] = watch.Elapsed.TotalMilliseconds;
                    var p = plugin.Runtime.Performance;
                    bake += p.BakeMilliseconds; vertex += p.VertexMilliseconds; upload += p.UploadMilliseconds;
                    surface += p.SurfaceMilliseconds; physics += p.SimulationMilliseconds; input += p.InputMilliseconds;
                    flesh += p.FleshSqueezeMilliseconds; renderer += p.RendererMilliseconds; snapshot += p.SnapshotMilliseconds;
                    parallelPasses += p.ParallelPasses;
#if JIGGLE_FUSED_SURFACE
                    fused += p.FusedSurfaceMilliseconds; fusedVertices += p.FusedSurfaceVertices;
#endif
                    peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false));
                    if (!string.IsNullOrEmpty(p.LastError) || !string.IsNullOrEmpty(engine.LastError))
                        throw new Exception("Performance fixture runtime error: " + p.LastError + " / " + engine.LastError);
                    if (engine.BodySolves != 0 || engine.Follow.Solves != 0)
                        throw new Exception("Static intent unexpectedly solved while only bones moved");
                }
                if (engine.Static.Refreshes != refreshes || handle.SamplerBakes != inputBakes || handle.DisplayBakes != displayBakes)
                    throw new Exception("Static motion invalidated owned geometry sampling cache");
                var runtimeMesh = (Mesh)typeof(JiggleRendererBinding).GetField("_runtimeMesh", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(binding);
                WriteSurface(Path.Combine(directory, name + "-surface.bin"), runtimeMesh);
                File.WriteAllLines(Path.Combine(directory, name + "-frames.csv"), new[] { "frame,total_ms" }
                    .Concat(timings.Select((value, index) => index + "," + value.ToString("0.000000", CultureInfo.InvariantCulture))).ToArray());
                double average = timings.Average(); Array.Sort(timings);
                lines.Add(name + ": input=" + binding.SourceVertexCount + " display=" + binding.VertexCount + " affected=" + binding.AffectedVertexCount
                    + " avg_ms=" + N(average) + " p95_ms=" + N(timings[(int)Math.Ceiling(MeasuredFrames * .95) - 1]) + " p99_ms=" + N(timings[(int)Math.Ceiling(MeasuredFrames * .99) - 1])
                    + " bake_ms=" + N(bake / MeasuredFrames) + " surface_ms=" + N(surface / MeasuredFrames)
                    + " fused_ms=" + N(fused / MeasuredFrames) + " vertex_ms=" + N(vertex / MeasuredFrames) + " upload_ms=" + N(upload / MeasuredFrames)
                    + " physics_ms=" + N(physics / MeasuredFrames) + " input_ms=" + N(input / MeasuredFrames) + " flesh_ms=" + N(flesh / MeasuredFrames)
                    + " renderer_ms=" + N(renderer / MeasuredFrames) + " snapshot_ms=" + N(snapshot / MeasuredFrames)
                    + " parallel_passes=" + N((double)parallelPasses / MeasuredFrames) + " fused_vertices=" + N((double)fusedVertices / MeasuredFrames)
                    + " gen0=" + (GC.CollectionCount(0) - gen0) + " managed_peak_delta_bytes=" + (peakHeap - heapBefore)
                    + " static_solves=0 static_input_bakes=0 static_display_bakes=0");
            }
            finally
            {
                MeshInterop.EvaluateFrame = null; MeshInterop.PresentationComplete = null;
                if (engine != null) engine.Dispose();
                plugin.Runtime.Clear(); JigglePhysicsPlugin.Instance = priorPlugin;
                Studio.Studio.Instance = priorStudio;
                MeshData.Destroy(original); MeshData.Destroy(sourceMesh); MeshData.Destroy(root);
            }
        }

        static void Frame(JiggleRuntime runtime, Transform active, Transform inactive, int frame)
        {
            active.localRotation = Quaternion.Euler(4f * Mathf.Sin(frame * .07f), 8f * Mathf.Sin(frame * .045f), 3f * Mathf.Cos(frame * .051f));
            inactive.localRotation = Quaternion.Euler(0, 2f * Mathf.Sin(frame * .03f), 0);
            runtime.Update(1f / 60, false);
        }

        static Mesh Grid(Transform root, Transform active, Transform inactive, bool fragmented)
        {
            const int count = 68015, width = 257;
            var mesh = new Mesh { name = "68015 body CPU benchmark", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            var p = new Vector3[count]; var n = new Vector3[count]; var t = new Vector4[count]; var w = new BoneWeight[count];
            for (int i = 0; i < count; i++)
            {
                float x = (i % width) / 256f - .5f, y = (i / width) / 264f - .5f;
                p[i] = new Vector3(x, y, .002f * Mathf.Sin(x * 8));
                n[i] = new Vector3(-.016f * Mathf.Cos(x * 8), 0, 1).normalized;
                t[i] = new Vector4(n[i].z, 0, -n[i].x, 1);
                bool affected = fragmented ? (long)(i + 1) * 13231 / count != (long)i * 13231 / count : i < 13231;
                w[i] = affected ? new BoneWeight { boneIndex0 = 0, weight0 = .65f, boneIndex1 = 1, weight1 = .35f }
                    : new BoneWeight { boneIndex0 = 1, weight0 = 1 };
            }
            var triangles = new List<int>();
            for (int i = 0; i + width + 1 < count; i++)
                if (i % width != width - 1) { triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + width); triangles.Add(i + 1); triangles.Add(i + width + 1); triangles.Add(i + width); }
            mesh.vertices = p; mesh.normals = n; mesh.tangents = t; mesh.triangles = triangles.ToArray(); mesh.boneWeights = w;
            mesh.bindposes = new[] { active.worldToLocalMatrix * root.localToWorldMatrix, inactive.worldToLocalMatrix * root.localToWorldMatrix };
            mesh.RecalculateBounds(); return mesh;
        }

        static string N(double value) { return value.ToString("0.000", CultureInfo.InvariantCulture); }
        static void WriteSurface(string path, Mesh mesh)
        {
            using (var file = new BinaryWriter(File.Create(path)))
            {
                file.Write(mesh.vertexCount);
                foreach (var v in mesh.vertices) { file.Write(v.x); file.Write(v.y); file.Write(v.z); }
                foreach (var v in mesh.normals) { file.Write(v.x); file.Write(v.y); file.Write(v.z); }
                foreach (var v in mesh.tangents) { file.Write(v.x); file.Write(v.y); file.Write(v.z); file.Write(v.w); }
            }
        }
    }
}
