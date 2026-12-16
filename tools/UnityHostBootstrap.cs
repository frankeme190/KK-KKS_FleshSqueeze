using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

public static class UnityHostBootstrap
{
    static AddRequest request;
    static double deadline;
    static bool ugui;
    public static void Run()
    {
        ugui = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-fleshUi") >= 0;
        request = Client.Add(ugui ? "com.unity.ugui@1.0.0" : "com.unity.modules.assetbundle@1.0.0");
        deadline = EditorApplication.timeSinceStartup + 120;
        EditorApplication.update += Poll;
    }

    static void Poll()
    {
        if (!request.IsCompleted && EditorApplication.timeSinceStartup < deadline)
            return;
        EditorApplication.update -= Poll;
        if (request.IsCompleted && request.Status == StatusCode.Success)
        {
            Debug.Log("Native host enabled " + request.Result.name + "@" + request.Result.version);
            EditorApplication.Exit(0);
        }
        else
        {
            Debug.LogError(request.Error != null ? request.Error.message : "Package resolution timed out");
            EditorApplication.Exit(1);
        }
    }
}
