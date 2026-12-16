using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class JigglePortableDataRunner
{
    public static void Run()
    {
        string directory = Environment.GetEnvironmentVariable("JIGGLE_DATA_OUT");
        try
        {
            int count = JigglePortableDataChecks.Run(directory, Environment.GetEnvironmentVariable("JIGGLE_DATA_IN"));
            File.WriteAllText(Path.Combine(directory, "native.txt"), "PASS Unity " + Application.unityVersion
                + " portable data " + count + " assertions\n");
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "native.txt"), "FAIL " + error);
            Debug.LogException(error); EditorApplication.Exit(1);
        }
    }
}
