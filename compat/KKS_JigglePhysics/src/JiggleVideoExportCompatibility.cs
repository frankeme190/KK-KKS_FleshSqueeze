using System;
using System.Collections;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;

namespace KksJigglePhysics
{
    internal static class JiggleVideoExportCompatibility
    {
        private const string VideoExportGuid = "com.joan6694.illusionplugins.videoexport";
        public static bool IsInstalled { get; private set; }
        public static string Version { get; private set; }
        public static string Backend { get; private set; }
        public static string DynamicBoneMode { get; private set; }
        private static BepInEx.PluginInfo _pluginInfo;
        private static int _lastProbeFrame = -1;
        private static bool _lastCaptureActive;

        public static void Refresh()
        {
            IsInstalled = false;
            Version = string.Empty;
            Backend = string.Empty;
            DynamicBoneMode = string.Empty;
            _pluginInfo = null;
            try
            {
                BepInEx.PluginInfo info;
                if (Chainloader.PluginInfos.TryGetValue(VideoExportGuid, out info) && info != null)
                {
                    IsInstalled = true;
                    _pluginInfo = info;
                    Version = info.Metadata != null && info.Metadata.Version != null
                        ? info.Metadata.Version.ToString() : "unknown";
                }
            }
            catch (Exception)
            {
                // Soft detection must never affect simulation startup.
            }
        }

        public static void UpdateRuntimeStatus(int frameCount, bool captureActive)
        {
            if (!IsInstalled || _pluginInfo == null)
                return;
            if (_lastProbeFrame >= 0 && frameCount - _lastProbeFrame < 60
                && captureActive == _lastCaptureActive)
                return;
            _lastProbeFrame = frameCount;
            _lastCaptureActive = captureActive;
            try
            {
                object instance = _pluginInfo.Instance;
                if (instance == null)
                {
                    Backend = "initializing";
                    return;
                }
                Type type = instance.GetType();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                FieldInfo selectedField = type.GetField("_selectedPlugin", flags);
                FieldInfo pluginsField = type.GetField("_screenshotPlugins", flags);
                int selected = selectedField != null ? Convert.ToInt32(selectedField.GetValue(instance)) : -1;
                IList plugins = pluginsField != null ? pluginsField.GetValue(instance) as IList : null;
                object backend = plugins != null && selected >= 0 && selected < plugins.Count
                    ? plugins[selected]
                    : null;
                Backend = backend != null ? ReadBackendName(backend, flags) : "unknown backend";

                FieldInfo dynamicBoneField = type.GetField("_selectedUpdateDynamicBones", flags);
                object dynamicBoneMode = dynamicBoneField != null ? dynamicBoneField.GetValue(instance) : null;
                DynamicBoneMode = dynamicBoneMode != null ? dynamicBoneMode.ToString() : string.Empty;
            }
            catch (Exception)
            {
                Backend = "backend probe unavailable";
                DynamicBoneMode = string.Empty;
            }
        }

        private static string ReadBackendName(object backend, BindingFlags flags)
        {
            Type type = backend.GetType();
            PropertyInfo nameProperty = type.GetProperty("name", flags);
            object name = nameProperty != null ? nameProperty.GetValue(backend, null) : null;
            string result = name != null ? name.ToString() : type.Name;
            FieldInfo captureMode = type.GetField("_captureMode", flags);
            if (captureMode != null)
            {
                object mode = captureMode.GetValue(backend);
                if (mode != null)
                    result += " / " + mode;
            }
            FieldInfo captureType = type.GetField("_captureType", flags);
            if (captureType != null)
            {
                object mode = captureType.GetValue(backend);
                if (mode != null)
                    result += " / " + mode;
            }
            return result;
        }

        public static string Status
        {
            get
            {
                if (!IsInstalled)
                    return "VE not detected; Unity capture clock";
                string status = "VE " + Version;
                if (!string.IsNullOrEmpty(Backend))
                    status += " | " + Backend;
                if (!string.IsNullOrEmpty(DynamicBoneMode))
                    status += " | DB " + DynamicBoneMode;
                return status;
            }
        }
    }
}
