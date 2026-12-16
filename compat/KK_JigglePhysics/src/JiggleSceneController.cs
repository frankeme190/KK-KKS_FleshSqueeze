using System;
using System.Collections.Generic;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using Studio;

namespace KksJigglePhysics
{
    internal sealed class JiggleSceneController : SceneCustomFunctionController
    {
        protected override void OnSceneSave()
        {
            JigglePhysicsPlugin plugin = JigglePhysicsPlugin.Instance;
            if (plugin == null)
                return;
            JiggleSceneState state = plugin.Runtime.CaptureState();
            PluginData data = new PluginData();
            data.version = JiggleSceneState.CurrentVersion;
            data.data["json"] = JigglePersistenceJson.Serialize(state);
            SetExtendedData(data);
        }

        protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            JigglePhysicsPlugin plugin = JigglePhysicsPlugin.Instance;
            if (plugin == null)
                return;
            bool import = operation == SceneOperationKind.Import;
            PluginData data = GetExtendedData();
            if (data == null || data.data == null || !data.data.ContainsKey("json"))
            {
                if (!import)
                    plugin.Runtime.Clear();
                return;
            }
            if (data.version != JiggleSceneState.CurrentVersion)
            {
                if (!import)
                    plugin.Runtime.Clear();
                plugin.Runtime.Status = "Ignored incompatible Jiggle scene data V" + data.version
                    + "; only V" + JiggleSceneState.CurrentVersion + " is supported.";
                return;
            }
            try
            {
                string json = data.data["json"] as string;
                JiggleSceneState state = JigglePersistenceJson.Deserialize<JiggleSceneState>(json);
                Dictionary<int, ObjectCtrlInfo> objectMap = CopyMap(loadedItems);
                plugin.Runtime.BeginRestoreState(state, objectMap, import);
            }
            catch (Exception ex)
            {
                if (!import)
                    plugin.Runtime.Clear();
                plugin.Runtime.Status = "Jiggle scene load failed: " + ex.Message;
            }
        }

        protected override void OnObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> copiedItems)
        {
            JigglePhysicsPlugin plugin = JigglePhysicsPlugin.Instance;
            if (plugin != null)
                plugin.Runtime.HandleObjectsCopied(CopyMap(copiedItems));
        }

        protected override void OnObjectDeleted(ObjectCtrlInfo objectCtrlInfo)
        {
            JigglePhysicsPlugin plugin = JigglePhysicsPlugin.Instance;
            if (plugin != null)
                plugin.Runtime.RemoveObject(objectCtrlInfo);
        }

        private static Dictionary<int, ObjectCtrlInfo> CopyMap(ReadOnlyDictionary<int, ObjectCtrlInfo> source)
        {
            Dictionary<int, ObjectCtrlInfo> result = new Dictionary<int, ObjectCtrlInfo>();
            if (source != null)
            {
                foreach (KeyValuePair<int, ObjectCtrlInfo> pair in source)
                    result[pair.Key] = pair.Value;
            }
            return result;
        }
    }
}
