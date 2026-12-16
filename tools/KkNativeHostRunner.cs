using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class KkNativeHostRunner
{
    public static void Run()
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.."));
        string path = Path.Combine(root, "docs/test-results/kk-host.txt");
        try
        {
            string result = FleshSqueeze.UI.HostChecks.Run();
            string cross = FleshSqueeze.UI.CrossHostChecks.Run(Path.Combine(root, "docs/test-results/cross-host/kk"));
            UnityGpuTests.Run();
            File.WriteAllText(path, "PASS Unity " + Application.unityVersion + Environment.NewLine + result + Environment.NewLine + cross);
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
