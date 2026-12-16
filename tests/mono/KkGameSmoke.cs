using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using FleshSqueeze.Core;
using FleshSqueeze.Integration.KKS;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;

[BepInPlugin("fleshsqueeze.kk.game-smoke", "FleshSqueeze isolated KK smoke", "0.1.0")]
[BepInDependency("fleshsqueeze.kk")]
public sealed class KkGameSmoke : BaseUnityPlugin
{
    readonly System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
    int stage;
    double started;
    void Start()
    {
        started = UnityEngine.Time.realtimeSinceStartup;
        StartCoroutine(Run());
    }

    void Update()
    {
        if (UnityEngine.Time.realtimeSinceStartup - started > 240)
            Finish(new Exception("Studio startup timeout; stage=" + stage));
    }

    void Finish(Exception error = null)
    {
        string path = Path.Combine(Paths.GameRootPath, "smoke-result.txt");
        File.WriteAllText(path, (error == null ? "PASS" : "FAIL " + error) + "\n" + string.Join("\n", lines.ToArray()));
        enabled = false;
        StopAllCoroutines();
        UnityEngine.Application.Quit();
    }

    IEnumerator Run()
    {
        while (global::Studio.Studio.Instance == null || global::Studio.Studio.Instance.treeNodeCtrl == null || global::Studio.Info.Instance == null || global::Studio.Info.Instance.dicBoneInfo.Count == 0)
            yield return null;
        for (int i = 0; i < 60; i++) yield return null;
        stage = 1;
        try
        {
            lines.Add("codec-before-character");
            var complex = File.ReadAllBytes(Path.Combine(Paths.GameRootPath, "complex.fsq"));
            Work.Start(() => DocumentCodec.Decode(complex)).GetResult();
            lines.Add("first worker complex stored mesh decode PASS");
            var bytes = DocumentCodec.Encode(new DocumentState());
            DocumentCodec.Decode(bytes);
            lines.Add("codec-before-character PASS");
            string card = Path.Combine(Paths.GameRootPath, "UserData/chara/female/fixture.png");
            var file = new ChaFileControl();
            if (!file.LoadCharaFile(card)) throw new Exception("Fixture card load failed");
            ExtensibleSaveFormat.ExtendedSave.SetExtendedDataById(file, DataIdentity.ExtendedDataId, null);
            foreach (var coordinate in file.coordinate)
                ExtensibleSaveFormat.ExtendedSave.SetExtendedDataById(coordinate, DataIdentity.ExtendedDataId, null);
            string fresh = Path.Combine(Paths.GameRootPath, "UserData/chara/female/fresh.png");
            using (var stream = File.Create(fresh))
                if (!file.SaveCharaFile(stream, true)) throw new Exception("Fresh isolated card save failed");
            var character = global::Studio.AddObjectFemale.Add(fresh);
            lines.Add("fresh actual character " + character.charInfo.GetInstanceID());
            global::Studio.Studio.Instance.treeNodeCtrl.SelectSingle(character.treeNodeObject);
        }
        catch (Exception error) { Finish(error); yield break; }
        for (int i = 0; i < 120; i++) yield return null;
        stage = 2;
        try
        {
            var p = Plugin.Instance;
            p.Window.Visible = true;
            p.Window.RefreshDiscovery(true);
        }
        catch (Exception error) { Finish(error); yield break; }
        while (Plugin.Instance.Engine.Catalog.Busy) yield return null;
        for (int i = 0; i < 15; i++) yield return null;
        MeshEntry target = null, source = null;
        MeshEntry[] members = null;
        WorkspaceView view = null;
        try
        {
            var p = Plugin.Instance;
            target = p.Engine.Catalog.Entries.First(e => e.Character != null && e.Category == "身体／角色" && e.Renderer.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0);
            members = p.Engine.Catalog.Entries.Where(e => e.Character == target.Character && e.Category == "服装" && p.Engine.Catalog.CanBrowse(e)).Take(2).ToArray();
            if (members.Length == 0) throw new Exception("No visible garment source fixture");
            source = members[0];
            var type = p.Window.GetType();
            type.GetMethod("SelectMesh", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(p.Window, new object[] { target.Key });
            type.GetField("sourceKey", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p.Window, source.Key);
            var selected = (System.Collections.Generic.HashSet<string>)type.GetField("sourceKeys", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p.Window);
            foreach (var member in members) selected.Add(member.Key);
            view = (WorkspaceView)type.GetField("view", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p.Window);
            lines.Add("FIRST ADD target=" + target.Renderer.name + "; source=" + source.Renderer.name + "; records=" + p.Engine.State.Targets.Count + "; ops=" + p.Engine.State.Targets.Sum(t => t.Operations.Count));
            view.BindSource();
        }
        catch (Exception error) { Finish(error); yield break; }
        for (int i = 0; i < 10; i++) yield return null;
        try
        {
            var p = Plugin.Instance;
            if (p.Engine.State.Bindings.Count != 1) throw new Exception("First queued UI binding failed: " + p.Engine.LastError);
            lines.Add("first UI binding PASS");
            var record = p.Engine.State.Bindings.Single();
            var t = p.Engine.State.Targets.Single();
            if (record.Variants.Count != members.Length - 1) throw new Exception("UI source group member count mismatch");
            lines.Add("actual source group PASS; members=" + members.Length);
            p.Engine.GpuEnabled = false;
            record.Parameters.Depth = .01f;
            record.Parameters.Width = .1f;
            record.Parameters.Projection = 1;
            record.Follow.Enabled = false;
            record.SynchronizeGroupParameters();
            t.CorrectiveSmoothing = .35f;
            p.Engine.Static.Refresh(t.Id);
            for (int i = 0; i < 20; i++) p.Engine.Frame();
            var h = p.Engine.Target(t);
            if (h.Output == null) throw new Exception("No output renderer mesh: " + p.Engine.LastError);
            var before = h.Basis.vertices;
            var after = h.Output.vertices;
            float max = before.Select((v, i) => (v - after[i]).magnitude).Max();
            if (max < 1e-6f) throw new Exception("Actual bound character did not deform: " + p.Engine.LastError);
            lines.Add("actual CPU body deformation PASS; max bind displacement=" + max);
            var editor = (FleshSqueeze.Editing.MeshEditor)p.Window.GetType().GetField("editor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p.Window);
            var weights = h.Basis.boneWeights;
            var triangles = h.Basis.triangles;
            int selectedFace = -1;
            for (int face = 0; face < triangles.Length / 3 && selectedFace < 0; face++)
                for (int edge = 0; edge < 3 && selectedFace < 0; edge++)
                {
                    var union = new System.Collections.Generic.HashSet<int>();
                    foreach (int v in new[] { triangles[face * 3 + edge], triangles[face * 3 + (edge + 1) % 3] })
                    {
                        var w = weights[v];
                        if (w.weight0 > 0) union.Add(w.boneIndex0);
                        if (w.weight1 > 0) union.Add(w.boneIndex1);
                        if (w.weight2 > 0) union.Add(w.boneIndex2);
                        if (w.weight3 > 0) union.Add(w.boneIndex3);
                    }
                    if (union.Count > 4) selectedFace = face;
                }
            if (selectedFace < 0) throw new Exception("Actual body lacks a >4-influence midpoint fixture");
            int originalCount = h.Basis.vertexCount;
            editor.Subdivide(t, new[] { selectedFace }, 3);
            h = p.Engine.Target(p.Engine.State.Targets.Single());
            byte[] fullCounts;
            BoneInfluence[] full;
            UnityMeshApi.ReadBones(h.Basis, out fullCounts, out full);
            if (h.Basis.vertexCount <= originalCount || !fullCounts.Any(c => c > 4) || UnityMeshApi.BoneNotice(h.Basis).Length == 0) throw new Exception("Actual >4-bone subdivision did not commit full data");
            string topologySignature = h.Signature;
            p.Window.History.Undo();
            if (p.Engine.Target(p.Engine.State.Targets.Single()).Basis.vertexCount != originalCount) throw new Exception("Actual body subdivision undo failed");
            p.Window.History.Redo();
            h = p.Engine.Target(p.Engine.State.Targets.Single());
            if (h.Signature != topologySignature) throw new Exception("Actual body subdivision redo lost full weights");
            lines.Add("actual body three-level >4-bone subdivision/undo/redo PASS; face=" + selectedFace + "; vertices=" + h.Basis.vertexCount + "; max logical bones=" + fullCounts.Max());
            for (int i = 0; i < 20; i++) p.Engine.Frame();
            p.Window.CaptureSelected();
            if (!h.DisplayNeeded) throw new Exception("Diagnostic fixture did not request display sampling");
            view.Preview.onClick.Invoke();
            p.Window.Update();
            if (p.Window.Overlay.Enabled || h.PickNeeded || h.DisplayNeeded || p.Engine.InspectBinding != null) throw new Exception("Preview OFF retained author work");
            int captures = h.SamplerBakes, displayCaptures = h.DisplayBakes;
            var camera = UnityEngine.Camera.main;
            var rotation = camera != null ? camera.transform.localRotation : UnityEngine.Quaternion.identity;
            for (int i = 0; i < 20; i++)
            {
                if (camera != null) camera.transform.localRotation = rotation * UnityEngine.Quaternion.Euler(0, i, 0);
                p.Engine.Frame();
                if (p.Engine.BodySolves != 0 || p.Engine.SolveReadbacks != 0 || h.SamplerBakes != captures || h.DisplayBakes != displayCaptures) throw new Exception("Hidden preview camera orbit triggered CPU author sampling");
            }
            if (camera != null) camera.transform.localRotation = rotation;
            lines.Add("actual UI preview OFF and camera orbit PASS; no static solve/input/display BakeMesh/readback");
            var saved = p.Store.Pack(p.Store.Character(target.Locator.Owner));
            p.Store.QueueCharacter(target.Locator.Owner, saved, false);
            p.Store.FlushLoads();
        }
        catch (Exception error) { Finish(error); yield break; }
        while (Plugin.Instance.Store.Loading || Plugin.Instance.Engine.Catalog.Busy) yield return null;
        try
        {
            var p = Plugin.Instance;
            var restored = p.Engine.State.Targets.Single();
            if (restored.CorrectiveSmoothing != .35f || p.Engine.State.Bindings.Single().Parameters.Depth != .01f) throw new Exception("Saved parameters lost on actual character payload load");
            var restoredHandle = p.Engine.Target(restored);
            byte[] restoredCounts;
            BoneInfluence[] restoredWeights;
            UnityMeshApi.ReadBones(restoredHandle.Basis, out restoredCounts, out restoredWeights);
            if (!restoredCounts.Any(c => c > 4) || restored.Operations.Count(o => o.Kind == "subdivide") != 3) throw new Exception("Saved body subdivisions lost complete bone distribution");
            lines.Add("actual saved character three-level full bone replay PASS; max logical bones=" + restoredCounts.Max());
            var type = p.Window.GetType();
            type.GetMethod("SelectMesh", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(p.Window, new object[] { target.Key });
            var selected = (System.Collections.Generic.HashSet<string>)type.GetField("sourceKeys", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p.Window);
            foreach (var member in members) selected.Add(member.Key);
            view.BindSource();
        }
        catch (Exception error) { Finish(error); yield break; }
        for (int i = 0; i < 10; i++) yield return null;
        try
        {
            if (Plugin.Instance.Engine.State.Bindings.Count != 2) throw new Exception("Second queued UI binding failed: " + Plugin.Instance.Engine.LastError);
            lines.Add("production saved-card payload reload and second queued UI binding PASS");
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.StartsWith("System.ServiceModel") || a.GetName().Name == "System.Runtime.Serialization"))
                lines.Add("ASSEMBLY " + assembly.GetName().Name + " " + assembly.Location);
            Finish();
        }
        catch (Exception error) { Finish(error); }
    }
}
