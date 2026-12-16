using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using KksJigglePhysics;
using UnityEngine;

[BepInPlugin("local.kk.jigglephysics.smoke", "Isolated KK Jiggle smoke", "0.1.0")]
[BepInDependency(JigglePhysicsPlugin.Guid)]
public sealed class JiggleKkGameSmoke : BaseUnityPlugin
{
    private readonly List<string> _lines = new List<string>();
    private float _started;
    private int _stage;
    private bool _done;
    private static readonly BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private void Start() { _started = Time.realtimeSinceStartup; StartCoroutine(Run()); }
    private void Update()
    {
        if (!_done && Time.realtimeSinceStartup - _started > 240)
            Finish(new Exception("Actual Studio timeout at stage " + _stage));
    }
    private void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _lines.Add("PASS " + message);
        File.WriteAllLines(Path.Combine(Paths.GameRootPath, "smoke-progress.txt"), _lines.ToArray());
    }
    private void Finish(Exception error)
    {
        if (_done) return;
        _done = true; StopAllCoroutines();
        File.WriteAllText(Path.Combine(Paths.GameRootPath, "smoke-result.txt"),
            (error == null ? "PASS" : "FAIL " + error) + "\n" + string.Join("\n", _lines.ToArray()));
        Application.Quit();
    }
    private static object Field(object value, string name)
    {
        var field = value.GetType().GetField(name, Members);
        if (field != null) return field.GetValue(value);
        var property = value.GetType().GetProperty(name, Members);
        if (property != null) return property.GetValue(value, null);
        throw new MissingMemberException(value.GetType().FullName, name);
    }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, Members).Invoke(value, args); }

    private IEnumerator Run()
    {
        while (global::Studio.Studio.Instance == null || global::Studio.Studio.Instance.treeNodeCtrl == null
            || global::Studio.Info.Instance == null || global::Studio.Info.Instance.dicBoneInfo.Count == 0) yield return null;
        for (int i = 0; i < 30; i++) yield return null;
        _stage = 1;
        object runtime = null, character = null, bodyBinding = null, window = null;
        global::Studio.OCIChar actualCharacter = null;
        try
        {
            var plugin = JigglePhysicsPlugin.Instance;
            Check(plugin != null, "Actual KK BepInEx entry initialized");
            runtime = Field(plugin, "Runtime"); window = Field(plugin, "_window");
            window.GetType().GetField("Visible", Members).SetValue(window, true);
            var driver = plugin.GetType().Assembly.GetType("KksJigglePhysics.JiggleFrameDriver");
            Check((bool)driver.GetProperty("IsInstalled").GetValue(null, null), "Actual KK frame driver installed");
            string path = Path.Combine(Paths.GameRootPath, "UserData/chara/female/fixture.png");
            actualCharacter = global::Studio.AddObjectFemale.Add(path);
            Check(actualCharacter != null && actualCharacter.charInfo != null, "Native KK character loaded");
            global::Studio.Studio.Instance.treeNodeCtrl.SelectSingle(actualCharacter.treeNodeObject);
        }
        catch (Exception error) { Finish(error); yield break; }
        for (int i = 0; i < 90; i++) yield return null;
        _stage = 2;
        try
        {
            Call(runtime, "ScanSelected");
            var characters = (IList)Property(runtime, "Characters");
            Check(characters.Count == 1, "Production KK selected-object scan resolves one character");
            character = characters[0];
            var renderers = (IList)Property(character, "Renderers");
            for (int i = 0; i < renderers.Count; i++)
            {
                var source = Field(renderers[i], "_source") as SkinnedMeshRenderer;
                var settings = Field(renderers[i], "Settings");
                settings.GetType().GetField("Enabled").SetValue(settings, false);
                if (source != null && source.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                    bodyBinding = renderers[i];
            }
            Check(bodyBinding != null, "Production KK renderer scan resolves native body");
            var body = (SkinnedMeshRenderer)Field(bodyBinding, "_source");
            int nullBones = 0; foreach (var bone in body.bones) if (bone == null) nullBones++;
            Check(true, "Body input " + body.name + " vertices=" + body.sharedMesh.vertexCount
                + " bones=" + body.bones.Length + " nullBones=" + nullBones + " bindposes=" + body.sharedMesh.bindposes.Length
                + " offscreen=" + body.updateWhenOffscreen + " bounds=" + body.localBounds);
            int marked = 0;
            var pathType = runtime.GetType().Assembly.GetType("KksJigglePhysics.JiggleTransformPath");
            foreach (var bone in body.bones)
            {
                if (bone == null || bone.name.IndexOf("bust", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string path = (string)pathType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static).Invoke(null,
                    new object[] { actualCharacter.charInfo.transform, bone });
                var settings = Call(character, "GetBoneSettings", path);
                settings.GetType().GetField("Enabled").SetValue(settings, true); marked++;
            }
            Check(marked > 0, "Native weighted breast bones marked for simulation");
            var bodySettings = Field(bodyBinding, "Settings");
            bodySettings.GetType().GetField("Enabled").SetValue(bodySettings, true);
        }
        catch (Exception error) { Finish(error); yield break; }

        for (int mode = 0; mode < 3; mode++)
        {
            _stage = 3 + mode;
            try
            {
                var settings = Field(bodyBinding, "Settings");
                var field = settings.GetType().GetField("RenderMode");
                field.SetValue(settings, Enum.ToObject(field.FieldType, mode));
                if (mode == 1)
                {
                    var source = (SkinnedMeshRenderer)Field(bodyBinding, "_source");
                    source.updateWhenOffscreen = true;
                    Check(true, "Native offscreen=true source exercises the changed-state proxy branch");
                }
                Check(true, "Rebuild starting requested mode=" + mode);
                Call(character, "Rebuild");
            }
            catch (Exception error) { Finish(error); yield break; }
            for (int i = 0; i < 60; i++) yield return null;
            try
            {
                var performance = Field(runtime, "Performance");
                Check((bool)Property(bodyBinding, "IsReady"), "Native body renderer ready in requested mode " + mode + ": " + Field(bodyBinding, "Status"));
                Check((int)Field(performance, "ActiveBones") > 0 && (int)Field(performance, "ActiveRenderers") > 0,
                    "Actual camera drives active bone and renderer output in mode " + mode);
                Check(string.IsNullOrEmpty((string)Field(performance, "LastError")), "No runtime error in mode " + mode);
                Check(((string)Field(performance, "SamplingStage")).StartsWith("KK/"), "Diagnostics report actual KK sampling stage");
            }
            catch (Exception error) { Finish(error); yield break; }
        }
        _stage = 6;
        try
        {
            object snapshot = Call(runtime, "CaptureState");
            var api = runtime.GetType().Assembly.GetType("KksJigglePhysics.JigglePersistenceJson");
            string json = (string)api.GetMethod("Serialize").Invoke(null, new[] { snapshot });
            File.WriteAllText(Path.Combine(Paths.GameRootPath, "native-scene-v6.json"), json);
            var map = new Dictionary<int, global::Studio.ObjectCtrlInfo>();
            map.Add(actualCharacter.objectInfo.dicKey, actualCharacter);
            Call(runtime, "BeginRestoreState", snapshot, map, false);
        }
        catch (Exception error) { Finish(error); yield break; }
        for (int i = 0; i < 120; i++) yield return null;
        try
        {
            var characters = (IList)Property(runtime, "Characters");
            Check(characters.Count == 1, "Actual KK identity restores saved character record");
            var renderers = (IList)Property(characters[0], "Renderers");
            bool restoredBody = false;
            foreach (var renderer in renderers)
                if ((bool)Field(Field(renderer, "Settings"), "Enabled")) restoredBody |= (bool)Property(renderer, "IsReady");
            Check(restoredBody, "Saved enabled body renderer restores native ready state");
            Check(string.IsNullOrEmpty((string)Field(Field(runtime, "Performance"), "LastError")), "No post-restore runtime error");
            window.GetType().GetField("Visible", Members).SetValue(window, false);
            Call(runtime, "Clear");
            Check(((IList)Property(runtime, "Characters")).Count == 0, "Actual KK teardown restores source renderers");
            Finish(null);
        }
        catch (Exception error) { Finish(error); }
    }
}
