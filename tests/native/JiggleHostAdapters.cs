// Only Studio identity and the BepInEx entry point are replaced in this native harness.
// Physics, renderer composition, skinning, mesh refinement and interop are product code.
using UnityEngine;
using System.Collections.Generic;
using Studio;
namespace KksJigglePhysics
{
    internal enum JiggleRendererKind { MeshFilter = 0, SkinnedMeshRenderer = 1 }
    internal static class JiggleStudioAdapter
    {
        public static string RelativePath(Transform root, Transform node) { return JiggleTransformPath.Get(root, node); }
        public static string CanonicalPath(Transform root, Transform node) { return JiggleTransformPath.Get(root, node); }
        public static string ShortName(string path, Transform node) { return JiggleTransformPath.ShortName(path, node); }
        public static List<ObjectCtrlInfo> GetSelectedObjects() { return new List<ObjectCtrlInfo>(Studio.Studio.Instance.dicObjectCtrl.Values); }
        public static int GetObjectId(ObjectCtrlInfo info) { return info == null ? -1 : info.objectInfo.dicKey; }
        public static GameObject GetRootObject(ObjectCtrlInfo info)
        {
            var character = info as OCIChar; var item = info as OCIItem;
            return character != null && character.charInfo != null ? character.charInfo.gameObject : item != null ? item.objectItem : null;
        }
        public static ObjectCtrlInfo FindObjectById(int id)
        {
            ObjectCtrlInfo info;
            return Studio.Studio.Instance != null && Studio.Studio.Instance.dicObjectCtrl.TryGetValue(id, out info) ? info : null;
        }
        public static Transform FindByCanonicalPath(Transform root, string path) { return JiggleTransformPath.Find(root, path); }
    }
    internal sealed class JigglePhysicsPlugin
    {
        public static JigglePhysicsPlugin Instance;
        public readonly JiggleRuntime Runtime = new JiggleRuntime();
    }
}
