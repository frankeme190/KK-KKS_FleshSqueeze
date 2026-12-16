using System;
using UnityEngine;
using FleshSqueeze.Runtime;
using FleshSqueeze.Core;

namespace KksJigglePhysics
{
    public static class JiggleKkPlatformChecks
    {
        public static void Run(Action<bool, string> check)
        {
            var options = new JiggleParallelOptions { MaxDegreeOfParallelism = 4 };
            var result = new int[103];
            for (int pass = 0; pass < 32; pass++)
            {
                JiggleParallel.For(3, result.Length, options, i => result[i] = i * i);
                for (int i = 3; i < result.Length; i++) check(result[i] == i * i, "CLR2 workers exact disjoint result");
            }
            bool failed = false;
            try { JiggleParallel.For(0, 4, options, i => { if (i == 2) throw new Exception("worker failure probe"); }); }
            catch (InvalidOperationException) { failed = true; }
            check(failed, "CLR2 worker error is surfaced after draining all workers");
            JiggleParallel.For(0, result.Length, options, i => result[i] = -i);
            check(result[102] == -102 && options.Pending == 0, "Worker cache remains usable after failure");

            var source = new Mesh { name = "KK 16-bit boundary" };
            var positions = new Vector3[65534];
            positions[65531] = Vector3.zero; positions[65532] = Vector3.right; positions[65533] = Vector3.up;
            source.vertices = positions;
            source.triangles = new[] { 65531, 65532, 65533 };
            JiggleProcessedMesh processed = null;
            try
            {
                var settings = new JiggleRendererSettings { SubdivisionLevel = 1, MaxProcessedVertices = 150000 };
                failed = false;
                try { processed = JiggleMeshProcessor.Process(source, null, settings, "overflow candidate"); }
                catch (InvalidOperationException error) { failed = error.Message.Contains("65535"); }
                check(failed && source.vertexCount == 65534 && source.GetTriangles(0)[2] == 65533,
                    "Overflow subdivision cancels before upload and leaves original indices intact");
                check(settings.MaxProcessedVertices == 150000, "KK effective cap does not truncate portable saved budget");
                JiggleMeshCompat.RequireVertices(65535, 150000);
                check(true, "65535 is accepted at platform boundary");
                settings.SubdivisionLevel = 0;
                processed = JiggleMeshProcessor.Process(source, null, settings, "valid high indices");
                check(processed.Mesh.vertexCount == 65534 && processed.Mesh.GetTriangles(0)[2] == 65533,
                    "16-bit high-index identity processing is exact");
            }
            finally
            {
                if (processed != null) MeshData.Destroy(processed.Mesh);
                MeshData.Destroy(source);
            }
            var q = JiggleLegacyMath.Normalize(new Quaternion(1, 2, 3, 4));
            check(Math.Abs(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w - 1) < 1e-6,
                "Old Unity quaternion normalization preserves unit rotation");
            q = JiggleLegacyMath.Normalize(new Quaternion(1e-8f, 0, 0, 0));
            check(q.x == 1 && q.w == 0, "Tiny valid quaternion retains rotation, matching Unity 2019 normalization");
            q = JiggleLegacyMath.Normalize(new Quaternion(0, 0, 0, 0));
            check(q.w == 1 && q.x == 0, "Zero quaternion normalization uses identity");
        }
    }

    [DefaultExecutionOrder(10000)]
    public sealed class JiggleKkLatePoseProbe : MonoBehaviour
    {
        public int LateFrame = -1;
        public Transform Bone;
        private void LateUpdate()
        {
            if (Bone != null) Bone.localRotation = Quaternion.Euler(0, Mathf.Sin(Time.frameCount * .1f) * 18, 0);
            LateFrame = Time.frameCount;
        }
    }

    public sealed class JiggleKkFrameChecks : MonoBehaviour
    {
        private Action<bool, string> _check;
        private Action<Exception> _finished;
        private Camera _first, _second, _helper;
        private RenderTexture _texture;
        private JiggleKkLatePoseProbe _pose;
        private int _start, _last = -1, _count, _phase;
        private JiggleRuntime _runtime;
        private Studio.Studio _previousStudio;
        private JigglePhysicsPlugin _previousPlugin;
        private JiggleCharacterBinding _character;
        private MeshHandle _handle;
        private Mesh _mesh;
        private int _prepared, _evaluated, _presented;

        public void Initialize(Action<bool, string> check, Action<Exception> finished)
        {
            _check = check; _finished = finished;
            foreach (var camera in Camera.allCameras) camera.enabled = false;
            _pose = gameObject.AddComponent<JiggleKkLatePoseProbe>();
            _texture = new RenderTexture(16, 16, 16);
            _first = NewCamera("first game camera", 0);
            _second = NewCamera("second game camera", 1);
            _helper = NewCamera("FleshSqueeze helper camera", 2);
            _helper.gameObject.AddComponent<OwnedHelper>(); _helper.enabled = false;
            _previousStudio = Studio.Studio.Instance; _previousPlugin = JigglePhysicsPlugin.Instance;
            var studio = new Studio.Studio(); Studio.Studio.Instance = studio;
            var plugin = new JigglePhysicsPlugin(); JigglePhysicsPlugin.Instance = plugin; _runtime = plugin.Runtime;
            var root = new GameObject("frame integration character"); root.transform.SetParent(transform, false);
            var first = new GameObject("frame animated bone").transform; first.SetParent(root.transform, false);
            var tip = new GameObject("frame tip").transform; tip.SetParent(first, false); tip.localPosition = Vector3.up;
            var end = new GameObject("frame end").transform; end.SetParent(tip, false); end.localPosition = Vector3.up * .2f;
            _pose.Bone = first;
            var body = root.AddComponent<SkinnedMeshRenderer>();
            _mesh = JiggleCompatibilityChecks.Body(root.transform, first, tip); body.sharedMesh = _mesh;
            body.bones = new[] { first, tip }; body.rootBone = first; body.quality = SkinQuality.Bone4;
            body.SetBlendShapeWeight(0, 43);
            studio.dicObjectCtrl.Add(1, new Studio.OCIChar { charInfo = root.AddComponent<ChaControl>(),
                objectInfo = new Studio.ObjectInfo { dicKey = 1 }, treeNodeObject = root.AddComponent<Studio.TreeNodeObject>() });
            _runtime.ScanSelected(); _character = _runtime.Characters[0];
            _character.GetBoneSettings(JiggleTransformPath.Get(root.transform, first)).Enabled = true;
            _character.GetBoneSettings(JiggleTransformPath.Get(root.transform, tip)).Enabled = true;
            _character.Renderers[0].Settings.RenderMode = JiggleRenderMode.FastRig;
            _character.Renderers[0].Settings.SubdivisionLevel = 1; _character.Rebuild();
            _handle = new MeshHandle(body) { Target = true, PickNeeded = false, DisplayNeeded = false };
            _handle.Capture(); _handle.Apply(new[] { new V3(0, 0, .01f), new V3(0, 0, .02f), new V3(0, 0, .03f) });
            MeshInterop.PreparePhysics = () => _prepared++;
            MeshInterop.EvaluateFrame = () => _evaluated++;
            MeshInterop.PresentationComplete = () => _presented++;
            _start = Time.frameCount;
            _check(JiggleFrameDriver.Install(Step), "KK render driver installed");
            Camera.onPreCull += BeginRender; Camera.onPostRender += EndRender;
        }

        private Camera NewCamera(string label, float depth)
        {
            var owner = new GameObject(label); owner.transform.SetParent(transform, false);
            var camera = owner.AddComponent<Camera>(); camera.depth = depth;
            camera.cullingMask = 0; camera.targetTexture = _texture;
            return camera;
        }

        private void Step()
        {
            _check(_last != Time.frameCount, "Multi-camera rendering never steps physics twice in one frame");
            _check(_pose.LateFrame == Time.frameCount, "KK sampling follows actual LateUpdate pose");
            _check(JiggleFrameDriver.SamplingStage == (_phase == 0 || _phase == 3 ? "KK/BeforeFirstCameraPreCull" : "KK/NoCameraLateUpdate"),
                "Diagnostic identifies actual KK sampling phase");
            _last = Time.frameCount; _count++;
            _runtime.Update(1f / 60, false);
            _check(string.IsNullOrEmpty(_runtime.Performance.LastError), "Cross-frame native runtime error: " + _runtime.Performance.LastError);
            _check(_prepared == _count && _evaluated == _count && _presented == _count,
                "Native logical callback composes prepare/evaluate/present once each across actual frames");
            _check(_character.Renderers[0].IsReady && _handle.Output != null,
                "Actual-frame refined Jiggle and static FleshSqueeze output remain active");
        }

        private void BeginRender(Camera ignored) { if (_runtime != null) _runtime.BeginRender(); }
        private void EndRender(Camera ignored) { if (_runtime != null) _runtime.EndRender(); }

        private void Update()
        {
            if (_finished == null) return;
            try
            {
                if (Time.frameCount <= _start + 1) return;
                _check(_last == Time.frameCount - 1, "KK driver supplies a logical update on every camera/no-camera frame");
                if (Time.frameCount < _start + 7)
                {
                    int before = _count; _helper.Render(); _first.Render();
                    _check(_count == before, "Early auxiliary or normal manual camera render does not sample unfinished animation");
                    return;
                }
                if (_phase == 0)
                {
                    _phase = 1; _start = Time.frameCount;
                    _first.enabled = false; _second.enabled = false;
                    return;
                }
                if (_phase == 1)
                {
                    _phase = 2; _start = Time.frameCount; _helper.enabled = true;
                    _character.Renderers[0].Settings.RenderMode = JiggleRenderMode.PostSkinProxy;
                    _character.Rebuild();
                    return;
                }
                if (_phase == 2)
                {
                    _phase = 3; _start = Time.frameCount; _first.enabled = true; _second.enabled = true;
                    return;
                }
                JiggleFrameDriver.Uninstall();
                int stopped = _count; _first.Render();
                _check(_count == stopped && !JiggleFrameDriver.IsInstalled, "Uninstall removes callbacks");
                _check(JiggleFrameDriver.Install(Step), "KK driver can reinstall after teardown");
                JiggleFrameDriver.Uninstall();
                Complete(null);
            }
            catch (Exception error) { Complete(error); }
        }

        private void Complete(Exception error)
        {
            JiggleFrameDriver.Uninstall();
            Camera.onPreCull -= BeginRender; Camera.onPostRender -= EndRender;
            MeshInterop.PreparePhysics = MeshInterop.EvaluateFrame = MeshInterop.PresentationComplete = null;
            if (_handle != null) _handle.Dispose();
            if (_runtime != null) _runtime.Clear();
            Studio.Studio.Instance = _previousStudio; JigglePhysicsPlugin.Instance = _previousPlugin;
            var finished = _finished; _finished = null;
            MeshData.Destroy(_mesh); MeshData.Destroy(_texture); MeshData.Destroy(gameObject);
            if (finished != null) finished(error);
        }
    }
}
