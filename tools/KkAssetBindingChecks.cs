using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Persistence;
using FleshSqueeze.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class KkAssetBindingChecks
{
    public static void Run()
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.."));
        string report = Path.Combine(root, "docs/test-results/kk-asset-binding.txt");
        var lines = new List<string>();
        var bundle = AssetBundle.LoadFromFile("D:/APP/Koikatus/abdata/chara/oo_base.unity3d");
        var e = new Engine
        {
            GpuEnabled = false
        };
        GameObject owner = null;
        Mesh source = null;
        try
        {
            if (bundle == null)
                throw new Exception("KK body asset bundle unavailable");
            foreach (var name in bundle.GetAllAssetNames())
                lines.Add("ASSET " + name);
            var prefab = bundle.LoadAllAssets<GameObject>().First(g => g.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r => r.sharedMesh != null && r.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0));
            var body = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0);
            var mesh = body.sharedMesh;
            lines.Add("BODY " + mesh.name + "; vertices=" + mesh.vertexCount + "; shapes=" + mesh.blendShapeCount + "; readable=" + mesh.isReadable);
            owner = new GameObject("KK body binding fixture");
            var character = owner.AddComponent<ChaControl>();
            var node = new GameObject("body");
            node.transform.SetParent(owner.transform, false);
            var renderer = node.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = body.bones;
            var cloth = new GameObject("ct_cloth");
            cloth.transform.SetParent(owner.transform, false);
            source = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up
                },
                triangles = new[]
                {
                    0,
                    1,
                    2
                }
            };
            source.RecalculateNormals();
            cloth.AddComponent<MeshFilter>().sharedMesh = source;
            var sourceRenderer = cloth.AddComponent<MeshRenderer>();
            string id = Catalog.CharacterOwner(character);
            e.Catalog.Owners[id] = owner.transform;
            e.Catalog.Refresh();
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var target = e.Catalog.Entries.Single(v => v.Renderer == renderer);
            var input = e.Catalog.Entries.Single(v => v.Renderer == sourceRenderer);
            var editor = new MeshEditor(e, new History());
            editor.Graph("first binding", () => e.Add(target, input), target.Key);
            var t = e.State.Targets.Single();
            var h = e.Target(t);
            lines.Add("SIGNATURE original=" + h.OriginalSignature + "; basis=" + h.Signature);
            var store = new Store(e);
            var data = store.Pack(store.Character(id));
            e.Release();
            e.State = new DocumentState();
            store.QueueCharacter(id, data, false);
            store.FlushLoads();
            e.Target(e.State.Targets.Single());
            editor.Graph("second binding after saved-card load", () => e.Add(target, input), target.Key);
            if (e.State.Bindings.Count != 2)
                throw new Exception("Bindings lost after reload");
            File.WriteAllText(report, "PASS actual KK base-body asset: first Graph/Add binding, production card payload reload, second binding; native engine uses test-only host identity\n" + string.Join("\n", lines.ToArray()));
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            File.WriteAllText(report, "FAIL " + error + "\n" + string.Join("\n", lines.ToArray()));
            Debug.LogException(error);
            EditorApplication.Exit(1);
        }
        finally
        {
            e.Dispose();
            if (owner != null)
                Object.DestroyImmediate(owner);
            if (source != null)
                Object.DestroyImmediate(source);
            if (bundle != null)
                bundle.Unload(true);
        }
    }
}
