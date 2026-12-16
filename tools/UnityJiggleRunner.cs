using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class UnityJiggleRunner
{
    static UnityJiggleRunner()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("FleshSqueeze.Jiggle.Pending", false))
            {
                SessionState.SetBool("FleshSqueeze.Jiggle.Pending", false);
                EditorApplication.delayCall += Execute;
            }
        };
    }
    public static void Run()
    {
        SessionState.SetBool("FleshSqueeze.Jiggle.Pending", true);
        EditorApplication.isPlaying = true;
    }
    static void Execute()
    {
        var report = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../docs/test-results/jiggle-native.txt"));
        int checks = 0;
        try
        {
            KksJigglePhysics.JiggleCompatibilityChecks.Run((ok, message) =>
            {
                if (!ok) throw new Exception(message);
                checks++;
            }, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute"));
            File.WriteAllText(report, "PASS Unity " + Application.unityVersion + " " + checks
                + " joint native assertions\nActual Jiggle runtime/physics/FastRig/PostSkin/refinement and FleshSqueeze engine/GPU/CPU sampling/output; Studio identities and BepInEx entry are test adapters.\n");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(report, "FAIL " + checks + " assertions completed\n" + ex);
            Debug.LogException(ex);
            EditorApplication.Exit(1);
        }
    }
}
