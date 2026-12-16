using System;
using System.Collections.Generic;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.UI
{
    public static class HostChecks
    {
        static void Assert(bool ok, string message)
        {
            if (!ok)
                throw new InvalidOperationException("Host check failed: " + message);
        }

        public static string Run(ComputeShader shader = null)
        {
            WorkChecks();
            var root = new GameObject("FleshSqueeze disposable host checks");
            root.hideFlags = HideFlags.HideAndDontSave;
            root.AddComponent<OwnedHelper>();
            Mesh input = null, subdivided = null;
            MeshHandle handle = null;
            try
            {
                input = new Mesh();
                input.vertices = new[]
                {
                    new Vector3(0, 0, 0),
                    new Vector3(1, 0, 0),
                    new Vector3(0, 1, 0),
                    new Vector3(1, 1, 0)
                };
                input.subMeshCount = 2;
                input.SetTriangles(new[] { 0, 1, 2 }, 0);
                input.SetTriangles(new[] { 2, 1, 3 }, 1);
                input.RecalculateNormals();
                input.tangents = new[]
                {
                    new Vector4(1, 0, 0, 1),
                    new Vector4(1, 0, 0, 1),
                    new Vector4(1, 0, 0, 1),
                    new Vector4(1, 0, 0, 1)
                };
                input.colors = new[]
                {
                    Color.red,
                    Color.green,
                    Color.blue,
                    Color.white
                };
                for (int c = 0; c < UnityMeshApi.UvChannels; c++)
                    input.SetUVs(c, new List<Vector4> { new Vector4(0, 0, c, 1), new Vector4(1, 0, c, 1), new Vector4(0, 1, c, 1), new Vector4(1, 1, c, 1) });
#if KK
                const int boneCount = 4;
#else
                const int boneCount = 5;
#endif
                var bones = new Transform[boneCount];
                var poses = new Matrix4x4[boneCount];
                for (int i = 0; i < bones.Length; i++)
                {
                    var bone = new GameObject("bone" + i).transform;
                    bone.SetParent(root.transform, false);
                    bones[i] = bone;
                    poses[i] = Matrix4x4.identity;
                }

                input.bindposes = poses;
                var per = new byte[]
                {
                    boneCount,
                    boneCount,
                    boneCount,
                    boneCount
                };
                var bw = new BoneInfluence[4 * boneCount];
                for (int i = 0; i < bw.Length; i++)
                    bw[i] = new BoneInfluence
                    {
                        boneIndex = i % boneCount,
                        weight = 1f / boneCount
                    };
                UnityMeshApi.WriteBones(input, per, bw);
                var shape = new Vector3[4];
                for (int i = 0; i < 4; i++)
                    shape[i] = new Vector3(0, 0, .1f);
                input.AddBlendShapeFrame("Native", 20, shape, new Vector3[4], new Vector3[4]);
                for (int i = 0; i < 4; i++)
                    shape[i] = new Vector3(0, 0, .5f);
                input.AddBlendShapeFrame("Native", 100, shape, new Vector3[4], new Vector3[4]);
                var plan = Subdivision.Build(MeshData.Surface(input), new[] { 0 });
                subdivided = MeshData.Subdivide(input, plan);
                Assert(subdivided.vertexCount == 7, "subdivision count");
                Assert(subdivided.subMeshCount == 2 && subdivided.GetTriangles(1).Length == 6, "conforming boundary / material slots");
                Assert(subdivided.blendShapeCount == 1 && subdivided.GetBlendShapeFrameCount(0) == 2, "native blendshape frames");
                Assert(subdivided.bindposes.Length == boneCount && subdivided.colors.Length == 7 && subdivided.tangents.Length == 7, "bindposes/colors/tangents preserved");
                var framePositions = new Vector3[7];
                subdivided.GetBlendShapeFrameVertices(0, 1, framePositions, new Vector3[7], new Vector3[7]);
                Assert(Math.Abs(framePositions[6].z - .5f) < 1e-7 && subdivided.GetBlendShapeFrameWeight(0, 0) == 20, "subdivided native frame values and weights");
                for (int c = 0; c < UnityMeshApi.UvChannels; c++)
                {
                    var uv = new List<Vector4>();
                    subdivided.GetUVs(c, uv);
                    Assert(uv.Count == 7 && uv[6].z == c, "UV channel " + c);
                }

                byte[] counts;
                BoneInfluence[] influences;
                UnityMeshApi.ReadBones(subdivided, out counts, out influences);
                {
                    Assert(counts.Length == 7 && counts[6] == boneCount, "all bone influences preserved");
                }

#if KK
                VerifyKkBoundaries(input, root.transform);
                VerifyKkProjection(shader);
#endif
                var smr = root.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = input;
                smr.bones = bones;
                smr.rootBone = bones[0];
                smr.enabled = false;
#if !KK
                smr.updateWhenOffscreen = true;
#endif
                smr.quality = SkinQuality.Bone4;
                smr.SetBlendShapeWeight(0, 20);
                VerifySubdivisionReplay(smr);
                handle = new MeshHandle(smr);
                handle.Target = true;
                handle.Capture();
                Assert(Math.Abs(handle.Input.Positions[0].Z - .1f) < 1e-5, "hidden sampler native morph");
                var original = handle.Input.Positions[0];
                var delta = new V3[4];
                for (int i = 0; i < 4; i++)
                    delta[i] = new V3(0, 0, .02f);
                for (int i = 0; i < 120; i++)
                {
                    handle.Capture();
                    Assert((handle.Input.Positions[0] - original).Length < 1e-5, "no feedback drift " + i);
                    handle.Apply(delta);
                }

                handle.Apply(new V3[4]);
                Assert((MeshData.V(handle.Output.vertices[0]) - handle.Rest.Positions[0]).Length < 1e-7, "zero delta restores basis");
                root.transform.localScale = new Vector3(2, .75f, 1.5f);
                root.transform.rotation = Quaternion.Euler(0, 0, 40);
                foreach (var bone in bones)
                    bone.localRotation = Quaternion.Euler(30, 0, 0);
                handle.Capture();
                Assert((handle.Input.Positions[0] - MeshData.V(Quaternion.Euler(30, 0, 0) * new Vector3(0, 0, .1f))).Length < 2e-6, "sampler nonuniform transform");
                Assert((handle.Input.Normals[0] - MeshData.V(Quaternion.Euler(30, 0, 0) * Vector3.forward)).Length < 2e-5, "nonuniform transform normal");
                var wanted = handle.Input.Positions[0] + delta[0];
                handle.Apply(delta);
                using (var verification = new MeshHandle(smr))
                {
                    verification.Capture();
                    Assert((verification.Input.Positions[0] - wanted).Length < 2e-6, "posed native output matches inverse skin displacement");
                }

                Assert(Math.Abs(smr.GetBlendShapeWeight(0) - 20) < 1e-6, "native morph weight survives swaps");
                foreach (var quality in new[]
                {
                    SkinQuality.Bone1,
                    SkinQuality.Bone2,
                    SkinQuality.Bone4,
                    SkinQuality.Auto
                }

                )
                {
                    smr.quality = quality;
                    for (int i = 0; i < bones.Length; i++)
                        bones[i].localRotation = Quaternion.Euler(5 + i * 9, i * 4, i * 3);
                    handle.Capture();
                    var expected = handle.Input.Positions[0] + delta[0];
                    handle.Apply(delta);
                    using (var verification = new MeshHandle(smr))
                    {
                        verification.Capture();
                        Assert((verification.Input.Positions[0] - expected).Length < 2e-6, "different bone transforms and quality " + quality);
                    }

                    if (shader != null)
                    {
                        root.transform.localScale = new Vector3(-2, .75f, 1.5f);
                        handle.Capture();
                        var varied = new[]
                        {
                            new V3(0, 0, .02f),
                            new V3(.005f, 0, .01f),
                            new V3(0, -.003f, -.01f),
                            V3.Zero
                        };
                        handle.Apply(varied);
                        var cpuPositions = handle.Output.vertices;
                        var cpuNormals = handle.Output.normals;
                        var cpuTangents = handle.Output.tangents;
                        handle.Capture(false);
                        handle.ApplyGpu(varied, shader);
                        var gpuPositions = handle.Output.vertices;
                        var gpuNormals = handle.Output.normals;
                        var gpuTangents = handle.Output.tangents;
                        for (int v = 0; v < 4; v++)
                        {
                            Assert((cpuPositions[v] - gpuPositions[v]).magnitude < 2e-6, "GPU inverse skin " + quality);
                            Assert((cpuNormals[v] - gpuNormals[v]).magnitude < 2e-5, "GPU normal " + quality);
                            Assert((cpuTangents[v] - gpuTangents[v]).magnitude < 2e-5, "GPU tangent " + quality);
                        }

                        root.transform.localScale = new Vector3(2, .75f, 1.5f);
                    }
                }

                var staticObject = new GameObject("static shape check");
                staticObject.transform.SetParent(root.transform, false);
                staticObject.AddComponent<MeshFilter>().sharedMesh = input;
                var staticRenderer = staticObject.AddComponent<MeshRenderer>();
                staticRenderer.enabled = false;
                using (var staticHandle = new MeshHandle(staticRenderer))
                {
                    staticHandle.Target = true;
                    var candidate = MeshData.Clone(input);
                    candidate.AddBlendShapeFrame("FleshSqueeze.Test", 100, shape, new Vector3[4], new Vector3[4]);
                    staticHandle.Commit(candidate, new Dictionary<string, float> { { "FleshSqueeze.Test", 25 } });
                    staticHandle.Capture();
                    staticHandle.Apply(new V3[4]);
                    Assert(Math.Abs(staticHandle.Output.vertices[0].z - .125f) < 1e-6, "static baked shape visible at configured weight");
                    if (shader != null)
                    {
                        staticHandle.Capture(false);
                        staticHandle.ApplyGpu(new V3[4], shader);
                        Assert(Math.Abs(staticHandle.Output.vertices[0].z - .125f) < 1e-6, "GPU static baked shape");
                    }

                    staticHandle.SetBakeWeight("FleshSqueeze.Test", 0);
                    staticHandle.Capture();
                    staticHandle.Apply(new V3[4]);
                    Assert(Math.Abs(staticHandle.Output.vertices[0].z) < 1e-7, "static shape zero weight");
                }

                handle.Dispose();
                handle = null;
                Assert(smr.sharedMesh == input, "disposing restores original renderer mesh");
                Assert(input.vertexCount == 4 && input.blendShapeCount == 1 && Math.Abs(input.vertices[0].z) < 1e-7, "original mesh remains unmodified");
                return "宿主自检通过：局部细分、" + UnityMeshApi.UvChannels + " UV、" + boneCount + " 骨骼权重、多帧形态键、隐藏采样、120 次无反馈、零增量、静态形态键、销毁恢复原网格。" + (shader != null ? " GPU 正负非均匀缩放、1/2/4/Auto 蒙皮及法线切线通过。" : "") + (UnityMeshApi.UvChannels == 4 ? " 完整5/6/8骨、四骨显示、连续三级细分、克隆/提交/回滚和蒙皮质量自检通过。" : "") + "游戏角色兼容与性能仍需另测。";
            }
            finally
            {
                if (handle != null)
                    handle.Dispose();
                if (input != null)
                    MeshData.Destroy(input);
                if (subdivided != null)
                    MeshData.Destroy(subdivided);
                MeshData.Destroy(root);
            }
        }

        static void WorkChecks()
        {
            var rows = new int[4096];
            Work.For(0, rows.Length, new WorkOptions { MaxDegreeOfParallelism = 4 }, index => rows[index]++);
            foreach (int count in rows)
                Assert(count == 1, "parallel rows execute exactly once");
            int hostThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            var job = Work.Start(() => System.Threading.Thread.CurrentThread.ManagedThreadId);
            Assert(job.GetResult() != hostThread && job.IsCompleted, "managed job completes off Unity thread");
            bool failed = false;
            try
            {
                Work.For(0, 128, new WorkOptions { MaxDegreeOfParallelism = 4 }, index =>
                {
                    if (index == 64)
                        throw new InvalidOperationException("worker probe");
                });
            }
            catch (Exception)
            {
                failed = true;
            }

            Assert(failed, "parallel failure reaches caller without escaping worker");
            using (var cancellation = new WorkCancellationSource())
            {
                cancellation.Cancel();
                int executed = 0;
                var cancelled = Work.Start(() => ++executed, cancellation.Token);
                failed = false;
                try
                {
                    cancelled.GetResult();
                }
                catch (Exception)
                {
                    failed = true;
                }

                Assert(failed && executed == 0, "cancelled job cannot publish result");
            }
        }
        static void VerifySubdivisionReplay(SkinnedMeshRenderer renderer)
        {
            var input = renderer.sharedMesh;
            var op = new MeshOperation
            {
                Kind = "subdivide", Algorithm = 4, Cuts = 3,
                Faces = new[] { 0 }, WeldGroups = new[] { 0, 1, 2, 3 },
                InputSignature = MeshData.Signature(input),
                InputParts = MeshData.PrepareParts(input).GetResult()
            };
            var output = MeshData.Subdivide(input, MeshData.ReplaySubdivision(input, op), true);
            var loaded = MeshData.Clone(input);
            try
            {
                op.OutputSignature = MeshData.Signature(output);
                op.OutputParts = MeshData.PrepareParts(output).GetResult();
                var poses = loaded.bindposes;
                poses[0].m03 += .001f;
                loaded.bindposes = poses;
                renderer.sharedMesh = loaded;
                using (var h = new MeshHandle(renderer))
                {
                    Assert(h.OriginalSignature != op.InputSignature, "fixture changes skin signature");
                    h.Replay(new[] { op });
                    Assert(h.Signature == op.OutputSignature && h.Basis.vertexCount == output.vertexCount,
                        "skin-only change retains paint field key");
                    Assert(h.Basis.bindposes[0].m03 == poses[0].m03, "replay keeps current bind poses");
                    var basis = h.Basis;
                    var saved = op.InputParts;
                    op.InputParts = null;
                    ExpectReplayFailure(h, basis, op);
                    op.InputParts = saved;
                    ExpectReplayFailure(h, basis, op, new MeshOperation { Kind = "basis" });
                    ExpectReplayFailure(h, basis, op, op);
                    var uv = loaded.uv;
                    uv[0].x += .1f;
                    loaded.uv = uv;
                    ExpectReplayFailure(h, basis, op);
                    var fullUv = new List<Vector4>();
                    input.GetUVs(0, fullUv);
                    loaded.SetUVs(0, fullUv);
                    var vertices = loaded.vertices;
                    vertices[0].x += .01f;
                    loaded.vertices = vertices;
                    bool rejected = false;
                    try { h.Replay(new[] { op }); }
                    catch (InvalidOperationException ex) { rejected = ex.Message.Contains("历史输入不匹配"); }
                    Assert(rejected && h.Basis == basis, "geometry change cannot replace last valid mesh");
                    loaded.vertices = input.vertices;
                    loaded.bindposes = input.bindposes;
                    h.Replay(new[] { op });
                    Assert(h.Signature == op.OutputSignature, "replay rechecks candidate despite stale handle signature");
                }
            }
            finally
            {
                renderer.sharedMesh = input;
                MeshData.Destroy(loaded);
                MeshData.Destroy(output);
            }
        }

        static void ExpectReplayFailure(MeshHandle h, Mesh basis, params MeshOperation[] history)
        {
            bool rejected = false;
            try { h.Replay(history); }
            catch (InvalidOperationException ex) { rejected = ex.Message.Contains("历史输入不匹配"); }
            Assert(rejected && h.Basis == basis, "reject unsafe replay and retain prior basis");
        }

#if KK
        static void VerifyKkProjection(ComputeShader shader)
        {
            var mesh = new Mesh();
            var root = new GameObject("KK complete bone projection checks");
            Mesh candidate = null, clone = null;
            MeshHandle handle = null;
            try
            {
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                mesh.triangles = new[] { 0, 1, 2 };
                mesh.RecalculateNormals();
                mesh.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
                var poses = new Matrix4x4[8];
                var bones = new Transform[8];
                for (int i = 0; i < 8; i++)
                {
                    poses[i] = Matrix4x4.identity;
                    bones[i] = new GameObject("projection bone " + i).transform;
                    bones[i].SetParent(root.transform, false);
                    bones[i].localPosition = new Vector3(.003f * i, -.002f * i, .001f * i);
                    bones[i].localRotation = Quaternion.Euler(i * 3, i * 2, i);
                }
                mesh.bindposes = poses;
                foreach (byte count in new byte[] { 5, 6, 8 })
                {
                    var full = new BoneInfluence[count * 3];
                    for (int v = 0; v < 3; v++)
                        for (int j = 0; j < count; j++)
                            full[v * count + j] = new BoneInfluence { boneIndex = count - 1 - j, weight = (j + 1f) / (count * (count + 1) / 2) };
                    UnityMeshApi.WriteBones(mesh, new byte[] { count, count, count }, full);
                    byte[] logicalCounts, runtimeCounts;
                    BoneInfluence[] logical, runtime;
                    UnityMeshApi.ReadBones(mesh, out logicalCounts, out logical);
                    UnityMeshApi.ReadRuntimeBones(mesh, out runtimeCounts, out runtime);
                    Assert(logicalCounts[0] == count && logical.Length == full.Length && runtimeCounts[0] == 4, "logical/runtime counts " + count);
                    for (int i = 0; i < full.Length; i++)
                        Assert(logical[i].boneIndex == full[i].boneIndex && logical[i].weight == full[i].weight, "unmodified full influence " + i);
                    float sum = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        Assert(runtime[i].boneIndex == i, "strongest four from unordered input " + count);
                        sum += runtime[i].weight;
                    }
                    Assert(Math.Abs(sum - 1) < 1e-6f && UnityMeshApi.BoneNotice(mesh).Length > 0, "native normalization and explicit notice " + count);
                    logical[0].weight = 0;
                    logicalCounts[0] = 0;
                    UnityMeshApi.ReadBones(mesh, out logicalCounts, out logical);
                    Assert(logicalCounts[0] == count && logical[0].weight == full[0].weight, "reader cannot mutate authoritative arrays");
                }
                clone = MeshData.Clone(mesh);
                Assert(MeshData.Signature(clone) == MeshData.Signature(mesh) && UnityMeshApi.LogicalBoneBytes(clone) > 0, "clone retains logical signature/data");
                UnityMeshApi.ReleaseBones(clone);
                Assert(UnityMeshApi.LogicalBoneBytes(clone) == 0 && UnityMeshApi.LogicalBoneBytes(mesh) > 0, "clone record ownership release isolated");
                MeshData.Destroy(clone);
                clone = null;
                string signature = MeshData.Signature(mesh);
                bool rejected = false;
                try { UnityMeshApi.WriteBones(mesh, new byte[] { 8, 8, 8 }, new BoneInfluence[1]); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected && MeshData.Signature(mesh) == signature, "invalid candidate preserves native and logical weights");

                // Begin with legal native endpoints, then require eight at midpoints.
                var baseWeights = new BoneInfluence[12];
                for (int v = 0; v < 3; v++)
                    for (int j = 0; j < 4; j++)
                        baseWeights[v * 4 + j] = new BoneInfluence { boneIndex = (v == 1 ? 4 : 0) + j, weight = new[] { .4f, .3f, .2f, .1f }[j] };
                UnityMeshApi.WriteBones(mesh, new byte[] { 4, 4, 4 }, baseWeights);
                Assert(UnityMeshApi.LogicalBoneBytes(mesh) == 0, "native four-bone write releases prior logical record");
                candidate = MeshData.Clone(mesh);
                for (int level = 0; level < 3; level++)
                {
                    var surface = MeshData.Surface(candidate);
                    var faces = new int[surface.Triangles.Length / 3];
                    for (int i = 0; i < faces.Length; i++) faces[i] = i;
                    var plan = Subdivision.Build(surface, faces);
                    byte[] counts;
                    BoneInfluence[] weights;
                    UnityMeshApi.ReadBones(candidate, out counts, out weights);
                    var parent = new Dictionary<int, float>[counts.Length];
                    int offset = 0;
                    for (int i = 0; i < parent.Length; i++)
                    {
                        parent[i] = new Dictionary<int, float>();
                        for (int j = 0; j < counts[i]; j++)
                        {
                            var w = weights[offset++];
                            parent[i][w.boneIndex] = w.weight;
                        }
                    }
                    var next = MeshData.Subdivide(candidate, plan, true);
                    MeshData.Destroy(candidate);
                    candidate = next;
                    UnityMeshApi.ReadBones(candidate, out counts, out weights);
                    offset = 0;
                    bool eight = false;
                    for (int i = 0; i < counts.Length; i++)
                    {
                        eight |= counts[i] == 8;
                        var expected = new Dictionary<int, float>();
                        foreach (int p in new[] { plan.ParentA[i], plan.ParentB[i] })
                            foreach (var w in parent[p])
                            {
                                float prior;
                                expected.TryGetValue(w.Key, out prior);
                                expected[w.Key] = prior + w.Value * .5f;
                            }
                        Assert(counts[i] == expected.Count, "no accumulated truncation at subdivision level " + level);
                        for (int j = 0; j < counts[i]; j++)
                        {
                            var w = weights[offset++];
                            Assert(expected[w.boneIndex] == w.weight, "full midpoint distribution retained " + level);
                        }
                    }
                    Assert(eight, "eight-bone midpoints supported " + level);
                }
                var smr = root.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = bones;
                smr.rootBone = bones[0];
                smr.enabled = false;
                handle = new MeshHandle(smr) { Target = true };
                handle.Commit(MeshData.Clone(candidate), new Dictionary<string, float>());
                Assert(handle.Signature == MeshData.Signature(candidate), "commit retains full logical mesh");
                var delta = new V3[candidate.vertexCount];
                for (int i = 0; i < delta.Length; i++) delta[i] = new V3(0, 0, .003f);
                foreach (var quality in new[] { SkinQuality.Bone1, SkinQuality.Bone2, SkinQuality.Bone4, SkinQuality.Auto })
                {
                    smr.quality = quality;
                    handle.Capture();
                    var expected = (V3[])handle.Input.Positions.Clone();
                    string diagnostic = handle.MeasureBoneApproximation();
                    byte[] fullCounts;
                    BoneInfluence[] fullWeights;
                    UnityMeshApi.ReadBones(handle.Basis, out fullCounts, out fullWeights);
                    double maximum = 0;
                    int cursor = 0;
                    for (int i = 0; i < fullCounts.Length; i++)
                    {
                        var fullPosition = Vector3.zero;
                        float sum = 0;
                        for (int j = 0; j < fullCounts[i]; j++)
                        {
                            var w = fullWeights[cursor++];
                            fullPosition += bones[w.boneIndex].localToWorldMatrix.MultiplyPoint3x4(candidate.vertices[i]) * w.weight;
                            sum += w.weight;
                        }
                        fullPosition /= sum;
                        maximum = Math.Max(maximum, (fullPosition - MeshData.V(expected[i])).magnitude);
                    }
                    Assert(diagnostic != null && Math.Abs(maximum - handle.BoneApproximationMaximum) < 3e-6, "on-demand current pose approximation error includes bone translation " + quality);
                    handle.Apply(delta);
                    using (var verification = new MeshHandle(smr))
                    {
                        verification.Capture();
                        for (int i = 0; i < delta.Length; i++)
                            Assert((verification.Input.Positions[i] - expected[i] - delta[i]).Length < 3e-6f, "four-slot display and inverse skin agree " + quality);
                    }
                    if (shader != null)
                    {
                        var cpu = handle.Output.vertices;
                        handle.Capture(false);
                        handle.ApplyGpu(delta, shader);
                        var gpu = handle.Output.vertices;
                        for (int i = 0; i < cpu.Length; i++)
                            Assert((cpu[i] - gpu[i]).magnitude < 3e-6f, "projected weights CPU/GPU agreement " + quality);
                    }
                }
                Assert(UnityMeshApi.LogicalBoneBytes(handle.Output) > 0, "output copy retains full logical data");
                Debug.Log("PASS KK logical 5/6/8 bones, strongest-four normalized display, three levels without cumulative truncation, clone/commit/release/rollback and native inverse skin qualities");
            }
            finally
            {
                if (handle != null) handle.Dispose();
                MeshData.Destroy(candidate);
                MeshData.Destroy(clone);
                MeshData.Destroy(mesh);
                MeshData.Destroy(root);
            }
        }

        static void VerifyKkBoundaries(Mesh input, Transform root)
        {
            bool rejected = false;
            try
            {
                UnityMeshApi.EnsureCapacity(65536);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }
            Assert(rejected, "KK oversized candidate rejected before Unity upload");
            string before = MeshData.Signature(input);
            rejected = false;
            try
            {
                UnityMeshApi.WriteBones(input, new byte[] { 5, 0, 0, 0 }, new BoneInfluence[5]);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }
            Assert(rejected && MeshData.Signature(input) == before, "KK invalid zero-sum bones preserve original mesh");
            var unsupported = new List<Vector4> { Vector4.one };
            UnityMeshApi.GetUVs(input, 7, unsupported);
            Assert(unsupported.Count == 0, "unsupported UV reads are canonical empty channels");
            var sliderObject = new GameObject("KK notification check", typeof(RectTransform));
            sliderObject.transform.SetParent(root, false);
            var slider = sliderObject.AddComponent<UnityEngine.UI.Slider>();
            int sliderEvents = 0;
            slider.onValueChanged.AddListener(_ => sliderEvents++);
            var sliderListeners = slider.onValueChanged;
            slider.SetValueWithoutNotify(.4f);
            Assert(sliderEvents == 0 && Math.Abs(slider.value - .4f) < 1e-7f && slider.onValueChanged == sliderListeners, "KK slider silent value keeps listeners");
            slider.value = .6f;
            Assert(sliderEvents == 1, "KK slider normal edits still notify");
            var inputObject = new GameObject("KK text notification check", typeof(RectTransform));
            inputObject.transform.SetParent(root, false);
            var field = inputObject.AddComponent<UnityEngine.UI.InputField>();
            int inputEvents = 0;
            field.onValueChanged.AddListener(_ => inputEvents++);
            var inputListeners = field.onValueChanged;
            field.SetTextWithoutNotify("sample");
            Assert(inputEvents == 0 && field.text == "sample" && field.onValueChanged == inputListeners, "KK input silent text keeps listeners");
            field.text = "changed";
            Assert(inputEvents == 1, "KK input normal edits still notify");
        }
#endif
    }
}
