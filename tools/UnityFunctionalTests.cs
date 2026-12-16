using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityFunctionalTests
{
    static Mesh Grid(int size, float radius, float z)
    {
        var p = new Vector3[(size + 1) * (size + 1)];
        var f = new List<int>();
        for (int y = 0; y <= size; y++)
            for (int x = 0; x <= size; x++)
            {
                int i = y * (size + 1) + x;
                p[i] = new Vector3((x * 2f / size - 1) * radius, (y * 2f / size - 1) * radius, z);
                if (x < size && y < size)
                    f.AddRange(new[] { i, i + 1, i + size + 2, i, i + size + 2, i + size + 1 });
            }

        var m = new Mesh
        {
            vertices = p,
            triangles = f.ToArray(),
            bindposes = new[]
            {
                Matrix4x4.identity
            }
        };
        m.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, p.Length).ToArray();
        m.RecalculateNormals();
        return m;
    }

    static Vector3[] Visible(SkinnedMeshRenderer renderer)
    {
        var mesh = new Mesh();
        try
        {
            renderer.BakeMesh(mesh);
            var matrix = renderer.transform.localToWorldMatrix;
            return mesh.vertices.Select(matrix.MultiplyPoint3x4).ToArray();
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    static float Error(Vector3[] a, Vector3[] b)
    {
        return a.Select((p, i) => (p - b[i]).magnitude).Max();
    }

    public static void Run(Action<bool, string> check)
    {
        AuthorDefaults(check, false);
        AuthorDefaults(check, true);
        CorrectiveTarget(check, false);
        CorrectiveTarget(check, true);
        SkinnedBake(check, false, true, .75f);
        SkinnedBake(check, true, true, .75f);
        foreach (bool follow in new[]
        {
            false,
            true
        }

        )
            foreach (bool blend in new[]
            {
                false,
                true
            }

            )
                SkinnedBake(check, blend, follow);
        EmptyBake(check);
        ReferenceFrames(check);
        StaticMotion(check, false, false);
        StaticMotion(check, true, false);
        StaticMotion(check, true, true);
        ShadingFrames(check, false);
        ShadingFrames(check, true);
        foreach (bool gpu in new[]
        {
            false,
            true
        }

        )
            foreach (bool blend in new[]
            {
                false,
                true
            }

            )
                ProjectionBake(check, blend, gpu);
    }

    static void AuthorDefaults(Action<bool, string> check, bool gpu)
    {
        var root = new GameObject("New binding defaults fixture");
        var bodyMesh = Grid(8, .08f, 0);
        var sourceMesh = Grid(4, .04f, .004f);
        var engine = new Engine
        {
            GpuEnabled = gpu,
            GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute")
        };
        try
        {
            var bone = new GameObject("bone").transform;
            bone.SetParent(root.transform);
            var renderers = new SkinnedMeshRenderer[2];
            for (int i = 0; i < renderers.Length; i++)
            {
                var child = new GameObject(i == 0 ? "body" : "ct_source");
                child.transform.SetParent(root.transform);
                renderers[i] = child.AddComponent<SkinnedMeshRenderer>();
                renderers[i].sharedMesh = i == 0 ? bodyMesh : sourceMesh;
                renderers[i].bones = new[]
                {
                    bone
                };
                renderers[i].rootBone = bone;
            }

            while (engine.Catalog.Busy)
                engine.Catalog.Tick();
            var binding = engine.Add(engine.Catalog.Entries.Single(x => x.Renderer == renderers[0]), engine.Catalog.Entries.Single(x => x.Renderer == renderers[1]));
            var p = binding.Parameters;
            check(binding.Follow.Enabled && p.Polynomial && p.Exponent == 12 && p.Smoothing == .5f && p.Iterations == 6, "new binding enables source/body follow and requested author defaults");
            binding.IgnoreVisibility = true;
            engine.Frame();
            check(engine.LastError == null && engine.BodySolves == 1 && engine.GpuBodySolves == (gpu ? 1 : 0) && engine.Follow.Solves == 1, "new binding defaults solve on requested backend with source follow");
            check(Error(sourceMesh.vertices, renderers[1].sharedMesh.vertices) > 1e-6f, "default enabled follow produces actual source displacement");
            var frozenBody = renderers[0].sharedMesh.vertices;
            var frozenSource = renderers[1].sharedMesh.vertices;
            bone.localRotation = Quaternion.Euler(30, 15, -10);
            engine.Frame();
            check(engine.BodySolves == 0 && engine.Follow.Solves == 0 && Error(frozenBody, renderers[0].sharedMesh.vertices) == 0 && Error(frozenSource, renderers[1].sharedMesh.vertices) == 0, "default static mode does not re-solve body or source when bone moves");
            p.Exponent = 24;
            engine.Frame();
            check(engine.LastError == null && engine.BodySolves == 1 && engine.Follow.Solves == 1 && p.Exponent == 24, "exponent 24 refreshes static body and source once");
            engine.Frame();
            check(engine.BodySolves == 0 && engine.Follow.Solves == 0, "extended exponent static refresh settles");
            bone.localRotation = Quaternion.identity;
            var history = new History();
            var editor = new MeshEditor(engine, history);
            foreach (bool blend in new[]
            {
                false,
                true
            }

            )
            {
                binding = engine.State.Bindings.Single();
                var target = engine.State.Targets.Single();
                target.CorrectiveSmoothing = .75f;
                binding.Parameters.Exponent = blend ? 24 : 12;
                engine.Static.Refresh(target.Id);
                engine.Frame();
                var bodyBefore = Visible(renderers[0]);
                var sourceBefore = Visible(renderers[1]);
                editor.Bake(target, binding, true, blend, "DefaultBake");
                engine.Frame();
                check(engine.LastError == null && engine.State.SourceBakes.Count == 1 && Error(bodyBefore, Visible(renderers[0])) < 5e-6f && Error(sourceBefore, Visible(renderers[1])) < 5e-6f, "requested defaults and exponent 24 support paired reference bake: shape=" + blend + " gpu=" + gpu);
                history.Undo();
                engine.Frame();
                check(engine.State.Bindings.Single().Follow.Enabled && engine.State.SourceBakes.Count == 0 && Error(bodyBefore, Visible(renderers[0])) < 5e-6f && Error(sourceBefore, Visible(renderers[1])) < 5e-6f, "default paired bake undo restores both editable outputs");
            }
        }
        finally
        {
            engine.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(bodyMesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    static void ProjectionBake(Action<bool, string> check, bool blend, bool gpu)
    {
        var root = new GameObject("Projection pressure bake fixture");
        var bodyMesh = Grid(8, .08f, 0);
        var a = new Vector3(-.04f, -.04f, .004f);
        var c = new Vector3(-.04f, .04f, .004f);
        var d = new Vector3(.04f, -.04f, .004f);
        var sourceMesh = new Mesh
        {
            vertices = new[]
            {
                a,
                d,
                c,
                a,
                d,
                c
            },
            triangles = new[]
            {
                0,
                1,
                2,
                3,
                4,
                5
            },
            bindposes = new[]
            {
                Matrix4x4.identity
            },
            boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 6).ToArray()
        };
        sourceMesh.RecalculateNormals();
        var e = new Engine
        {
            GpuEnabled = gpu,
            GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute")
        };
        var history = new History();
        var editor = new MeshEditor(e, history);
        try
        {
            var bone = new GameObject("shared bone").transform;
            bone.SetParent(root.transform);
            var bodyObject = new GameObject("body");
            bodyObject.transform.SetParent(root.transform);
            var body = bodyObject.AddComponent<SkinnedMeshRenderer>();
            body.sharedMesh = bodyMesh;
            body.bones = new[]
            {
                bone
            };
            body.rootBone = bone;
            var sourceObject = new GameObject("ct_source");
            sourceObject.transform.SetParent(root.transform);
            var source = sourceObject.AddComponent<SkinnedMeshRenderer>();
            source.sharedMesh = sourceMesh;
            source.bones = new[]
            {
                bone
            };
            source.rootBone = bone;
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var binding = e.Add(e.Catalog.Entries.Single(x => x.Renderer == body), e.Catalog.Entries.Single(x => x.Renderer == source));
            var target = e.State.Targets.Single();
            check(target.Static && binding.Parameters.PressureProjection, "new author binding defaults to static and projection pressure");
            binding.Follow.Enabled = false;
            binding.IgnoreVisibility = true;
            var p = binding.Parameters;
            p.Pressure = true;
            p.Depth = .003f;
            p.Transition = .009f;
            p.Width = .018f;
            p.Projection = .02f;
            p.Smoothing = 0;
            p.Iterations = 0;
            var field = e.State.Fields.Single(f => f.Id == binding.PressureId);
            field.Values = new[]
            {
                1f,
                0,
                0,
                .25f,
                .000000001f,
                1f
            };
            int point = Array.FindIndex(bodyMesh.vertices, v => (v - new Vector3(.04f, -.04f, 0)).magnitude < 1e-6f);
            e.Frame();
            check(e.LastError == null && e.BodySolves == 1 && e.GpuBodySolves == (gpu ? 1 : 0), "static projection fixture uses requested backend: gpu=" + gpu);
            check(Math.Abs(Visible(body)[point].z + p.Depth) < 2e-7f, "zero tail no longer shadows positive coat in native output");
            e.Frame();
            check(e.BodySolves == 0, "projection static cache settles after first solve");
            p.PressureProjection = false;
            e.Frame();
            check(e.BodySolves == 1 && Math.Abs(Visible(body)[point].z) < 2e-7f, "switch to legacy pressure invalidates static result and reproduces excluded point");
            p.PressureProjection = true;
            e.Frame();
            var before = Visible(body);
            check(e.BodySolves == 1 && Math.Abs(before[point].z + p.Depth) < 2e-7f, "switch back restores cropped static result once");
            check(source.sharedMesh == sourceMesh && sourceMesh.vertexCount == 6 && field.Values.SequenceEqual(new[] { 1f, 0, 0, .25f, .000000001f, 1f }), "virtual pressure crop leaves source topology and stored gray weights intact");
            editor.Bake(target, binding, true, blend, "ProjectionBake");
            e.Frame();
            var op = e.State.Targets.Single().Operations.Single();
            check(e.LastError == null && !e.State.Bindings.Single().Enabled && Error(before, Visible(body)) < 5e-6f, "projection reference bake preserves native output: shape=" + blend + " gpu=" + gpu);
            check(op.Bake.Parameters.Single().PressureProjection && op.Bake.Error <= op.Bake.Tolerance, "bake evidence retains pressure projection semantics and error bound");
            history.Undo();
            e.Frame();
            check(e.State.Targets.Single().Operations.Count == 0 && e.State.Bindings.Single().Enabled && Error(before, Visible(body)) < 5e-6f, "projection bake undo restores live static result");
            history.Redo();
            e.Frame();
            check(Error(before, Visible(body)) < 5e-6f, "projection bake redo restores baked native result");
            e.State = DocumentCodec.Clone(e.State);
            e.Release();
            UnityRebuildTests.Ready(e);
            check(e.LastError == null && e.State.Bindings.Single().Parameters.PressureProjection && Error(before, Visible(body)) < 5e-6f, "projection mode and both bake outputs survive save and native replay");
        }
        finally
        {
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(bodyMesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    static void CorrectiveTarget(Action<bool, string> check, bool gpu)
    {
        var root = new GameObject("Corrective target fixture");
        var bodyMesh = Grid(16, .1f, 0);
        var sourceMesh = Grid(6, .04f, .003f);
        var e = new Engine { GpuEnabled = gpu, GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute") };
        var history = new History();
        var editor = new MeshEditor(e, history);
        try
        {
            var bone = new GameObject("bone").transform;
            bone.SetParent(root.transform);
            var renderers = new SkinnedMeshRenderer[3];
            for (int i = 0; i < renderers.Length; i++)
            {
                var child = new GameObject(i == 0 ? "body" : "ct_source" + i);
                child.transform.SetParent(root.transform);
                renderers[i] = child.AddComponent<SkinnedMeshRenderer>();
                renderers[i].sharedMesh = i == 0 ? bodyMesh : sourceMesh;
                renderers[i].bones = new[] { bone };
                renderers[i].rootBone = bone;
            }
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            for (int i = 1; i < renderers.Length; i++)
            {
                var binding = e.Add(e.Catalog.Entries.Single(x => x.Renderer == renderers[0]), e.Catalog.Entries.Single(x => x.Renderer == renderers[i]));
                binding.IgnoreVisibility = true;
                binding.Parameters.Depth = i * .002f;
                binding.Parameters.Transition = .02f;
                binding.Parameters.Width = .03f;
                binding.Parameters.Projection = .04f;
                binding.Parameters.Smoothing = 0;
                binding.Parameters.Iterations = 0;
                binding.Follow.Nodes = 32;
                binding.Follow.Thickness = 0;
                binding.Follow.StableContact = false;
                binding.Follow.BalancedConstraints = false;
            }
            var t = e.State.Targets.Single();
            e.Frame();
            var h = e.Target(t);
            var expected = (V3[])e.Static.Get(t.Id).Delta.Clone();
            var original = h.Output.vertices;
            check(t.CorrectiveSmoothing == 0 && e.LastError == null, "new target keeps corrective smoothing disabled on " + (gpu ? "GPU" : "CPU"));
            h.Correction().Apply(expected, .75f);
            for (int i = 0; i < expected.Length; i++)
                expected[i] = Numbers.Limit(expected[i], .004f);
            t.CorrectiveSmoothing = .75f;
            t.Limit = .004f;
            e.Frame();
            var corrected = h.Output.vertices;
            var wanted = h.Rest.Positions.Select((p, i) => MeshData.V(p + expected[i])).ToArray();
            check(e.LastError == null && e.BodySolves == 2 && e.GpuBodySolves == (gpu ? 2 : 0) && Error(corrected, wanted) < 3e-6f && Error(original, corrected) > 1e-5f, "target correction processes combined sources before cap and native output: gpu=" + gpu + " error=" + e.LastError + " solves=" + e.BodySolves + "/" + e.GpuBodySolves + " expected=" + Error(corrected, wanted) + " change=" + Error(original, corrected));
            check(e.Follow.Solves > 0, "corrected static body refreshes actual source followers");
            int samplers = h.SamplerBakes;
            bone.localRotation = Quaternion.Euler(30, 10, 5);
            for (int frame = 0; frame < 10; frame++)
            {
                e.Frame();
                check(e.BodySolves == 0 && e.Follow.Solves == 0 && h.SamplerBakes == samplers && Error(corrected, h.Output.vertices) == 0, "corrective static animation retains frozen geometry without re-solving");
            }
            bone.localRotation = Quaternion.identity;
            t.Static = false;
            e.Frame();
            check(e.BodySolves == 2 && Error(corrected, h.Output.vertices) < 3e-6f, "live and static correction use the same output semantics");
            t.Static = true;
            e.Static.Refresh(t.Id);
            e.Frame();
            corrected = Visible(renderers[0]);
            var beforeFailed = DocumentCodec.Encode(e.State);
            bool rejected = false;
            try { editor.Bake(t, e.State.Bindings.First(), false, false, "OverconstrainedPartial"); }
            catch (InvalidOperationException error)
            {
                rejected = error.Message.StartsWith("来源保形组合烘焙未收敛");
                if (!rejected)
                    throw;
            }
            check(rejected && beforeFailed.SequenceEqual(DocumentCodec.Encode(e.State)) && Error(corrected, Visible(renderers[0])) == 0, "nonconvergent partial source-preservation bake is rejected without changing body or document");
            foreach (bool all in new[] { false, true })
            {
                foreach (var b in e.State.Bindings)
                    b.Follow.Enabled = all;
                e.Static.Refresh(e.State.Targets.Single().Id);
                e.Frame();
                foreach (bool blend in new[] { false, true })
                {
                    t = e.State.Targets.Single();
                    var binding = e.State.Bindings.First();
                    var sourceBefore = renderers.Skip(1).Select(Visible).ToArray();
                    editor.Bake(t, binding, all, blend, "CorrectiveBake");
                    e.Frame();
                    t = e.State.Targets.Single();
                    check(e.LastError == null && Error(corrected, Visible(renderers[0])) < 5e-6f && t.Operations.Single().Bake.CorrectiveSmoothing == .75f, "current/all basis/blendshape bake retains target correction and remaining-source composition");
                    if (all)
                        check(e.State.SourceBakes.Count == 2 && renderers.Skip(1).Select((r, i) => Error(sourceBefore[i], Visible(r))).Max() < 6e-6f, "all-source corrective bake retains both actual source follower shapes");
                    history.Undo();
                    e.Frame();
                    check(e.State.Targets.Single().CorrectiveSmoothing == .75f && Error(corrected, Visible(renderers[0])) < 5e-6f, "corrective bake undo restores editable target");
                    history.Redo();
                    e.Frame();
                    check(Error(corrected, Visible(renderers[0])) < 5e-6f, "corrective bake redo matches corrected reference output");
                    history.Undo();
                    e.Frame();
                }
            }
            e.State = DocumentCodec.Clone(e.State);
            e.Release();
            UnityRebuildTests.Ready(e);
            check(e.State.Targets.Single().CorrectiveSmoothing == .75f && Error(corrected, Visible(renderers[0])) < 5e-6f, "save/reload rebuild retains target correction");
            foreach (int levels in new[] { 1, 2, 3 })
            {
                t = e.State.Targets.Single();
                h = e.Target(t);
                int count = h.Rest.Positions.Length;
                var graph = h.Correction();
                editor.Subdivide(t, new[] { 240, 241 }, levels);
                UnityRebuildTests.Ready(e);
                t = e.State.Targets.Single();
                h = e.Target(t);
                check(e.LastError == null && h.Rest.Positions.Length > count && h.Correction() != graph && h.Correction().Neighbors.Length == h.Output.vertexCount && t.CorrectiveSmoothing == .75f, "1/2/3-level subdivision replaces correction topology and retains target setting: " + levels);
                check(h.Output.vertices.All(p => MeshData.V(p).IsFinite) && h.Output.normals.All(n => MeshData.V(n).IsFinite && Math.Abs(n.magnitude - 1) < 1e-5f), "subdivided corrective output has finite positions and smooth normalized shading");
                history.Undo();
                UnityRebuildTests.Ready(e);
                check(e.State.Targets.Single().CorrectiveSmoothing == .75f && Error(corrected, Visible(renderers[0])) < 5e-6f, "subdivision undo restores corrected geometry and intent");
            }
        }
        finally
        {
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(bodyMesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    static void SkinnedBake(Action<bool, string> check, bool blend, bool follow, float correction = 0)
    {
        var root = new GameObject("Offset skinned bake fixture");
        var bodyMesh = Grid(16, .12f, 0);
        var sourceMesh = Grid(6, .055f, .003f);
        var e = new Engine
        {
            GpuEnabled = false
        };
        var history = new History();
        var selections = new SelectionSessions();
        var editor = new MeshEditor(e, history, selections);
        var paint = new PaintSession(e, history, selections);
        var overlay = new Overlay
        {
            Paint = paint,
            Mode = 4,
            Enabled = false,
            Alpha = .2f
        };
        try
        {
            var bone = new GameObject("shared bone").transform;
            bone.SetParent(root.transform);
            bone.localRotation = Quaternion.identity;
            var bg = new GameObject("body");
            bg.transform.SetParent(root.transform);
            bg.transform.localPosition = new Vector3(.4f, -.25f, .2f);
            var body = bg.AddComponent<SkinnedMeshRenderer>();
            body.sharedMesh = bodyMesh;
            body.bones = new[]
            {
                bone
            };
            body.rootBone = bone;
            var sg = new GameObject("ct_source");
            sg.transform.SetParent(root.transform);
            sg.transform.localPosition = new Vector3(-.7f, .3f, -.1f);
            var source = sg.AddComponent<SkinnedMeshRenderer>();
            source.sharedMesh = sourceMesh;
            source.bones = new[]
            {
                bone
            };
            source.rootBone = bone;
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var target = new TargetRecord
            {
                Static = false,
                CorrectiveSmoothing = correction,
                Mesh = e.Catalog.Entries.Single(x => x.Renderer == body).Locator.Copy()
            };
            var b = new BindingRecord
            {
                TargetId = target.Id,
                Owner = target.Mesh.Owner,
                Scope = "scene",
                Source = e.Catalog.Entries.Single(x => x.Renderer == source).Locator.Copy(),
                Parameters = new Parameters
                {
                    Depth = .004f,
                    Transition = .012f,
                    Width = .015f,
                    OuterFeather = .008f,
                    Projection = .05f,
                    Smoothing = 0,
                    Iterations = 0,
                    Pressure = true
                },
                Follow = new FollowSettings
                {
                    Enabled = follow,
                    Nodes = 32,
                    Range = .06f,
                    Thickness = 0
                }
            };
            e.State.Targets.Add(target);
            e.State.Bindings.Add(b);
            b.PressureId = e.EnsureField(null, e.Handle(e.Catalog.Resolve(b.Source)), 1).Id;
            e.Frame();
            if (e.LastError != null)
                throw new Exception(e.LastError);
            var h = e.Target(target);
            var sh = e.Handle(e.Catalog.Resolve(b.Source));
            var bodyBefore = Visible(body);
            var sourceBefore = Visible(source);
            check(h.DisplayPositions.Select((p, i) => (p - h.Input.Positions[i]).Length).Max() > .001f, "offset skinned fixture has visible live squeeze");
            var oldMatrix = body.transform.worldToLocalMatrix * source.transform.localToWorldMatrix;
            var oldSource = new Surface(sh.Rest.Positions.Select(p => MeshData.V(oldMatrix.MultiplyPoint3x4(MeshData.V(p)))).ToArray(), sh.Rest.Triangles);
            var rest = h.ReferenceSurface();
            var oldSolve = new Solver().Evaluate(rest, new Bvh(rest), oldSource, b.Parameters, null, null);
            check(oldSolve.Delta.All(d => d.Length == 0), "old renderer-only reference frame reproduces zero-effect bake");
            var corrected = sh.ReferenceWorld(h);
            check(corrected.Positions.Select(p => Math.Abs(p.Z - body.transform.position.z - .003f)).Max() < 1e-6f, "shared bindpose reference ignores animated renderer offsets");
            paint.Begin(b, PaintField.Pressure, true);
            overlay.SyncAuthor();
            check(overlay.Enabled && overlay.Mode == 0 && overlay.Wireframe, "weight paint temporarily enables heatmap and wireframe");
            paint.Gesture = 1;
            overlay.SyncAuthor();
            check(overlay.Mode == 2, "box selection automatically uses wireframe");
            paint.Dispose();
            overlay.SyncAuthor();
            check(!overlay.Enabled && overlay.Mode == 4 && !overlay.Wireframe && overlay.Alpha == .2f, "exiting author session restores exact previous debug preferences");
            editor.Bake(target, b, true, blend, "FunctionalBake");
            target = e.State.Targets.Single();
            e.Frame();
            check(e.LastError == null && Error(bodyBefore, Visible(body)) < 5e-6f, "native visible skinned bake survives runtime disable: shape=" + blend + " follow=" + follow);
            if (follow)
                check(Error(sourceBefore, Visible(source)) < 6e-6f, "native skinned paired source bake preserves visible output: error=" + Error(sourceBefore, Visible(source)).ToString("R"));
            check(!e.State.Bindings.Single().Enabled && target.Operations.Single().Delta.Any(d => d.Length > .001f), "nonzero bake is stored and only then disables live binding");
            if (blend)
            {
                var op = target.Operations.Single();
                int index = body.sharedMesh.GetBlendShapeIndex(op.Name);
                body.SetBlendShapeWeight(index, 0);
                e.Frame();
                check(body.GetBlendShapeWeight(index) == 100 && Error(bodyBefore, Visible(body)) < 5e-6f, "host shape-weight reset does not erase managed bake");
                op.Weight = 0;
                e.Frame();
                check(body.GetBlendShapeWeight(index) == 0 && Error(bodyBefore, Visible(body)) > .001f, "bake weight remains user adjustable");
                op.Weight = 100;
                e.Frame();
            }

            history.Undo();
            e.Frame();
            check(e.State.Targets.Single().Operations.Count == 0 && e.State.Bindings.Single().Enabled && Error(bodyBefore, Visible(body)) < 5e-6f, "native bake undo restores live visible output");
            history.Redo();
            e.Frame();
            check(Error(bodyBefore, Visible(body)) < 5e-6f, "native bake redo restores visible baked output");
            e.State = DocumentCodec.Clone(e.State);
            e.Release();
            UnityRebuildTests.Ready(e);
            check(e.LastError == null && Error(bodyBefore, Visible(body)) < 5e-6f, "native skinned bake survives save/reload replay");
        }
        finally
        {
            paint.Dispose();
            overlay.Dispose();
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(bodyMesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    static void StaticMotion(Action<bool, string> check, bool skinned, bool follow)
    {
        var root = new GameObject("Static evaluation fixture");
        var mesh = Grid(12, .12f, 0);
        var sourceMesh = Grid(5, .055f, .003f);
        var nativeDelta = Enumerable.Repeat(new Vector3(0, 0, .012f), mesh.vertexCount).ToArray();
        mesh.AddBlendShapeFrame("Native", 100, nativeDelta, new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount]);
        var e = new Engine
        {
            GpuEnabled = false
        };
        var history = new History();
        var paint = new PaintSession(e, history);
        var editor = new MeshEditor(e, history);
        try
        {
            var bodyObject = new GameObject("body");
            bodyObject.transform.SetParent(root.transform);
            var sourceObject = new GameObject("ct_source");
            sourceObject.transform.SetParent(root.transform);
            var bodyBone = new GameObject("body bone").transform;
            bodyBone.SetParent(root.transform);
            var sourceBone = new GameObject("source bone").transform;
            sourceBone.SetParent(root.transform);
            Renderer body, source;
            if (skinned)
            {
                var br = bodyObject.AddComponent<SkinnedMeshRenderer>();
                br.sharedMesh = mesh;
                br.bones = new[]
                {
                    bodyBone
                };
                br.rootBone = bodyBone;
                var sr = sourceObject.AddComponent<SkinnedMeshRenderer>();
                sr.sharedMesh = sourceMesh;
                sr.bones = new[]
                {
                    sourceBone
                };
                sr.rootBone = sourceBone;
                body = br;
                source = sr;
            }
            else
            {
                bodyObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                body = bodyObject.AddComponent<MeshRenderer>();
                sourceObject.AddComponent<MeshFilter>().sharedMesh = sourceMesh;
                source = sourceObject.AddComponent<MeshRenderer>();
            }

            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var t = new TargetRecord
            {
                Mesh = e.Catalog.Entries.Single(x => x.Renderer == body).Locator.Copy(),
                Static = true
            };
            var b = new BindingRecord
            {
                TargetId = t.Id,
                Owner = t.Mesh.Owner,
                Scope = "scene",
                Source = e.Catalog.Entries.Single(x => x.Renderer == source).Locator.Copy(),
                Parameters = new Parameters
                {
                    Depth = .005f,
                    Transition = .012f,
                    Width = .025f,
                    Projection = .06f,
                    Pressure = true,
                    Smoothing = 0,
                    Iterations = 0
                },
                Follow = new FollowSettings
                {
                    Enabled = follow,
                    Nodes = 32,
                    Range = .06f,
                    Thickness = 0
                }
            };
            e.State.Targets.Add(t);
            e.State.Bindings.Add(b);
            var sh = e.Handle(e.Catalog.Resolve(b.Source));
            b.PressureId = e.EnsureField(null, sh, 1).Id;
            e.Frame();
            if (e.LastError != null)
                throw new Exception(e.LastError);
            var h = e.Target(t);
            var frozenBody = h.Output.vertices;
            var frozenNormals = h.Output.normals;
            var frozenSource = follow ? sh.Output.vertices : sourceMesh.vertices;
            check(e.BodySolves == 1 && e.Static.Get(t.Id).Delta.Any(d => d.Length > .001f), "static first entry evaluates current pose: skinned=" + skinned);
            var beforeVisible = skinned ? Visible((SkinnedMeshRenderer)body) : frozenBody;
            int bodyBakes = h.SamplerBakes, sourceBakes = sh.SamplerBakes;
            for (int i = 0; i < 12; i++)
            {
                if (skinned)
                {
                    bodyBone.localPosition = new Vector3(.1f + .01f * i, .02f, .03f);
                    bodyBone.localRotation = Quaternion.Euler(17, 23 + i, 0);
                    sourceBone.localPosition = new Vector3(.4f, -.2f, 0);
                }
                else
                    sourceObject.transform.localPosition = new Vector3(.4f, -.2f, 0);
                e.Frame();
                check(e.BodySolves == 0 && e.Follow.Solves == 0 && Error(frozenBody, h.Output.vertices) < 2e-7f && Error(frozenNormals, h.Output.normals) < 2e-6f, "motion never re-solves or alters frozen bind geometry/shading");
                if (follow)
                    check(Error(frozenSource, sh.Output.vertices) < 2e-6f, "static source follows normal bones but does not re-solve contacts");
            }

            if (skinned)
            {
                check(h.SamplerBakes == bodyBakes && sh.SamplerBakes == sourceBakes, "closed static animation performs no input BakeMesh for body or frozen source");
                check(Error(beforeVisible, Visible((SkinnedMeshRenderer)body)) > .1f, "static does not stop character animation");
                ((SkinnedMeshRenderer)body).SetBlendShapeWeight(0, 100);
                e.Frame();
                check(e.BodySolves == 0 && Error(frozenBody, h.Output.vertices) < 2e-7f, "native shape animation keeps the static increment fixed");
                ((SkinnedMeshRenderer)body).SetBlendShapeWeight(0, 0);
                h.DisplayNeeded = true;
                bodyBone.localRotation = Quaternion.Euler(21, 27, 13);
                e.Frame();
                check(h.DisplayBakes > 0 && Error(Visible((SkinnedMeshRenderer)body), MeshData.V(h.DisplayPositions)) < 4e-6f && Error(frozenBody, h.Output.vertices) < 2e-7f, "static debug samples actual animated output without rewriting frozen geometry");
                h.DisplayNeeded = false;
                var idleDemand = new PreviewDemand();
                idleDemand.Use(h, false);
                int idleSkins = h.SkinPreparations, idleBvh = h.InputBvhRefits, idlePicks = h.PickBvhRefits;
                int idleInput = h.SamplerBakes, idleDisplay = h.DisplayBakes;
                for (int frame = 0; frame < 8; frame++)
                {
                    bodyBone.localRotation = Quaternion.Euler(frame * 7, frame * 5, frame * 3);
                    e.Frame();
                    check(e.BodySolves == 0 && e.Follow.Solves == 0 && h.DisplayNeeded == !h.NativePreview && !h.PickNeeded
                        && h.SamplerBakes == idleInput && (!h.NativePreview || h.DisplayBakes == idleDisplay)
                        && h.SkinPreparations == idleSkins && h.InputBvhRefits == idleBvh && h.PickBvhRefits == idlePicks,
                        "native idle preview movement adds no CPU solve/input/display/skin/BVH work: " + frame);
                }
                idleDemand.Clear();
                bodyBone.localPosition = sourceBone.localPosition = Vector3.zero;
                bodyBone.localRotation = Quaternion.identity;
            }

            sourceObject.transform.localPosition = Vector3.zero;
            e.Frame();
            b.Parameters.Depth *= 1.4f;
            e.Frame();
            check(e.BodySolves == 1 && Error(frozenBody, h.Output.vertices) > .0003f, "parameter edit automatically refreshes static effect");
            if (follow)
                check(e.Follow.Solves == 1, "parameter edit refreshes static source graph once");
            e.Frame();
            check(e.BodySolves == 0 && e.Follow.Solves == 0, "static intent settles after one refresh");
            check(e.Bindings[b.Id].Result != null, "static diagnostic range keeps the result of its last solve");
            b.Parameters.OuterFeather = .012f;
            e.Frame();
            check(e.BodySolves == 1, "outer feather edit refreshes static cache");
            e.Static.Refresh(t.Id);
            e.Frame();
            check(e.BodySolves == 1, "manual refresh re-samples the current pose");
            var cpuStaticBody = h.Output.vertices;
            var cpuStaticNormals = h.Output.normals;
            var cpuStaticDelta = (V3[])e.Static.Get(t.Id).Delta.Clone();
            var cpuStaticSource = follow ? sh.Output.vertices : null;
            e.GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            e.GpuEnabled = true;
            e.Static.Refresh(t.Id);
            e.Frame();
            check(e.GpuEnabled && e.GpuBodySolves == 1 && e.OutputReadbacks == 1 && Error(cpuStaticBody, h.Output.vertices) < 3e-6f, "static refresh really uses GPU and matches CPU current-pose bind output: skinned=" + skinned);
            check(Error(cpuStaticNormals, h.Output.normals) < 3e-6f && cpuStaticDelta.Zip(e.Static.Get(t.Id).Delta, (a, c) => (a - c).Length).Max() < 3e-6f, "static GPU cache retains CPU shading and inverse-skin semantics");
            if (follow)
                check(e.Follow.QueryReadbacks > 0 && Error(cpuStaticSource, sh.Output.vertices) < 3e-6f, "static GPU body/contact queries preserve paired source geometry");
            e.Frame();
            check(e.BodySolves == 0 && e.GpuBodySolves == 0 && e.OutputReadbacks == 0 && e.Follow.Solves == 0 && e.Follow.QueryReadbacks == 0, "static GPU refresh settles without ongoing solve/readback");
            int version = e.Static.Get(t.Id).Version;
            var currentOutput = h.Output.vertices;
            check(e.InspectResult(b.Id) != null && e.InspectResult(b.Id).Preview.Length == h.Rest.Positions.Length && e.SolveReadbacks == 1 && e.Static.Get(t.Id).Version == version && Error(currentOutput, h.Output.vertices) == 0, "static diagnostics lazily read last solver result once without resampling pose or changing output");
            var demand = new PreviewDemand();
            var cameraObject = new GameObject("preview demand orbit camera");
            cameraObject.transform.SetParent(root.transform);
            var orbit = cameraObject.AddComponent<Camera>();
            orbit.enabled = false;
            for (int state = 0; state < 4; state++)
            {
                demand.Synchronize(e, true, false, false, true, false, false, b.Id);
                demand.Use(h, true);
                e.Frame();
                check(h.PickNeeded && h.DisplayNeeded && e.InspectBinding == b.Id, "visible diagnostic requests its current mesh and solver preview");
                demand.Synchronize(e, state != 1, state == 2, false, state != 0, state == 3, false, b.Id);
                check(!h.PickNeeded && !h.DisplayNeeded && e.InspectBinding == null, "preview off/closed/collapsed/modal releases sampling and solver readback demand: " + state);
                int captures = h.SamplerBakes, displays = h.DisplayBakes, sourceCaptures = sh.SamplerBakes;
                for (int frame = 0; frame < 12; frame++)
                {
                    orbit.transform.position = Quaternion.Euler(0, frame * 17, 0) * new Vector3(0, 0, -2);
                    orbit.transform.LookAt(root.transform);
                    if (skinned)
                    {
                        bodyBone.localRotation = Quaternion.Euler(frame * 2, frame * 3, 0);
                        sourceBone.localRotation = Quaternion.Euler(0, frame * 2, frame);
                    }
                    e.Frame();
                    check(e.BodySolves == 0 && e.Follow.Solves == 0 && e.SolveReadbacks == 0 && e.OutputReadbacks == 0 && e.Follow.QueryReadbacks == 0 && h.SamplerBakes == captures && h.DisplayBakes == displays && sh.SamplerBakes == sourceCaptures && Error(currentOutput, h.Output.vertices) == 0, "hidden preview orbit and camera-linked bones cause no solve, BakeMesh or readback: " + state + "/" + frame);
                }
            }
            demand.Synchronize(e, true, false, false, true, false, true, b.Id);
            demand.Use(h, true);
            demand.Use(sh, false);
            check(!h.PickNeeded && !h.DisplayNeeded && !sh.PickNeeded && sh.DisplayNeeded == !sh.NativePreview && e.InspectBinding == null, "switching subdivision preview releases old mesh and requests only its required display path");
            demand.Clear();
            check(!sh.PickNeeded && !sh.DisplayNeeded, "preview release clears final mesh demand");
            bodyBone.localRotation = sourceBone.localRotation = Quaternion.identity;
            Object.DestroyImmediate(cameraObject);
            e.GpuEnabled = false;
            if (follow)
            {
                var staticBody = h.Output.vertices;
                var staticSource = sh.Output.vertices;
                var otherObject = new GameObject("second live body");
                otherObject.transform.SetParent(root.transform);
                otherObject.transform.localPosition = new Vector3(0, 0, .02f);
                otherObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                var otherRenderer = otherObject.AddComponent<MeshRenderer>();
                e.Catalog.Refresh();
                while (e.Catalog.Busy)
                    e.Catalog.Tick();
                var otherTarget = new TargetRecord
                {
                    Static = false,
                    Mesh = e.Catalog.Entries.Single(x => x.Renderer == otherRenderer).Locator.Copy()
                };
                var otherBinding = new BindingRecord
                {
                    TargetId = otherTarget.Id,
                    Owner = otherTarget.Mesh.Owner,
                    Scope = "scene",
                    Source = b.Source.Copy(),
                    PressureId = b.PressureId,
                    Parameters = b.Parameters.Copy(),
                    Follow = b.Follow.Copy()
                };
                e.State.Targets.Add(otherTarget);
                e.State.Bindings.Add(otherBinding);
                e.Frame();
                check(e.BodySolves == 1 && e.Follow.Solves == 2 && Error(staticBody, h.Output.vertices) < 2e-7f, "adding a shared driver refreshes frozen source constraints without re-solving frozen body");
                var fixedField = e.EnsureField(null, sh, 1);
                b.Follow.FixedId = fixedField.Id;
                e.Frame();
                check(Error(sourceMesh.vertices, sh.Output.vertices) < 7e-6f, "static driver's fixed field also blocks the live phase on a shared source");
                Array.Clear(fixedField.Values, 0, fixedField.Values.Length);
                fixedField.Values[0] = 1;
                fixedField.Revision++;
                var groupField = e.EnsureField(null, sh, 1);
                b.Follow.Groups.Add(new RigidRegion { MaskId = groupField.Id });
                e.Frame();
                if (b.Follow.Algorithm == FollowAlgorithm.GlobalShell)
                {
                    var rest = sourceMesh.vertices; var result = sh.Output.vertices;
                    float distortion = 0;
                    for (int i = 1; i < rest.Length; i++) distortion = Math.Max(distortion, Math.Abs((result[i] - result[0]).magnitude / (rest[i] - rest[0]).magnitude - 1));
                    check((result[0] - rest[0]).magnitude < 2e-6f && distortion < .02f, "Global Shell static rigid group keeps its fixed pivot and preserves shape while allowing rotation in live phase");
                }
                else check(Error(sourceMesh.vertices, sh.Output.vertices) < 7e-6f, "Legacy static rigid group with one fixed member locks entire group in live phase");
                b.Follow.Groups.Clear();
                b.Follow.RigidityId = groupField.Id;
                e.Frame();
                check((sh.Output.vertices[0] - sourceMesh.vertices[0]).magnitude < 2e-6f && e.Follow.Metrics.Single().RigidGroups == 1, "static hard-region field and exact pivot remain constraints for mixed live motion");
                b.Follow.FixedId = b.Follow.RigidityId = null;
                otherObject.transform.localPosition = Vector3.zero;
                var materialScope = e.Follow.MaterialScope(otherBinding, 0);
                check(materialScope.Count == 2, "runtime resolves both drivers of the actual source into one material scope");
                var materialEdits = new ParameterEdits();
                materialEdits.EditFollow(otherBinding, 0, s => s.MaxMove = .002f, false, materialScope);
                var materialChanges = materialEdits.Commit(e.State);
                check(b.Follow.MaxMove == .002f && otherBinding.Follow.MaxMove == .002f, "shared cap changes both actual runtime drivers through the author command");
                e.Frame();
                check(e.Follow.Error != null && e.Follow.Error.Contains("共享上限"), "mixed cumulative follow detects the shared displacement cap and rejects the live phase");
                check(sh.Output.vertices.Select((p, i) => (p - sourceMesh.vertices[i]).magnitude).Max() <= .002f + 2e-6f, "mixed cap conflict retains the bounded static result without shearing it");
                foreach (var materialChange in materialChanges) materialChange.Apply(e.State, false);
                check(b.Follow.MaxMove == otherBinding.Follow.MaxMove && b.Follow.MaxMove > .002f, "material cap undo restores the complete runtime scope");
                otherObject.transform.localPosition = new Vector3(.4f, 0, 0);
                e.Frame();
                e.Frame();
                check(e.BodySolves == 1 && e.Follow.Solves == 1 && Error(staticBody, h.Output.vertices) < 2e-7f, "live driver motion leaves static target and cached contact phase unchanged");
                otherBinding.Enabled = false;
                e.Frame();
                check(e.BodySolves == 0 && e.Follow.Solves == 1 && Error(staticSource, sh.Output.vertices) < 7e-6f, "disabling a shared live driver restores and refreshes static-only source constraints");
                e.Frame();
                check(e.Follow.Solves == 0, "static-only shared constraints settle without motion-triggered solves");
                e.State.Bindings.Remove(otherBinding);
                e.State.Targets.Remove(otherTarget);
            }

            paint.Begin(b, PaintField.Pressure, true);
            paint.Fill(0);
            paint.Dispose();
            e.Frame();
            check(e.BodySolves == 1 && Error(mesh.vertices, h.Output.vertices) < 2e-7f, "weight editing invalidates cache and removes effect");
            history.Undo();
            e.Frame();
            check(e.BodySolves == 1 && Error(mesh.vertices, h.Output.vertices) > .001f, "weight undo refreshes static effect");
            history.Redo();
            e.Frame();
            check(e.BodySolves == 1 && Error(mesh.vertices, h.Output.vertices) < 2e-7f, "weight redo refreshes static effect");
            history.Undo();
            e.Frame();
            source.enabled = false;
            e.Frame();
            check(Error(mesh.vertices, h.Output.vertices) < 2e-7f, "hidden source removes frozen effect according to visibility policy");
            source.enabled = true;
            e.Frame();
            check(e.BodySolves == 1 && Error(mesh.vertices, h.Output.vertices) > .001f, "source visibility restoration refreshes static effect");
            e.State = DocumentCodec.Clone(e.State);
            e.Release();
            e.Frame();
            t = e.State.Targets.Single();
            b = e.State.Bindings.Single();
            h = e.Target(t);
            check(t.Static && e.BodySolves == 1 && h.Output.vertices.Length == mesh.vertexCount, "static mode reloads as editable intent and builds a new cache");
            editor.Subdivide(t, new[] { 0 }, 1);
            e.Frame();
            t = e.State.Targets.Single();
            h = e.Target(t);
            check(e.BodySolves == 1 && e.Static.Get(t.Id).Delta.Length == h.Basis.vertexCount && h.Basis.vertexCount > mesh.vertexCount, "subdivision invalidates static topology before using vertex indices");
            history.Undo();
            e.Frame();
            t = e.State.Targets.Single();
            h = e.Target(t);
            check(e.BodySolves == 1 && h.Basis.vertexCount == mesh.vertexCount, "topology undo rebuilds static cache on the restored mesh");
            if (skinned && follow)
            {
                var beforeBake = Visible((SkinnedMeshRenderer)body);
                var beforeSourceBake = Visible((SkinnedMeshRenderer)source);
                editor.Bake(t, e.State.Bindings.Single(), true, true, "StaticReferenceBake");
                e.Frame();
                check(Error(beforeBake, Visible((SkinnedMeshRenderer)body)) < 7e-6f && Error(beforeSourceBake, Visible((SkinnedMeshRenderer)source)) < 7e-6f, "static author mode still bakes body/source in the reference frame");
                history.Undo();
                e.Frame();
                t = e.State.Targets.Single();
                h = e.Target(t);
            }

            t.Static = false;
            if (skinned)
                sourceBone.localPosition = new Vector3(.4f, 0, 0);
            else
                sourceObject.transform.localPosition = new Vector3(.4f, 0, 0);
            e.Frame();
            check(e.BodySolves == 1 && Error(mesh.vertices, h.Output.vertices) < 2e-7f, "returning to real time follows source motion immediately");
        }
        finally
        {
            paint.Dispose();
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    static void ShadingFrames(Action<bool, string> check, bool skinned)
    {
        var root = new GameObject("Authored shading transport fixture");
        var mesh = new Mesh
        {
            vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up
            },
            triangles = new[]
            {
                0,
                1,
                2
            }
        };
        var normal = new Vector3(.2f, .3f, 1).normalized;
        var tangent = Vector3.Cross(Vector3.up, normal).normalized;
        mesh.normals = Enumerable.Repeat(normal, 3).ToArray();
        mesh.tangents = Enumerable.Repeat(new Vector4(tangent.x, tangent.y, tangent.z, -1), 3).ToArray();
        mesh.bindposes = new[]
        {
            Matrix4x4.identity
        };
        mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 3).ToArray();
        MeshHandle h = null;
        try
        {
            Renderer renderer;
            if (skinned)
            {
                var bone = new GameObject("scaled bone").transform;
                bone.SetParent(root.transform);
                bone.localRotation = Quaternion.Euler(15, 24, 33);
                bone.localScale = new Vector3(-1.2f, .8f, 1.4f);
                var smr = root.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[]
                {
                    bone
                };
                smr.rootBone = bone;
                renderer = smr;
            }
            else
            {
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = root.AddComponent<MeshRenderer>();
            }

            h = new MeshHandle(renderer)
            {
                PickNeeded = true
            };
            h.Capture();
            var rotation = Quaternion.Euler(55, 0, 0);
            var delta = mesh.vertices.Select((p, i) => h.PoseDelta(i, MeshData.V(rotation * p - p))).ToArray();
            h.Apply(delta);
            check(h.Output.normals.All(n => (n - rotation * normal).magnitude < 3e-6f), "bind-space shading rotates authored normals under nonuniform/negative skin: skinned=" + skinned);
            check(h.Output.tangents.All(v => (new Vector3(v.x, v.y, v.z) - rotation * tangent).magnitude < 3e-6f && v.w == -1), "transport retains authored tangent orientation and UV handedness");
            V3[] dn, dt;
            MeshData.ShadingDelta(mesh, mesh.vertices.Select(p => MeshData.V(rotation * p - p)).ToArray(), out dn, out dt);
            check(dn.Select((n, i) => (MeshData.V(n) + normal - h.Output.normals[i]).magnitude).Max() < 3e-6f, "baked shading uses the same frame transport as runtime");
            var expectedNormals = h.Output.normals;
            var expectedTangents = h.Output.tangents;
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            h.ApplyGpu(delta, shader);
            check(Error(expectedNormals, h.Output.normals) < 3e-6f && expectedTangents.Select((v, i) => (v - h.Output.tangents[i]).magnitude).Max() < 3e-6f, "CPU/GPU shading transport agrees with native mesh output");
            h.Apply(new V3[3]);
            check(Error(mesh.normals, h.Output.normals) == 0 && h.Output.tangents.SequenceEqual(mesh.tangents), "zero deformation restores authored normals and tangents exactly");
        }
        finally
        {
            if (h != null)
                h.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }
    }

    static void EmptyBake(Action<bool, string> check)
    {
        var root = new GameObject("Empty reference bake fixture");
        var bodyMesh = Grid(4, .1f, 0);
        var sourceMesh = Grid(2, .02f, 2);
        var e = new Engine
        {
            GpuEnabled = false
        };
        try
        {
            var bgo = new GameObject("body");
            bgo.transform.SetParent(root.transform);
            bgo.AddComponent<MeshFilter>().sharedMesh = bodyMesh;
            var body = bgo.AddComponent<MeshRenderer>();
            var sgo = new GameObject("source");
            sgo.transform.SetParent(root.transform);
            sgo.AddComponent<MeshFilter>().sharedMesh = sourceMesh;
            var source = sgo.AddComponent<MeshRenderer>();
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var t = new TargetRecord
            {
                Mesh = e.Catalog.Entries.Single(x => x.Renderer == body).Locator.Copy()
            };
            var b = new BindingRecord
            {
                TargetId = t.Id,
                Source = e.Catalog.Entries.Single(x => x.Renderer == source).Locator.Copy(),
                Owner = t.Mesh.Owner,
                Scope = "scene"
            };
            b.Parameters.Pressure = true;
            b.PressureId = e.EnsureField(null, e.Handle(e.Catalog.Resolve(b.Source)), 1).Id;
            e.State.Targets.Add(t);
            e.State.Bindings.Add(b);
            var editor = new MeshEditor(e, new History());
            foreach (bool shape in new[]
            {
                false,
                true
            }

            )
            {
                bool rejected = false;
                try
                {
                    editor.Bake(t, b, true, shape, "Empty");
                }
                catch (InvalidOperationException ex)
                {
                    rejected = ex.Message.Contains("没有可烘焙位移");
                }

                check(rejected && b.Enabled && t.Operations.Count == 0 && e.State.SourceBakes.Count == 0, "empty reference bake is rejected without disabling or recording: shape=" + shape);
            }
        }
        finally
        {
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(bodyMesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    static void ReferenceFrames(Action<bool, string> check)
    {
        var root = new GameObject("Shared skeleton reference fixture");
        var bodyMesh = Grid(3, .1f, 0);
        var sourceMesh = Grid(3, .1f, .003f);
        MeshHandle bodyHandle = null, sourceHandle = null;
        try
        {
            var a = new GameObject("bone a").transform;
            var b = new GameObject("bone b").transform;
            a.SetParent(root.transform);
            b.SetParent(root.transform);
            var bindB = Matrix4x4.Translate(new Vector3(.04f, -.02f, .01f)).inverse;
            var frame = Matrix4x4.TRS(new Vector3(.13f, .02f, -.01f), Quaternion.Euler(10, -8, 15), new Vector3(.9f, 1.2f, -1.05f));
            bodyMesh.bindposes = new[]
            {
                Matrix4x4.identity,
                bindB
            };
            sourceMesh.bindposes = new[]
            {
                bindB * frame,
                frame
            };
            var weights = new BoneWeight[bodyMesh.vertexCount];
            for (int i = 0; i < weights.Length; i++)
                weights[i] = new BoneWeight
                {
                    boneIndex0 = 0,
                    boneIndex1 = 1,
                    weight0 = .2f + .6f * i / (weights.Length - 1),
                    weight1 = .8f - .6f * i / (weights.Length - 1)
                };
            bodyMesh.boneWeights = weights;
            sourceMesh.boneWeights = weights.Select(w => new BoneWeight { boneIndex0 = 1, boneIndex1 = 0, weight0 = w.weight0, weight1 = w.weight1 }).ToArray();
            var expectedLocal = sourceMesh.vertices;
            sourceMesh.vertices = expectedLocal.Select(frame.inverse.MultiplyPoint3x4).ToArray();
            sourceMesh.RecalculateNormals();
            var body = new GameObject("body").AddComponent<SkinnedMeshRenderer>();
            body.transform.SetParent(root.transform);
            body.transform.localPosition = new Vector3(.3f, -.2f, .4f);
            body.transform.localRotation = Quaternion.Euler(5, 12, 33);
            body.transform.localScale = new Vector3(1.1f, .7f, 1.3f);
            body.sharedMesh = bodyMesh;
            body.bones = new[]
            {
                a,
                b
            };
            var source = new GameObject("source").AddComponent<SkinnedMeshRenderer>();
            source.transform.SetParent(root.transform);
            source.transform.localPosition = new Vector3(-.6f, .8f, -.3f);
            source.sharedMesh = sourceMesh;
            source.bones = new[]
            {
                b,
                a
            };
            bodyHandle = new MeshHandle(body);
            sourceHandle = new MeshHandle(source);
            byte[] sourceCounts;
            BoneInfluence[] sourceInfluences;
            UnityMeshApi.ReadBones(sourceHandle.Basis, out sourceCounts, out sourceInfluences);
            check(bodyHandle.Basis.bindposes.Length == 2 && sourceHandle.Basis.bindposes.Length == 2 && body.bones.Length == 2 && source.bones.Length == 2 && sourceCounts.Length == weights.Length && sourceCounts[0] == 2, "reference fixture retains both native bone influences: body poses=" + bodyHandle.Basis.bindposes.Length + " source poses=" + sourceHandle.Basis.bindposes.Length + " bone weights=" + sourceCounts.Length);
            var expected = expectedLocal.Select(body.transform.localToWorldMatrix.MultiplyPoint3x4).ToArray();
            var reference = sourceHandle.ReferenceWorld(bodyHandle);
            check(Error(expected, reference.Positions.Select(MeshData.V).ToArray()) < 1e-6f, "shared skeleton reference handles reordered weighted bones and distinct reflected bind frames: error=" + Error(expected, reference.Positions.Select(MeshData.V).ToArray()).ToString("R") + " expected=" + expected[0].ToString("F7") + " actual=" + MeshData.V(reference.Positions[0]).ToString("F7"));
            var delta = Enumerable.Repeat(new V3(.001f, -.002f, .003f), weights.Length).ToArray();
            var roundtrip = sourceHandle.ReferenceDelta(bodyHandle, sourceHandle.ReferenceDelta(bodyHandle, delta, true), false);
            check(delta.Select((p, i) => (p - roundtrip[i]).Length).Max() < 1e-7f, "reference source delta inverse roundtrip handles rotation and nonuniform negative scale");
            a.localRotation = Quaternion.Euler(40, 15, -20);
            b.localPosition = new Vector3(.2f, -.1f, .3f);
            var moved = sourceHandle.ReferenceWorld(bodyHandle);
            check(reference.Positions.Select((p, i) => (p - moved.Positions[i]).Length).Max() == 0 && moved.Normals.All(n => n.IsFinite && Math.Abs(n.Length - 1) < 1e-5f), "reference bake frame is independent of animated bone pose and keeps finite unit normals");
        }
        finally
        {
            if (sourceHandle != null)
                sourceHandle.Dispose();
            if (bodyHandle != null)
                bodyHandle.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(bodyMesh);
            Object.DestroyImmediate(sourceMesh);
        }
    }
}
