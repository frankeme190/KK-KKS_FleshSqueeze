using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEngine;

namespace KksJigglePhysics
{
    public static class PreviewPerformanceChecks
    {
        const int Warmup = 24, Frames = 180;
        public static string Run(string directory, bool baseline)
        {
            var results = new List<string>();
            results.Add("Unity " + Application.unityVersion + "; 68015 vertices, static FleshSqueeze, preview on, wire off; " + Warmup + " warmup + " + Frames + " measured frames/case");
            results.Add("Synchronous native CPU update + camera.Render submission; isolated fixture, not game FPS or full GPU frame time. Exact production sources recorded in sources.json.");
            foreach (bool jiggle in new[] { false, true })
                foreach (string motion in new[] { "idle", "camera", "bones" })
                    RunCase(directory, baseline, jiggle, motion, results);
            return string.Join("\n", results.ToArray()) + "\n";
        }

        static void RunCase(string directory, bool baseline, bool jiggle, string motion, List<string> results)
        {
            var priorStudio = Studio.Studio.Instance;
            var studio = new Studio.Studio(); Studio.Studio.Instance = studio;
            var priorPlugin = JigglePhysicsPlugin.Instance;
            var plugin = new JigglePhysicsPlugin(); JigglePhysicsPlugin.Instance = plugin;
            var root = new GameObject("preview performance character");
            var active = new GameObject("active bone").transform; active.SetParent(root.transform, false);
            var tip = new GameObject("active tip").transform; tip.SetParent(active, false); tip.localPosition = Vector3.up * .4f;
            var inactive = new GameObject("animated bone").transform; inactive.SetParent(root.transform, false);
            var body = root.AddComponent<SkinnedMeshRenderer>();
            var original = (Mesh)typeof(JigglePerformanceChecks).GetMethod("Grid", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { root.transform, active, inactive, false });
            body.sharedMesh = original; body.bones = new[] { active, inactive }; body.rootBone = active;
            body.quality = SkinQuality.Bone4; body.updateWhenOffscreen = true;
            var material = new Material(Shader.Find("Unlit/Color")); material.color = Color.gray; body.sharedMaterial = material;
            var sourceMesh = new Mesh();
            sourceMesh.vertices = new[] { new Vector3(-1,-1,.008f), new Vector3(1,-1,.008f), new Vector3(0,2,.008f) };
            sourceMesh.triangles = new[] { 0,1,2 }; sourceMesh.RecalculateNormals(); sourceMesh.RecalculateBounds();
            var sourceObject = new GameObject("pressure source"); sourceObject.transform.SetParent(root.transform, false);
            sourceObject.AddComponent<MeshFilter>().sharedMesh = sourceMesh;
            var source = sourceObject.AddComponent<MeshRenderer>();
            var cha = root.AddComponent<ChaControl>();
            studio.dicObjectCtrl.Add(40, new Studio.OCIChar { charInfo = cha, objectInfo = new Studio.ObjectInfo { dicKey = 40 }, treeNodeObject = root.AddComponent<Studio.TreeNodeObject>() });
            var cameraObject = new GameObject("preview benchmark camera");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black; camera.transform.position = new Vector3(0,0,-2); camera.orthographic = true; camera.orthographicSize = .8f;
            var texture = new RenderTexture(256,256,24); texture.Create(); camera.targetTexture = texture;
            Engine engine = null; Overlay overlay = null; JiggleRendererBinding physical = null;
            Camera.CameraCallback draw = c => { if (c == camera && overlay != null) overlay.Render(c); };
            string name = (jiggle ? "jiggle-" : "native-") + motion;
            UnityEngine.Debug.Log("Preview performance starts: " + name);
            try
            {
                if (Camera.main != camera) throw new Exception("Preview performance camera is not the main camera");
                if (jiggle)
                {
                    plugin.Runtime.ScanSelected();
                    var character = plugin.Runtime.Characters[0];
                    character.GetBoneSettings(JiggleTransformPath.Get(root.transform, active)).Enabled = true;
                    physical = character.Renderers.Single(r => r.SourceVertexCount == 68015);
                    physical.Settings.RenderMode = JiggleRenderMode.PostSkinProxy;
                    physical.Settings.WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly;
                    character.Rebuild();
                }
                engine = new Engine { GpuEnabled = false, Workers = 1 };
                engine.Catalog.SetDiscovery(new[] { root.transform }); while (engine.Catalog.Busy) engine.Catalog.Tick();
                var bodyEntry = engine.Catalog.Entries.Single(e => e.Renderer == body);
                var sourceEntry = engine.Catalog.Entries.Single(e => e.Renderer == source);
                var target = new TargetRecord { Static = true, Mesh = bodyEntry.Locator.Copy() };
                var link = new BindingRecord { TargetId = target.Id, Owner = target.Mesh.Owner, Scope = "scene", Source = sourceEntry.Locator.Copy(),
                    Parameters = new Parameters { Depth = .008f, Transition = .08f, Width = .2f, Projection = .5f, Iterations = 0, Smoothing = 0 },
                    Follow = new FollowSettings { Enabled = true, Algorithm = FollowAlgorithm.GlobalShell, Nodes = 16, Range = 5, Thickness = 0 } };
                engine.State.Targets.Add(target); engine.State.Bindings.Add(link);
                if (jiggle) { MeshInterop.EvaluateFrame = engine.Frame; MeshInterop.PresentationComplete = engine.RefreshPresentation; }
                Step(engine, plugin.Runtime, jiggle);
                var handle = engine.Handle(bodyEntry);
                new PreviewDemand().Use(handle, false);
                var preview = engine.InspectResult(link.Id).Preview;
                overlay = new Overlay { Handle = handle, Values = preview, Mode = 0, Wireframe = false, WeightShader = Shader.Find("Hidden/FleshSqueeze/WeightOverlay") };
                Camera.onPostRender += draw;
                for (int f = 0; f < Warmup; f++) Frame(engine, plugin.Runtime, camera, active, inactive, jiggle, motion, f);
                if (overlay.ColorUploads == 0) throw new Exception(name + ": overlay did not render during warmup");
                int inputBakes = handle.SamplerBakes, displayBakes = handle.DisplayBakes;
                int skins = Counter(handle, "SkinPreparations"), inputBvh = Counter(handle, "InputBvhRefits"), picks = Counter(handle, "PickBvhRefits");
                int uploads = overlay.GeometryUploads + Counter(overlay, "NativeGeometryUploads"), colors = overlay.ColorUploads, wire = Counter(overlay, "WireUploads");
                int positionReads = jiggle ? Counter(physical,"PresentedPositionUpdates") : 0, normalReads = jiggle ? Counter(physical,"PresentedNormalUpdates") : 0;
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                int gen0 = GC.CollectionCount(0); long heap = GC.GetTotalMemory(false), peak = heap;
                var times = new double[Frames]; var watch = new Stopwatch();
                for (int f = 0; f < Frames; f++)
                {
                    watch.Restart(); Frame(engine, plugin.Runtime, camera, active, inactive, jiggle, motion, f + Warmup); watch.Stop();
                    times[f] = watch.Elapsed.TotalMilliseconds; peak = Math.Max(peak, GC.GetTotalMemory(false));
                    if (engine.BodySolves != 0 || engine.Follow.Solves != 0 || !string.IsNullOrEmpty(engine.LastError) || (jiggle && !string.IsNullOrEmpty(plugin.Runtime.Performance.LastError)))
                        throw new Exception(name + ": unexpected solve or runtime failure: " + engine.LastError);
                }
                int inputDelta = handle.SamplerBakes - inputBakes, displayDelta = handle.DisplayBakes - displayBakes;
                int skinDelta = Counter(handle, "SkinPreparations") - skins, bvhDelta = Counter(handle, "InputBvhRefits") - inputBvh, pickDelta = Counter(handle, "PickBvhRefits") - picks;
                if (!baseline && (inputDelta != 0 || displayDelta != 0 || skinDelta != 0 || bvhDelta != 0 || pickDelta != 0 || Counter(overlay, "WireUploads") != wire))
                    throw new Exception(name + ": idle preview performed author/input/wire work");
                var shown = jiggle ? (Mesh)typeof(JiggleRendererBinding).GetField("_runtimeMesh", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(physical) : body.sharedMesh;
                WriteSurface(Path.Combine(directory, name + "-surface.bin"), shown);
                File.WriteAllLines(Path.Combine(directory, name + "-frames.csv"), new[] { "frame,total_ms" }.Concat(times.Select((v, i) => i + "," + N(v))).ToArray());
                double average = times.Average(); Array.Sort(times);
                results.Add(name + ": vertices=" + shown.vertexCount + " avg_ms=" + N(average) + " p95_ms=" + N(times[(int)Math.Ceiling(Frames * .95)-1]) + " p99_ms=" + N(times[(int)Math.Ceiling(Frames * .99)-1])
                    + " gen0=" + (GC.CollectionCount(0)-gen0) + " managed_peak_delta_bytes=" + (peak-heap) + " input_bakes=" + inputDelta + " display_bakes=" + displayDelta
                    + " skin_preparations=" + skinDelta + " input_bvh_refits=" + bvhDelta + " pick_bvh_refits=" + pickDelta
                    + " geometry_uploads=" + (overlay.GeometryUploads + Counter(overlay, "NativeGeometryUploads") - uploads) + " color_uploads=" + (overlay.ColorUploads-colors)
                    + " wire_uploads=" + (Counter(overlay, "WireUploads")-wire) + " wire_indices=" + overlay.WireIndices + " body_solves=0 follow_solves=0"
                    + " published_positions=" + (jiggle ? Counter(physical,"PresentedPositionUpdates")-positionReads : 0) + " published_normals=" + (jiggle ? Counter(physical,"PresentedNormalUpdates")-normalReads : 0));
                UnityEngine.Debug.Log(results[results.Count-1]);
            }
            finally
            {
                Camera.onPostRender -= draw; MeshInterop.EvaluateFrame = null; MeshInterop.PresentationComplete = null;
                if (overlay != null) overlay.Dispose(); if (engine != null) engine.Dispose();
                plugin.Runtime.Clear(); JigglePhysicsPlugin.Instance = priorPlugin; Studio.Studio.Instance = priorStudio;
                camera.targetTexture = null; texture.Release();
                cameraObject.SetActive(false); root.SetActive(false);
                foreach (var item in new UnityEngine.Object[] { original, sourceMesh, material, texture, cameraObject, root }) MeshData.Destroy(item);
            }
        }

        static void Step(Engine engine, JiggleRuntime runtime, bool jiggle) { if (jiggle) runtime.Update(1f/60, false); else { engine.Frame(); engine.RefreshPresentation(); } }
        static void Frame(Engine engine, JiggleRuntime runtime, Camera camera, Transform active, Transform inactive, bool jiggle, string motion, int frame)
        {
            if (motion == "bones")
            {
                active.localRotation = Quaternion.Euler(4*Mathf.Sin(frame*.07f),8*Mathf.Sin(frame*.045f),3*Mathf.Cos(frame*.051f));
                inactive.localRotation = Quaternion.Euler(0,2*Mathf.Sin(frame*.03f),0);
            }
            if (motion == "camera") { camera.transform.position = new Vector3(.2f*Mathf.Sin(frame*.07f),.1f*Mathf.Cos(frame*.08f),-2); camera.transform.LookAt(Vector3.zero); }
            Step(engine, runtime, jiggle);
            if (jiggle) runtime.BeginRender();
            try { camera.Render(); } finally { if (jiggle) runtime.EndRender(); }
        }
        static int Counter(object item, string name) { var p = item.GetType().GetProperty(name); return p == null ? 0 : (int)p.GetValue(item, null); }
        static string N(double value) { return value.ToString("0.000000", CultureInfo.InvariantCulture); }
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
