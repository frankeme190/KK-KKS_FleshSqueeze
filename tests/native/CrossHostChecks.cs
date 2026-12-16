using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.UI
{
    public static class CrossHostChecks
    {
        static void Check(bool valid, string message)
        {
            if (!valid)
                throw new InvalidOperationException("Cross-host fixture failed: " + message);
        }

        public static Mesh Fixture()
        {
            var mesh = new Mesh
            {
                name = "FleshSqueeze cross-host canonical fixture"
            };
            mesh.vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector3(1, 1, 0)
            };
            mesh.normals = new[]
            {
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
                Vector3.forward
            };
            mesh.tangents = new[]
            {
                new Vector4(1, 0, 0, 1),
                new Vector4(1, 0, 0, 1),
                new Vector4(1, 0, 0, 1),
                new Vector4(1, 0, 0, 1)
            };
            mesh.colors = new[]
            {
                Color.red,
                Color.green,
                Color.blue,
                Color.white
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 2, 1, 3 }, 1);
            for (int channel = 0; channel < 4; channel++)
                mesh.SetUVs(channel, new List<Vector4> { new Vector4(0, 0, channel, 1), new Vector4(1, 0, channel, 1), new Vector4(0, 1, channel, 1), new Vector4(1, 1, channel, 1) });
            mesh.bindposes = new[]
            {
                Matrix4x4.identity,
                Matrix4x4.identity,
                Matrix4x4.identity,
                Matrix4x4.identity
            };
            var weights = new BoneInfluence[16];
            for (int vertex = 0; vertex < 4; vertex++)
                for (int bone = 0; bone < 4; bone++)
                    weights[vertex * 4 + bone] = new BoneInfluence
                    {
                        boneIndex = bone,
                        weight = new[]
                        {
                            .4f,
                            .3f,
                            .2f,
                            .1f
                        }[bone]
                    };
            UnityMeshApi.WriteBones(mesh, new byte[] { 4, 4, 4, 4 }, weights);
            foreach (float frame in new[]
            {
                20f,
                100f
            }

            )
            {
                var delta = new Vector3[4];
                for (int vertex = 0; vertex < delta.Length; vertex++)
                    delta[vertex] = new Vector3(0, 0, (vertex + 1) * frame * .0001f);
                mesh.AddBlendShapeFrame("Native.CrossHost", frame, delta, new Vector3[4], new Vector3[4]);
            }

            MeshData.Validate(mesh);
            return mesh;
        }

        public static string Run(string outputFolder)
        {
            Directory.CreateDirectory(outputFolder);
            ProbeNativeBlendShape(outputFolder);
            ProbeNormalization(outputFolder);
            var lines = new List<string>
            {
                "FleshSqueeze canonical cross-host fixtures v1"
            };
            var allocated = new List<Mesh>();
            try
            {
                var mesh = Fixture();
                allocated.Add(mesh);
                lines.Add("basis=" + MeshData.Signature(mesh));
                var pressure = new[]
                {
                    1f,
                    .7f,
                    .25f,
                    0f
                };
                var protection = new[]
                {
                    0f,
                    .2f,
                    .6f,
                    1f
                };
                var operations = new List<MeshOperation>();
                for (int level = 1; level <= 3; level++)
                {
                    string inputSignature = MeshData.Signature(mesh);
                    var surface = MeshData.Surface(mesh);
                    var selected = new int[surface.Triangles.Length / 3];
                    for (int i = 0; i < selected.Length; i++)
                        selected[i] = i;
                    var plan = Subdivision.Build(surface, selected);
                    mesh = MeshData.Subdivide(mesh, plan);
                    allocated.Add(mesh);
                    pressure = plan.Expand(pressure);
                    protection = plan.Expand(protection);
                    Check(pressure.Length == mesh.vertexCount && protection.Length == mesh.vertexCount, "field indices follow topology " + level);
                    Check(pressure[0] == 1 && pressure[3] == 0 && protection[0] == 0 && protection[3] == 1, "original field values retained " + level);
                    lines.Add("subdivision-" + level + "=" + MeshData.Signature(mesh));
                    operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = level - 1, Faces = selected, WeldGroups = level == 3 ? MeshData.BuildWeld(allocated[allocated.Count - 2], surface).Groups : null, InputSignature = inputSignature, OutputSignature = MeshData.Signature(mesh) });
                    lines.Add("fields-" + level + "=" + FieldsHash(pressure, protection));
                    Check(mesh.blendShapeCount == 1 && mesh.GetBlendShapeFrameCount(0) == 2, "native frames retained " + level);
                }

                var target = MeshData.Surface(mesh);
                var source = new Surface(new[] { new V3(.2f, .1f, .02f), new V3(.8f, .1f, .02f), new V3(.2f, .9f, .02f), new V3(.8f, .9f, .02f) }, new[] { 0, 1, 2, 2, 1, 3 });
                var parameters = new Parameters
                {
                    Depth = .01f,
                    Bulge = .004f,
                    Transition = .25f,
                    Width = .65f,
                    Projection = .2f,
                    Pressure = true,
                    Protection = true,
                    Smoothing = .5f,
                    Iterations = 6,
                    OuterFeather = .003f
                };
                var result = new Solver().Evaluate(target, new Bvh(target), source, parameters, new[] { 1f, .7f, .25f, 0f }, protection);
                float maximum = 0;
                foreach (var delta in result.Delta)
                {
                    Check(delta.IsFinite, "finite solver displacement");
                    maximum = Math.Max(maximum, delta.Length);
                }

                Check(maximum > 0 && result.Delta[3].Length < 1e-7f, "nonzero squeeze and fully protected original vertex");
                File.WriteAllBytes(Path.Combine(outputFolder, "cross-host-displacement.bin"), Vectors(result.Delta));
                lines.Add("displacement=" + Hash(Vectors(result.Delta)));
                File.WriteAllText(Path.Combine(outputFolder, "cross-host-fixtures.txt"), string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
                var bakeDelta = result.Delta;
                lines.Add("fixture-bake-zero-sign=original solver bits, preserved through DocumentCodec metadata");
                V3[] normals, tangents;
                MeshData.ShadingDelta(mesh, result.Delta, out normals, out tangents, MeshData.BuildWeld(mesh, target));
                File.WriteAllBytes(Path.Combine(outputFolder, "shading-delta-normals.bin"), Vectors(normals));
                File.WriteAllBytes(Path.Combine(outputFolder, "shading-delta-tangents.bin"), Vectors(tangents));
                var basisBake = MeshData.Clone(mesh);
                allocated.Add(basisBake);
                MeshData.ApplyBasis(basisBake, bakeDelta, normals, tangents);
                File.WriteAllBytes(Path.Combine(outputFolder, "basis-bake-positions.bin"), Vectors(MeshData.V(basisBake.vertices)));
                File.WriteAllBytes(Path.Combine(outputFolder, "basis-bake-normals.bin"), Vectors(MeshData.V(basisBake.normals)));
                File.WriteAllBytes(Path.Combine(outputFolder, "basis-bake-tangents.bin"), Tangents(basisBake.tangents));
                var basePositions = basisBake.vertices;
                for (int i = 0; i < basePositions.Length; i++)
                    Check((MeshData.V(basePositions[i]) - target.Positions[i] - result.Delta[i]).Length < 1e-7f, "basis bake displacement " + i);
                Check(basisBake.blendShapeCount == 1 && basisBake.GetBlendShapeFrameCount(0) == 2, "basis bake keeps native frames");
                lines.Add("basis-bake=" + MeshData.Signature(basisBake));
                SaveOperations(outputFolder, "canonical-basis.fsq", allocated[0], operations, new MeshOperation { Kind = "basis", Delta = bakeDelta, DeltaNormals = normals, DeltaTangents = tangents, InputSignature = MeshData.Signature(mesh), OutputSignature = MeshData.Signature(basisBake) }, "canonical");
                File.WriteAllText(Path.Combine(outputFolder, "cross-host-fixtures.txt"), string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
                var shapeBake = MeshData.Clone(mesh);
                allocated.Add(shapeBake);
                shapeBake.AddBlendShapeFrame("FleshSqueeze.CrossHost", 100, MeshData.V(bakeDelta), MeshData.V(normals), MeshData.V(tangents));
                var shapePositions = new Vector3[shapeBake.vertexCount];
                var shapeNormals = new Vector3[shapePositions.Length];
                var shapeTangents = new Vector3[shapePositions.Length];
                shapeBake.GetBlendShapeFrameVertices(1, 0, shapePositions, shapeNormals, shapeTangents);
                File.WriteAllBytes(Path.Combine(outputFolder, "blendshape-bake-positions.bin"), Vectors(MeshData.V(shapePositions)));
                File.WriteAllBytes(Path.Combine(outputFolder, "blendshape-bake-normals.bin"), Vectors(MeshData.V(shapeNormals)));
                File.WriteAllBytes(Path.Combine(outputFolder, "blendshape-bake-tangents.bin"), Vectors(MeshData.V(shapeTangents)));
                int nativeFiltered = 0;
                float maximumNativeLoss = 0;
                for (int i = 0; i < shapePositions.Length; i++)
                {
                    var actual = MeshData.V(shapePositions[i]);
                    float error = (actual - result.Delta[i]).Length;
                    bool nativeZero = actual.X == 0 && actual.Y == 0 && actual.Z == 0 && result.Delta[i].Length <= 1e-5f;
                    Check(error < 1e-7f || nativeZero, "blendshape bake displacement " + i + "; expected=" + Exact(result.Delta[i]) + "; actual=" + Exact(actual) + "; error=" + error.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    if (nativeZero && error != 0)
                    {
                        nativeFiltered++;
                        maximumNativeLoss = Math.Max(maximumNativeLoss, error);
                    }
                }

                lines.Add("native-blendshape-filtered=" + nativeFiltered);
                lines.Add("native-blendshape-maximum-loss=" + maximumNativeLoss.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                lines.Add("native-blendshape-limit=probe-confirmed exact-zero filtering for <=1e-5 displacement; original solver delta retained in binary; remaining components validated within 1e-7; full stored Mesh signatures still compared exactly across hosts");
                Check(MeshData.Signature(mesh) == lines.Find(value => value.StartsWith("subdivision-3=")).Substring("subdivision-3=".Length), "bakes leave input unchanged");
                Check(shapeBake.blendShapeCount == 2 && shapeBake.GetBlendShapeFrameCount(0) == 2, "blendshape bake keeps native frames");
                lines.Add("blendshape-bake=" + MeshData.Signature(shapeBake));
                SaveOperations(outputFolder, "canonical-blendshape.fsq", allocated[0], operations, new MeshOperation { Kind = "blendshape", Name = "FleshSqueeze.CrossHost", Delta = bakeDelta, DeltaNormals = normals, DeltaTangents = tangents, InputSignature = MeshData.Signature(mesh), OutputSignature = MeshData.Signature(shapeBake) }, "canonical");
                AdditionalOperations(outputFolder, lines, false);
                AdditionalOperations(outputFolder, lines, true);
                CutOperations(outputFolder, lines, false);
                CutOperations(outputFolder, lines, true);
                File.WriteAllText(Path.Combine(outputFolder, "cross-host-fixtures.txt"), string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
                ReplaySavedOperations(outputFolder, lines);
                string report = string.Join("\n", lines.ToArray()) + "\n";
                File.WriteAllText(Path.Combine(outputFolder, "cross-host-fixtures.txt"), report, new UTF8Encoding(false));
                return report;
            }
            finally
            {
                foreach (var mesh in allocated)
                    MeshData.Destroy(mesh);
            }
        }

        static Mesh CompactFixture()
        {
            var mesh = Fixture();
            mesh.name = "FleshSqueeze 2D/3D UV two-bone fixture";
            mesh.vertices = new[]
            {
                new Vector3(.13f, -.03f, .02f),
                new Vector3(1.04f, .01f, .14f),
                new Vector3(-.02f, .93f, -.08f),
                new Vector3(1.1f, 1.08f, .27f)
            };
            mesh.normals = new[]
            {
                new Vector3(.6f, 0, .8f),
                new Vector3(0, .8f, .6f),
                new Vector3(.8f, .6f, 0),
                new Vector3(-.6f, 0, .8f)
            };
            mesh.tangents = new[]
            {
                new Vector4(.8f, 0, -.6f, 1),
                new Vector4(1, 0, 0, 1),
                new Vector4(-.6f, .8f, 0, -1),
                new Vector4(.8f, 0, .6f, -1)
            };
            foreach (var normal in mesh.normals)
                Check(Math.Abs(normal.sqrMagnitude - 1) < 1e-6f, "compact authored unit normal");
            mesh.SetUVs(0, new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
            mesh.SetUVs(1, new List<Vector3> { new Vector3(0, 0, .2f), new Vector3(1, 0, .3f), new Vector3(0, 1, .4f), new Vector3(1, 1, .5f) });
            var influences = new BoneInfluence[8];
            for (int i = 0; i < 4; i++)
            {
                influences[i * 2] = new BoneInfluence
                {
                    boneIndex = 1,
                    weight = .75f
                };
                influences[i * 2 + 1] = new BoneInfluence
                {
                    boneIndex = 3,
                    weight = .25f
                };
            }

            UnityMeshApi.WriteBones(mesh, new byte[] { 2, 2, 2, 2 }, influences);
            return mesh;
        }

        static void SaveOperations(string outputFolder, string file, Mesh original, List<MeshOperation> history, MeshOperation bake, string model)
        {
            var state = new DocumentState();
            var target = new TargetRecord
            {
                Mesh = new MeshLocator
                {
                    Owner = "cross-host-fixture",
                    Path = "mesh",
                    Model = model,
                    Signature = MeshData.Signature(original)
                },
                Operations = new List<MeshOperation>(history)
            };
            if (bake != null)
                target.Operations.Add(bake);
            state.Targets.Add(target);
            var encoded = DocumentCodec.Encode(state);
            File.WriteAllBytes(Path.Combine(outputFolder, file), encoded);
            var decoded = DocumentCodec.Decode(encoded);
            if (bake != null)
            {
                var stored = decoded.Targets[0].Operations[history.Count];
                File.WriteAllBytes(Path.Combine(outputFolder, file + ".delta-roundtrip.bin"), Vectors(stored.Delta));
                File.WriteAllText(Path.Combine(outputFolder, file + ".roundtrip.txt"), "delta=" + Hash(Vectors(bake.Delta)) + "/" + Hash(Vectors(stored.Delta)) + "\nnormal=" + Hash(Vectors(bake.DeltaNormals)) + "/" + Hash(Vectors(stored.DeltaNormals)) + "\ntangent=" + Hash(Vectors(bake.DeltaTangents)) + "/" + Hash(Vectors(stored.DeltaTangents)) + "\n", new UTF8Encoding(false));
                Check(Hash(Vectors(bake.Delta)) == Hash(Vectors(stored.Delta)) && Hash(Vectors(bake.DeltaNormals)) == Hash(Vectors(stored.DeltaNormals)) && Hash(Vectors(bake.DeltaTangents)) == Hash(Vectors(stored.DeltaTangents)), "all original bake vector bits survive JSON " + file);
            }
        }

        static Mesh DenseFixture()
        {
            var mesh = Fixture();
            mesh.name = "FleshSqueeze disjoint four-bone endpoints";
            var poses = new Matrix4x4[8];
            for (int i = 0; i < poses.Length; i++) poses[i] = Matrix4x4.identity;
            mesh.bindposes = poses;
            var weights = new BoneInfluence[16];
            for (int v = 0; v < 4; v++)
                for (int j = 0; j < 4; j++)
                    weights[v * 4 + j] = new BoneInfluence { boneIndex = (v % 2 == 0 ? 0 : 4) + j, weight = new[] { .4f, .3f, .2f, .1f }[j] };
            UnityMeshApi.WriteBones(mesh, new byte[] { 4, 4, 4, 4 }, weights);
            return mesh;
        }

        static void AdditionalOperations(string outputFolder, List<string> lines, bool dense)
        {
            string prefix = dense ? "dense" : "compact";
            var original = dense ? DenseFixture() : CompactFixture();
            var candidate = original;
            var history = new List<MeshOperation>();
            try
            {
                lines.Add(prefix + "-basis=" + MeshData.Signature(original));
                for (int level = 1; level <= 3; level++)
                {
                    var surface = MeshData.Surface(candidate);
                    var faces = new int[surface.Triangles.Length / 3];
                    for (int f = 0; f < faces.Length; f++)
                        faces[f] = f;
                    var op = new MeshOperation
                    {
                        Kind = "subdivide",
                        Algorithm = dense ? 3 : level - 1,
                        Faces = faces,
                        WeldGroups = dense || level == 3 ? MeshData.BuildWeld(candidate, surface).Groups : null,
                        InputSignature = MeshData.Signature(candidate)
                    };
                    var next = MeshData.Subdivide(candidate, MeshData.ReplaySubdivision(candidate, op), op.Algorithm >= 3);
                    if (candidate != original)
                        MeshData.Destroy(candidate);
                    candidate = next;
                    op.OutputSignature = MeshData.Signature(candidate);
                    history.Add(op);
                    lines.Add(prefix + "-subdivision-" + level + "=" + op.OutputSignature);
                    File.WriteAllBytes(Path.Combine(outputFolder, prefix + "-" + level + "-positions.bin"), Vectors(MeshData.V(candidate.vertices)));
                    File.WriteAllBytes(Path.Combine(outputFolder, prefix + "-" + level + "-normals.bin"), Vectors(MeshData.V(candidate.normals)));
                    File.WriteAllBytes(Path.Combine(outputFolder, prefix + "-" + level + "-tangents.bin"), Tangents(candidate.tangents));
                    if (dense)
                    {
                        byte[] counts;
                        BoneInfluence[] weights;
                        UnityMeshApi.ReadBones(candidate, out counts, out weights);
                        var dump = new StringBuilder();
                        int offset = 0;
                        for (int v = 0; v < counts.Length; v++)
                        {
                            dump.Append(v).Append(':');
                            for (int j = 0; j < counts[v]; j++)
                            {
                                var w = weights[offset++];
                                dump.Append(' ').Append(w.boneIndex).Append('=').Append(w.weight.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                            }
                            dump.Append('\n');
                        }
                        File.WriteAllText(Path.Combine(outputFolder, "dense-" + level + "-bones.txt"), dump.ToString());
                        Check(Array.Exists(counts, count => count == 8), "full eight-bone distribution survives level " + level);
                    }
                }

                SaveOperations(outputFolder, prefix + "-subdivision.fsq", original, history, null, prefix);
                if (dense)
                    foreach (string kind in new[] { "basis", "blendshape" })
                    {
                        var baked = MeshData.Clone(candidate);
                        try
                        {
                            var delta = new V3[baked.vertexCount];
                            for (int i = 0; i < delta.Length; i++) delta[i] = new V3(0, 0, .005f);
                            var op = new MeshOperation { Kind = kind, Name = "FleshSqueeze.Dense", InputSignature = MeshData.Signature(candidate), Delta = delta, DeltaNormals = new V3[delta.Length], DeltaTangents = new V3[delta.Length] };
                            if (kind == "basis") MeshData.ApplyBasis(baked, delta, op.DeltaNormals, op.DeltaTangents);
                            else baked.AddBlendShapeFrame(op.Name, 100, MeshData.V(delta), new Vector3[delta.Length], new Vector3[delta.Length]);
                            op.OutputSignature = MeshData.Signature(baked);
                            lines.Add("dense-" + kind + "-bake=" + op.OutputSignature);
                            SaveOperations(outputFolder, "dense-" + kind + ".fsq", original, history, op, "dense");
                        }
                        finally { MeshData.Destroy(baked); }
                    }
            }
            finally
            {
                if (candidate != original)
                    MeshData.Destroy(candidate);
                MeshData.Destroy(original);
            }
        }

        static void CutOperations(string outputFolder, List<string> lines, bool dense)
        {
            string prefix = dense ? "dense" : "compact";
            var original = dense ? DenseFixture() : CompactFixture();
            try
            {
                for (int cuts = 1; cuts <= 3; cuts++)
                {
                    var surface = MeshData.Surface(original, adjacency: false, seamAnalysis: false);
                    var groups = MeshData.BuildWeld(original, surface).Groups;
                    surface.SeamGroups = groups;
                    var op = new MeshOperation { Kind = "subdivide", Algorithm = 4, Cuts = cuts, WeldGroups = groups, Faces = new[] { 0 }, InputSignature = MeshData.Signature(original) };
                    var candidate = MeshData.Subdivide(original, Subdivision.BuildCuts(surface, op.Faces, cuts), true);
                    try
                    {
                        op.OutputSignature = MeshData.Signature(candidate);
                        lines.Add(prefix + "-cuts-" + cuts + "=" + op.OutputSignature);
                        SaveOperations(outputFolder, prefix + "-cuts-" + cuts + ".fsq", original, new List<MeshOperation> { op }, null, prefix);
                    }
                    finally { MeshData.Destroy(candidate); }
                }
            }
            finally { MeshData.Destroy(original); }
        }

        static void ReplaySavedOperations(string outputFolder, List<string> lines)
        {
            foreach (var hostFolder in Directory.GetDirectories(Path.GetDirectoryName(outputFolder)))
                foreach (var path in Directory.GetFiles(hostFolder, "*.fsq"))
                {
                    var state = DocumentCodec.Decode(File.ReadAllBytes(path));
                    var target = state.Targets[0];
                    var mesh = target.Mesh.Model == "dense" ? DenseFixture() : target.Mesh.Model == "compact" ? CompactFixture() : Fixture();
                    var gameObject = new GameObject("cross-host saved operation replay");
                    MeshHandle handle = null;
                    try
                    {
                        var filter = gameObject.AddComponent<MeshFilter>();
                        filter.sharedMesh = mesh;
                        var renderer = gameObject.AddComponent<MeshRenderer>();
                        TraceReplay(mesh, target.Operations, path);
                        handle = new MeshHandle(renderer);
                        Check(handle.OriginalSignature == target.Mesh.Signature, "saved original signature " + path);
                        handle.Replay(target.Operations);
                        string expected = target.Operations[target.Operations.Count - 1].OutputSignature;
                        Check(handle.Signature == expected, "saved final signature " + path);
                        lines.Add("strict-replay=" + Path.GetFileName(hostFolder) + "/" + Path.GetFileName(path) + "; operations=" + target.Operations.Count + "; output=" + handle.Signature);
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException("Saved operation replay failed for " + path + ": " + error.Message, error);
                    }
                    finally
                    {
                        if (handle != null)
                            handle.Dispose();
                        MeshData.Destroy(gameObject);
                        MeshData.Destroy(mesh);
                    }
                }
        }

        static void TraceReplay(Mesh original, List<MeshOperation> operations, string path)
        {
            var candidate = MeshData.Clone(original);
            try
            {
                for (int i = 0; i < operations.Count; i++)
                {
                    var op = operations[i];
                    string actual = MeshData.Signature(candidate);
                    Check(actual == op.InputSignature, path + "; operation=" + i + "; input expected=" + op.InputSignature + "; actual=" + actual);
                    if (op.Kind == "subdivide")
                    {
                        var next = MeshData.Subdivide(candidate, MeshData.ReplaySubdivision(candidate, op), op.Algorithm >= 3);
                        MeshData.Destroy(candidate);
                        candidate = next;
                    }
                    else if (op.Kind == "basis")
                        MeshData.ApplyBasis(candidate, op.Delta, op.DeltaNormals, op.DeltaTangents);
                    else
                        candidate.AddBlendShapeFrame(op.Name, 100, MeshData.V(op.Delta), MeshData.V(op.DeltaNormals), MeshData.V(op.DeltaTangents));
                    actual = MeshData.Signature(candidate);
                    Check(actual == op.OutputSignature, path + "; operation=" + i + "; kind=" + op.Kind + "; output expected=" + op.OutputSignature + "; actual=" + actual);
                }
            }
            finally
            {
                MeshData.Destroy(candidate);
            }
        }

        static string Exact(V3 value)
        {
            var format = System.Globalization.CultureInfo.InvariantCulture;
            return value.X.ToString("R", format) + "," + value.Y.ToString("R", format) + "," + value.Z.ToString("R", format);
        }

        static float Float32(float value)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(value), 0);
        }

        static void ProbeNormalization(string outputFolder)
        {
            var values = new[]
            {
                new Vector3(.6f, .8f, 1.4f),
                new Vector3(1.4f, .6f, .8f),
                new Vector3(.2f, 1.4f, .6f),
                new Vector3(.8f, 1, -.6f),
                new Vector3(.2f, .8f, .6f)
            };
            var lines = new List<string>();
            foreach (var value in values)
            {
                float x2 = Float32(value.x * value.x), y2 = Float32(value.y * value.y), z2 = Float32(value.z * value.z);
                float singleSquare = Float32(Float32(x2 + y2) + z2);
                float singleLength = Float32((float)Math.Sqrt(singleSquare));
                float doubleLength = Float32((float)Math.Sqrt((double)value.x * value.x + (double)value.y * value.y + (double)value.z * value.z));
                float mixedLength = Float32((float)Math.Sqrt((double)x2 + y2 + z2));
                var single = new Vector3(Float32(value.x / singleLength), Float32(value.y / singleLength), Float32(value.z / singleLength));
                var doubleSquare = new Vector3(Float32(value.x / doubleLength), Float32(value.y / doubleLength), Float32(value.z / doubleLength));
                var mixed = new Vector3(Float32(value.x / mixedLength), Float32(value.y / mixedLength), Float32(value.z / mixedLength));
                lines.Add("input=" + Exact(MeshData.V(value)) + "; native=" + Exact(MeshData.V(value.normalized)) + "; single=" + Exact(MeshData.V(single)) + "; double=" + Exact(MeshData.V(doubleSquare)) + "; mixed=" + Exact(MeshData.V(mixed)));
            }

            File.WriteAllText(Path.Combine(outputFolder, "normalize-probe.txt"), string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
        }

        static void ProbeNativeBlendShape(string outputFolder)
        {
            var values = new[]
            {
                0f,
                1e-8f,
                1e-7f,
                1e-6f,
                5e-6f,
                9e-6f,
                1e-5f,
                2e-5f,
                1e-4f,
                1e-3f
            };
            var mesh = new Mesh
            {
                name = "native blendshape epsilon probe"
            };
            try
            {
                var positions = new Vector3[values.Length];
                var delta = new Vector3[values.Length];
                for (int i = 0; i < positions.Length; i++)
                {
                    positions[i] = new Vector3(i * .01f, 0, 0);
                    delta[i] = new Vector3(0, 0, values[i]);
                }

                mesh.vertices = positions;
                mesh.AddBlendShapeFrame("epsilon", 100, delta, new Vector3[delta.Length], new Vector3[delta.Length]);
                var stored = new Vector3[delta.Length];
                mesh.GetBlendShapeFrameVertices(0, 0, stored, new Vector3[stored.Length], new Vector3[stored.Length]);
                var report = new StringBuilder();
                for (int i = 0; i < values.Length; i++)
                    report.Append("expected=" + Exact(MeshData.V(delta[i])) + "; actual=" + Exact(MeshData.V(stored[i])) + "\n");
                File.WriteAllText(Path.Combine(outputFolder, "blendshape-epsilon-probe.txt"), report.ToString(), new UTF8Encoding(false));
            }
            finally
            {
                MeshData.Destroy(mesh);
            }
        }

        static byte[] Vectors(V3[] values)
        {
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(values.Length);
                foreach (var value in values)
                {
                    writer.Write(value.X);
                    writer.Write(value.Y);
                    writer.Write(value.Z);
                }

                writer.Flush();
                return output.ToArray();
            }
        }

        static byte[] Tangents(Vector4[] values)
        {
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(values.Length);
                foreach (var value in values)
                {
                    writer.Write(value.x);
                    writer.Write(value.y);
                    writer.Write(value.z);
                    writer.Write(value.w);
                }

                writer.Flush();
                return output.ToArray();
            }
        }

        static string FieldsHash(params float[][] values)
        {
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                foreach (var field in values)
                {
                    writer.Write(field.Length);
                    foreach (float value in field)
                        writer.Write(value);
                }

                writer.Flush();
                return Hash(output.ToArray());
            }
        }

        static string Hash(byte[] values)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(values)).Replace("-", "");
        }
    }
}
