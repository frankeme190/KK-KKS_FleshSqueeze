using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleInputPatches
    {
        public static bool BlockInput;
        public static bool AllowPluginInput;

        public static void Install(Harmony harmony)
        {
            PatchBool(harmony, "GetKey", new[] { typeof(KeyCode) });
            PatchBool(harmony, "GetKeyDown", new[] { typeof(KeyCode) });
            PatchBool(harmony, "GetKeyUp", new[] { typeof(KeyCode) });
            PatchBool(harmony, "GetMouseButton", new[] { typeof(int) });
            PatchBool(harmony, "GetMouseButtonDown", new[] { typeof(int) });
            PatchBool(harmony, "GetMouseButtonUp", new[] { typeof(int) });
            PatchFloat(harmony, "GetAxis", new[] { typeof(string) });
            PatchFloat(harmony, "GetAxisRaw", new[] { typeof(string) });
            PatchBool(harmony, "GetButton", new[] { typeof(string) });
            PatchBool(harmony, "GetButtonDown", new[] { typeof(string) });
            PatchBool(harmony, "GetButtonUp", new[] { typeof(string) });
        }

        public static bool ReadShortcut(KeyboardShortcut shortcut)
        {
            bool previous = AllowPluginInput;
            AllowPluginInput = true;
            try
            {
                return shortcut.IsDown();
            }
            finally
            {
                AllowPluginInput = previous;
            }
        }

        private static void PatchBool(Harmony harmony, string methodName, Type[] arguments)
        {
            MethodInfo original = typeof(Input).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static, null, arguments, null);
            MethodInfo prefix = typeof(JiggleInputPatches).GetMethod("BlockBoolPrefix", BindingFlags.NonPublic | BindingFlags.Static);
            if (original != null && prefix != null)
                harmony.Patch(original, new HarmonyMethod(prefix), null, null);
        }

        private static void PatchFloat(Harmony harmony, string methodName, Type[] arguments)
        {
            MethodInfo original = typeof(Input).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static, null, arguments, null);
            MethodInfo prefix = typeof(JiggleInputPatches).GetMethod("BlockFloatPrefix", BindingFlags.NonPublic | BindingFlags.Static);
            if (original != null && prefix != null)
                harmony.Patch(original, new HarmonyMethod(prefix), null, null);
        }

        private static bool BlockBoolPrefix(ref bool __result)
        {
            if (!BlockInput || AllowPluginInput)
                return true;
            __result = false;
            return false;
        }

        private static bool BlockFloatPrefix(ref float __result)
        {
            if (!BlockInput || AllowPluginInput)
                return true;
            __result = 0f;
            return false;
        }
    }
}
