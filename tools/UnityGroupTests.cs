using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Geometry;
using FleshSqueeze.Persistence;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityGroupTests
{
    sealed class Fixture : IDisposable
    {
        public readonly GameObject Root = new GameObject("Source group fixture");
        public readonly Engine Engine = new Engine
        {
            GpuEnabled = false
        };
        public readonly History History = new History();
        public readonly SelectionSessions Selections = new SelectionSessions();
        public readonly Mesh Mesh;
        public readonly MeshEntry Body;
        public readonly MeshEntry[] Sources;
        public readonly Camera Camera;
        public readonly List<Transform> Bones = new List<Transform>();
        public readonly MeshEditor Editor;
        public readonly PaintSession Paint;
        public readonly string BindingId, TargetId;
        public BindingRecord Binding => Engine.State.Bindings.Find(b => b.Id == BindingId);
        public TargetRecord Target => Engine.State.Targets.Find(t => t.Id == TargetId);
        public MeshLocator[] Locators => new[]
        {
            Target.Mesh,
            Binding.Source,
            Binding.Variants[0].Mesh
        };

        public Fixture(bool skinned = false, bool gpu = false, bool character = false, bool dense = false)
        {
            if (character)
                Root.AddComponent<ChaControl>();
            Engine.GpuEnabled = gpu;
            Engine.GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            Mesh = new Mesh
            {
                name = "group attributes",
                vertices = new[]
                {
                    new Vector3(-.08f, -.08f, 0),
                    new Vector3(.08f, -.08f, 0),
                    new Vector3(.08f, .08f, 0),
                    new Vector3(-.08f, .08f, 0)
                },
                triangles = new[]
                {
                    0,
                    2,
                    1,
                    0,
                    3,
                    2
                }
            };
            Mesh.RecalculateNormals();
            Mesh.colors = Enumerable.Repeat(Color.cyan, 4).ToArray();
            Mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), 4).ToArray();
            for (int channel = 0; channel < UnityMeshApi.UvChannels; channel++)
                Mesh.SetUVs(channel, Mesh.vertices.Select(p => new Vector4(p.x, p.y, channel, 1)).ToList());
            Mesh.AddBlendShapeFrame("native", 40, Enumerable.Repeat(new Vector3(0, .001f, 0), 4).ToArray(), new Vector3[4], new Vector3[4]);
            Mesh.AddBlendShapeFrame("native", 100, Enumerable.Repeat(new Vector3(0, .002f, 0), 4).ToArray(), new Vector3[4], new Vector3[4]);
            if (skinned)
            {
                Mesh.bindposes = Enumerable.Repeat(Matrix4x4.identity, dense ? 8 : 1).ToArray();
                if (dense)
                {
                    var weights = new BoneInfluence[16];
                    for (int v = 0; v < 4; v++)
                        for (int j = 0; j < 4; j++)
                            weights[v * 4 + j] = new BoneInfluence { boneIndex = (v % 2 == 0 ? 0 : 4) + j, weight = new[] { .4f, .3f, .2f, .1f }[j] };
                    UnityMeshApi.WriteBones(Mesh, new byte[] { 4, 4, 4, 4 }, weights);
                }
                else
                    Mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 4).ToArray();
            }

            var renderers = new List<Renderer>();
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject(character && i > 0 ? "cloth source " + i : "group mesh " + i);
                go.transform.SetParent(Root.transform);
                go.transform.localPosition = new Vector3(0, 0, -.004f * i);
                if (skinned)
                {
                    var skinBones = new Transform[dense ? 8 : 1];
                    for (int j = 0; j < skinBones.Length; j++)
                    {
                        skinBones[j] = new GameObject("bone " + i + ":" + j).transform;
                        skinBones[j].SetParent(go.transform, false);
                        Bones.Add(skinBones[j]);
                    }
                    var renderer = go.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = Mesh;
                    renderer.bones = skinBones;
                    renderer.rootBone = skinBones[0];
                    renderer.updateWhenOffscreen = true;
                    renderers.Add(renderer);
                }
                else
                {
                    go.AddComponent<MeshFilter>().sharedMesh = Mesh;
                    renderers.Add(go.AddComponent<MeshRenderer>());
                }
            }

            Engine.Catalog.Refresh();
            while (Engine.Catalog.Busy)
                Engine.Catalog.Tick();
            Body = Engine.Catalog.Entries.Single(e => e.Renderer == renderers[0]);
            Sources = renderers.Skip(1).Select(r => Engine.Catalog.Entries.Single(e => e.Renderer == r)).ToArray();
            var binding = Engine.AddGroup(Body, Sources);
            BindingId = binding.Id;
            TargetId = binding.TargetId;
            binding.Follow.Enabled = false;
            binding.SynchronizeGroupParameters();
            for (int part = 0; part < 2; part++)
                foreach (var kind in new[]
                {
                    PaintField.Follow,
                    PaintField.Rigidity,
                    PaintField.Fixed
                }

                )
                    binding.SetField(kind, part, Engine.EnsureField(null, Engine.Source(Sources[part]), kind == PaintField.Follow ? 1 : 0).Id);
            Engine.Frame();
            var cameraGo = new GameObject("Group camera");
            cameraGo.transform.SetParent(Root.transform);
            Camera = cameraGo.AddComponent<Camera>();
            Camera.transform.position = new Vector3(0, 0, -1);
            Camera.orthographic = true;
            Camera.orthographicSize = .15f;
            Camera.aspect = 1;
            Camera.pixelRect = new Rect(0, 0, 512, 512);
            Paint = new PaintSession(Engine, History, Selections);
            Editor = new MeshEditor(Engine, History, Selections);
        }

        public Vector2 Screen(Vector3 p) => Camera.WorldToScreenPoint(p);
        public void Box(Vector2 a, Vector2 b, bool control = false)
        {
            Paint.Gesture = 1;
            Paint.Process(Camera, new AuthorInput { Position = a, Down = true, Held = true });
            Paint.Process(Camera, new AuthorInput { Position = b, Held = true, Control = control });
            Paint.Process(Camera, new AuthorInput { Position = b, Up = true });
        }

        public void Build()
        {
            int ticks = 0;
            while (Editor.Building && ticks++ < 100000)
                Editor.TickSubdivision();
            if (!Editor.Prepared)
                throw new Exception("group candidate did not finish: " + Editor.Status);
        }

        public MeshEditor.SubdivisionRequest[] Requests(int count = 3)
        {
            return Locators.Take(count).Select(m => new MeshEditor.SubdivisionRequest { Mesh = m, Faces = new[] { 0 } }).ToArray();
        }

        public void Dispose()
        {
            Paint.Dispose();
            Editor.CancelSubdivision();
            History.Clear();
            Engine.Dispose();
            Object.DestroyImmediate(Root);
            Object.DestroyImmediate(Mesh);
        }
    }

    public static void Run(Action<bool, string> check)
    {
        GroupBinding(check);
        OwnershipAndRepair(check);
        ParameterGesture(check);
        foreach (bool gpu in new[] { false, true }) RigidDiagnostics(check, gpu);
        GroupSelection(check);
        for (int level = 1; level <= 3; level++)
        {
            GroupSubdivision(check, level);
            GroupSubdivision(check, level, true);
            GroupSubdivision(check, level, cuts: true);
            GroupSubdivision(check, level, true, true);
        }
        GroupModes(check);
        GroupFailure(check);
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
            {
                GroupSkinnedBake(check, gpu, blend);
                GroupFineContacts(check, gpu, blend);
            }
    }

    static void RigidDiagnostics(Action<bool, string> check, bool gpu)
    {
        foreach (var algorithm in new[] { FollowAlgorithm.GlobalShell, FollowAlgorithm.LegacyGraph })
        using (var f = new Fixture(true, gpu))
        {
            f.Binding.Follow.Enabled = true; f.Binding.Follow.Algorithm = algorithm;
            f.Binding.SynchronizeGroupParameters();
            var rigidity = f.Engine.State.Field(f.Binding.Follow.RigidityId);
            for (int i = 0; i < rigidity.Values.Length; i++) rigidity.Values[i] = 1;
            f.Engine.State.Field(f.Binding.Follow.FollowId).Values[0] = 0;
            f.Engine.Frame();
            var source = f.Engine.Source(f.Sources[0]);
            check(f.Engine.Follow.RigidVertices(source, false).Length == 4, "applied rigid-region diagnostics GPU=" + gpu + " algorithm=" + algorithm);
            check(f.Engine.Follow.RigidVertices(source, true).Length == (algorithm == FollowAlgorithm.LegacyGraph ? 4 : 0), "Global Shell zero follow disables attachment; only Legacy treats it as whole-region pin GPU=" + gpu);
            check(f.Engine.Follow.RigidVertices(f.Engine.Source(f.Sources[1]), false).Length == 0, "independent group member keeps soft diagnostics GPU=" + gpu);
            if (algorithm == FollowAlgorithm.LegacyGraph) check(f.Engine.Follow.Diagnostic(f.BindingId).Contains("锁定 1"), "Legacy retains original pinned-group diagnostics");
            else
            {
                var fixedField = f.Engine.State.Field(f.Binding.Follow.FixedId); fixedField.Values[0] = 1; fixedField.Revision++;
                f.Engine.Frame();
                check(f.Engine.Follow.RigidVertices(source, true).Length == 4, "Global Shell diagnostic shows rigid region containing a true fixed anchor GPU=" + gpu);
            }
            check(f.Engine.Follow.Diagnostic(f.BindingId, f.Sources[0].Renderer).Contains(f.Sources[0].Renderer.name) && !f.Engine.Follow.Diagnostic(f.BindingId, f.Sources[0].Renderer).Contains(f.Sources[1].Renderer.name), "selected member residuals exclude other group members GPU=" + gpu);
        }
    }

    static void OwnershipAndRepair(Action<bool, string> check)
    {
        using (var f = new Fixture(character: true))
        {
            var store = new Store(f.Engine);
            check(f.Binding.AutomaticScope && f.Binding.Scope == "coordinate" && f.Binding.Follow.StableContact && f.Binding.Follow.BalancedConstraints, "new character clothing group uses automatic coordinate ownership and enhanced follow defaults");
            var scene = new GameObject("external source");
            try
            {
                scene.AddComponent<MeshFilter>().sharedMesh = f.Mesh;
                var renderer = scene.AddComponent<MeshRenderer>();
                f.Engine.Catalog.Refresh();
                while (f.Engine.Catalog.Busy) f.Engine.Catalog.Tick();
                var entry = f.Engine.Catalog.Entries.Single(e => e.Renderer == renderer);
                f.Editor.Graph("join scene member", () => f.Engine.AddGroupMembers(f.Binding, new[] { entry }), f.Target.Mesh.Key);
                check(f.Binding.Scope == "scene" && store.Character(f.Binding.Owner, true).Bindings.Count == 0, "external source promotes automatic group and removes coordinate-owned binding");
                f.Editor.Graph("remove scene member", () => f.Engine.RemoveGroupMember(f.Binding, 2), f.Target.Mesh.Key);
                check(f.Binding.Scope == "coordinate" && store.Character(f.Binding.Owner, true).Bindings.Count == 1, "removing last external source returns automatic ownership to coordinate card");
                f.History.Undo();
                check(f.Binding.Scope == "scene" && f.Binding.Variants.Count == 2, "ownership and membership undo together");
                f.History.Redo();
                f.Binding.AutomaticScope = false;
                f.Binding.Scope = "scene";
                f.Editor.Graph("manual member removal", () => f.Engine.RemoveGroupMember(f.Binding, 1), f.Target.Mesh.Key);
                check(f.Binding.Scope == "scene" && !f.Binding.AutomaticScope, "manual save ownership survives removing clothing members");
                var legacy = DocumentCodec.Decode(DocumentCodec.Encode(f.Engine.State));
                check(!legacy.Bindings[0].AutomaticScope, "manual ownership remains explicit on save roundtrip");
                f.History.Undo();
                string id = f.Binding.Variants[0].PressureId;
                f.Binding.Variants[0].Mesh.Path = "missing mesh";
                f.Engine.Invalidate();
                f.Engine.Frame();
                check(f.Engine.BindingStatus(f.Binding).Contains("1/2") && f.Engine.BindingStatus(f.Binding, true).Contains("缺失成员") && f.Engine.BodySolves == 0, "missing group member is named and pauses entire group without deleting fields");
                f.Editor.Graph("repair source", () => f.Engine.ReplaceGroupMember(f.Binding, 1, f.Sources[1]), f.Target.Mesh.Key);
                f.Engine.Frame();
                check(f.Binding.Variants[0].PressureId == id && f.Engine.BindingStatus(f.Binding).Contains("2/2") && f.Engine.State.Field(id).Values.All(v => v == 1), "rebind restores same-mesh member while retaining field identity and data");
                f.History.Undo();
                check(f.Engine.BindingStatus(f.Binding).Contains("1/2"), "rebind undo returns missing locator without discarding data");
                using (var view = new WorkspaceView())
                {
                    view.SetSourceReplacement(true);
                    check(view.Root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Any(t => t.text == "确认重新绑定此成员"), "repair picker clearly labels single-member rebind");
                    view.SetSourceReplacement(false);
                    check(view.Root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Any(t => t.text == "建立来源组并绑定目标"), "normal picker restores group creation labels");
                }
            }
            finally { Object.DestroyImmediate(scene); }
        }
    }

    static void ParameterGesture(Action<bool, string> check)
    {
        using (var f = new Fixture())
        using (var view = new WorkspaceView())
        {
            var edits = new ParameterEdits();
            Action commit = () =>
            {
                foreach (var change in edits.Commit(f.Engine.State))
                {
                    var value = change;
                    f.History.Add(value.Label, () => value.Apply(f.Engine.State, false), () => value.Apply(f.Engine.State, true));
                }
            };
            var form = new UiForm(view.Kit, view.DetailContent, null, commit);
            form.Number("draft depth", () => edits.Body(f.Binding).Depth, v => edits.Edit(f.Binding, p => p.Depth = v, false), 0, .05f);
            form.Finish();
            var slider = view.DetailContent.GetComponentInChildren<UnityEngine.UI.Slider>();
            var depth = f.Binding.Parameters.Depth;
            int refreshes = f.Engine.Static.Refreshes;
            f.History.Clear();
            var samples = new SampleWindow();
            int gc = GC.CollectionCount(0);
            for (int i = 1; i <= 100; i++)
            {
                slider.onValueChanged.Invoke(depth + i * .00001f);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                f.Engine.Frame();
                watch.Stop();
                samples.Add(watch.Elapsed.TotalMilliseconds);
                check(f.Engine.BodySolves == 0, "actual slider sample keeps static output cached " + i);
            }
            check(f.Binding.Parameters.Depth == depth && edits.Pending && f.Engine.Static.Refreshes == refreshes, "continuous slider drag previews draft values without repeated deformation");
            slider.GetComponent<UiRelease>().OnPointerUp(null);
            f.Engine.Frame();
            check(!edits.Pending && f.Binding.Parameters.Depth > depth && f.Engine.Static.Refreshes == refreshes + 1 && f.History.Status == "1 / 1", "actual UGUI pointer release commits once with one static refresh and one history record");
            f.History.Undo();
            check(f.Binding.Parameters.Depth == depth, "slider release undo restores pre-gesture parameters");
            f.History.Redo();
            check(f.Binding.Parameters.Depth > depth, "slider release redo restores committed parameters");
            Debug.Log("PARAMETER DRAG 100 samples: " + samples.Report() + " / Gen0=" + (GC.CollectionCount(0) - gc) + " / refreshes=1");
        }
    }

    static void GroupFineContacts(Action<bool, string> check, bool gpu, bool blend)
    {
        using (var f = new Fixture(true, gpu))
        {
            foreach (var entry in f.Sources)
                entry.Renderer.transform.localPosition = Vector3.zero;
            var requests = f.Requests();
            foreach (var request in requests)
                request.Faces = new[]
                {
                    0,
                    1
                };
            f.Editor.StartSubdivision(requests, 3, "fine-group");
            f.Build();
            f.Editor.CommitSubdivision("fine-group");
            var body = f.Engine.Target(f.Target);
            var protection = f.Engine.EnsureField(null, body);
            protection.Values = protection.Reference.Select(p => (float)(.4 * (1 + Math.Sin(p.X * 90) * Math.Cos(p.Y * 70)))).ToArray();
            f.Binding.ProtectionId = protection.Id;
            f.Binding.Parameters.Protection = true;
            f.Binding.Follow.Enabled = true;
            f.Binding.Follow.Nodes = 16;
            f.Binding.Follow.Preserve = f.Binding.Follow.Correction = f.Binding.Follow.Thickness = 0;
            f.Binding.Follow.Iterations = 1;
            f.Binding.SynchronizeGroupParameters();
            f.Engine.Frame();
            check(f.Engine.Follow.Error == null && f.Engine.GpuEnabled == gpu && f.Engine.Follow.Count == 2 && f.Engine.Follow.Metrics.All(m => m.DetailContacts == 81), "both subdivided group members use actual-vertex contacts GPU=" + gpu);
            foreach (var entry in f.Sources)
            {
                var h = f.Engine.Source(entry);
                var expected = UnityFollowTests.FineExpected(body, h, f.Binding.Follow);
                check(h.DisplayPositions.Zip(expected, (a, b) => (a - b).Length).Max() < 4e-6f, "shared group settings retain fine per-member follow GPU=" + gpu);
            }

            var expectedOutputs = f.Sources.Select(e => (V3[])f.Engine.Source(e).DisplayPositions.Clone()).ToArray();
            f.Editor.Bake(f.Target, f.Binding, true, blend, "FineGroupBake");
            f.Engine.Frame();
            check(f.Engine.State.SourceBakes.Count == 2 && f.Engine.State.SourceBakes.All(b => b.Delta.Length == 81), "fine source group reference bake includes every subdivision vertex GPU=" + gpu + " blend=" + blend);
            for (int i = 0; i < f.Sources.Length; i++)
                check(f.Engine.Source(f.Sources[i]).DisplayPositions.Zip(expectedOutputs[i], (a, b) => (a - b).Length).Max() < 5e-6f, "paired source bake retains fine group deformation GPU=" + gpu + " blend=" + blend);
            f.History.Undo();
            f.Engine.Frame();
            check(f.Binding.Enabled && f.Engine.State.SourceBakes.Count == 0 && f.Engine.Follow.Metrics.All(m => m.DetailContacts == 81), "undo fine group bake resumes editable fine contact GPU=" + gpu);
        }
    }

    static void GroupBinding(Action<bool, string> check)
    {
        using (var f = new Fixture())
        {
            var b = f.Binding;
            check(f.Engine.State.Bindings.Count == 1 && b.SourceGroup && b.Variants.Count == 1, "multiple sources form exactly one logical group binding");
            check(b.PressureId != b.Variants[0].PressureId && b.Follow.FollowId != b.Variants[0].Follow.FollowId, "group fields belong to each actual mesh");
            string field = b.Variants[0].Follow.FollowId;
            b.Follow.Strength = .43f;
            b.Follow.Preserve = .78f;
            b.SynchronizeGroupParameters();
            check(b.Variants[0].Follow.Strength == .43f && b.Variants[0].Follow.Preserve == .78f && b.Variants[0].Follow.FollowId == field, "group coefficients sync without copying field IDs");
            f.Engine.State.Field(b.PressureId).Values[0] = .2f;
            check(f.Engine.State.Field(b.Variants[0].PressureId).Values.All(v => v == 1), "painting one source never rewrites another group member");
            f.Engine.Frame();
            var state = f.Engine.Bindings[b.Id];
            check(state.Source.Positions.Length == 8 && state.Source.Triangles.Length == 12 && f.Engine.BodySolves == 1, "group combines source geometry into one solve instead of additive member solves");
            var restored = DocumentCodec.Decode(DocumentCodec.Encode(f.Engine.State));
            check(restored.Bindings[0].SourceGroup && restored.Bindings[0].Variants[0].Follow.Strength == .43f, "source group protocol roundtrip preserves shared parameters");
            bool duplicate = false;
            try
            {
                f.Editor.Graph("invalid duplicate", () => f.Engine.AddGroupMembers(f.Binding, new[] { f.Sources[0] }), f.Target.Mesh.Key);
            }
            catch (InvalidOperationException)
            {
                duplicate = true;
            }

            check(duplicate && f.Binding.Variants.Count == 1, "duplicate group membership rejected atomically");
            f.Editor.Graph("remove primary", () => f.Engine.RemoveGroupMember(f.Binding, 0), f.Target.Mesh.Key);
            check(f.Binding.Variants.Count == 0 && f.Binding.Source.Key == f.Sources[1].Key && f.Binding.Follow.FollowId == field, "removing primary promotes a member with its own fields intact");
            f.History.Undo();
            check(f.Binding.Variants.Count == 1 && f.Binding.Source.Key == f.Sources[0].Key, "group membership removal is reversible");
            var choices = WorkspaceView.SourceRows(f.Engine.Catalog, f.Sources, new HashSet<string>(f.Sources.Select(e => e.Key)), "group mesh", new HashSet<string>(), _ =>
            {
            }, _ =>
            {
            });
            check(choices.Count(c => c.Selected) == 2 && choices.Where(c => c.Selected).All(c => c.Title.StartsWith("☑")), "virtual source candidate rows show simultaneous checked members");
        }
    }

    static void GroupSelection(Action<bool, string> check)
    {
        using (var f = new Fixture())
        using (var overlay = new Overlay
        {
            Paint = f.Paint
        }

        )
        {
            f.Paint.BeginSelection(f.Locators, true);
            f.Paint.SetFaces(true);
            f.History.Clear();
            var lo = f.Screen(new Vector3(-.1f, -.1f, 0));
            var hi = f.Screen(new Vector3(.1f, .1f, 0));
            f.Box(lo, hi);
            var members = f.Paint.Members.ToArray();
            check(members.Length == 3 && members[0].State.Mask.Indices.Count == 0 && members[1].State.Mask.Indices.Count == 0 && members[2].State.Mask.Indices.Count == 2, "group visible box selects only front mesh, including mutual occlusion");
            check(f.History.Status == "1 / 1", "group selection adds one history command");
            f.Paint.BackFaces = true;
            f.Box(hi, lo);
            check(members.All(p => p.State.Mask.Indices.Count == 2), "group through box selects each mesh using independent masks");
            f.History.Undo();
            check(members[0].State.Mask.Indices.Count == 0 && members[2].State.Mask.Indices.Count == 2, "group box undo restores every mesh together");
            f.History.Redo();
            check(members.All(p => p.State.Mask.Indices.Count == 2), "group box redo restores every mesh together");
            f.Paint.SetFaces(false);
            check(members.All(p => !p.Faces && p.State.Mask.Indices.Count == 4), "group face to vertex conversion applies to all meshes");
            f.History.Undo();
            check(members.All(p => p.Faces && p.State.Mask.Indices.Count == 2), "group conversion undo is one command");
            f.Paint.SelectCommand(0);
            f.History.Clear();
            f.Paint.Gesture = 2;
            f.Paint.Radius = .2f;
            f.Paint.HalfDepth = .02f;
            f.Paint.FollowRadius = false;
            var center = f.Screen(Vector3.zero);
            f.Paint.Process(f.Camera, new AuthorInput { Position = center, Down = true, Held = true });
            f.Paint.Process(f.Camera, new AuthorInput { Position = center, Up = true });
            check(members.All(p => p.State.Mask.Indices.Count == 2), "one through brush anchor selects multiple meshes within normal depth");
            f.Paint.SelectCommand(0);
            f.Paint.BackFaces = false;
            f.Paint.Process(f.Camera, new AuthorInput { Position = center, Down = true, Held = true });
            f.Paint.Process(f.Camera, new AuthorInput { Position = center, Up = true });
            check(members[0].State.Mask.Indices.Count == 0 && members[1].State.Mask.Indices.Count == 0 && members[2].State.Mask.Indices.Count == 2, "visible group brush honors cross mesh occlusion");
            f.Paint.BackFaces = true;
            f.Paint.SelectCommand(1);
            f.History.Clear();
            f.Box(lo, hi, true);
            check(members.All(p => p.State.Mask.Indices.Count == 2) && f.History.Status == "0 / 0", "camera takeover cancels every pending group box");
            overlay.Handle = f.Paint.Handle;
            overlay.Values = new float[4];
            overlay.CaptureGroup();
            overlay.UpdateMeshes();
            check(overlay.GroupLayerCount == 2, "group selection renders separate cached layers for all members");
            f.Paint.Dispose();
            overlay.SyncAuthor();
            check(overlay.GroupLayerCount == 0, "exiting group edit releases additional debug layers");
            f.Paint.BeginSelection(new[] { f.Binding.Source, f.Binding.Variants[0].Mesh }, true);
            check(f.Paint.MeshCount == 2 && f.Paint.Members.All(p => p.Locator.Key != f.Target.Mesh.Key), "source only edit excludes target and keeps saved session masks");
        }
    }

    static void GroupSubdivision(Action<bool, string> check, int levels, bool dense = false, bool cuts = false)
    {
        using (var f = new Fixture(skinned: dense, dense: dense))
        {
            foreach (var mesh in f.Locators)
            {
                var mask = new SelectionMask
                {
                    Faces = true
                };
                mask.Indices.Add(0);
                f.Selections.Set(f.Selections.Key(f.Engine, mesh), f.Engine.Source(f.Engine.Catalog.Resolve(mesh)).Signature, mask);
            }

            var locators = f.Locators;
            if (cuts)
            {
                foreach (var field in f.Engine.State.Fields)
                    for (int v = 0; v < field.Values.Length; v++)
                        field.Values[v] = .1f + .2f * (field.Reference[v].X + .08f) / .16f + .3f * (field.Reference[v].Y + .08f) / .16f;
                f.Editor.StartSubdivisionCuts(f.Requests(), levels, "both");
            }
            else f.Editor.StartSubdivision(f.Requests(), levels, "both");
            f.Build();
            check(f.Engine.State.Targets.Count == 1 && f.Engine.Source(f.Sources[0]).Basis.vertexCount == 4, "batch candidates leave source records and live geometry unchanged at level " + levels);
            f.Editor.CommitSubdivision("both");
            check(f.Engine.State.Targets.Count(t => t.SourceOnly) == 2 && f.History.Status == "1 / 1", "source topology owners and one batch history entry at level " + levels);
            var counts = locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount).ToArray();
            var signatures = locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Signature).ToArray();
            if (cuts)
                check(f.Engine.State.Targets.All(t => t.Operations.Count == 1 && t.Operations[0].Algorithm == 4 && t.Operations[0].Cuts == levels), "new batch records one versioned cut operation per mesh");
            foreach (var mesh in locators)
            {
                var h = f.Engine.Source(f.Engine.Catalog.Resolve(mesh));
                if (dense)
                {
                    byte[] logical;
                    BoneInfluence[] weights;
                    UnityMeshApi.ReadBones(h.Basis, out logical, out weights);
                    check(logical.Max() == 8, "batch retains full eight influences at level " + levels);
#if KK
                    UnityMeshApi.ReadRuntimeBones(h.Basis, out logical, out weights);
                    check(logical.Max() <= 4 && UnityMeshApi.BoneNotice(h.Basis).Length > 0, "batch native display and cached approximation notice");
#endif
                }
                var mask = f.Selections.Get(f.Selections.Key(f.Engine, mesh), h.Signature);
                int children = cuts ? (levels + 1) * (levels + 1) : 1 << (2 * levels);
                check(h.Basis.vertexCount > 4 && mask.Signature == h.Signature && mask.Mask.Indices.Count == children, "child faces preserve only selected parents on " + mesh.Path + " count " + levels + " cuts=" + cuts);
                if (cuts)
                    check(h.Basis.triangles.Length / 3 == children + levels + 1, "single cut growth includes selected children and only the shared-edge neighbor repair");
                check(h.Basis.colors.Length == h.Basis.vertexCount && h.Basis.tangents.Length == h.Basis.vertexCount && h.Basis.GetBlendShapeFrameCount(0) == 2, "batch preserves colors/tangents/native blend frames on " + mesh.Path);
                for (int channel = 0; channel < UnityMeshApi.UvChannels; channel++)
                {
                    var uv = new List<Vector4>();
                    h.Basis.GetUVs(channel, uv);
                    check(uv.Count == h.Basis.vertexCount && uv.All(v => Math.Abs(v.z - channel) < 1e-6), "batch UV channel " + channel + " on " + mesh.Path + "; max channel error " + (uv.Count == 0 ? -1 : uv.Max(v => Math.Abs(v.z - channel))));
                    if (cuts)
                        check(uv.Zip(h.Basis.vertices, (u, p) => Math.Abs(u.x - p.x) < 1e-6 && Math.Abs(u.y - p.y) < 1e-6 && Math.Abs(u.w - 1) < 1e-6).All(x => x), "barycentric cuts preserve linear data in UV channel " + channel);
                }
                if (cuts)
                {
                    var d = new Vector3[h.Basis.vertexCount];
                    var dn = new Vector3[d.Length]; var dt = new Vector3[d.Length];
                    h.Basis.GetBlendShapeFrameVertices(0, 1, d, dn, dt);
                    check(d.All(v => (v - new Vector3(0, .002f, 0)).magnitude < 1e-8) && h.Basis.tangents.All(t => t.w == -1), "new cuts preserve all native frames and tangent handedness");
                }
            }
            if (cuts)
                check(f.Engine.State.Fields.All(field => field.Values.Select((value, v) => Math.Abs(value - (.1f + .2f * (field.Reference[v].X + .08f) / .16f + .3f * (field.Reference[v].Y + .08f) / .16f)) < 2e-6).All(x => x)), "cut interpolation maps all nonuniform independent author fields");

            for (int part = 0; part < 2; part++)
                foreach (string id in f.Binding.SourceFieldIds(part))
                    check(f.Engine.State.Field(id).Values.Length == counts[part + 1], "all independent source fields mapped at level " + levels);
            f.Engine.Frame();
            check(f.Engine.Bindings[f.BindingId].Source.Positions.Length == counts[1] + counts[2], "runtime solver consumes subdivided source bases");
            f.History.Undo();
            check(f.Engine.State.Targets.Count == 1 && locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "one undo restores all original topologies and removes source-only owners");
            check(locators.All(m => f.Selections.Get(f.Selections.Key(f.Engine, m), f.Engine.Source(f.Engine.Catalog.Resolve(m)).Signature).Mask.Indices.SetEquals(new[] { 0 })), "batch undo restores original per mesh selections");
            f.History.Redo();
            check(locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount).SequenceEqual(counts), "one redo reproduces every subdivided mesh deterministically");
            check(locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Signature).SequenceEqual(signatures), "redo preserves complete logical signatures " + dense);
            var saved = new Store(f.Engine).Unpack(new Store(f.Engine).Pack(f.Engine.State));
            f.Engine.Release();
            f.Engine.State = saved;
            for (int i = 0; i < 10000 && f.Engine.State.Targets.Any(t => !f.Engine.Ready(t)); i++)
                f.Engine.Frame();
            check(f.Engine.State.Targets.All(t => f.Engine.Ready(t)) && locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount).SequenceEqual(counts), "saved group source subdivisions rebuild at level " + levels);
            check(locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Signature).SequenceEqual(signatures), "saved replay preserves complete logical signatures " + dense);
            f.History.Clear();
            f.Editor.RestoreMeshes(locators, false);
            check(locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4) && f.History.Status == "1 / 1", "batch restore maps fields and commits as one command");
            f.History.Undo();
            check(locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount).SequenceEqual(counts), "one undo of restore recovers all subdivided sources and target");
            f.History.Redo();
            check(locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "one redo of restore recovers original topologies");
        }
    }

    static void GroupModes(Action<bool, string> check)
    {
        for (int mode = 0; mode < 3; mode++)
            using (var f = new Fixture())
            {
                var all = f.Requests();
                var requests = mode == 0 ? all.Take(1).ToArray() : mode == 1 ? all.Skip(1).ToArray() : all;
                f.Editor.StartSubdivision(requests, 1, "mode:" + mode);
                f.Build();
                f.Editor.CommitSubdivision("mode:" + mode);
                check((f.Engine.Target(f.Target).Basis.vertexCount > 4) == (mode != 1), "target topology follows selected subdivision mode " + mode);
                check(f.Sources.All(e => (f.Engine.Source(e).Basis.vertexCount > 4) == (mode != 0)), "source group topology follows selected subdivision mode " + mode);
                check(f.Engine.State.Targets.Count(t => t.SourceOnly) == (mode == 0 ? 0 : 2), "source mode records topology without creating extra deformation targets " + mode);
                f.History.Undo();
                check(f.Engine.State.Targets.Count == 1 && f.Locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "undo selected mode restores all touched meshes " + mode);
            }

        using (var f = new Fixture())
        {
            var requests = f.Requests();
            requests[0].Faces = new int[0];
            f.Editor.StartSubdivision(requests, 1, "empty-target");
            f.Build();
            f.Editor.CommitSubdivision("empty-target");
            check(f.Engine.Target(f.Target).Basis.vertexCount == 4 && f.Sources.All(e => f.Engine.Source(e).Basis.vertexCount > 4), "meshes without selected faces remain unchanged in a combined edit batch");
        }
    }

    static void GroupSkinnedBake(Action<bool, string> check, bool gpu, bool blend)
    {
        using (var f = new Fixture(true, gpu))
        {
            f.Editor.StartSubdivision(f.Requests(), 1, "both-skinned");
            f.Build();
            f.Editor.CommitSubdivision("both-skinned");
            foreach (var locator in f.Locators)
            {
                var h = f.Engine.Source(f.Engine.Catalog.Resolve(locator));
                byte[] counts;
                BoneInfluence[] weights;
                UnityMeshApi.ReadBones(h.Basis, out counts, out weights);
                check(counts.Length == h.Basis.vertexCount && counts.All(c => c == 1) && weights.All(w => w.boneIndex == 0 && w.weight == 1), "group skinned subdivision retains complete bone attributes GPU=" + gpu);
            }

            f.Binding.Follow.Enabled = true;
            f.Binding.SynchronizeGroupParameters();
            f.Engine.InspectBinding = f.BindingId;
            f.Engine.Frame();
            check(f.Engine.Follow.Count == 2 && f.Engine.Bindings[f.BindingId].Error == null && f.Engine.Follow.Error == null, "subdivided group members follow body with shared coefficients GPU=" + gpu);
            var versions = f.Locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).InputVersion).ToArray();
            for (int frame = 0; frame < 8; frame++)
            {
                foreach (var bone in f.Bones)
                    bone.localRotation = Quaternion.Euler(0, frame + 1, 0);
                f.Engine.Frame();
                check(f.Engine.BodySolves == 0 && f.Locators.Select(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).InputVersion).SequenceEqual(versions), "static group bone motion keeps solved topology and input cache GPU=" + gpu);
            }

            foreach (var bone in f.Bones)
                bone.localRotation = Quaternion.identity;
            f.Paint.Begin(f.Binding, PaintField.Pressure, true, 1);
            f.Paint.Fill(.25f);
            check(f.Engine.State.Field(f.Binding.Variants[0].PressureId).Values.All(v => v == .25f) && f.Engine.State.Field(f.Binding.PressureId).Values.All(v => v == 1), "subdivided skinned group painting writes only chosen member GPU=" + gpu);
            f.Paint.Dispose();
            f.Engine.Frame();
            f.Editor.Bake(f.Target, f.Binding, true, blend, "GroupBake");
            var operation = f.Target.Operations.Last();
            check(!f.Binding.Enabled && operation.Kind == (blend ? "blendshape" : "basis") && operation.Bake != null && operation.Bake.Error <= operation.Bake.Tolerance, "group reference bake validates body output GPU=" + gpu + " blend=" + blend);
            check(f.Engine.State.SourceBakes.Count == 2 && f.Engine.State.SourceBakes.All(b => b.Delta.Length == f.Engine.Source(f.Engine.Catalog.Resolve(b.Mesh)).Basis.vertexCount), "group bake includes both subdivided followers GPU=" + gpu + " blend=" + blend);
            f.History.Undo();
            check(f.Binding.Enabled && f.Engine.State.SourceBakes.Count == 0, "group bake undo restores editable live binding GPU=" + gpu);
        }
    }

    static void GroupFailure(Action<bool, string> check)
    {
        using (var f = new Fixture())
        {
            f.History.MaxBytes = 128;
            bool failed = false;
            try
            {
                f.Editor.StartSubdivisionCuts(f.Requests(), 3, "history-preflight");
                f.Build();
            }
            catch (InvalidOperationException) { failed = true; }
            check(failed && !f.Editor.Prepared && !f.Editor.Building && f.History.Status == "0 / 0"
                && f.Locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4)
                && f.Editor.Status.Contains("历史预算"), "history budget rejects during candidate preparation, before showing a commit-ready result");
        }
        using (var f = new Fixture())
        {
            f.Editor.CandidateMemoryBytes = f.Engine.ResidentMemoryEstimate;
            f.Editor.StartSubdivision(f.Requests(), 3, "memory-before-clone");
            bool failed = false;
            try { f.Editor.TickSubdivision(); } catch (InvalidOperationException) { failed = true; }
            check(failed && !f.Editor.Building && f.Engine.State.Targets.Count == 1 && f.History.Status == "0 / 0" && f.Locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "combined resident/history/candidate budget rejects before cloning and retains all original meshes");
        }
        using (var f = new Fixture())
        {
            f.Editor.StartSubdivision(f.Requests(), 3, "both");
            f.Editor.TickSubdivision();
            f.Editor.CancelSubdivision();
            check(!f.Editor.Prepared && f.Engine.State.Targets.Count == 1 && f.Locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "batch cancellation preserves every mesh and record");
            var field = f.Engine.State.Field(f.Binding.Variants[0].PressureId);
            string signature = field.Signature;
            field.Signature = "mismatched";
            bool failed = false;
            try
            {
                f.Editor.StartSubdivision(f.Requests(), 1, "both");
                f.Build();
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }

            check(failed && f.Engine.State.Targets.Count == 1 && f.Locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "invalid final member rejects whole batch after earlier candidates built");
            field.Signature = signature;
            f.Editor.StartSubdivision(f.Requests(), 1, "both");
            f.Build();
            f.Binding.Parameters.Depth += .001f;
            failed = false;
            try
            {
                f.Editor.CommitSubdivision("both");
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }

            check(failed && f.Engine.State.Targets.Count == 1 && f.History.Status == "0 / 0", "stale group parameters reject whole candidate before any native commit");
            f.Editor.StartSubdivision(f.Requests(), 1, "both");
            f.Build();
            f.History.MaxBytes = 128;
            failed = false;
            try
            {
                f.Editor.CommitSubdivision("both");
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }

            check(failed && f.Engine.State.Targets.Count == 1 && f.Locators.All(m => f.Engine.Source(f.Engine.Catalog.Resolve(m)).Basis.vertexCount == 4), "aggregate history memory gate rejects all meshes before commit");
        }
    }
}
