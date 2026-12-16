using System;
using System.Reflection;
using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleFleshSqueezeCompatibility
    {
        internal delegate void RegisterPose(Renderer renderer, object owner, string name,
            Func<Transform[]> bones, Func<Mesh, BoneWeight[]> weights,
            Func<Mesh, Matrix4x4[][]> postSkin, Func<int> revision,
            Func<bool> active, Func<bool> cpuOnly, Func<bool> visible, Action changed,
            Func<Vector3[][]> presented);

        private static Type _api;
        private static RegisterPose _register;
        private static Action<Renderer, object> _unregister;
        private static Action<Renderer, object, Func<Vector3[]>> _preview;
        private static Action _prepare, _evaluate;
        private static Func<GameObject, bool> _paused;
        private static Func<Transform, bool> _helper;
        private static Func<string> _diagnostic;
        private static bool _searched;
        public static string LastError = string.Empty;

        static JiggleFleshSqueezeCompatibility()
        {
            AppDomain.CurrentDomain.AssemblyLoad += AssemblyLoaded;
        }

        private static void AssemblyLoaded(object sender, AssemblyLoadEventArgs args)
        {
            if (_api == null) _searched = false;
        }

        private static void Resolve()
        {
            if (_searched) return;
            _searched = true;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type api = assembly.GetType("FleshSqueeze.Runtime.MeshInterop", false);
                if (api == null) continue;
                try
                {
                    FieldInfo protocol = api.GetField("Protocol");
                    if (protocol == null || (int)protocol.GetRawConstantValue() != 1)
                        throw new NotSupportedException("FleshSqueeze mesh interop protocol is unsupported");
                    _register = (RegisterPose)Delegate.CreateDelegate(typeof(RegisterPose), api.GetMethod("Register"));
                    _unregister = (Action<Renderer, object>)Delegate.CreateDelegate(typeof(Action<Renderer, object>), api.GetMethod("Unregister"));
                    var preview = api.GetMethod("RegisterPreview");
                    _preview = preview == null ? null : (Action<Renderer, object, Func<Vector3[]>>)Delegate.CreateDelegate(typeof(Action<Renderer, object, Func<Vector3[]>>), preview);
                    _paused = (Func<GameObject, bool>)Delegate.CreateDelegate(typeof(Func<GameObject, bool>), api.GetMethod("IsPaused"));
                    _helper = (Func<Transform, bool>)Delegate.CreateDelegate(typeof(Func<Transform, bool>), api.GetMethod("IsOwnedHelper"));
                    _diagnostic = (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), api.GetMethod("Diagnostic"));
                    _api = api;
                }
                catch (Exception ex)
                {
                    _register = null;
                    LastError = "FleshSqueeze compatibility: " + ex.Message;
                }
                return;
            }
        }

        public static void Register(JiggleRendererBinding binding, Renderer source,
            Func<Transform[]> bones, Func<Mesh, BoneWeight[]> weights,
            Func<Mesh, Matrix4x4[][]> postSkin, Func<int> revision,
            Func<bool> active, Func<bool> cpuOnly, Func<bool> visible, Action changed,
            Func<Vector3[][]> presented)
        {
            Resolve();
            if (_register == null) return;
            _register(source, binding, "KKS_JigglePhysics", bones, weights, postSkin, revision,
                active, cpuOnly, visible, changed, presented);
        }

        public static void Unregister(JiggleRendererBinding binding, Renderer source)
        {
            if (_unregister != null) _unregister(source, binding);
        }
        public static void RegisterPreview(JiggleRendererBinding binding, Renderer source, Func<Vector3[]> positions)
        {
            if (_preview != null) _preview(source, binding, positions);
        }

        public static bool IsPaused(GameObject root)
        {
            Resolve();
            return _paused != null && _paused(root);
        }

        public static bool IsHelper(Transform node)
        {
            Resolve();
            return _helper != null && _helper(node);
        }

        // Only the optional frame delegates need refreshing; reflection is not used per vertex.
        public static void PreparePhysics()
        {
            Resolve();
            if (_api == null) return;
            _prepare = _api.GetField("PreparePhysics").GetValue(null) as Action;
            if (_prepare != null) _prepare();
        }

        public static void EvaluateSurface()
        {
            if (_api == null) return;
            _evaluate = _api.GetField("EvaluateFrame").GetValue(null) as Action;
            if (_evaluate != null) _evaluate();
        }

        public static string Diagnostic()
        {
            Resolve();
            return _diagnostic != null ? _diagnostic() : LastError.Length == 0
                ? "FleshSqueeze 未加载，Jiggle 独立运行。" : LastError;
        }

        public static void PresentationComplete()
        {
            if (_api == null) return;
            var complete = _api.GetField("PresentationComplete").GetValue(null) as Action;
            if (complete != null) complete();
        }
    }
}
