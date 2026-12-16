using System;
using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleTransformPath
    {
        public static string Get(Transform root, Transform target)
        {
            if (root == null || target == null || root == target)
                return string.Empty;
            List<string> names = new List<string>();
            Transform cursor = target;
            while (cursor != null && cursor != root)
            {
                names.Add(Segment(cursor));
                cursor = cursor.parent;
            }
            if (cursor != root)
                return string.Empty;
            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        public static Transform Find(Transform root, string path)
        {
            if (root == null)
                return null;
            if (string.IsNullOrEmpty(path))
                return root;
            string[] segments = path.Split('/');
            Transform current = root;
            for (int i = 0; i < segments.Length; i++)
            {
                string name;
                int ordinal;
                ParseSegment(segments[i], out name, out ordinal);
                Transform found = null;
                int seen = 0;
                for (int childIndex = 0; childIndex < current.childCount; childIndex++)
                {
                    Transform child = current.GetChild(childIndex);
                    if (!string.Equals(child.name, name, StringComparison.Ordinal))
                        continue;
                    if (seen == ordinal)
                    {
                        found = child;
                        break;
                    }
                    seen++;
                }
                if (found == null)
                    return null;
                current = found;
            }
            return current;
        }

        public static string ShortName(string path, Transform transform)
        {
            if (transform != null && !string.IsNullOrEmpty(transform.name))
                return transform.name;
            if (string.IsNullOrEmpty(path))
                return "(root)";
            int slash = path.LastIndexOf('/');
            string segment = slash >= 0 ? path.Substring(slash + 1) : path;
            string name;
            int ignored;
            ParseSegment(segment, out name, out ignored);
            return name;
        }

        private static string Segment(Transform transform)
        {
            int ordinal = 0;
            Transform parent = transform.parent;
            if (parent != null)
            {
                for (int i = 0; i < parent.childCount; i++)
                {
                    Transform sibling = parent.GetChild(i);
                    if (sibling == transform)
                        break;
                    if (string.Equals(sibling.name, transform.name, StringComparison.Ordinal))
                        ordinal++;
                }
            }
            return transform.name + "[" + ordinal + "]";
        }

        private static void ParseSegment(string segment, out string name, out int ordinal)
        {
            name = segment ?? string.Empty;
            ordinal = 0;
            int close = name.LastIndexOf(']');
            int open = close == name.Length - 1 ? name.LastIndexOf('[') : -1;
            int parsed;
            if (open >= 0 && int.TryParse(name.Substring(open + 1, close - open - 1), out parsed))
            {
                ordinal = Math.Max(0, parsed);
                name = name.Substring(0, open);
            }
        }
    }
}
