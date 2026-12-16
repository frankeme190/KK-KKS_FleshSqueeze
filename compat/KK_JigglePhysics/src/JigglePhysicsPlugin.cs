using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using KKAPI.Studio.SaveLoad;
using Studio;
using System.IO;
using UnityEngine;

namespace KksJigglePhysics
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInProcess("CharaStudio")]
    [BepInDependency("marco.kkapi", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("com.bepis.bepinex.extendedsave", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("fleshsqueeze.kk", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class JigglePhysicsPlugin : BaseUnityPlugin
    {
        public const string Guid = "local.kk.jigglephysics";
        public const string SaveGuid = "local.kks.jigglephysics";
        public const string Name = "KK Jiggle Physics";
        public const string Version = "0.11.4.6";

        public static JigglePhysicsPlugin Instance { get; private set; }

        internal readonly JiggleRuntime Runtime = new JiggleRuntime();
        private JiggleWindow _window;
        private Harmony _harmony;
        private ConfigEntry<KeyboardShortcut> _toggleWindow;
        private ConfigEntry<bool> _openOnStartup;
        private ConfigEntry<bool> _chinese;
        private ConfigEntry<float> _windowX;
        private ConfigEntry<float> _windowY;
        private ConfigEntry<float> _windowWidth;
        private ConfigEntry<float> _windowHeight;
        private ConfigEntry<int> _page;
        private bool _playerLoopFallback;

        private void Awake()
        {
            Instance = this;
            JiggleVideoExportCompatibility.Refresh();
            BindConfig();
            JiggleBonePresetManager.Initialize(Path.Combine(Path.Combine(Paths.ConfigPath, "KK_JigglePhysics"), "Presets"));
            _window = new JiggleWindow(Runtime);
            _window.Visible = _openOnStartup.Value;
            _window.Chinese = _chinese.Value;
            _window.Page = Mathf.Clamp(_page.Value, 0, 6);
            _window.Rect = new Rect(
                _windowX.Value,
                _windowY.Value,
                Mathf.Max(720f, _windowWidth.Value),
                Mathf.Max(520f, _windowHeight.Value));
            _harmony = new Harmony(Guid);
            try
            {
                JiggleInputPatches.Install(_harmony);
                JigglePoseTimingHooks.Install(_harmony);
                if (!string.IsNullOrEmpty(JigglePoseTimingHooks.LastError))
                    Logger.LogWarning("Pose timing hook installation partially failed: " + JigglePoseTimingHooks.LastError);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Input patch installation failed: " + ex.Message);
            }
            InstallRigLifecycleHooks();
            StudioSaveLoadApi.RegisterExtraBehaviour<JiggleSceneController>(SaveGuid);
            if (!JiggleFrameDriver.Install(PrepareLogicalFrame))
            {
                _playerLoopFallback = true;
                Logger.LogWarning("KK Jiggle pre-cull driver unavailable; using LateUpdate fallback. Capture determinism is limited.");
            }
            Camera.onPreCull += HandleCameraPreCull;
            Camera.onPostRender += HandleCameraPostRender;
            Logger.LogInfo(Name + " " + Version + " initialized.");
        }

        private void InstallRigLifecycleHooks()
        {
            try
            {
                _harmony.Patch(AccessTools.Method(typeof(OCIChar), "ChangeChara", new[] { typeof(string) }),
                    prefix: new HarmonyMethod(typeof(JigglePhysicsPlugin), "BeforeChangeCharacter"));
            }
            catch (Exception ex) { Logger.LogWarning("Jiggle ChangeChara hook: " + ex.Message); }
            try
            {
                _harmony.Patch(AccessTools.Method(typeof(ChaControl), "Reload",
                    new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) }),
                    prefix: new HarmonyMethod(typeof(JigglePhysicsPlugin), "BeforeReloadCharacter"));
            }
            catch (Exception ex) { Logger.LogWarning("Jiggle Reload hook: " + ex.Message); }
        }

        private static void BeforeChangeCharacter(OCIChar __instance)
        {
            if (__instance != null)
                BeforeReloadCharacter(__instance.charInfo);
        }

        private static void BeforeReloadCharacter(ChaControl __instance)
        {
            JigglePhysicsPlugin plugin = Instance;
            if (plugin == null)
                return;
            try { plugin.Runtime.BeforeCharacterReload(__instance); }
            catch (Exception ex) { plugin.Logger.LogWarning("Jiggle rig invalidation: " + ex.Message); }
        }

        private void Update()
        {
            if (JiggleInputPatches.ReadShortcut(_toggleWindow.Value))
                _window.Visible = !_window.Visible;
            JiggleInputPatches.BlockInput = _window != null && _window.Visible && _window.InputBlocked;
        }

        private void LateUpdate()
        {
            if (_playerLoopFallback)
                PrepareLogicalFrame();
        }

        private void HandleCameraPreCull(Camera camera)
        {
            try
            {
                Runtime.BeginRender();
            }
            catch (Exception ex)
            {
                Runtime.EndRenderNow();
                Runtime.Performance.LastError = "BeginRender: " + ex.Message;
                Logger.LogWarning("Jiggle render begin failed: " + ex.Message);
            }
        }

        private void HandleCameraPostRender(Camera camera)
        {
            try
            {
                Runtime.EndRender();
            }
            catch (Exception ex)
            {
                Runtime.EndRenderNow();
                Runtime.Performance.LastError = "EndRender: " + ex.Message;
                Logger.LogWarning("Jiggle render end failed: " + ex.Message);
            }
        }

        private void OnGUI()
        {
            if (_window == null)
                return;
            if (JiggleBlenderFrameClock.IsCaptureActive)
            {
                _window.SuppressForCapture();
                return;
            }
            try
            {
                JiggleInputPatches.AllowPluginInput = true;
                _window.Draw();
                JiggleInputPatches.BlockInput = _window.Visible && _window.InputBlocked;
            }
            catch (Exception ex)
            {
                Runtime.Performance.LastError = "UI: " + ex.Message;
                Logger.LogWarning("Jiggle UI failed: " + ex);
            }
            finally
            {
                JiggleInputPatches.AllowPluginInput = false;
            }
        }

        private void OnDestroy()
        {
            SaveWindowState();
            JiggleFrameDriver.Uninstall();
            _playerLoopFallback = false;
            JiggleBlenderFrameClock.ResetCaptureState();
            Camera.onPreCull -= HandleCameraPreCull;
            Camera.onPostRender -= HandleCameraPostRender;
            Runtime.EndRenderNow();
            Runtime.Clear();
            if (_window != null)
                _window.Destroy();
            JiggleDebugOverlay.Destroy();
            JiggleInputPatches.BlockInput = false;
            if (_harmony != null)
                _harmony.UnpatchSelf();
            if (Instance == this)
                Instance = null;
        }

        private void OnRenderObject()
        {
            if (!JiggleBlenderFrameClock.IsCaptureActive && _window != null && _window.ShowDebugOverlay)
                JiggleDebugOverlay.Draw(Runtime);
        }

        private void PrepareLogicalFrame()
        {
            try
            {
                JiggleBlenderFrameClock.RefreshCaptureState();
                JiggleVideoExportCompatibility.UpdateRuntimeStatus(
                    Time.frameCount, JiggleBlenderFrameClock.IsCaptureActive);
                Runtime.Update(Time.deltaTime, _playerLoopFallback);
            }
            catch (Exception ex)
            {
                Runtime.Performance.LastError = ex.GetType().Name + ": " + ex.Message;
                Logger.LogWarning("Jiggle logical frame update failed: " + ex);
            }
        }

        private void BindConfig()
        {
            _toggleWindow = Config.Bind("Hotkeys", "Toggle window", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl), "Open or close the Jiggle Physics window.");
            _openOnStartup = Config.Bind("General", "Open window on startup", false, "Open the Jiggle Physics window when Studio starts.");
            _chinese = Config.Bind("UI", "Chinese", true, "Use Chinese UI text.");
            _windowX = Config.Bind("UI", "Window X", 90f, "Window horizontal position.");
            _windowY = Config.Bind("UI", "Window Y", 90f, "Window vertical position.");
            _windowWidth = Config.Bind("UI", "Window width", 920f, "Window width.");
            _windowHeight = Config.Bind("UI", "Window height", 650f, "Window height.");
            _page = Config.Bind("UI", "Active page", 0, "Last active workflow page.");
        }

        private void SaveWindowState()
        {
            if (_window == null)
                return;
            _chinese.Value = _window.Chinese;
            _windowX.Value = _window.Rect.x;
            _windowY.Value = _window.Rect.y;
            _windowWidth.Value = _window.Rect.width;
            _windowHeight.Value = _window.Rect.height;
            _page.Value = _window.Page;
            Config.Save();
        }
    }
}
