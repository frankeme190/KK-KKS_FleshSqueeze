using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class UnityJigglePerformanceRunner
{
    static UnityJigglePerformanceRunner()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("FleshSqueeze.Jiggle.Performance", false))
            {
                SessionState.SetBool("FleshSqueeze.Jiggle.Performance", false);
                EditorApplication.delayCall += Execute;
            }
        };
    }
    public static void Run() { SessionState.SetBool("FleshSqueeze.Jiggle.Performance", true); EditorApplication.isPlaying = true; }
    static void Execute()
    {
        string directory = Environment.GetEnvironmentVariable("FS_JIGGLE_PERFORMANCE_REPORT");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "performance.txt"), "PASS " + KksJigglePhysics.JigglePerformanceChecks.Run(directory));
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(directory, "performance.txt"), "FAIL " + ex);
            Debug.LogException(ex); EditorApplication.Exit(1);
        }
    }
}
