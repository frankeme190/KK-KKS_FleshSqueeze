using HarmonyLib;
using UnityEngine;
using FleshSqueeze.Runtime;

namespace FleshSqueeze.Integration.KKS
{
    internal static class PauseHooks
    {
        public static void Install(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(PauseHooks), nameof(Allow));
            foreach (string name in new[]
            {
                "DynamicBone",
                "DynamicBone_Ver01",
                "DynamicBone_Ver02"
            }

            )
            {
                var type = AccessTools.TypeByName(name);
                if (type == null)
                    continue;
                foreach (string method in new[]
                {
                    "Update",
                    "LateUpdate",
                    "UpdateDynamicBones"
                }

                )
                {
                    var target = AccessTools.DeclaredMethod(type, method);
                    if (target != null && !target.IsStatic)
                        harmony.Patch(target, prefix: prefix);
                }
            }

            var cameraPrefix = new HarmonyMethod(typeof(PauseHooks), nameof(AllowCamera));
            foreach (string name in new[]
            {
                "CameraControl",
                "CameraControl_Ver2",
                "BaseCameraControl",
                "BaseCameraControl_Ver2",
                "Studio.CameraControl",
                "Studio.GuideObject",
                "CustomUtility.CustomGuideObject",
                "HSceneUtility.HSceneGuideObject"
            }

            )
            {
                var type = AccessTools.TypeByName(name);
                if (type == null)
                    continue;
                if (name.StartsWith("BaseCameraControl") || name.StartsWith("CameraControl"))
                {
                    foreach (string method in new[] { "InputMouseProc", "InputTouchProc", "InputMouseWheelZoomProc" })
                    {
                        var input = AccessTools.DeclaredMethod(type, method);
                        if (input != null && input.ReturnType == typeof(bool))
                            harmony.Patch(input, prefix: cameraPrefix);
                    }
                    continue;
                }
                var target = AccessTools.DeclaredMethod(type, "LateUpdate");
                if (target != null)
                    harmony.Patch(target, prefix: cameraPrefix);
            }
        }

        static bool Allow(object __instance)
        {
            var p = Plugin.Instance;
            if (p == null || p.Engine.PausedOwners.Count == 0)
                return true;
            var component = __instance as Component;
            if (component == null)
                return true;
            var character = component.GetComponentInParent<ChaControl>();
            return character == null || !p.Engine.PausedOwners.Contains(Catalog.CharacterOwner(character));
        }

        static bool AllowCamera()
        {
            var p = Plugin.Instance;
            return p == null || p.Window == null || !p.Window.ClaimMouse;
        }
    }
}
