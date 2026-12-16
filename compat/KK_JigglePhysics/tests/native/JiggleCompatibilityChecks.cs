using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KksJigglePhysics
{
    public static class JiggleCompatibilityChecks
    {
        static Action<bool, string> check;
        public static void Run(Action<bool, string> assertion, ComputeShader shader)
        {
            check = assertion;
            var pauseRoot = new GameObject("destroyed pause owner");
            var pauseMap = (System.Collections.IDictionary)typeof(MeshInterop).GetField("pauses", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            int pauseCount = pauseMap.Count;
            MeshInterop.Pause(pauseRoot.transform, true);
            var pauseTransform = pauseRoot.transform;
            Object.DestroyImmediate(pauseRoot);
            MeshInterop.Pause(pauseTransform, false);
            check(pauseMap.Count == pauseCount, "Destroyed edit owner releases its pause registration");
            RigReloadLifecycle();
            for (int level = 0; level <= 2; level++)
                LargeTopology(JiggleRenderMode.PostSkinProxy, level);
            LargeTopology(JiggleRenderMode.FastRig, 1);
            LargeTopology(JiggleRenderMode.Auto, 1);
            foreach (JiggleRenderMode mode in new[] { JiggleRenderMode.Auto, JiggleRenderMode.FastRig, JiggleRenderMode.PostSkinProxy })
                for (int level = 0; level <= 2; level++)
                    ExpandedWeights(mode, level, shader);
            foreach (JiggleRenderMode mode in new[] { JiggleRenderMode.FastRig, JiggleRenderMode.PostSkinProxy })
                for (int level = 0; level <= 2; level++)
                    Case(mode, level, false);
            Case(JiggleRenderMode.Auto, 1, true);
            Case(JiggleRenderMode.PostSkinProxy, 1, true);
            foreach (JiggleRenderMode mode in new[] { JiggleRenderMode.Auto, JiggleRenderMode.FastRig, JiggleRenderMode.PostSkinProxy })
                Case(mode, 1, false, true);
            Pipeline(JiggleRenderMode.FastRig, 0, shader);
            Pipeline(JiggleRenderMode.FastRig, 1, shader);
            Pipeline(JiggleRenderMode.PostSkinProxy, 1, shader);
            foreach (bool smooth in new[] { false, true }) SurfaceOptimization(smooth);
            SurfaceOptimization(false, 8191);
            SurfaceOptimization(false, 8192);
            SurfaceOptimization(false, 16385);
            SurfaceOptimization(false, 14000, true, false);
            SurfaceOptimization(false, 14000, false, true);
            SurfaceOptimization(false, 14000, false, false, 1);
            check(MeshInterop.Diagnostic().Contains("0 个物理输入"), "Interop teardown releases all renderer providers");
        }

        static T Private<T>(object target, string field)
        {
            return (T)target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        }

        static void RigReloadLifecycle()
        {
            var previousStudio = Studio.Studio.Instance;
            var studio = new Studio.Studio();
            Studio.Studio.Instance = studio;
            var root = new GameObject("reload character");
            var control = root.AddComponent<ChaControl>();
            control.loadEnd = false;
            var owner = new Studio.OCIChar { charInfo = control };
            owner.objectInfo.dicKey = 12;
            studio.dicObjectCtrl.Add(12, owner);
            var hip = new GameObject("thigh").transform;
            hip.SetParent(root.transform, false);
            var tip = new GameObject("tip").transform;
            tip.SetParent(hip, false);
            tip.localPosition = Vector3.down;
            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.down, Vector3.right };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, 3).ToArray();
            var material = new Material(Shader.Find("Standard"));
            var body = ReloadMesh(root, "body", mesh, material, hip);
            var runtime = new JiggleRuntime();
            var record = new JiggleCharacterRecord
            {
                StudioObjectId = 73,
                Enabled = true,
                Bones = new[] { new JiggleBoneRecord
                {
                    BonePath = JiggleTransformPath.Get(root.transform, hip),
                    Parameters = JiggleBoneParameterData.FromSettings(new JiggleBoneSettings { Enabled = true })
                } },
                Renderers = new[] { new JiggleRendererRecord
                {
                    RendererPath = "stocking[0]",
                    RendererKind = (int)JiggleRendererKind.SkinnedMeshRenderer,
                    Settings = new JiggleRendererSettings { RenderMode = JiggleRenderMode.PostSkinProxy }
                } }
            };
            try
            {
                runtime.BeginRestoreState(new JiggleSceneState { Characters = new[] { record } },
                    new Dictionary<int, Studio.ObjectCtrlInfo> { { 73, owner } }, false);
                int frame = Time.frameCount;
                runtime.UpdateBindings(frame);
                check(runtime.FindCharacter(12) == null, "Scene waits for native character readiness");
                check(runtime.CaptureState().Characters.Single().StudioObjectId == 12, "Pending restore survives save with remapped ID");
                control.loadEnd = true;
                frame += 30;
                runtime.UpdateBindings(frame);
                runtime.UpdateBindings(frame);
                check(runtime.FindCharacter(12) == null, "Same frame cannot confirm a stable rig twice");
                runtime.UpdateBindings(++frame);
                var character = runtime.FindCharacter(12);
                check(character != null && character.Renderers.Count == 1, "Ready stable body restores");
                check(character.ToRecord().Renderers.Any(r => r.RendererPath == "stocking[0]"),
                    "Absent stocking settings survive partial restore");

                var stocking = ReloadMesh(root, "stocking", mesh, material, hip);
                frame = character.NextRigAuditFrame;
                runtime.UpdateBindings(frame);
                check(character.WaitingForRig, "A newly created SMR invalidates the old inventory");
                runtime.UpdateBindings(++frame);
                var stockingBinding = character.Renderers.Single(r => r.Path == "stocking[0]");
                check(stockingBinding.IsReady && stockingBinding.ActualMode == JiggleRenderMode.PostSkinProxy
                    && stockingBinding.AffectedVertexCount == 3, "Late stocking joins the active thigh with saved output settings");
                var bodyBinding = character.Renderers.Single(r => r.Path == "body[0]");
                var oldProxy = Private<GameObject>(bodyBinding, "_proxyObject");
                character.Update(1f / 60, runtime.Performance, false, 0);
                character.PrepareSurfaceInputs();
                character.Present(runtime.Performance);
                runtime.BeginRender();
                check(oldProxy != null && oldProxy.transform.parent == body.transform
                    && oldProxy.GetComponent<SkinnedMeshRenderer>().enabled, "FastRig proxy follows and renders under its exact source");
                runtime.BeforeCharacterReload(control);
                check(character.WaitingForRig && body.enabled
                    && !oldProxy.activeSelf && oldProxy.transform.parent == null,
                    "Reload restores the source and synchronously removes the retired proxy from the host hierarchy");
                runtime.EndRender();
                Object.DestroyImmediate(stocking.gameObject);
                stocking = ReloadMesh(root, "stocking", mesh, material, hip);
                runtime.UpdateBindings(++frame);
                runtime.UpdateBindings(++frame);
                var replacement = character.Renderers.Single(r => r.Path == "stocking[0]");
                check(replacement != stockingBinding && replacement.IsReady,
                    "Same-path stocking replacement binds the new component");

                Object.DestroyImmediate(body.gameObject);
                runtime.BeginRender();
                runtime.EndRender();
                frame = character.NextRigAuditFrame;
                runtime.UpdateBindings(frame);
                runtime.UpdateBindings(++frame);
                check(character.Renderers.Count == 1, "Removed renderer is dropped from the active inventory");
                runtime.RemoveObject(owner);
                check(runtime.FindCharacter(12) == null && stocking.enabled,
                    "Delete releases the replacement without hiding the source");
            }
            finally
            {
                runtime.Clear();
                Studio.Studio.Instance = previousStudio;
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
            }
        }

        static SkinnedMeshRenderer ReloadMesh(GameObject root, string name, Mesh mesh, Material material, Transform bone)
        {
            var node = new GameObject(name);
            node.transform.SetParent(root.transform, false);
            var renderer = node.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterial = material;
            renderer.bones = new[] { bone };
            renderer.rootBone = bone;
            return renderer;
        }

        static void SurfaceOptimization(bool smooth, int count = 14000, bool missingNormals = false, bool missingTangents = false, int level = 0)
        {
            Debug.Log("KK_JIGGLE_TEST SurfaceOptimization " + count + " smooth=" + smooth + " level=" + level);
            int affected = Math.Min(13231, count - 2);
            var root = new GameObject("surface optimization regression");
            var first = new GameObject("active bone").transform; first.SetParent(root.transform, false);
            var tip = new GameObject("active tip").transform; tip.SetParent(first, false); tip.localPosition = Vector3.up * .5f;
            var inactive = new GameObject("inactive bone").transform; inactive.SetParent(root.transform, false);
            var mesh = new Mesh();
            var vertices = new Vector3[count]; var normals = new Vector3[count]; var tangents = new Vector4[count];
            var weights = new BoneWeight[count]; var shape = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                vertices[i] = new Vector3((i % 140) * .007f, .1f + (i / 140) * .006f, .002f * Mathf.Sin(i * .01f));
                normals[i] = new Vector3(.1f * Mathf.Sin(i * .005f), .03f, 1).normalized;
                tangents[i] = new Vector4(normals[i].z, 0, -normals[i].x, (i & 1) == 0 ? -1 : 1);
                weights[i] = i < affected ? new BoneWeight { boneIndex0 = 0, weight0 = .7f, boneIndex1 = 1, weight1 = .3f }
                    : new BoneWeight { boneIndex0 = 1, weight0 = 1 };
                shape[i] = new Vector3(0, .003f * Mathf.Cos(i * .01f), .001f);
            }
            mesh.vertices = vertices;
            if (!missingNormals) mesh.normals = normals;
            if (!missingTangents) mesh.tangents = tangents;
            mesh.triangles = new[] { 0, 1, 140 };
            mesh.boneWeights = weights;
            mesh.bindposes = new[] { first.worldToLocalMatrix * root.transform.localToWorldMatrix, inactive.worldToLocalMatrix * root.transform.localToWorldMatrix };
            mesh.AddBlendShapeFrame("native shape", 100, shape, new Vector3[count], new Vector3[count]);
            mesh.RecalculateBounds();
            var source = root.AddComponent<SkinnedMeshRenderer>(); source.sharedMesh = mesh;
            source.bones = new[] { first, inactive }; source.rootBone = first; source.quality = SkinQuality.Bone4;
            source.SetBlendShapeWeight(0, 43);
            var material = new Material(Shader.Find("Standard")); source.sharedMaterial = material;
            root.transform.localScale = new Vector3(-.8f, 1.2f, .9f);
            root.transform.rotation = Quaternion.Euler(10, 15, 8);
            var character = new JiggleCharacterBinding(30, root, root.name);
            string label = "surface " + (smooth ? "identity weight processing" : "unprocessed") + " count=" + count
                + " missingNormals=" + missingNormals + " missingTangents=" + missingTangents + " refinement=" + level;
            try
            {
                character.ScanRenderers();
                character.GetBoneSettings(JiggleTransformPath.Get(root.transform, first)).Enabled = true;
                var binding = character.Renderers[0]; binding.Settings.RenderMode = JiggleRenderMode.PostSkinProxy;
                binding.Settings.WeightSmoothing = smooth ? JiggleWeightSmoothingMode.JiggleBones : JiggleWeightSmoothingMode.InterpolateOnly;
                binding.Settings.SubdivisionLevel = level;
                character.Rebuild();
                var stats = new JigglePerformanceStats();
                for (int f = 0; f < 8; f++) { character.Update(1f / 60, stats, false, 0); character.PrepareSurfaceInputs(); character.Present(stats); }
                var pose = MeshInterop.Resolve(source);
                var input = pose.PostSkin(mesh);
                check(binding.FramePostSkinInputVertices == affected, label + " input transforms only physical influence candidates");
                check(input[0][count - 1].Equals(Matrix4x4.identity) && input[1][count - 1].Equals(Matrix4x4.identity), label + " nonphysical vertices retain identity position/normal adaptation");
                check(binding.FrameBoneTransformBuilds == 1, label + " sampling and display share one bone table");
                check(object.ReferenceEquals(Private<List<Vector3>>(binding, "_outputVertices"), Private<List<Vector3>>(binding, "_bakedVertices")) == (level == 0), label + " identity topology uses sampling buffer while refined topology remains isolated");
                binding.SurfaceFusionEnabled = false; binding.SurfaceWorkerCount = 1; stats.ResetFrame(); character.Present(stats);
                var runtime = Private<Mesh>(binding, "_runtimeMesh");
                var referenceP = runtime.vertices; var referenceN = runtime.normals; var referenceT = runtime.tangents;
                binding.SurfaceFusionEnabled = true; binding.SurfaceWorkerCount = 4; stats.ResetFrame(); character.Present(stats);
                var actualP = runtime.vertices; var actualN = runtime.normals; var actualT = runtime.tangents;
                bool expectedFusion = level == 0 && !missingNormals && !missingTangents;
                check(stats.FusedSurfaceVertices == (expectedFusion ? count : 0),
                    label + " fusion requires complete attributes and identity topology");
                if (expectedFusion)
                {
                    check(stats.ParallelPasses == (count >= 8192 ? 1 : 0), label + " fused sampling and physical correction have one scheduling boundary");
                    check(stats.FusedSurfaceMilliseconds > 0 && stats.VertexMilliseconds == 0,
                        label + " fused work has its own exclusive timing without pretending vertex work disappeared");
                }
                float positionError = 0, normalError = 0, tangentError = 0;
                for (int i = 0; i < referenceP.Length; i++)
                {
                    positionError = Mathf.Max(positionError, (referenceP[i] - actualP[i]).magnitude);
                    if (i < referenceN.Length) normalError = Mathf.Max(normalError, (referenceN[i] - actualN[i]).magnitude);
                    if (i < referenceT.Length) tangentError = Mathf.Max(tangentError, (referenceT[i] - actualT[i]).magnitude);
                }
                check(positionError < 1e-7f && normalError < 1e-7f && tangentError < 1e-7f,
                    label + " legacy serial / fused parallel surface equality: " + positionError + "/" + normalError + "/" + tangentError);
                foreach (int workers in new[] { 1, 2, 3 })
                {
                    binding.SurfaceWorkerCount = workers; stats.ResetFrame(); character.Present(stats);
                    actualP = runtime.vertices; actualN = runtime.normals; actualT = runtime.tangents;
                    bool exact = true;
                    for (int i = 0; i < referenceP.Length; i++)
                        exact &= referenceP[i].Equals(actualP[i]) && (i >= referenceN.Length || referenceN[i].Equals(actualN[i]))
                            && (i >= referenceT.Length || referenceT[i].Equals(actualT[i]));
                    check(exact, label + " fused block coverage and exact legacy output with " + workers + " worker(s)");
                    if (expectedFusion)
                        check(stats.ParallelPasses == (workers == 1 || count < 8192 ? 0 : 1), label + " fused serial/parallel scheduling with " + workers + " worker(s)");
                }
                binding.SurfaceWorkerCount = 4;
                var buffer = Private<Array>(binding, "_surfaceResults");
                stats.ResetFrame(); character.Present(stats);
                check(object.ReferenceEquals(buffer, Private<Array>(binding, "_surfaceResults")), label + " worker result capacity is reused across preparation/deformation and frames");
                Materials(character, binding, source, label);
                source.receiveShadows = !source.receiveShadows;
                character.Present(stats);
                var proxy = Private<MeshRenderer>(binding, "_proxyRenderer");
                check(proxy.receiveShadows == source.receiveShadows, label + " changed renderer flags remain synchronized");
                source.SetBlendShapeWeight(0, 67); character.Present(stats);
                check((runtime.vertices[100] - actualP[100]).magnitude > 1e-5, label + " native shape changes still update display");
            }
            finally
            {
                character.RestoreOriginal(); MeshData.Destroy(mesh); MeshData.Destroy(material); MeshData.Destroy(root);
            }
        }

        static void LargeTopology(JiggleRenderMode mode, int level)
        {
            Debug.Log("KK_JIGGLE_TEST LargeTopology " + mode + " " + level);
            var root = new GameObject("large topology regression");
            var first = new GameObject("large bone").transform;
            first.SetParent(root.transform, false);
            var tip = new GameObject("large tip").transform;
            tip.SetParent(first, false); tip.localPosition = Vector3.up;
            var mesh = new Mesh { name = "UInt16 to UInt32 subdivision" };
            const int count = 65480;
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var weights = new BoneWeight[count];
            for (int i = 0; i < count; i++)
            {
                vertices[i] = new Vector3(-1f - i * .00001f, .2f, .01f);
                normals[i] = Vector3.forward;
                weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = .7f, boneIndex1 = 1, weight1 = .3f };
            }
            vertices[count - 3] = new Vector3(-.3f, 1.1f, .05f);
            vertices[count - 2] = new Vector3(.3f, 1.1f, .05f);
            vertices[count - 1] = new Vector3(0, 1.7f, .05f);
            mesh.vertices = vertices; mesh.normals = normals;
            mesh.triangles = new[] { count - 3, count - 2, count - 1 };
            mesh.boneWeights = weights;
            mesh.bindposes = new[] { first.worldToLocalMatrix * root.transform.localToWorldMatrix, tip.worldToLocalMatrix * root.transform.localToWorldMatrix };
            mesh.RecalculateBounds();
            var source = root.AddComponent<SkinnedMeshRenderer>();
            source.sharedMesh = mesh; source.bones = new[] { first, tip }; source.rootBone = first;
            var character = new JiggleCharacterBinding(20, root, root.name);
            MeshHandle handle = null;
            string label = "large " + mode + " topology Jiggle level " + level;
            try
            {
                character.ScanRenderers();
                character.GetBoneSettings(JiggleTransformPath.Get(root.transform, first)).Enabled = true;
                var binding = character.Renderers[0];
                binding.Settings.RenderMode = mode;
                binding.Settings.SubdivisionLevel = level;
                if (mode == JiggleRenderMode.Auto)
                {
                    root.transform.localScale = new Vector3(1.8f, .55f, 1.1f);
                    first.localRotation = Quaternion.Euler(20, 0, 42);
                    character.Gravity = new Vector3(20, -9.81f, 0);
                    character.GetBoneSettings(JiggleTransformPath.Get(root.transform, tip)).Enabled = true;
                }
                character.Rebuild();
                var stats = new JigglePerformanceStats();
                for (int frame = 0; frame < 10; frame++)
                {
                    character.Update(1f / 60, stats, false, 0); character.PrepareSurfaceInputs(); character.Present(stats);
                }
                if (mode == JiggleRenderMode.Auto)
                    check(binding.ActualMode == JiggleRenderMode.PostSkinProxy, label + " actual shear makes Auto fall back to PostSkin: " + binding.ActualMode);
                MeshInterop.Pause(root.transform, true);
                handle = new MeshHandle(source) { Target = true };
                var plan = Subdivision.Build(MeshData.Surface(handle.Basis), new[] { 0 });
                handle.Commit(MeshData.Subdivide(handle.Basis, plan, true));
                var refinedSnapshot = MeshData.Clone(handle.Basis);
                try
                {
                    for (int stage = 0; stage < 3; stage++)
                    {
                        if (stage == 1) handle.Commit(MeshData.Clone(mesh));
                        if (stage == 2) handle.Commit(MeshData.Clone(refinedSnapshot));
                        character.PrepareSurfaceInputs(); handle.Capture();
                        handle.Apply(new V3[handle.Rest.Positions.Length]); character.Present(stats);
                        var proxySkin = Private<SkinnedMeshRenderer>(binding, "_proxySkinnedRenderer");
                        var runtime = proxySkin != null ? proxySkin.sharedMesh : Private<Mesh>(binding, "_runtimeMesh");
                        var processed = Private<JiggleProcessedMesh>(binding, "_processedMesh");
                        var expected = processed != null ? processed.Mesh : handle.Output;
                        check(runtime.vertexCount <= 65535 && runtime.vertexCount >= count, label + " high-index fixture remains within native KK limit");
                        check(runtime.GetTriangles(0).SequenceEqual(expected.GetTriangles(0)),
                            label + " stage " + stage + " high vertex indices are preserved without wrapping: actual="
                            + string.Join(",", runtime.GetTriangles(0).Select(i => i.ToString()).ToArray()) + " expected=" + string.Join(",", expected.GetTriangles(0).Select(i => i.ToString()).ToArray()));
                        check(runtime.vertexCount == expected.vertexCount, label + " stage " + stage + " exact display vertex count");
                    }
                }
                finally { MeshData.Destroy(refinedSnapshot); }
            }
            finally
            {
                if (handle != null) handle.Dispose();
                character.RestoreOriginal(); MeshInterop.Pause(root.transform, false);
                MeshData.Destroy(mesh); MeshData.Destroy(root);
            }
        }

        static void ExpandedWeights(JiggleRenderMode mode, int level, ComputeShader shader)
        {
            Debug.Log("KK_JIGGLE_TEST ExpandedWeights " + mode + " " + level);
            var root = new GameObject("eight bone subdivision regression");
            var bones = new Transform[8];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject("joint " + i).transform;
                bones[i].SetParent(i == 0 ? root.transform : bones[i - 1], false);
                bones[i].localPosition = new Vector3(.013f, .07f, .009f);
            }
            var mesh = new Mesh { name = "four slots per parent / eight per midpoint" };
            mesh.vertices = new[] { new Vector3(-.3f, 1.1f, .05f), new Vector3(.3f, 1.1f, .05f), new Vector3(0, 1.7f, .05f) };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * root.transform.localToWorldMatrix).ToArray();
            mesh.boneWeights = new[] {
                new BoneWeight { boneIndex0=0, weight0=.4f, boneIndex1=1, weight1=.3f, boneIndex2=2, weight2=.2f, boneIndex3=3, weight3=.1f },
                new BoneWeight { boneIndex0=4, weight0=.4f, boneIndex1=5, weight1=.3f, boneIndex2=6, weight2=.2f, boneIndex3=7, weight3=.1f },
                new BoneWeight { boneIndex0=0, weight0=.35f, boneIndex1=4, weight1=.3f, boneIndex2=2, weight2=.2f, boneIndex3=6, weight3=.15f }
            };
            mesh.RecalculateBounds();
            var source = root.AddComponent<SkinnedMeshRenderer>();
            source.sharedMesh = mesh;
            source.bones = bones;
            source.rootBone = bones[0];
            source.quality = SkinQuality.Auto;
            var previousSkinWeights = QualitySettings.blendWeights;
            QualitySettings.blendWeights = BlendWeights.FourBones;
            var character = new JiggleCharacterBinding(19, root, root.name);
            MeshHandle handle = null;
            string label = "expanded weights " + mode + " Jiggle level " + level;
            MeshInterop.Pause(root.transform, true);
            try
            {
                character.ScanRenderers();
                character.GetBoneSettings(JiggleTransformPath.Get(root.transform, bones[0])).Enabled = true;
                var binding = character.Renderers[0];
                binding.Settings.RenderMode = mode;
                binding.Settings.SubdivisionLevel = level;
                binding.Settings.WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly;
                character.Rebuild();
                var stats = new JigglePerformanceStats();
                character.Update(1f / 60, stats, false, 0);
                character.PrepareSurfaceInputs();
                character.Present(stats);
                check(binding.IsReady, label + " initial rig ready: " + binding.Status);
                handle = new MeshHandle(source) { Target = true, PickNeeded = true };
                for (int step = 0; step < 3; step++)
                {
                    var plan = Subdivision.Build(MeshData.Surface(handle.Basis), new[] { 0 });
                    handle.Commit(MeshData.Subdivide(handle.Basis, plan, true));
                    character.PrepareSurfaceInputs();
                    handle.Capture();
                    var delta = new V3[handle.Rest.Positions.Length];
                    handle.Apply(delta);
                    character.Present(stats);
                    var shown = Display(binding, source);
                    var processed = Private<JiggleProcessedMesh>(binding, "_processedMesh");
                    var reference = handle.Output.vertices;
                    for (int i = 0; i < shown.Length; i++)
                    {
                        Vector3 expected = processed != null ? processed.Sources[i].Evaluate(reference) : reference[i];
                        check(Vector3.Distance(shown[i], expected) < 3e-5f,
                            label + " step " + step + " rest pose has no collapsed vertex " + i
                            + " error=" + Vector3.Distance(shown[i], expected) + " shown=" + shown[i] + " expected=" + expected);
                    }
                    Match(handle, binding, source, delta, label + " step " + step + " zero effect");
                }
                MeshInterop.Pause(root.transform, false);
                for (int frame = 0; frame < 12; frame++)
                {
                    for (int bone = 0; bone < bones.Length; bone++)
                    {
                        bones[bone].localRotation = Quaternion.Euler(frame * (bone % 3 - 1) * 3, frame * (bone % 2 == 0 ? 2 : -2), bone * frame);
                        bones[bone].localScale = new Vector3(1 + bone * .015f, .8f + bone * .035f, 1.1f);
                    }
                    character.Update(1f / 60, stats, false, 0);
                    character.PrepareSurfaceInputs();
                    handle.Capture();
                    var delta = Enumerable.Repeat(new V3(.012f, -.017f, .021f), handle.Rest.Positions.Length).ToArray();
                    handle.Apply(delta);
                    character.Present(stats);
                    Match(handle, binding, source, delta, label + " moving frame " + frame);
                    if (level == 0 && binding.ActualMode == JiggleRenderMode.FastRig)
                    {
                        handle.ApplyGpu(delta, shader);
                        character.Present(stats);
                        Match(handle, binding, source, delta, label + " moving GPU frame " + frame);
                    }
                }
            }
            finally
            {
                if (handle != null) handle.Dispose();
                character.RestoreOriginal();
                MeshInterop.Pause(root.transform, false);
                QualitySettings.blendWeights = previousSkinWeights;
                MeshData.Destroy(mesh);
                MeshData.Destroy(root);
            }
        }

        static Vector3[] Display(JiggleRendererBinding binding, SkinnedMeshRenderer original)
        {
            var skin = Private<SkinnedMeshRenderer>(binding, "_proxySkinnedRenderer");
            var rigid = Private<MeshRenderer>(binding, "_proxyRenderer");
            if (skin == null)
            {
                var mesh = rigid.GetComponent<MeshFilter>().sharedMesh;
                var points = mesh.vertices;
                for (int i = 0; i < points.Length; i++)
                    points[i] = original.transform.InverseTransformPoint(rigid.transform.TransformPoint(points[i]));
                return points;
            }
            var helper = new GameObject("native presentation oracle");
            var baked = new Mesh();
            try
            {
                helper.transform.position = skin.transform.position;
                helper.transform.rotation = skin.transform.rotation;
                var sampler = helper.AddComponent<SkinnedMeshRenderer>();
                sampler.sharedMesh = skin.sharedMesh;
                sampler.bones = skin.bones;
                sampler.rootBone = skin.rootBone;
                sampler.quality = skin.quality;
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                    sampler.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                sampler.BakeMesh(baked);
                var points = baked.vertices;
                for (int i = 0; i < points.Length; i++)
                    points[i] = original.transform.InverseTransformPoint(helper.transform.TransformPoint(points[i]));
                return points;
            }
            finally { MeshData.Destroy(baked); MeshData.Destroy(helper); }
        }

        internal static Mesh Body(Transform root, Transform first, Transform second)
        {
            var mesh = new Mesh { name = "joint native fixture" };
            mesh.vertices = new[] { new Vector3(-.3f, .2f, 0), new Vector3(.3f, .2f, 0), new Vector3(0, .8f, 0) };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
            mesh.bindposes = new[] { first.worldToLocalMatrix * root.localToWorldMatrix, second.worldToLocalMatrix * root.localToWorldMatrix };
            mesh.boneWeights = new[] {
                new BoneWeight { boneIndex0=0,weight0=.7f,boneIndex1=1,weight1=.3f },
                new BoneWeight { boneIndex0=1,weight0=.8f,boneIndex1=0,weight1=.2f },
                new BoneWeight { boneIndex0=0,weight0=.55f,boneIndex1=1,weight1=.45f } };
            mesh.AddBlendShapeFrame("native shape", 100,
                new[] { new Vector3(0, 0, .01f), new Vector3(0, 0, .02f), new Vector3(0, 0, .03f) }, new Vector3[3], new Vector3[3]);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void Match(MeshHandle handle, JiggleRendererBinding binding, SkinnedMeshRenderer source, V3[] delta, string context)
        {
            var shown = Display(binding, source);
            check(shown.Length >= delta.Length, context + " proxy retains all edited vertices");
            for (int i = 0; i < delta.Length; i++)
                check((MeshData.V(shown[i]) - handle.Input.Positions[i] - delta[i]).Length < 3e-5f,
                    context + " native presented displacement " + i + " error="
                    + (MeshData.V(shown[i]) - handle.Input.Positions[i] - delta[i]).Length
                    + " shown=" + shown[i] + " input=" + MeshData.V(handle.Input.Positions[i])
                    + " delta=" + MeshData.V(delta[i]) + " mode=" + binding.ActualMode);
        }

        static void MatchDisplay(MeshHandle handle, JiggleRendererBinding binding, SkinnedMeshRenderer source, string context)
        {
            var shown = Display(binding, source);
            for (int i = 0; i < handle.DisplayPositions.Length; i++)
                check((MeshData.V(shown[i]) - (handle.PreviewPositions != null ? MeshData.V(handle.PreviewPositions[i]) : handle.DisplayPositions[i])).Length < 3e-5f,
                    context + " author display/picking matches physical presentation " + i);
        }

        static void Materials(JiggleCharacterBinding character, JiggleRendererBinding binding, SkinnedMeshRenderer source, string label)
        {
            Renderer proxy = Private<SkinnedMeshRenderer>(binding, "_proxySkinnedRenderer");
            if (proxy == null) proxy = Private<MeshRenderer>(binding, "_proxyRenderer");
            var block = new MaterialPropertyBlock();
            block.SetFloat("_FleshSqueezeTest", .37f);
            source.SetPropertyBlock(block);


            character.Present(new JigglePerformanceStats());
            proxy.GetPropertyBlock(block);
            check(Math.Abs(block.GetFloat("_FleshSqueezeTest") - .37f) < 1e-6, label + " global material override retained");


            source.SetPropertyBlock(null);
            character.Present(new JigglePerformanceStats());
            proxy.GetPropertyBlock(block); check(block.isEmpty, label + " cleared global override removed");
 check(block.isEmpty, label + " cleared slot override removed");
        }

        static void Case(JiggleRenderMode mode, int level, bool scaled, bool cuts = false)
        {
            Debug.Log("KK_JIGGLE_TEST Case " + mode + " " + level + " scaled=" + scaled);
            var root = new GameObject("joint character");
            var first = new GameObject("joint bone").transform;
            first.SetParent(root.transform, false);
            var second = new GameObject("joint tip").transform;
            second.SetParent(first, false); second.localPosition = Vector3.up;
            var tail = new GameObject("joint end").transform;
            tail.SetParent(second, false); tail.localPosition = Vector3.up * .2f;
            if (scaled) { root.transform.localScale = new Vector3(-.8f, 1.2f, .9f); root.transform.rotation = Quaternion.Euler(10, 15, 8); }
            var source = root.AddComponent<SkinnedMeshRenderer>();
            var original = Body(root.transform, first, second);
            source.sharedMesh = original; source.bones = new[] { first, second }; source.rootBone = first;
            source.quality = SkinQuality.Bone4;
            var material = new Material(Shader.Find("Standard")); source.sharedMaterial = material;
            source.SetBlendShapeWeight(0, 43);
            var character = new JiggleCharacterBinding(1, root, root.name);
            MeshHandle handle = null;
            string label = mode + " level " + level + (scaled ? " negative/nonuniform" : "");
            try
            {
                var helper = new GameObject("owned preview"); helper.transform.SetParent(root.transform, false);
                helper.AddComponent<OwnedHelper>(); helper.AddComponent<SkinnedMeshRenderer>().sharedMesh = original;
                character.ScanRenderers();
                check(character.Renderers.Count == 1, label + " scan excludes FleshSqueeze helpers");
                character.GetBoneSettings(JiggleTransformPath.Get(root.transform, first)).Enabled = true;
                character.GetBoneSettings(JiggleTransformPath.Get(root.transform, second)).Enabled = true;
                var binding = character.Renderers[0];
                binding.Settings.RenderMode = mode;
                binding.Settings.SubdivisionLevel = level;
                if (level > 0) binding.Settings.WeightSmoothing = JiggleWeightSmoothingMode.JiggleBones;
                character.Rebuild();
                var stats = new JigglePerformanceStats();
                for (int i = 0; i < 18; i++) { character.Update(1f / 60, stats, false, 0); character.PrepareSurfaceInputs(); character.Present(stats); }
                check(binding.IsReady, label + " jiggle renderer is ready: " + binding.Status);
                check(MeshInterop.Resolve(source) != null, label + " optional provider attached");
                if (binding.ActualMode == JiggleRenderMode.PostSkinProxy)
                {
                    var pose = MeshInterop.Resolve(source);
                    int positionsBefore = binding.PresentedPositionUpdates, normalsBefore = binding.PresentedNormalUpdates;
                    check(pose.PresentedPositions != null, label + " optional positions-only publisher registered");
                    var points = pose.PresentedPositions(); var again = pose.PresentedPositions();
                    check(ReferenceEquals(points,again) && binding.PresentedPositionUpdates == positionsBefore + 1 && binding.PresentedNormalUpdates == normalsBefore, label + " pure preview reuses one position transform and never computes normals");
                    var full = pose.Presented(); var repeated = pose.Presented();
                    check(ReferenceEquals(full,repeated) && full[0].SequenceEqual(points) && binding.PresentedPositionUpdates == positionsBefore + 1 && binding.PresentedNormalUpdates == normalsBefore + 1, label + " author upgrade obtains normals once without retransforming positions");
                }
                handle = new MeshHandle(source) { Target = true, PickNeeded = true };
                handle.Capture();
                var baseline = (V3[])handle.Input.Positions.Clone();
                var delta = new V3[baseline.Length];
                for (int i = 0; i < delta.Length; i++) delta[i] = new V3(.012f, -.017f, .021f) * (i + 1);
                handle.Apply(delta);
                character.Present(stats);
                Match(handle, binding, source, delta, label + " same frame");
                Materials(character, binding, source, label);
                check(source.sharedMaterial == material, label + " original material identity retained");
                check(source.GetBlendShapeWeight(0) == 43, label + " native shape activation retained");
                for (int i = 0; i < 12; i++)
                {
                    handle.Capture();
                    for (int v = 0; v < baseline.Length; v++)
                        check((handle.Input.Positions[v] - baseline[v]).Length < 2e-6f, label + " no output feedback " + v);
                    handle.Apply(delta); character.Present(stats);
                }
                MeshInterop.Pause(root.transform, true);
                try
                {
                    stats = new JigglePerformanceStats();
                    character.Update(.4f, stats, false, 0);
                    check(stats.LogicalSteps == 0, label + " editor pause does not advance physics");
                    handle.Capture(); handle.Apply(delta); character.Present(stats);
                    Match(handle, binding, source, delta, label + " paused parameter update");
                }
                finally { MeshInterop.Pause(root.transform, false); }
                handle.ResetLive(); character.Present(stats);
                Match(handle, binding, source, new V3[delta.Length], label + " disable restores native animated shape");

                foreach (var rate in new[] { JiggleFrameRate.Hz20, JiggleFrameRate.Hz30, JiggleFrameRate.Hz60 })
                {
                    character.RendererOutputRate = rate;
                    handle.Capture();
                    var fixedDelta = new V3[handle.Rest.Positions.Length];
                    for (int i = 0; i < fixedDelta.Length; i++) fixedDelta[i] = new V3(.009f, -.012f, .023f) * (i + 1);
                    handle.ApplyFixed(fixedDelta); character.Present(stats);
                    var fixedVertices = handle.Output.vertices;
                    for (int frame = 0; frame < 8; frame++)
                    {
                        first.localRotation = Quaternion.Euler(frame * 2, frame * 3, frame);
                        stats = new JigglePerformanceStats();
                        character.Update(1f / 60, stats, false, 0); character.PrepareSurfaceInputs();
                        handle.Capture(); handle.ApplyFixed(fixedDelta); character.Present(stats);
                        handle.RefreshPresentation();
                        MatchDisplay(handle, binding, source, label + " static " + rate + " frame " + frame);
                        var now = handle.Output.vertices;
                        for (int i = 0; i < now.Length; i++)
                            check(now[i] == fixedVertices[i], label + " static animation makes no bind-space mesh writes");
                    }
                }
                character.RendererOutputRate = JiggleFrameRate.Hz60;
                first.localRotation = Quaternion.identity;
                character.Update(1f / 60, stats, false, 0); character.PrepareSurfaceInputs();
                handle.Capture(); handle.ResetLive(); character.Present(stats);

                for (int step = 0; step < 3; step++)
                {
                    var subdivision = cuts ? Subdivision.BuildCuts(MeshData.Surface(handle.Basis), new[] { 0 }, step + 1)
                        : Subdivision.Build(MeshData.Surface(handle.Basis), new[] { 0 });
                    var refined = MeshData.Subdivide(handle.Basis, subdivision, true);
                    handle.Commit(refined);
                    character.PrepareSurfaceInputs();
                    handle.Capture();
                    delta = new V3[handle.Rest.Positions.Length];
                    for (int i = 0; i < delta.Length; i++) delta[i] = new V3(.007f, -.008f, .014f);
                    handle.Apply(delta); character.Present(stats);
                    Match(handle, binding, source, delta, label + " topology " + (step + 1));
                    check(binding.SourceVertexCount == delta.Length, label + " no stale source topology");
                    check(handle.Basis.blendShapeCount == 1 && handle.Basis.uv.Length == delta.Length, label + " source attributes retained");
                }
                var record = character.ToRecord();
                check(record.Renderers[0].Settings.SubdivisionLevel == level, label + " jiggle record retains refinement");
                character.BeginRender();
                check(MeshInterop.IsVisible(source), label + " temporary proxy hiding is not wardrobe visibility");
                character.EndRender();
                source.enabled = false; check(!handle.Visible, label + " real hidden source remains hidden"); source.enabled = true;
                handle.Dispose(); handle = null;
                character.PrepareSurfaceInputs(); character.Present(stats);
                check(source.sharedMesh == original, label + " FleshSqueeze disposal restores original");
                character.RestoreOriginal();
                check(MeshInterop.Resolve(source) == null && source.enabled, label + " jiggle disposal removes provider/restores visibility");
            }
            finally
            {
                if (handle != null) handle.Dispose();
                character.RestoreOriginal();
                MeshData.Destroy(original); MeshData.Destroy(material); MeshData.Destroy(root);
            }
        }

        static void Pipeline(JiggleRenderMode mode, int level, ComputeShader shader)
        {
            Debug.Log("KK_JIGGLE_TEST Pipeline " + mode + " " + level);
            string label = "full pipeline " + mode + " level " + level;
            var priorStudio = Studio.Studio.Instance;
            var studio = new Studio.Studio(); Studio.Studio.Instance = studio;
            var plugin = new JigglePhysicsPlugin(); JigglePhysicsPlugin.Instance = plugin;
            var jiggle = plugin.Runtime;
            var roots = new List<GameObject>(); var meshes = new List<Mesh>();
            var bodies = new List<SkinnedMeshRenderer>(); var bones = new List<Transform>();
            Engine engine = null;
            int prepared = 0, evaluated = 0, presented = 0;
            try
            {
                for (int c = 0; c < 2; c++)
                {
                    var root = new GameObject("pipeline character " + c); roots.Add(root);
                    root.transform.position = Vector3.right * c * 4;
                    var first = new GameObject("pipeline bone").transform; first.SetParent(root.transform, false); bones.Add(first);
                    var tip = new GameObject("pipeline tip").transform; tip.SetParent(first, false); tip.localPosition = Vector3.up;
                    var end = new GameObject("pipeline end").transform; end.SetParent(tip, false); end.localPosition = Vector3.up * .2f;
                    var body = root.AddComponent<SkinnedMeshRenderer>(); bodies.Add(body);
                    var mesh = Body(root.transform, first, tip); meshes.Add(mesh);
                    body.sharedMesh = mesh; body.bones = new[] { first, tip }; body.rootBone = first; body.quality = SkinQuality.Bone4;
                    var character = root.AddComponent<ChaControl>();
                    studio.dicObjectCtrl.Add(c, new Studio.OCIChar { charInfo = character, objectInfo = new Studio.ObjectInfo { dicKey = c }, treeNodeObject = root.AddComponent<Studio.TreeNodeObject>() });
                    var cloth = new GameObject("pipeline cloth"); cloth.transform.SetParent(root.transform, false);
                    var clothMesh = new Mesh { vertices = new[] { new Vector3(-3,-2,.02f),new Vector3(3,-2,.02f),new Vector3(0,4,.02f) }, triangles = new[] { 0,1,2 } };
                    clothMesh.RecalculateNormals(); clothMesh.RecalculateBounds(); meshes.Add(clothMesh);
                    clothMesh.bindposes = mesh.bindposes;
                    clothMesh.boneWeights = mesh.boneWeights;
                    var clothRenderer = cloth.AddComponent<SkinnedMeshRenderer>();
                    clothRenderer.sharedMesh = clothMesh; clothRenderer.bones = body.bones; clothRenderer.rootBone = first; clothRenderer.quality = SkinQuality.Bone4;
                }
                jiggle.ScanSelected();
                foreach (var character in jiggle.Characters)
                {
                    foreach (var bone in character.Root.GetComponentsInChildren<Transform>())
                        if (bone.name == "pipeline bone" || bone.name == "pipeline tip") character.GetBoneSettings(JiggleTransformPath.Get(character.Root.transform, bone)).Enabled = true;
                    foreach (var renderer in character.Renderers)
                    {
                        renderer.Settings.RenderMode = mode;
                        renderer.Settings.SubdivisionLevel = level;
                    }
                    character.Rebuild();
                }
                engine = new Engine { GpuEnabled = true, GpuShader = shader, Workers = 1 };
                engine.Catalog.SetDiscovery(roots.Select(r => r.transform));
                while (engine.Catalog.Busy) engine.Catalog.Tick();
                check(engine.Catalog.Entries.Count == 4, label + " catalog excludes physical proxies");
                for (int c = 0; c < 2; c++)
                {
                    var target = new TargetRecord { Static = false, Mesh = engine.Catalog.Entries.Single(e => e.Renderer == bodies[c]).Locator.Copy() };
                    var source = engine.Catalog.Entries.Single(e => e.Renderer.transform.parent == roots[c].transform && e.Renderer.name == "pipeline cloth");
                    var binding = new BindingRecord { TargetId = target.Id, Owner = target.Mesh.Owner, Scope = "scene", Source = source.Locator.Copy(),
                        Parameters = new Parameters { Depth = .025f, Transition = .1f, Width = .25f, Projection = .7f, Iterations = 0, Smoothing = 0, Pressure = true },
                        Follow = new FollowSettings { Enabled = mode == JiggleRenderMode.PostSkinProxy, Nodes = 16, Range = 5, Thickness = 0 } };
                    engine.State.Targets.Add(target); engine.State.Bindings.Add(binding);
                    binding.PressureId = engine.EnsureField(null, engine.Handle(source), 1).Id;
                }
                MeshInterop.PreparePhysics = () => prepared++;
                MeshInterop.EvaluateFrame = () => { evaluated++; engine.Frame(); };
                MeshInterop.PresentationComplete = () => { presented++; engine.RefreshPresentation(); };
                Action frame = () =>
                {
                    int before = evaluated;
                    jiggle.Update(1f / 60, false);
                    check(evaluated == before + 1 && prepared == evaluated && presented == evaluated, label + " one ordered surface evaluation for two characters");
                    check(string.IsNullOrEmpty(jiggle.Performance.LastError) && string.IsNullOrEmpty(engine.LastError), label + " runtime error: " + jiggle.Performance.LastError + " / " + engine.LastError);
                };
                for (int f = 0; f < 5; f++) frame();
                check(engine.GpuEnabled, label + " optional CPU adaptation keeps GPU preference");
                if (mode == JiggleRenderMode.FastRig && level == 0) check(engine.GpuBodySolves == 2, label + " unprocessed FastRig keeps GPU solve");
                else check(engine.GpuBodySolves == 0 && engine.BodySolves == 2, label + " processed/PostSkin uses exact CPU pose mapping");
                foreach (var t in engine.State.Targets)
                {
                    var h = engine.Target(t);
                    var binding = jiggle.Characters.Single(c => c.Root == h.Renderer.gameObject).Renderers[0];
                    check(engine.InspectResult(engine.State.Bindings.Single(b => b.TargetId == t.Id).Id) != null, label + " real binding solve result");
                    check(h.Output != null && h.Output.vertices.Where((p,i) => (p-MeshData.V(h.Rest.Positions[i])).sqrMagnitude > 1e-10f).Any(), label + " visible nonzero squeeze");
                    MatchDisplay(h, binding, (SkinnedMeshRenderer)h.Renderer, label + " live display");
                    var sourceBinding = engine.State.Bindings.Single(b => b.TargetId == t.Id);
                    if (sourceBinding.Follow.Enabled)
                    {
                        var followed = engine.Handle(engine.Catalog.Resolve(sourceBinding.Source));
                        var physical = jiggle.Characters.Single(c => c.Root == h.Renderer.gameObject).Renderers.Single(r => Private<SkinnedMeshRenderer>(r, "_source") == followed.Renderer);
                        check(followed.Output != null, label + " actual source follow output");
                        MatchDisplay(followed, physical, (SkinnedMeshRenderer)followed.Renderer, label + " source follow");
                    }
                    t.Static = true;
                    h.PickNeeded = false; h.DisplayNeeded = false;
                }
                frame();
                var perf = jiggle.Performance;
                float exclusive = perf.SimulationMilliseconds + perf.InputMilliseconds + perf.FleshSqueezeMilliseconds
                    + perf.BakeMilliseconds + perf.SurfaceMilliseconds + perf.FusedSurfaceMilliseconds + perf.VertexMilliseconds + perf.UploadMilliseconds
                    + perf.RendererMilliseconds + perf.SnapshotMilliseconds;
                check(Math.Abs(exclusive - perf.TotalMilliseconds) < .2f, label + " exclusive timing stages agree with total without double counting");
                check(perf.PostSkinRenderers + perf.FastRigRenderers == perf.ActiveRenderers,
                    label + " diagnostics identify all actual renderer modes");
                int refreshes = engine.Static.Refreshes;
                var handles = engine.State.Targets.Select(t => engine.Target(t)).ToArray();
                var bakes = handles.Select(h => h.SamplerBakes).ToArray();
                for (int f = 0; f < 8; f++)
                {
                    foreach (var bone in bones) bone.localRotation = Quaternion.Euler(f * 2, f * 3, 0);
                    frame();
                }
                check(engine.Static.Refreshes == refreshes && engine.BodySolves == 0, label + " static physics movement does not re-solve");
                check(engine.Follow.Solves == 0, label + " pure static source following does not re-solve on physical movement");
                for (int c = 0; c < handles.Length; c++) check(handles[c].SamplerBakes == bakes[c], label + " closed preview static movement adds no FleshSqueeze input bakes");
                var displayBakes = handles.Select(h => h.DisplayBakes).ToArray();
                var skins = handles.Select(h => h.SkinPreparations).ToArray();
                var bvhs = handles.Select(h => h.InputBvhRefits).ToArray();
                foreach (var h in handles) { h.PickNeeded = false; h.DisplayNeeded = true; }
                for (int f = 0; f < 8; f++)
                {
                    foreach (var bone in bones) bone.localRotation = Quaternion.Euler(f * 3, f * 4, f);
                    frame();
                    foreach (var target in engine.State.Targets)
                    {
                        var h = engine.Target(target);
                        var character = jiggle.Characters.First(c => c.Root == h.Renderer.transform.root.gameObject);
                        var rendererBinding = character.Renderers.First(r => r.SourceVertexCount == h.Rest.Positions.Length);
                        MatchDisplay(h, rendererBinding, (SkinnedMeshRenderer)h.Renderer, label + " idle preview " + f);
                    }
                }
                for (int c = 0; c < handles.Length; c++)
                {
                    check(handles[c].SamplerBakes == bakes[c], label + " active preview needs no input BakeMesh");
                    check(handles[c].SkinPreparations == skins[c] && handles[c].InputBvhRefits == bvhs[c], label + " pure preview prepares no inverse skin or input BVH");
                    if (mode == JiggleRenderMode.PostSkinProxy)
                        check(handles[c].DisplayBakes == displayBakes[c] && handles[c].PreviewPositions != null, label + " PostSkin published preview needs no output BakeMesh");
                    handles[c].PickNeeded = handles[c].DisplayNeeded = false;
                }
                var fleshData = DocumentCodec.Encode(engine.State);
                var jiggleData = JsonUtility.FromJson<JiggleSceneState>(JsonUtility.ToJson(jiggle.CaptureState()));
                engine.Dispose(); engine = new Engine { GpuEnabled = true, GpuShader = shader, Workers = 1, State = DocumentCodec.Decode(fleshData) };
                engine.Catalog.SetDiscovery(roots.Select(r => r.transform)); while (engine.Catalog.Busy) engine.Catalog.Tick();
                jiggle.BeginRestoreState(jiggleData, studio.dicObjectCtrl, false);
                for (int f = 0; f < 8; f++)
                {
                    jiggle.UpdateBindings(Time.frameCount + f);
                    frame();
                }
                check(jiggle.Characters.Count == 2 && engine.State.Targets.Count == 2 && engine.State.Bindings.Count == 2, label + " both saved states restore two characters");
                foreach (var t in engine.State.Targets) check(engine.Target(t).Output != null && MeshInterop.Resolve(engine.Target(t).Renderer) != null, label + " restored visible effect and physical provider");
                MeshInterop.EvaluateFrame = () => { throw new InvalidOperationException("intentional surface failure"); };
                jiggle.Update(1f / 60, false);
                check(jiggle.Performance.LogicalSteps > 0 && jiggle.Performance.LastError.Contains("intentional surface failure"), label + " surface failure does not stop physics/presentation");
            }
            finally
            {
                MeshInterop.PreparePhysics = null; MeshInterop.EvaluateFrame = null; MeshInterop.PresentationComplete = null;
                if (engine != null) engine.Dispose(); jiggle.Clear();
                JigglePhysicsPlugin.Instance = null; Studio.Studio.Instance = priorStudio;
                foreach (var mesh in meshes) MeshData.Destroy(mesh); foreach (var root in roots) MeshData.Destroy(root);
            }
        }
    }
}
