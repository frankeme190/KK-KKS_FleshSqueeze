using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class UnityJiggleKkRunner
{
    static int _checks;
    static string _report;
    static double _frameWaitStart;
    static int _watchCount;
    static UnityJiggleKkRunner()
    {
        EditorApplication.playmodeStateChanged += () =>
        {
            if (!EditorApplication.isPlaying || !SessionState.GetBool("Jiggle.KK.Pending", false)) return;
            SessionState.SetBool("Jiggle.KK.Pending", false);
            EditorApplication.delayCall += Execute;
        };
    }
    public static void Run() { SessionState.SetBool("Jiggle.KK.FramesOnly", false); StartPlay(); }
    public static void RunFrames() { SessionState.SetBool("Jiggle.KK.FramesOnly", true); StartPlay(); }
    static void StartPlay()
    {
        Application.runInBackground = true;
        SessionState.SetBool("Jiggle.KK.Pending", true); EditorApplication.isPlaying = true;
    }
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }
    static void Execute()
    {
        bool framesOnly = SessionState.GetBool("Jiggle.KK.FramesOnly", false);
        _report = Environment.GetEnvironmentVariable("JIGGLE_KK_NATIVE_REPORT");
        if (string.IsNullOrEmpty(_report))
            _report = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../docs/test-results/jiggle-kk/"
                + (framesOnly ? "frames.txt" : "native.txt")));
        try
        {
            if (!framesOnly)
            {
                KksJigglePhysics.JiggleCompatibilityChecks.Run(Check,
                    AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute"));
                Debug.Log("KK_JIGGLE_TEST Platform");
                KksJigglePhysics.JiggleKkPlatformChecks.Run(Check);
                Finish(null); return;
            }
            Debug.Log("KK_JIGGLE_TEST FrameDriver");
            var owner = new GameObject("KK actual frame ordering checks");
            owner.AddComponent<KksJigglePhysics.JiggleKkFrameChecks>().Initialize(Check, Finish);
            _frameWaitStart = EditorApplication.timeSinceStartup;
            EditorApplication.update += WatchFrames;
            Debug.Log("KK_JIGGLE_TEST Frame initialized playing=" + EditorApplication.isPlaying
                + " paused=" + EditorApplication.isPaused + " frame=" + Time.frameCount);
        }
        catch (Exception error) { Finish(error); }
    }
    static void WatchFrames()
    {
        if (++_watchCount == 1 || _watchCount == 30)
            Debug.Log("KK_JIGGLE_TEST Frame watch playing=" + EditorApplication.isPlaying
                + " paused=" + EditorApplication.isPaused + " frame=" + Time.frameCount);
        if (EditorApplication.timeSinceStartup - _frameWaitStart > 25)
            Finish(new Exception("Native frame checks stopped progressing: playing=" + EditorApplication.isPlaying
                + " paused=" + EditorApplication.isPaused + " frame=" + Time.frameCount));
    }
    static void Finish(Exception error)
    {
        EditorApplication.update -= WatchFrames;
        File.WriteAllText(_report, (error == null ? "PASS" : "FAIL") + " Unity " + Application.unityVersion + " " + _checks
            + " native assertions\nActual KK physics/renderers/mesh processing/FleshSqueeze/worker OR real frame driver (separate invocation); Studio identity and BepInEx entry use adapters.\n" + error);
        if (error != null) Debug.LogException(error);
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
