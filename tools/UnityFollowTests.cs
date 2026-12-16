using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using FleshSqueeze.Editing;
using FleshSqueeze.Persistence;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityFollowTests
{
    sealed class Fixture : IDisposable
    {
        public readonly GameObject Root = new GameObject("Source follow fixture");
        public readonly Engine E = new Engine
        {
            GpuEnabled = false
        };
        public readonly History History = new History();
        public readonly SelectionSessions Selections = new SelectionSessions();
        public readonly MeshEditor Editor;
        public readonly Mesh BodyMesh, SourceMesh;
        public readonly Renderer BodyRenderer, SourceRenderer;
        public readonly MeshEntry SourceEntry;
        public readonly Material Material;
        public readonly Transform Bone;
        readonly string targetId, bindingId;
        public TargetRecord T
        {
            get
            {
                return E.State.Targets.Single(t => t.Id == targetId);
            }
        }

        public BindingRecord B
        {
            get
            {
                return E.State.Bindings.Single(b => b.Id == bindingId);
            }
        }

        public MeshHandle Body
        {
            get
            {
                return E.Target(T);
            }
        }

        public MeshHandle Source
        {
            get
            {
                return E.Source(SourceEntry);
            }
        }

        public Fixture(bool skinned = false)
        {
            BodyMesh = Grid(20, .12f, 0);
            SourceMesh = Grid(8, .06f, .003f);
            Material = new Material(Shader.Find("Standard"));
            var bg = new GameObject("body");
            bg.transform.SetParent(Root.transform);
            bg.AddComponent<MeshFilter>().sharedMesh = BodyMesh;
            BodyRenderer = bg.AddComponent<MeshRenderer>();
            BodyRenderer.sharedMaterial = Material;
            var sg = new GameObject("source");
            sg.transform.SetParent(Root.transform);
            if (skinned)
            {
                Bone = new GameObject("animated bone").transform;
                Bone.SetParent(Root.transform);
                SourceMesh.bindposes = new[]
                {
                    Matrix4x4.identity
                };
                SourceMesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, SourceMesh.vertexCount).ToArray();
                var smr = sg.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = SourceMesh;
                smr.bones = new[]
                {
                    Bone
                };
                smr.rootBone = Bone;
                SourceRenderer = smr;
            }
            else
            {
                sg.AddComponent<MeshFilter>().sharedMesh = SourceMesh;
                SourceRenderer = sg.AddComponent<MeshRenderer>();
            }

            SourceRenderer.sharedMaterial = Material;
            for (int i = 0; E.Catalog.Busy && i < 10000; i++)
                E.Catalog.Tick();
            SourceEntry = E.Catalog.Entries.Single(e => e.Renderer == SourceRenderer);
            var entry = E.Catalog.Entries.Single(e => e.Renderer == BodyRenderer);
            var target = new TargetRecord
            {
                Static = false,
                Mesh = entry.Locator.Copy()
            };
            E.State.Targets.Add(target);
            targetId = target.Id;
            var binding = new BindingRecord
            {
                TargetId = target.Id,
                Source = SourceEntry.Locator.Copy(),
                Owner = target.Mesh.Owner,
                Scope = "scene",
                Parameters = new Parameters
                {
                    Polynomial = false,
                    Exponent = 4,
                    Depth = .004f,
                    Transition = .012f,
                    Width = .015f,
                    Projection = .05f,
                    Smoothing = 0,
                    Iterations = 0
                },
                Follow = new FollowSettings
                {
                    Enabled = true,
                    Range = .06f,
                    Nodes = 32,
                    Preserve = .35f,
                    Thickness = 0,
                    MaxMove = .05f
                }
            };
            E.State.Bindings.Add(binding);
            bindingId = binding.Id;
            Editor = new MeshEditor(E, History, Selections);
        }

        public void Frame()
        {
            E.Frame();
            if (E.Follow.Error != null)
                throw new Exception(E.Follow.Error);
        }

        public void Dispose()
        {
            Editor.CancelSubdivision();
            E.Dispose();
            Object.DestroyImmediate(Root);
            Object.DestroyImmediate(BodyMesh);
            Object.DestroyImmediate(SourceMesh);
            Object.DestroyImmediate(Material);
        }
    }

    static Mesh Grid(int segments, float radius, float z)
    {
        var positions = new Vector3[(segments + 1) * (segments + 1)];
        var triangles = new List<int>();
        for (int y = 0; y <= segments; y++)
            for (int x = 0; x <= segments; x++)
                positions[y * (segments + 1) + x] = new Vector3((x * 2f / segments - 1) * radius, (y * 2f / segments - 1) * radius, z);
        for (int y = 0; y < segments; y++)
            for (int x = 0; x < segments; x++)
            {
                int a = y * (segments + 1) + x;
                triangles.AddRange(new[] { a, a + 1, a + segments + 2, a, a + segments + 2, a + segments + 1 });
            }

        var mesh = new Mesh
        {
            vertices = positions,
            triangles = triangles.ToArray()
        };
        mesh.RecalculateNormals();
        return mesh;
    }

    static float Error(V3[] a, V3[] b)
    {
        return a.Select((p, i) => (p - b[i]).Length).Max();
    }

    static V3[] ReferenceLive(Fixture f)
    {
        var inputs = new Dictionary<MeshHandle, FleshSqueeze.Geometry.Surface>
        {
            {
                f.Body,
                f.Body.Input
            }
        };
        var deltas = new Dictionary<MeshHandle, V3[]>
        {
            {
                f.Body,
                f.Body.DisplayPositions.Select((p, i) => p - f.Body.Input.Positions[i]).ToArray()
            }
        };
        return f.E.Follow.Reference(f.E.State, inputs, deltas)[f.Source].Select((d, i) => f.Source.Input.Positions[i] + d).ToArray();
    }

    static readonly List<string> detailEvidence = new List<string>();
    static V3[] FineExpected(Fixture f)
    {
        return FineExpected(f.Body, f.Source, f.B.Follow);
    }

    public static V3[] FineExpected(MeshHandle bodyHandle, MeshHandle sourceHandle, FollowSettings settings)
    {
        var bodyMatrix = bodyHandle.Renderer.transform.localToWorldMatrix;
        var normalMatrix = bodyMatrix.inverse.transpose;
        var body = new Surface(bodyHandle.Input.Positions.Select(p => MeshData.V(bodyMatrix.MultiplyPoint3x4(MeshData.V(p)))).ToArray(), bodyHandle.Input.Triangles, bodyHandle.Input.Normals.Select(p => MeshData.V(normalMatrix.MultiplyVector(MeshData.V(p)).normalized)).ToArray());
        var final = bodyHandle.DisplayPositions.Select(p => MeshData.V(bodyMatrix.MultiplyPoint3x4(MeshData.V(p)))).ToArray();
        var sourceMatrix = sourceHandle.Renderer.transform.localToWorldMatrix;
        var source = new Surface(sourceHandle.Input.Positions.Select(p => MeshData.V(sourceMatrix.MultiplyPoint3x4(MeshData.V(p)))).ToArray(), sourceHandle.Input.Triangles);
        var graph = new FollowGraph(source, sourceHandle.EditWeld, source.Positions.Length, 0);
        graph.Begin(source.Positions);
        graph.AddFields(null, null, null, 1);
        new FollowAttachment(graph.Nodes.Length).Project(graph, body, new Bvh(body), final, settings, null);
        graph.SetRigidGroups(new float[0][]);
        var exact = graph.Solve(0, 0, 0, 1, settings.MaxMove);
        var inverse = sourceMatrix.inverse;
        return Enumerable.Range(0, source.Positions.Length).Select(i => MeshData.V(inverse.MultiplyPoint3x4(MeshData.V(exact[graph.Logical[i]])))).ToArray();
    }

    static void SubdividedContacts(Action<bool, string> check, int level, bool gpu, bool frozen)
    {
        using (var f = new Fixture(level > 1))
        {
            string label = " level=" + level + " GPU=" + gpu + " static=" + frozen;
            var vertices = f.SourceMesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].z = 0;
            f.SourceMesh.vertices = vertices;
            f.T.Static = frozen;
            f.B.Follow.Nodes = 16;
            f.B.Follow.Preserve = f.B.Follow.Correction = 0;
            f.B.Follow.Iterations = 1;
            f.B.Parameters.Protection = true;
            var protection = f.E.EnsureField(null, f.Body);
            protection.Values = protection.Reference.Select(p => (float)(.45 * (1 + Math.Sin(p.X * 150) * Math.Sin(p.Y * 110)))).ToArray();
            f.B.ProtectionId = protection.Id;
            if (level == 3)
                f.Root.transform.localScale = new Vector3(-1.2f, .8f, 1.4f);
            if (f.Bone != null)
                f.Bone.localRotation = Quaternion.Euler(0, 0, 11);
            f.E.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            f.E.GpuEnabled = gpu;
            f.Frame();
            var before = (V3[])f.Source.DisplayPositions.Clone();
            var linear = before;
            var surface = f.Source.Rest;
            for (int step = 0; step < level; step++)
            {
                var plan = Subdivision.Build(surface, Enumerable.Range(0, surface.Triangles.Length / 3).ToArray());
                linear = plan.Expand(linear);
                surface = new Surface(plan.Expand(surface.Positions), plan.Triangles);
            }

            string context = "fine-source";
            f.Editor.StartSubdivision(new[] { new MeshEditor.SubdivisionRequest { Mesh = f.B.Source, Faces = Enumerable.Range(0, f.Source.Rest.Triangles.Length / 3).ToArray() } }, level, context);
            int ticks = 0;
            while (f.Editor.Building && ticks++ < 100000)
                f.Editor.TickSubdivision();
            if (!f.Editor.Prepared)
                throw new Exception("fine contact candidate did not finish: " + f.Editor.Status);
            f.Editor.CommitSubdivision(context);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            f.Frame();
            double refreshMs = watch.Elapsed.TotalMilliseconds;
            int count = f.Source.Basis.vertexCount;
            var output = (V3[])f.Source.DisplayPositions.Clone();
            float error = Error(output, FineExpected(f));
            check(f.E.GpuEnabled == gpu && error < 4e-6f, "subdivided source output matches actual-vertex body attachment rather than coarse controls" + label);
            check(f.E.Follow.Metrics.Single().DetailContacts == count && count == linear.Length, "fine contact count includes every added source vertex" + label);
            check(Error(output, linear) > 1e-5f, "new source vertices receive nonlinear deformation rather than interpolated old output" + label);
            using (var displayed = new MeshHandle(f.SourceRenderer))
            {
                displayed.Capture();
                check(Error(output, displayed.Input.Positions) < 4e-6f, "original renderer displays the fine follow result including inverse skin" + label);
            }

            if (frozen)
            {
                int version = f.Source.InputVersion;
                watch.Restart();
                for (int frame = 0; frame < 12; frame++)
                {
                    if (f.Bone != null)
                        f.Bone.localRotation = Quaternion.Euler(0, 0, 12 + frame);
                    f.Frame();
                    check(f.E.BodySolves == 0 && f.E.Follow.Solves == 0 && f.Source.InputVersion == version, "fine static follow does not solve or resample on bone-only motion" + label);
                }

                detailEvidence.Add("Static cached average ms=" + (watch.Elapsed.TotalMilliseconds / 12).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + label);
                if (f.Bone != null)
                    f.Bone.localRotation = Quaternion.Euler(0, 0, 11);
            }

            f.History.Undo();
            f.Frame();
            check(f.Source.Basis.vertexCount == vertices.Length && Error(f.Source.DisplayPositions, FineExpected(f)) < 4e-6f, "source undo resets contact and static caches to original topology" + label);
            f.History.Redo();
            f.Frame();
            check(f.Source.Basis.vertexCount == count && Error(f.Source.DisplayPositions, output) < 4e-6f, "source redo rebuilds fine contact at the restored topology" + label);
            var saved = new Store(f.E).Unpack(new Store(f.E).Pack(f.E.State));
            f.E.Release();
            f.E.State = saved;
            for (int i = 0; i < 100000 && f.E.State.Targets.Any(t => !f.E.Ready(t)); i++)
                f.E.Frame();
            f.Frame();
            check(f.Source.Basis.vertexCount == count && Error(f.Source.DisplayPositions, FineExpected(f)) < 4e-6f, "saved source subdivision rebuild restores fine-resolution follow" + label);
            detailEvidence.Add("Vertices=" + count + " error=" + error.ToString("G9", System.Globalization.CultureInfo.InvariantCulture) + " refresh ms=" + refreshMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + label);
        }
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (bool gpu in new[]
        {
            false,
            true
        }

        )
            foreach (bool frozen in new[]
            {
                false,
                true
            }

            )
                for (int level = 1; level <= 3; level++)
                    SubdividedContacts(check, level, gpu, frozen);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(UnityTestCompat.ReportDirectory, "follow-detail-native.txt"), new[] { "PASS Unity " + Application.unityVersion + " fine source follow: 1/2/3 subdivision, CPU/GPU, static/live, native display, inverse skin, undo/redo and saved rebuild.", "Exact-soft fixtures disable preserve/correction/material constraints to measure contact resolution independently; native identity uses test substitutes, real game acceptance remains pending." }.Concat(detailEvidence).ToArray());
        using (var f = new Fixture())
        {
            f.B.Follow.Enabled = false;
            f.Frame();
            var body = (V3[])f.Body.DisplayPositions.Clone();
            f.B.Follow.Enabled = true;
            f.Frame();
            var source = (V3[])f.Source.DisplayPositions.Clone();
            check(Error(source, f.Source.Input.Positions) > .001f, "source follows squeezed body");
            check(Error(body, f.Body.DisplayPositions) < 1e-8f, "source follow does not change original body math");
            for (int i = 0; i < 120; i++)
                f.Frame();
            check(Error(source, f.Source.DisplayPositions) < 1e-7f && Error(body, f.Body.DisplayPositions) < 1e-7f, "120 repeated frames have no source-to-body feedback drift");
            check(f.SourceRenderer.sharedMaterial == f.Material && f.SourceRenderer is MeshRenderer, "source keeps original renderer and material");
            f.B.Follow.Enabled = false;
            f.Frame();
            check(Error(f.Source.DisplayPositions, f.Source.Input.Positions) < 1e-7f, "disabling source follow restores native source input");
            f.B.Follow.Enabled = true;
            f.B.Parameters.Strength = 0;
            f.Frame();
            check(Error(f.Source.DisplayPositions, f.Source.Input.Positions) < 1e-7f, "zero body strength gives no source movement");
            f.B.Parameters.Strength = 1;
            f.SourceRenderer.enabled = false;
            f.Frame();
            check(f.E.Follow.Count == 0, "hidden source disables follow with binding visibility");
            f.B.IgnoreVisibility = true;
            f.Frame();
            check(Error(f.Source.DisplayPositions, f.Source.Input.Positions) > .001f, "ignore-visibility follows hidden source");
            f.SourceRenderer.enabled = true;
            f.E.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            f.E.GpuEnabled = true;
            f.Frame();
            check(f.E.GpuEnabled && Error(f.Source.DisplayPositions, source) < 3e-6f, "GPU body and CPU body drive equivalent source output");
            var t2 = new TargetRecord
            {
                Static = false,
                Mesh = f.SourceEntry.Locator.Copy()
            };
            f.E.State.Targets.Add(t2);
            f.Frame();
            check(Error(f.Source.DisplayPositions, source) < 3e-6f, "source can also be inactive target without losing follow output");
            f.E.State.Bindings.Add(new BindingRecord { TargetId = t2.Id, Source = f.T.Mesh.Copy(), Owner = t2.Mesh.Owner, Scope = "scene", Parameters = new Parameters { Depth = .001f, Projection = .05f }, Follow = new FollowSettings { Enabled = true, Range = .1f, Nodes = 32, Thickness = 0 } });
            f.Frame();
            var cycleBody = (V3[])f.Body.DisplayPositions.Clone();
            var cycleSource = (V3[])f.Source.DisplayPositions.Clone();
            f.E.State.Targets.Reverse();
            f.Frame();
            check(Error(cycleBody, f.Body.DisplayPositions) < 1e-6f && Error(cycleSource, f.Source.DisplayPositions) < 1e-6f, "cyclic dual-role meshes compose from frozen inputs independently of target order");
            for (int i = 0; i < 60; i++)
                f.Frame();
            check(Error(cycleBody, f.Body.DisplayPositions) < 1e-6f && Error(cycleSource, f.Source.DisplayPositions) < 1e-6f, "cyclic source follow has no frame feedback");
            int operations = f.T.Operations.Count;
            bool refused = false;
            try
            {
                f.Editor.Bake(f.T, f.B, true, false, "cyclic");
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }

            check(refused && f.T.Operations.Count == operations, "bake refuses changing active pressure input of another target atomically");
            t2.Limit = .0001f;
            f.E.Frame();
            check(Error(f.Source.DisplayPositions, f.Source.Input.Positions) <= .0001001f && f.E.Follow.Error != null && f.E.Follow.Error.Contains("上限"), "dual-role target cap pauses conflicting follow without shearing or exceeding body limit");
        }

        using (var f = new Fixture())
        {
            var p = f.BodyMesh.vertices;
            for (int i = 0; i < p.Length; i++)
                p[i].z += p[i].x * p[i].y * .8f;
            f.BodyMesh.vertices = p;
            f.BodyMesh.RecalculateNormals();
            f.Root.transform.localScale = new Vector3(-1.4f, .7f, 1.6f);
            f.Root.transform.localRotation = Quaternion.Euler(12, -9, 23);
            f.B.Follow.SetGap = true;
            f.B.Follow.Gap = .002f;
            f.Frame();
            var cpu = (V3[])f.Source.DisplayPositions.Clone();
            f.E.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            f.E.GpuEnabled = true;
            f.Frame();
            check(f.E.GpuEnabled && Error(cpu, f.Source.DisplayPositions) < 3e-6f, "curved negative-scale body contact, transformed normals and explicit gap agree on CPU/GPU");
        }

        using (var f = new Fixture())
        {
            f.Frame();
            var field = f.E.EnsureField(null, f.Source, .7f);
            f.B.Follow.FollowId = field.Id;
            field.Signature = "unmatched-source-topology";
            field.Reference = field.Reference.Select(p => p + new V3(4, 0, 0)).ToArray();
            var values = (float[])field.Values.Clone();
            var reference = (V3[])field.Reference.Clone();
            f.E.Frame();
            check(field.Paused && field.Values.SequenceEqual(values) && field.Reference.SequenceEqual(reference) && f.E.Follow.Error != null, "low-confidence source follow reprojection pauses and preserves original field");
            check(Error(f.Source.DisplayPositions, f.Source.Input.Positions) < 1e-7f, "invalid source field clears prior follow output without changing native input");
        }

        using (var f = new Fixture(true))
        {
            f.Root.transform.localScale = new Vector3(-1.2f, .8f, 1.4f);
            f.Bone.localPosition = new Vector3(.002f, -.001f, 0);
            f.Bone.localRotation = Quaternion.Euler(0, 0, 12);
            f.Frame();
            var expected = (V3[])f.Source.DisplayPositions.Clone();
            using (var native = new MeshHandle(f.SourceRenderer))
            {
                native.Capture();
                check(Error(expected, native.Input.Positions) < 2e-6f, "native skinned source displays posed follow with negative nonuniform scale");
            }

            var input = (V3[])f.Source.Input.Positions.Clone();
            for (int i = 0; i < 60; i++)
                f.Frame();
            check(Error(expected, f.Source.DisplayPositions) < 1e-6f && Error(input, f.Source.Input.Positions) < 1e-7f, "skinned source sampler remains independent of output");
            f.Bone.localRotation = Quaternion.Euler(0, 0, -18);
            f.Frame();
            check(Error(expected, f.Source.DisplayPositions) > .001f && f.E.Follow.Error == null, "skinned source follows current animation without stale attachments");
            f.E.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            f.E.GpuEnabled = true;
            f.Bone.localRotation = Quaternion.Euler(7, 3, 10);
            f.Frame();
            var gpuResult = (V3[])f.Source.DisplayPositions.Clone();
            using (var native = new MeshHandle(f.SourceRenderer))
            {
                native.Capture();
                check(Error(f.Source.DisplayPositions, native.Input.Positions) < 2e-6f && f.E.GpuEnabled, "GPU body and contact path refreshes source inverse skin under animated nonuniform transforms");
            }

            f.Source.Capture(false);
            f.Source.Apply(gpuResult.Select((p, i) => p - f.Source.Input.Positions[i]).ToArray());
            using (var native = new MeshHandle(f.SourceRenderer))
            {
                native.Capture();
                check(Error(gpuResult, native.Input.Positions) < 2e-6f, "CPU output after GPU-only capture lazily prepares current inverse skin");
            }

            f.E.GpuEnabled = false;
            f.Frame();
            check(Error(gpuResult, f.Source.DisplayPositions) < 3e-6f, "animated skinned source GPU-driven path agrees with CPU fallback");
        }

        using (var f = new Fixture())
        {
            var paint = new PaintSession(f.E, f.History, f.Selections);
            foreach (var kind in new[]
            {
                PaintField.Follow,
                PaintField.Rigidity,
                PaintField.Fixed
            }

            )
            {
                paint.Begin(f.B, kind, true);
                paint.Fill(.4f);
                string id = paint.Field.Id;
                check(paint.Handle == f.Source && f.E.State.Field(id).Values.All(v => Math.Abs(v - .4f) < 1e-6f), "source author field fill: " + kind);
                paint.Dispose();
                f.History.Undo();
                check(f.E.State.Field(id).Values.All(v => v == (kind == PaintField.Follow ? 1 : 0)), "source author field undo: " + kind);
                f.History.Redo();
            }

            f.B.Follow.Groups.Add(new RigidRegion { MaskId = f.B.Follow.RigidityId });
            var sourceTarget = new TargetRecord
            {
                Static = false,
                Mesh = f.SourceEntry.Locator.Copy()
            };
            f.E.State.Targets.Add(sourceTarget);
            int n = f.Source.Rest.Positions.Length;
            f.Editor.Subdivide(sourceTarget, new[] { 0, 1 }, 2);
            f.Frame();
            check(f.Source.Rest.Positions.Length > n && f.B.Follow.FieldIds().All(id => f.E.State.Field(id).Values.Length == f.Source.Rest.Positions.Length), "source follow masks and rigid group fields map across two subdivision levels");
            f.History.Undo();
            f.Frame();
            check(f.Source.Rest.Positions.Length == n && f.B.Follow.FieldIds().All(id => f.E.State.Field(id).Values.Length == n), "source topology undo restores every follow field");
            f.History.Redo();
            f.Frame();
            f.Editor.Restore(f.E.State.Targets.Single(t => t.Id == sourceTarget.Id), false);
            f.Frame();
            check(f.Source.Rest.Positions.Length == n, "source topology restore retains mapped follow fields");
        }

        foreach (bool blend in new[]
        {
            false,
            true
        }

        )
            foreach (bool all in new[]
            {
                false,
                true
            }

            )
                using (var f = new Fixture())
                {
                    var second = new BindingRecord
                    {
                        TargetId = f.T.Id,
                        Source = f.B.Source.Copy(),
                        Scope = "scene",
                        Owner = f.B.Owner,
                        Parameters = f.B.Parameters.Copy(),
                        Follow = new FollowSettings
                        {
                            Enabled = true,
                            Range = .06f,
                            Nodes = 32,
                            Thickness = 0
                        }
                    };
                    second.Parameters.Strength = .4f;
                    f.E.State.Bindings.Add(second);
                    f.Frame();
                    var body = (V3[])f.Body.DisplayPositions.Clone();
                    var source = (V3[])f.Source.DisplayPositions.Clone();
                    check(Error(source, ReferenceLive(f)) < 1e-6f, "fresh reference follower agrees with current live output");
                    var solveMethod = typeof(MeshEditor).GetMethod("SolveReference", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var refBefore = f.Body.ReferenceSurface();
                    var refGoal = (V3[])solveMethod.Invoke(f.Editor, new object[] { f.T, refBefore, f.E.State.Bindings.ToArray() });
                    var sourceGoal = f.E.Follow.Reference(f.E.State, new Dictionary<MeshHandle, FleshSqueeze.Geometry.Surface> { { f.Body, refBefore } }, new Dictionary<MeshHandle, V3[]> { { f.Body, refGoal } })[f.Source].Select((d, i) => d + f.Source.Input.Positions[i]).ToArray();
                    check(Error(sourceGoal, source) < 1e-6f, "bake reference inputs agree before bake " + Error(sourceGoal, source));
                    f.Editor.Bake(f.T, f.B, all, blend, "FollowBake");
                    f.Frame();
                    var refAfter = f.Body.ReferenceSurface();
                    var refLive = (V3[])solveMethod.Invoke(f.Editor, new object[] { f.T, refAfter, f.E.State.Bindings.Where(b => b.Enabled).ToArray() });
                    var afterGoal = f.E.Follow.Reference(f.E.State, new Dictionary<MeshHandle, FleshSqueeze.Geometry.Surface> { { f.Body, refAfter } }, new Dictionary<MeshHandle, V3[]> { { f.Body, refLive } })[f.Source].Select((d, i) => d + f.Source.Input.Positions[i]).ToArray();
                    check(Error(afterGoal, source) < 4e-6f, "bake replayed reference agrees with desired " + Error(afterGoal, source) + " input " + Error(refAfter.Positions, f.Body.Input.Positions) + " live " + Error(refLive, f.Body.DisplayPositions.Select((p, i) => p - f.Body.Input.Positions[i]).ToArray()));
                    check(f.E.State.SourceBakes.Count == 1 && Error(body, f.Body.DisplayPositions) < 4e-6f && Error(source, f.Source.DisplayPositions) < 4e-6f, "paired bake preserves body and source reference output: blend=" + blend + " all=" + all + " layers=" + f.E.State.SourceBakes.Count + " body=" + Error(body, f.Body.DisplayPositions) + " source=" + Error(source, f.Source.DisplayPositions) + " reference/runtime=" + Error(ReferenceLive(f), f.Source.DisplayPositions) + " " + f.Editor.Status);
                    f.E.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
                    f.E.GpuEnabled = true;
                    f.Frame();
                    check(f.E.GpuEnabled && Error(source, f.Source.DisplayPositions) < 5e-6f, "paired baked source layer plus remaining live GPU output agrees with CPU reference");
                    f.E.GpuEnabled = false;
                    check(all || f.E.State.Bindings.Single(b => b.Id == second.Id).Enabled, "partial paired bake leaves remaining source enabled");
                    f.History.Undo();
                    f.Frame();
                    check(f.E.State.SourceBakes.Count == 0 && Error(source, f.Source.DisplayPositions) < 4e-6f, "paired bake undo restores live source");
                    f.History.Redo();
                    f.Frame();
                    var saved = DocumentCodec.Encode(f.E.State);
                    f.E.Release();
                    f.E.State = DocumentCodec.Decode(saved);
                    UnityRebuildTests.Ready(f.E);
                    check(Error(source, f.Source.DisplayPositions) < 4e-6f && Error(body, f.Body.DisplayPositions) < 4e-6f, "paired bake reload retains source and body");
                    if (blend && all)
                    {
                        var layer = f.E.State.SourceBakes[0];
                        var signature = layer.Signature;
                        var bakedBody = (V3[])f.Body.DisplayPositions.Clone();
                        layer.Signature = "different-source-mesh";
                        f.E.Frame();
                        check(f.E.Follow.Error != null && f.E.State.SourceBakes.Contains(layer) && Error(bakedBody, f.Body.DisplayPositions) < 1e-7f && Error(f.Source.Input.Positions, f.Source.DisplayPositions) < 1e-7f, "mismatched source bake is retained and paused while body bake remains intact");
                        layer.Signature = signature;
                        f.Frame();
                        check(Error(source, f.Source.DisplayPositions) < 4e-6f, "matching source bake resumes without losing saved layer");
                        f.T.Operations.Last().Weight = 0;
                        f.Frame();
                        check(Error(f.Source.DisplayPositions, f.Source.Input.Positions) < 2e-6f, "body blendshape zero weight also disables baked source layer");
                        f.T.Operations.Last().Weight = 50;
                        f.Frame();
                        var half = source.Select((p, i) => (p + f.Source.Input.Positions[i]) * .5f).ToArray();
                        check(Error(half, f.Source.DisplayPositions) < 2e-6f, "body blendshape weight scales baked source layer");
                        f.T.Operations.Last().Weight = 100;
                        f.Frame();
                        var st = new TargetRecord
                        {
                            Static = false,
                            Mesh = f.SourceEntry.Locator.Copy()
                        };
                        f.E.State.Targets.Add(st);
                        f.Editor.Subdivide(st, new[] { 0, 1 }, 1);
                        f.Frame();
                        check(f.E.State.SourceBakes[0].Delta.Length == f.Source.Rest.Positions.Length && f.E.State.SourceBakes[0].Signature == f.Source.Signature, "source bake layer maps through later subdivision");
                        f.History.Undo();
                        f.Frame();
                        check(Error(source, f.Source.DisplayPositions) < 4e-6f, "source layer topology undo returns original baked shape");
                    }
                }
    }
}
