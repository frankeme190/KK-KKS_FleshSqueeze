using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class UnityHostRunner
{
    public static void Run()
    {
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../docs/test-results/unity-host.txt"));
        try
        {
            string result = FleshSqueeze.UI.HostChecks.Run();
            string cross = FleshSqueeze.UI.CrossHostChecks.Run(Path.GetFullPath(Path.Combine(Application.dataPath, "../../../docs/test-results/cross-host/kks")));
            ComputeShader shader = null;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fleshGpu") >= 0)
                shader = UnityGpuTests.Run();
            File.WriteAllText(path, "PASS Unity " + Application.unityVersion + Environment.NewLine + result + Environment.NewLine + cross);
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fleshSkipPerformance") < 0)
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(path), "unity-native-performance.txt"), UnityHostPerformance.Run());
                if (shader != null)
                    File.WriteAllText(Path.Combine(Path.GetDirectoryName(path), "unity-gpu-performance.txt"), UnityHostPerformance.Run(shader));
            }

            Debug.Log(result);
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(path, "FAIL Unity " + Application.unityVersion + Environment.NewLine + ex);
            Debug.LogException(ex);
            EditorApplication.Exit(1);
        }
    }
}
