using System;
using UnityEngine;

namespace KksJigglePhysics
{
    // Unity 5.6 has no public PlayerLoop API. Normal camera culling follows LateUpdate.
    internal static class JiggleFrameDriver
    {
        private static Action _callback;
        private static JiggleNoCameraDriver _host;
        private static bool _stepping;
        private static int _lastFrame = -1;
        private static int _lateReadyFrame = -1;
        private static Camera[] _cameras = new Camera[4];
        private static string _stage = "KK/DirectRuntime";

        public static bool IsInstalled { get { return _callback != null; } }
        public static string SamplingStage { get { return _stage; } }

        public static bool Install(Action callback)
        {
            if (callback == null) return false;
            if (IsInstalled) return true;
            _callback = callback;
            _lastFrame = -1;
            _lateReadyFrame = -1;
            GameObject owner = new GameObject("KK Jiggle frame driver");
            owner.hideFlags = HideFlags.HideAndDontSave;
            if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(owner);
            _host = owner.AddComponent<JiggleNoCameraDriver>();
            Camera.onPreCull += BeforeCamera;
            return true;
        }

        public static void Uninstall()
        {
            Camera.onPreCull -= BeforeCamera;
            _callback = null;
            if (_host != null) UnityEngine.Object.Destroy(_host.gameObject);
            _host = null;
            _stepping = false;
            _lastFrame = -1;
            _lateReadyFrame = -1;
            _stage = "KK/DirectRuntime";
        }

        private static void BeforeCamera(Camera camera)
        {
            if (_lateReadyFrame != Time.frameCount || camera == null || camera.cameraType != CameraType.Game
                || JiggleFleshSqueezeCompatibility.IsHelper(camera.transform)) return;
            Invoke("KK/BeforeFirstCameraPreCull");
        }

        internal static void WithoutCamera()
        {
            _lateReadyFrame = Time.frameCount;
            int count = Camera.allCamerasCount;
            if (_cameras.Length < count) _cameras = new Camera[count];
            int used = Camera.GetAllCameras(_cameras);
            bool hasGameCamera = false;
            for (int i = 0; i < used; i++)
            {
                Camera camera = _cameras[i];
                if (camera != null && camera.enabled && camera.gameObject.activeInHierarchy
                    && camera.cameraType == CameraType.Game
                    && !JiggleFleshSqueezeCompatibility.IsHelper(camera.transform)) hasGameCamera = true;
                _cameras[i] = null;
            }
            if (!hasGameCamera) Invoke("KK/NoCameraLateUpdate");
        }

        private static void Invoke(string stage)
        {
            if (_stepping || _callback == null || _lastFrame == Time.frameCount) return;
            _lastFrame = Time.frameCount;
            _stepping = true;
            _stage = stage;
            try { _callback(); }
            finally { _stepping = false; _stage = "KK/DirectRuntime"; }
        }
    }

    [DefaultExecutionOrder(32000)]
    internal sealed class JiggleNoCameraDriver : MonoBehaviour
    {
        private void LateUpdate() { JiggleFrameDriver.WithoutCamera(); }
    }
}
