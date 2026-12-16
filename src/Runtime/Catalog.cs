using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    public sealed class MeshEntry
    {
        public Renderer Renderer;
        public MeshLocator Locator;
        public string Key, Label, Search, Category, Unavailable;
        public ChaControl Character;
        public int Vertices, Faces;
        public Mesh ObservedMesh;
        public global::Studio.TreeNodeObject WorkspaceNode;
    }

    public sealed class Catalog
    {
        public readonly List<MeshEntry> Entries = new List<MeshEntry>();
        public readonly Dictionary<string, Transform> Owners = new Dictionary<string, Transform>();
        public Transform PersistentAnchor;
        public Func<IEnumerable<MeshLocator>> RequiredMeshes;
        public bool ScopedDiscovery { get; private set; }
        public bool AllWorkspaceObjects { get; private set; }

        readonly List<Transform> browseRoots = new List<Transform>();
        readonly HashSet<int> browseIds = new HashSet<int>();
        readonly Dictionary<string, global::Studio.TreeNodeObject> workspaceNodes = new Dictionary<string, global::Studio.TreeNodeObject>();
        public void SetDiscovery(IEnumerable<Transform> roots, bool all = false)
        {
            var next = roots.Where(r => r != null).Distinct().ToArray();
            var ids = new HashSet<int>(next.Select(r => r.GetInstanceID()));
            if (ScopedDiscovery && AllWorkspaceObjects == all && browseIds.SetEquals(ids))
                return;
            ScopedDiscovery = true;
            AllWorkspaceObjects = all;
            browseRoots.Clear();
            browseRoots.AddRange(next);
            browseIds.Clear();
            browseIds.UnionWith(ids);
            Refresh();
        }

        public static IEnumerable<Transform> WorkspaceRoots(bool all)
        {
            var studio = global::Studio.Studio.Instance;
            if (studio == null || studio.treeNodeCtrl == null)
                yield break;
            var selected = new HashSet<global::Studio.TreeNodeObject>(studio.treeNodeCtrl.selectNodes);
            foreach (var info in studio.dicObjectCtrl.Values)
            {
                bool visible = true;
                for (var ancestor = info.treeNodeObject; ancestor != null; ancestor = ancestor.parent)
                    visible &= ancestor.visible;
                if (!visible)
                    continue;
                bool include = all;
                for (var node = info.treeNodeObject; !include && node != null; node = node.parent)
                    include = selected.Contains(node);
                if (!include)
                    continue;
                var character = info as global::Studio.OCIChar;
                var item = info as global::Studio.OCIItem;
                var root = character != null && character.charInfo != null ? character.charInfo.transform : item != null && item.objectItem != null ? item.objectItem.transform : null;
                if (root != null)
                    yield return root;
            }
        }

        public bool CanBrowse(MeshEntry entry)
        {
            if (entry == null || !MeshInterop.IsVisible(entry.Renderer))
                return false;
            for (var node = entry.WorkspaceNode; node != null; node = node.parent)
                if (!node.visible)
                    return false;
            if (!ScopedDiscovery)
                return true;
            for (var t = entry.Renderer.transform; t != null; t = t.parent)
                if (browseIds.Contains(t.GetInstanceID()))
                    return true;
            return false;
        }

        public string OwnerLabel(MeshEntry entry)
        {
            if (entry.WorkspaceNode != null)
                return entry.WorkspaceNode.textName;
            Transform root;
            return Owners.TryGetValue(entry.Locator.Owner, out root) && root != null ? root.name : entry.Locator.Owner;
        }

        public static string CharacterOwner(ChaControl c)
        {
            return "char:" + c.GetInstanceID();
        }

        public static string Path(Transform root, Transform child)
        {
            var parts = new List<string>();
            while (child != null && child != root)
            {
                parts.Add(Uri.EscapeDataString(child.name) + "@" + child.GetSiblingIndex());
                child = child.parent;
            }

            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        readonly Dictionary<string, MeshEntry> byKey = new Dictionary<string, MeshEntry>();
        readonly Dictionary<int, string> anchors = new Dictionary<int, string>();
        readonly Dictionary<int, ChaControl> characterRoots = new Dictionary<int, ChaControl>();
        List<MeshEntry> candidate;
        Dictionary<string, Transform> candidateOwners;
        RendererWalk walk;
        readonly Dictionary<int, bool> helperNodes = new Dictionary<int, bool>();
        readonly List<Transform> helperPath = new List<Transform>();
        bool requested = true;
        double scanMilliseconds;
        public int Revision { get; private set; }
        public int ScanCount { get; private set; }

        public int Visited
        {
            get
            {
                return walk != null ? walk.Visited : 0;
            }
        }

        public bool Busy
        {
            get
            {
                return requested || walk != null;
            }
        }

        public double LastScanMilliseconds { get; private set; }
        public double LastSliceMilliseconds { get; private set; }
        public double PeakSliceMilliseconds { get; private set; }

        public void Refresh()
        {
            requested = true;
        }

        public void Tick()
        {
            if (!Busy)
                return;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            if (requested)
            {
                requested = false;
                candidate = new List<MeshEntry>();
                candidateOwners = new Dictionary<string, Transform>();
                anchors.Clear();
                characterRoots.Clear();
                helperNodes.Clear();
                var roots = new List<Transform>();
                for (int i = 0; !ScopedDiscovery && i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (scene.isLoaded)
                        foreach (var go in scene.GetRootGameObjects())
                            roots.Add(go.transform);
                }

                // SceneManager does not enumerate the DontDestroyOnLoad scene.
                // BepInEx provides an existing anchor, avoiding a global resource scan.
                if (!ScopedDiscovery && PersistentAnchor != null)
                {
                    var persistentScene = PersistentAnchor.gameObject.scene;
                    if (persistentScene.IsValid() && persistentScene.isLoaded)
                        foreach (var go in persistentScene.GetRootGameObjects())
                            roots.Add(go.transform);
                }

                // Registered owners also cover inactive and DontDestroyOnLoad characters.
                foreach (var pair in Owners)
                    if (pair.Value != null)
                    {
                        candidateOwners[pair.Key] = pair.Value;
                        var c = pair.Value.GetComponent<ChaControl>();
                        if (c != null)
                            characterRoots[pair.Value.GetInstanceID()] = c;
                        if (!ScopedDiscovery && c != null)
                            roots.Add(pair.Value);
                    }

                var studio = global::Studio.Studio.Instance;
                workspaceNodes.Clear();
                if (studio != null)
                    foreach (var pair in studio.dicObjectCtrl)
                    {
                        var c = pair.Value as global::Studio.OCIChar;
                        if (c != null && c.charInfo != null)
                        {
                            string owner = CharacterOwner(c.charInfo);
                            candidateOwners[owner] = c.charInfo.transform;
                            characterRoots[c.charInfo.transform.GetInstanceID()] = c.charInfo;
                            workspaceNodes[owner] = c.treeNodeObject;
                            continue;
                        }

                        var item = pair.Value as global::Studio.OCIItem;
                        if (item == null || item.objectItem == null)
                            continue;
                        var node = item.objectItem.transform;
                        anchors[node.GetInstanceID()] = "oci:" + pair.Key;
                        candidateOwners["oci:" + pair.Key] = node;
                        workspaceNodes["oci:" + pair.Key] = item.treeNodeObject;
                        if (!ScopedDiscovery)
                            roots.Add(node);
                    }

                if (ScopedDiscovery)
                {
                    roots.AddRange(browseRoots);
                    if (RequiredMeshes != null)
                        foreach (var locator in RequiredMeshes().GroupBy(m => m.Key).Select(g => g.First()))
                        {
                            Transform root;
                            if (!candidateOwners.TryGetValue(locator.Owner, out root) || root == null)
                                continue;
                            var node = Locate(root, locator.Path, true);
                            if (node != null)
                                Visit(node);
                        }
                }

                walk = new RendererWalk(roots, Visit, DiscoverCharacters, node => Helper(node) || ScopedDiscovery && !node.gameObject.activeInHierarchy);
                scanMilliseconds = 0;
                ScanCount++;
            }

            walk.Step(2);
            if (walk.Complete)
            {
                candidate.RemoveAll(entry => entry.Renderer == null);
                candidate = candidate.GroupBy(e => e.Key).Select(g => g.First()).ToList();
                candidate.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.Ordinal));
                Entries.Clear();
                Entries.AddRange(candidate);
                byKey.Clear();
                foreach (var entry in Entries)
                    byKey[entry.Key] = entry;
                if (RequiredMeshes != null)
                    foreach (var locator in RequiredMeshes().GroupBy(m => m.Key).Select(g => g.First()))
                    {
                        if (byKey.ContainsKey(locator.Key))
                            continue;
                        Transform root;
                        if (!candidateOwners.TryGetValue(locator.Owner, out root) || root == null)
                            continue;
                        var node = Locate(root, locator.Path, true);
                        var entry = Entries.Find(e => e.Locator.Owner == locator.Owner && e.Renderer.transform == node && e.Locator.Skinned == locator.Skinned && e.Locator.Ordinal == locator.Ordinal);
                        if (entry != null)
                            byKey[locator.Key] = entry;
                    }

                Owners.Clear();
                foreach (var pair in candidateOwners)
                    if (pair.Value != null)
                        Owners[pair.Key] = pair.Value;
                walk = null;
                candidate = null;
                candidateOwners = null;
                Revision++;
            }

            LastSliceMilliseconds = timer.Elapsed.TotalMilliseconds;
            PeakSliceMilliseconds = Math.Max(PeakSliceMilliseconds, LastSliceMilliseconds);
            scanMilliseconds += LastSliceMilliseconds;
            if (walk == null)
                LastScanMilliseconds = scanMilliseconds;
        }

        void DiscoverCharacters(Transform root)
        {
            foreach (var character in root.GetComponentsInChildren<ChaControl>(true))
                if (!Helper(character.transform))
                {
                    candidateOwners[CharacterOwner(character)] = character.transform;
                    characterRoots[character.transform.GetInstanceID()] = character;
                }
        }

        void Visit(Transform node)
        {
            if (Helper(node))
                return;
            var character = node.GetComponent<ChaControl>();
            if (character != null)
            {
                candidateOwners[CharacterOwner(character)] = node;
                characterRoots[node.GetInstanceID()] = character;
            }

            var renderers = node.GetComponents<Renderer>();
            int skinnedOrdinal = 0, staticOrdinal = 0;
            foreach (var renderer in renderers)
            {
                bool skinned = renderer is SkinnedMeshRenderer;
                int ordinal = skinned ? skinnedOrdinal++ : staticOrdinal++;
                if (!skinned && renderer.GetComponent<MeshFilter>() == null)
                    continue;
                character = null;
                for (var ancestor = node; ancestor != null; ancestor = ancestor.parent)
                    if (characterRoots.TryGetValue(ancestor.GetInstanceID(), out character))
                        break;
                Transform root = character != null ? character.transform : null;
                string owner = character != null ? CharacterOwner(character) : null;
                if (root == null)
                    for (var parent = node; parent != null; parent = parent.parent)
                        if (anchors.TryGetValue(parent.GetInstanceID(), out owner))
                        {
                            root = parent;
                            break;
                        }

                if (root == null)
                {
                    root = node.root;
                    owner = "world:" + Uri.EscapeDataString(root.name) + "@" + root.GetSiblingIndex();
                }

                candidateOwners[owner] = root;
                var mesh = MeshData.Get(renderer);
                string path = Path(root, node), lower = path.ToLowerInvariant();
                string category = lower.Contains("accessory") || lower.Contains("ca_slot") ? "饰品" : lower.Contains("cloth") || lower.Contains("ct_") ? "服装" : lower.Contains("hair") ? "头发" : character != null ? "身体／角色" : "场景";
                int faces = 0;
                if (mesh != null)
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                        if (mesh.GetTopology(sub) == MeshTopology.Triangles)
                            faces += (int)mesh.GetIndexCount(sub) / 3;
                var locator = new MeshLocator
                {
                    Owner = owner,
                    Path = path,
                    Skinned = skinned,
                    Ordinal = ordinal,
                    Model = mesh != null ? mesh.name : ""
                };
                string label = root.name + " / " + renderer.name;
                global::Studio.TreeNodeObject workspace;
                workspaceNodes.TryGetValue(owner, out workspace);
                candidate.Add(new MeshEntry { Renderer = renderer, Character = character, Locator = locator, Key = locator.Key, Label = label, Search = (label + path + category + (workspace != null ? workspace.textName : "")).ToLowerInvariant(), Category = category, WorkspaceNode = workspace, ObservedMesh = mesh, Vertices = mesh != null ? mesh.vertexCount : 0, Faces = faces, Unavailable = mesh == null ? "没有网格" : !mesh.isReadable ? "网格不可读" : null });
            }
        }

        bool Helper(Transform node)
        {
            helperPath.Clear();
            bool helper = false;
            for (var parent = node; parent != null; parent = parent.parent)
            {
                if (helperNodes.TryGetValue(parent.GetInstanceID(), out helper))
                    break;
                helperPath.Add(parent);
                if (parent.GetComponent<OwnedHelper>() != null
                    || parent.GetComponent("KksJigglePhysics.JiggleProxyMarker") != null)
                {
                    helper = true;
                    break;
                }
            }
            foreach (var parent in helperPath)
                helperNodes[parent.GetInstanceID()] = helper;
            return helper;
        }

        static Transform Locate(Transform root, string path, bool relocate = false)
        {
            if (string.IsNullOrEmpty(path))
                return root;
            foreach (string segment in path.Split('/'))
            {
                int separator = segment.LastIndexOf('@'), index;
                if (separator < 0 || !int.TryParse(segment.Substring(separator + 1), out index) || index < 0)
                    return null;
                string name = Uri.UnescapeDataString(segment.Substring(0, separator));
                var child = index < root.childCount ? root.GetChild(index) : null;
                if (child == null || child.name != name)
                {
                    if (!relocate)
                        return null;
                    child = null;
                    for (int i = 0; i < root.childCount; i++)
                        if (root.GetChild(i).name == name)
                        {
                            if (child != null)
                                return null;
                            child = root.GetChild(i);
                        }

                    if (child == null)
                        return null;
                }

                root = child;
            }

            return root;
        }

        public static bool RefreshMetadata(MeshEntry entry)
        {
            if (entry == null || entry.Renderer == null)
                return false;
            var mesh = MeshData.Get(entry.Renderer);
            int vertices = mesh != null ? mesh.vertexCount : 0;
            if (entry.ObservedMesh == mesh && entry.Vertices == vertices)
                return false;
            entry.ObservedMesh = mesh;
            entry.Vertices = vertices;
            entry.Faces = 0;
            entry.Unavailable = mesh == null ? "没有网格" : !mesh.isReadable ? "网格不可读" : null;
            if (mesh != null)
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    if (mesh.GetTopology(sub) == MeshTopology.Triangles)
                        entry.Faces += (int)mesh.GetIndexCount(sub) / 3;
            return true;
        }

        public MeshEntry Resolve(MeshLocator locator)
        {
            return locator == null ? null : Resolve(locator.Key);
        }

        public MeshEntry Resolve(string key)
        {
            MeshEntry entry;
            return key != null && byKey.TryGetValue(key, out entry) && entry.Renderer != null ? entry : null;
        }

        public int Coordinate(string owner)
        {
            Transform root;
            return Owners.TryGetValue(owner, out root) && root != null && root.GetComponent<ChaControl>() != null ? (int)root.GetComponent<ChaControl>().fileStatus.coordinateType : 0;
        }

        public Dictionary<string, string> StudioMap(bool save, KKAPI.Utilities.ReadOnlyDictionary<int, global::Studio.ObjectCtrlInfo> loaded = null)
        {
            var result = new Dictionary<string, string>();
            var studio = global::Studio.Studio.Instance;
            if (studio == null)
                return result;
            if (loaded != null)
            {
                foreach (var pair in loaded)
                {
                    var c = pair.Value as global::Studio.OCIChar;
                    var item = pair.Value as global::Studio.OCIItem;
                    string runtime = c != null ? CharacterOwner(c.charInfo) : item != null ? "oci:" + item.objectInfo.dicKey : null;
                    if (runtime != null)
                        result["oci:" + pair.Key] = runtime;
                }
            }
            else
                foreach (var pair in studio.dicObjectCtrl)
                {
                    var c = pair.Value as global::Studio.OCIChar;
                    if (c != null)
                        result[save ? CharacterOwner(c.charInfo) : "oci:" + pair.Key] = save ? "oci:" + pair.Key : CharacterOwner(c.charInfo);
                    else if (pair.Value is global::Studio.OCIItem)
                        result["oci:" + pair.Key] = "oci:" + pair.Key;
                }

            return result;
        }
    }
}
