using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityGlobalShellTests
{
    public static void Run(Action<bool, string> check)
    {
        GlobalShellTests.Run(check);
        OptimizationTests.Run(check);
        var source = GlobalShellTests.Grid(16, 12, true);
        var body = GlobalShellTests.Grid(30, 24);
        var final = body.Positions.Select(p => p + new V3(0, 0, .008f * (float)Math.Exp(-(p.X * p.X + p.Y * p.Y) / .001))).ToArray();
        var frame = new FollowSurface { Input = body, Bvh = new Bvh(body), Final = final };
        var solver = GlobalShellTests.Shell(source); var attachment = new FollowAttachment(solver.Input.Length);
        var settings = new FollowSettings { Range = 1, MaxMove = 0, StableContact = true, Thickness = 0 };
        solver.Begin(source.Positions); solver.AddFields(null, null, null, 1, settings.Shell); solver.SetRigidGroups(new float[0][]);
        attachment.Project(solver, frame, settings, null); solver.Solve(settings.Preserve, 0, 0, 12, 0, settings.Correction);
        check(solver.Metrics.DetailContacts == solver.Input.Length && solver.Quality.AttachmentMean < .004f && solver.Quality.FlippedTriangles == 0, "actual CPU BVH body surface provider drives every shell logical vertex without graph nodes");
        foreach (bool negative in new[] { false, true }) Skin(check, source, negative);
        string evidence = "PASS Unity " + Application.unityVersion + " Global Shell: numerical suite, true BVH provider, skinned inverse output, nonuniform/negative scale, native blendshape, seam/material/tangent attributes.\nGame scenes and FPS require user validation.\n";
        File.WriteAllText(Path.Combine(UnityTestCompat.ReportDirectory, "shell-native.txt"), evidence);
        string directory = Path.Combine(UnityTestCompat.ReportDirectory, "global-shell");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, Application.unityVersion.StartsWith("5.6.", StringComparison.Ordinal) ? "native-KK.txt" : "native-KKS.txt"), evidence);
    }
    static void Skin(Action<bool, string> check, Surface source, bool negative)
    {
        var root = new GameObject("Shell skin fixture"); var go = new GameObject("source"); go.transform.SetParent(root.transform);
        var a = new GameObject("bone A").transform; a.SetParent(root.transform);
        var b = new GameObject("bone B").transform; b.SetParent(a); b.localPosition = new Vector3(.02f, 0, 0);
        root.transform.position = new Vector3(.4f, -.2f, .3f); root.transform.localScale = new Vector3(negative ? -1.3f : 1.3f, .8f, 1.1f);
        var mesh = new Mesh(); mesh.vertices = MeshData.V(source.Positions); mesh.triangles = source.Triangles;
        mesh.uv = source.Positions.Select(p => new Vector2(p.X, p.Y)).ToArray(); mesh.RecalculateNormals(); mesh.tangents = mesh.normals.Select(n => { var t = Vector3.Cross(Vector3.up, n).normalized; return new Vector4(t.x, t.y, t.z, 1); }).ToArray();
        mesh.bindposes = new[] { a.worldToLocalMatrix * go.transform.localToWorldMatrix, b.worldToLocalMatrix * go.transform.localToWorldMatrix };
        mesh.boneWeights = source.Positions.Select(p => new BoneWeight { boneIndex0 = 0, weight0 = .6f, boneIndex1 = 1, weight1 = .4f }).ToArray();
        var blend = source.Positions.Select(p => new Vector3(0, 0, .001f * (float)Math.Cos(p.X * 20))).ToArray();
        mesh.AddBlendShapeFrame("native detail", 100, blend, new Vector3[blend.Length], new Vector3[blend.Length]);
        var smr = go.AddComponent<SkinnedMeshRenderer>(); smr.sharedMesh = mesh; smr.bones = new[] { a, b }; smr.rootBone = a;
        var material = new Material(Shader.Find("Standard")); smr.sharedMaterial = material; smr.SetBlendShapeWeight(0, 37);
        MeshHandle handle = null;
        try
        {
            handle = new MeshHandle(smr); handle.Target = true;
            b.localRotation = Quaternion.Euler(0, 28, 15); a.localPosition += new Vector3(.003f, .002f, -.001f);
            handle.Capture();
            var local = handle.Input; var matrix = go.transform.localToWorldMatrix;
            var world = new Surface(local.Positions.Select(p => MeshData.V(matrix.MultiplyPoint3x4(MeshData.V(p)))).ToArray(), local.Triangles);
            var solver = GlobalShellTests.Shell(world);
            var target = world.Positions.Select(p => p + new V3(0, .002f, .003f * (float)Math.Cos(p.X * 12))).ToArray();
            GlobalShellTests.Solve(solver, world, target, iterations: 12);
            var inverse = matrix.inverse; var delta = solver.Output.Select((p, i) => MeshData.V(inverse.MultiplyVector(MeshData.V(p - solver.Input[i])))).ToArray();
            handle.Apply(delta);
            // Match independent sampling: a unit-scale renderer avoids counting
            // renderer lossyScale twice in Unity's native BakeMesh result.
            var probe = new GameObject("native output probe"); probe.transform.position = go.transform.position; probe.transform.rotation = go.transform.rotation;
            var outputSampler = probe.AddComponent<SkinnedMeshRenderer>(); outputSampler.sharedMesh = smr.sharedMesh; outputSampler.bones = smr.bones; outputSampler.rootBone = smr.rootBone; outputSampler.quality = smr.quality; outputSampler.SetBlendShapeWeight(0, 37);
            var display = new Mesh(); outputSampler.BakeMesh(display);
            try
            {
                var visible = display.vertices.Select(p => MeshData.V(probe.transform.localToWorldMatrix.MultiplyPoint3x4(p))).ToArray();
                check(visible.Select((p, i) => (p - solver.Output[i]).Length).Max() < 6e-6f, "shell inverse skin matches native posed render output, negative=" + negative);
                check(smr.sharedMaterial == material && handle.Output.uv.SequenceEqual(mesh.uv) && handle.Output.blendShapeCount == 1 && handle.Output.tangents.Length == mesh.vertexCount && handle.Output.subMeshCount == mesh.subMeshCount, "shell keeps original renderer/material and UV/tangent/native shape channels, negative=" + negative);
                var captured = (V3[])handle.Input.Positions.Clone(); handle.Capture();
                check(handle.Input.Positions.Select((p, i) => (p - captured[i]).Length).Max() < 1e-7f, "shell output never enters independent source sampling");
            }
            finally { Object.DestroyImmediate(display); Object.DestroyImmediate(probe); }
        }
        finally { if (handle != null) handle.Dispose(); Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); Object.DestroyImmediate(material); }
    }
}
