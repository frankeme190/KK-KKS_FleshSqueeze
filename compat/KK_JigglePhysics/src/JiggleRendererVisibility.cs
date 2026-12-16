using System;
using System.Reflection;
using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleRendererVisibility
    {
        private static PropertyInfo _forceRenderingOff;
        private static Func<Renderer, bool> _getForceRenderingOff;
        private static Action<Renderer, bool> _setForceRenderingOff;
        private static bool _resolved;

        public static bool TryGet(Renderer renderer, out bool value)
        {
            value = false;
            Resolve();
            if (renderer == null || _forceRenderingOff == null)
                return false;
            try
            {
                value = _getForceRenderingOff != null ? _getForceRenderingOff(renderer)
                    : (bool)_forceRenderingOff.GetValue(renderer, null);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TrySet(Renderer renderer, bool value)
        {
            Resolve();
            if (renderer == null || _forceRenderingOff == null)
                return false;
            try
            {
                if (_setForceRenderingOff != null)
                    _setForceRenderingOff(renderer, value);
                else
                    _forceRenderingOff.SetValue(renderer, value, null);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void Resolve()
        {
            if (_resolved)
                return;
            _resolved = true;
            _forceRenderingOff = typeof(Renderer).GetProperty("forceRenderingOff", BindingFlags.Instance | BindingFlags.Public);
            if (_forceRenderingOff == null)
                return;
            try
            {
                _getForceRenderingOff = (Func<Renderer, bool>)Delegate.CreateDelegate(
                    typeof(Func<Renderer, bool>), _forceRenderingOff.GetGetMethod());
                _setForceRenderingOff = (Action<Renderer, bool>)Delegate.CreateDelegate(
                    typeof(Action<Renderer, bool>), _forceRenderingOff.GetSetMethod());
            }
            catch
            {
                // Some runtimes cannot bind native accessors. Retain the existing reflection fallback.
                _getForceRenderingOff = null;
                _setForceRenderingOff = null;
            }
        }
    }
}
