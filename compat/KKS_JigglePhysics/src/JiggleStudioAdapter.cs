using System;
using System.Collections.Generic;
using System.Reflection;
using Studio;
using UnityEngine;

namespace KksJigglePhysics
{
    internal enum JiggleRendererKind
    {
        MeshFilter = 0,
        SkinnedMeshRenderer = 1
    }

    internal sealed class JiggleRendererTarget
    {
        public ObjectCtrlInfo Info;
        public int StudioObjectId;
        public GameObject Root;
        public SkinnedMeshRenderer Renderer;
        public string Path;
        public string ShortName;
    }

    internal static class JiggleStudioAdapter
    {
        private static PropertyInfo _instanceProperty;

        public static Studio.Studio Instance
        {
            get
            {
                if (_instanceProperty == null)
                    _instanceProperty = typeof(Studio.Studio).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                return _instanceProperty != null ? _instanceProperty.GetValue(null, null) as Studio.Studio : null;
            }
        }

        public static int GetObjectId(ObjectCtrlInfo info)
        {
            return info != null && info.objectInfo != null ? info.objectInfo.dicKey : -1;
        }

        public static GameObject GetRootObject(ObjectCtrlInfo info)
        {
            OCIChar character = info as OCIChar;
            if (character != null && character.charInfo != null)
                return character.charInfo.gameObject;
            OCIItem item = info as OCIItem;
            return item != null ? item.objectItem : null;
        }

        public static List<ObjectCtrlInfo> GetSelectedObjects()
        {
            List<ObjectCtrlInfo> result = new List<ObjectCtrlInfo>();
            Studio.Studio studio = Instance;
            if (studio == null || studio.treeNodeCtrl == null || studio.treeNodeCtrl.selectObjectCtrl == null)
                return result;
            ObjectCtrlInfo[] selected = studio.treeNodeCtrl.selectObjectCtrl;
            for (int i = 0; i < selected.Length; i++)
                if (selected[i] != null && !result.Contains(selected[i]))
                    result.Add(selected[i]);
            return result;
        }

        public static ObjectCtrlInfo FindObjectById(int id)
        {
            Studio.Studio studio = Instance;
            if (studio == null || studio.dicObjectCtrl == null)
                return null;
            ObjectCtrlInfo info;
            return studio.dicObjectCtrl.TryGetValue(id, out info) ? info : null;
        }

        public static List<JiggleRendererTarget> CollectSkinnedRenderers(ObjectCtrlInfo info)
        {
            List<JiggleRendererTarget> result = new List<JiggleRendererTarget>();
            GameObject root = GetRootObject(info);
            if (root == null)
                return result;
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            int id = GetObjectId(info);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null || renderers[i].GetComponent<JiggleProxyMarker>() != null)
                    continue;
                result.Add(new JiggleRendererTarget
                {
                    Info = info,
                    StudioObjectId = id,
                    Root = root,
                    Renderer = renderers[i],
                    Path = RelativePath(root.transform, renderers[i].transform),
                    ShortName = renderers[i].name
                });
            }
            return result;
        }

        public static SkinnedMeshRenderer FindRenderer(ObjectCtrlInfo info, string path)
        {
            GameObject root = GetRootObject(info);
            if (root == null)
                return null;
            Transform target = FindByCanonicalPath(root.transform, path);
            return target != null ? target.GetComponent<SkinnedMeshRenderer>() : null;
        }

        public static string RelativePath(Transform root, Transform target)
        {
            return CanonicalPath(root, target);
        }

        public static string CanonicalPath(Transform root, Transform target)
        {
            return JiggleTransformPath.Get(root, target);
        }

        public static Transform FindByCanonicalPath(Transform root, string path)
        {
            return JiggleTransformPath.Find(root, path);
        }

        public static string ShortName(string path, Transform transform)
        {
            return JiggleTransformPath.ShortName(path, transform);
        }

        public static Transform FindFirstByName(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name))
                return null;
            if (string.Equals(root.name, name, StringComparison.Ordinal))
                return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindFirstByName(root.GetChild(i), name);
                if (found != null)
                    return found;
            }
            return null;
        }
    }
}
