using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class UnityPreviewPerformanceRunner
{
    static UnityPreviewPerformanceRunner()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("FleshSqueeze.Preview.Performance", false))
            {
                SessionState.SetBool("FleshSqueeze.Preview.Performance", false);
                EditorApplication.delayCall += Execute;
            }
        };
    }
    public static void Run() { SessionState.SetBool("FleshSqueeze.Preview.Performance", true); EditorApplication.isPlaying = true; }
    static void Execute()
    {
        string directory = Environment.GetEnvironmentVariable("FS_PREVIEW_PERFORMANCE_REPORT");
        try
        {
            Directory.CreateDirectory(directory);
            bool baseline = Environment.GetEnvironmentVariable("FS_PREVIEW_PERFORMANCE_BASELINE") == "1";
            File.WriteAllText(Path.Combine(directory,"performance.txt"),"PASS " + KksJigglePhysics.PreviewPerformanceChecks.Run(directory,baseline));
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(directory,"performance.txt"),"FAIL " + ex);
            Debug.LogException(ex); EditorApplication.Exit(1);
        }
    }
}
