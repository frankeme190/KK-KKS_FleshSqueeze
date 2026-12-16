using System;
using System.Diagnostics;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using FleshSqueeze.Backends;
using UnityEngine;
using UnityEngine.Rendering;

public static class UnityHostPerformance
{
    public static Mesh Grid(int nx, int ny, float y0, float height, float offset, Transform[] bones)
    {
        var positions = new Vector3[(nx + 1) * (ny + 1)];
        var triangles = new int[nx * ny * 6];
        var weights = new BoneWeight[positions.Length];
        for (int y = 0; y <= ny; y++)
            for (int x = 0; x <= nx; x++)
            {
                float xx = (float)x / nx - .5f, yy = y0 + (float)y / ny * height;
                int i = y * (nx + 1) + x;
                positions[i] = new Vector3(xx, yy, .08f * Mathf.Sin(xx * 4) * Mathf.Cos(yy * 3) + offset);
                weights[i] = new BoneWeight
                {
                    boneIndex0 = 0,
                    boneIndex1 = 1,
                    boneIndex2 = 2,
                    boneIndex3 = 3,
                    weight0 = .4f,
                    weight1 = .3f,
                    weight2 = .2f,
                    weight3 = .1f
                };
            }

        int k = 0;
        for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int a = y * (nx + 1) + x;
                triangles[k++] = a;
                triangles[k++] = a + 1;
                triangles[k++] = a + nx + 1;
                triangles[k++] = a + 1;
                triangles[k++] = a + nx + 2;
                triangles[k++] = a + nx + 1;
            }

        var mesh = new Mesh();
        UnityMeshApi.IndexCapacity(mesh, positions.Length);
        mesh.vertices = positions;
        mesh.triangles = triangles;
        mesh.boneWeights = weights;
        mesh.bindposes = new[]
        {
            Matrix4x4.identity,
            Matrix4x4.identity,
            Matrix4x4.identity,
            Matrix4x4.identity
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    public static string Run(ComputeShader shader = null)
    {
        var root = new GameObject("FleshSqueeze disposable performance host");
        root.AddComponent<OwnedHelper>();
        var bones = new Transform[4];
        Mesh targetMesh = null, sourceMesh = null;
        MeshHandle target = null, source = null;
        GpuBinding binding = null;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                bones[i] = new GameObject("bone" + i).transform;
                bones[i].SetParent(root.transform, false);
            }

            targetMesh = Grid(200, 200, -.5f, 1, 0, bones);
            sourceMesh = Grid(100, 40, -.04f, .08f, .003f, bones);
            var a = new GameObject("target");
            a.transform.SetParent(root.transform, false);
            var b = new GameObject("source");
            b.transform.SetParent(root.transform, false);
            var tr = a.AddComponent<SkinnedMeshRenderer>();
            tr.sharedMesh = targetMesh;
            tr.bones = bones;
            tr.rootBone = bones[0];
            tr.quality = SkinQuality.Bone4;
            tr.enabled = false;
            var sr = b.AddComponent<SkinnedMeshRenderer>();
            sr.sharedMesh = sourceMesh;
            sr.bones = bones;
            sr.rootBone = bones[0];
            sr.quality = SkinQuality.Bone4;
            sr.enabled = false;
            target = new MeshHandle(tr);
            target.Target = true;
            source = new MeshHandle(sr);
            target.Workers = source.Workers = 6;
            target.Profile = true;
            target.PickNeeded = source.PickNeeded = false;
            var solver = new Solver
            {
                MaxWorkers = 6,
                Profile = true
            };
            var p = new Parameters
            {
                Transition = .015f,
                Width = .02f
            };
            var watch = new Stopwatch();
            double[] totals = new double[4];
            double peak = 0;
            double[] inputParts = new double[5], outputParts = new double[4];
            int gc0 = GC.CollectionCount(0);
            for (int frame = 0; frame < 48; frame++)
            {
                if (frame == 16)
                    gc0 = GC.CollectionCount(0);
                for (int i = 0; i < 4; i++)
                    bones[i].localRotation = Quaternion.Euler(Mathf.Sin(frame * .03f + i) * 2, 0, 0);
                watch.Restart();
                target.Capture(shader == null);
                source.Capture(shader == null);
                if (shader != null)
                {
                    var mesh = target.Gpu(shader);
                    if (binding == null)
                        binding = new GpuBinding(shader, mesh.Target, source.Input);
                }

                double capture = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var result = shader == null ? solver.Evaluate(target.Input, target.Bvh, source.Input, p, null, null) : binding.Evaluate(source.Input, p, null, null);
                double solve = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                if (shader == null)
                    target.Apply(result.Delta);
                else
                    target.ApplyGpu(result.Delta, shader);
                double output = watch.Elapsed.TotalMilliseconds;
                if (frame >= 16)
                {
                    totals[0] += capture;
                    totals[1] += solve;
                    totals[2] += output;
                    totals[3] += capture + solve + output;
                    peak = Math.Max(peak, capture + solve + output);
                    for (int i = 0; i < 5; i++)
                        inputParts[i] += target.CaptureTimes[i];
                    for (int i = 0; i < 4; i++)
                        outputParts[i] += target.OutputTimes[i];
                }
            }

            for (int i = 0; i < 4; i++)
                totals[i] /= 32;
            return "Unity native isolated " + (shader == null ? "CPU" : "GPU compute with same-frame readback") + " benchmark; 40401 target vertices, 4141 source vertices, 4 bones, 6 workers, 16 warmup + 32 animated frames\n" + "Capture+input BVH " + totals[0].ToString("F3") + " ms; solver " + totals[1].ToString("F3") + " ms; output " + totals[2].ToString("F3") + " ms; total " + totals[3].ToString("F3") + " ms; peak " + peak.ToString("F3") + " ms; measured GC0 delta " + (GC.CollectionCount(0) - gc0) + "\n" + (shader == null ? "Input stages (bake/read-transform/bones/inverse/BVH) " + string.Join(",", Array.ConvertAll(inputParts, v => (v / 32).ToString("F3"))) + " ms; output stages (position/normals/pick BVH/write-bounds) " + string.Join(",", Array.ConvertAll(outputParts, v => (v / 32).ToString("F3"))) + " ms\n" : "") + "Excluded: game animation, other plugins, catalog discovery, GUI/debug, scene rendering. This is not a game FPS measurement.";
        }
        finally
        {
            if (binding != null)
                binding.Dispose();
            if (target != null)
                target.Dispose();
            if (source != null)
                source.Dispose();
            MeshData.Destroy(targetMesh);
            MeshData.Destroy(sourceMesh);
            MeshData.Destroy(root);
        }
    }
}
