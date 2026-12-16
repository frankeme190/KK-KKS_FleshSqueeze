using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace KksJigglePhysics
{
    internal static class JigglePoseTimingHooks
    {
        public static int PatchedCount { get; private set; }
        public static string LastError { get; private set; }

        public static void Install(Harmony harmony)
        {
            PatchedCount = 0;
            LastError = string.Empty;
            HashSet<MethodBase> patched = new HashSet<MethodBase>();
            PatchPostfix(harmony, patched, "DynamicBone", "LateUpdate");
            PatchPostfix(harmony, patched, "DynamicBone_Ver01", "LateUpdate");
            PatchPostfix(harmony, patched, "DynamicBone_Ver02", "LateUpdate");
            PatchPostfix(harmony, patched, "DynamicBoneBust", "LateUpdate");
            PatchPostfix(harmony, patched, "Performancer.HookPatch+Hooks", "DynamicBonesBeforeLateUpdate");
        }

        private static void PatchPostfix(
            Harmony harmony,
            HashSet<MethodBase> patched,
            string typeName,
            string methodName)
        {
            try
            {
                Type type = AccessTools.TypeByName(typeName);
                if (type == null)
                    return;
                MethodInfo original = AccessTools.Method(type, methodName);
                MethodInfo postfix = AccessTools.Method(typeof(JigglePoseTimingHooks), "PoseUpdatedPostfix");
                if (original == null || postfix == null)
                    return;
                if (!patched.Add(original))
                    return;
                harmony.Patch(original, postfix: new HarmonyMethod(postfix));
                PatchedCount++;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static void PoseUpdatedPostfix()
        {
            JigglePhysicsPlugin plugin = JigglePhysicsPlugin.Instance;
            if (plugin != null)
                plugin.Runtime.NotifyDynamicPoseSignal();
        }
    }
}
