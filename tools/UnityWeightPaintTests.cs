using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public static class UnityWeightPaintTests
{
    sealed class Fixture : IDisposable
    {
        public readonly GameObject Root = new GameObject("Weight editing regression");
        public readonly Engine Engine = new Engine
        {
            GpuEnabled = false
        };
        public readonly History History = new History();
        public readonly SelectionSessions Selections = new SelectionSessions();
        public readonly PaintSession Paint;
        public readonly Mesh Mesh;
        public readonly MeshFilter Source;
        public readonly Camera Camera;
        readonly string bindingId;
        Mesh replacement;
        public BindingRecord Binding => Engine.State.Bindings.Find(b => b.Id == bindingId);

        public Fixture()
        {
            Mesh = new Mesh
            {
                name = "paintable sheet",
                vertices = new[]
                {
                    new Vector3(-1, -1, 0),
                    new Vector3(1, -1, 0),
                    new Vector3(1, 1, 0),
                    new Vector3(-1, 1, 0)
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
            var body = new GameObject("body");
            body.transform.SetParent(Root.transform);
            body.AddComponent<MeshFilter>().sharedMesh = Mesh;
            var bodyRenderer = body.AddComponent<MeshRenderer>();
            var source = new GameObject("source");
            source.transform.SetParent(Root.transform);
            source.transform.localPosition = new Vector3(0, 0, -.05f);
            Source = source.AddComponent<MeshFilter>();
            Source.sharedMesh = Mesh;
            var sourceRenderer = source.AddComponent<MeshRenderer>();
            var camera = new GameObject("weight camera");
            camera.transform.SetParent(Root.transform);
            Camera = camera.AddComponent<Camera>();
            Camera.transform.position = new Vector3(0, 0, -5);
            Camera.orthographic = true;
            Camera.orthographicSize = 2;
            Camera.aspect = 1;
            Camera.pixelRect = new Rect(0, 0, 512, 512);
            while (Engine.Catalog.Busy)
                Engine.Catalog.Tick();
            var bodyEntry = Engine.Catalog.Entries.Single(e => e.Renderer == bodyRenderer);
            var sourceEntry = Engine.Catalog.Entries.Single(e => e.Renderer == sourceRenderer);
            var target = new TargetRecord
            {
                Mesh = bodyEntry.Locator.Copy()
            };
            Engine.State.Targets.Add(target);
            var binding = new BindingRecord
            {
                TargetId = target.Id,
                Source = sourceEntry.Locator.Copy(),
                Owner = target.Mesh.Owner,
                Scope = "scene"
            };
            Engine.State.Bindings.Add(binding);
            bindingId = binding.Id;
            Paint = new PaintSession(Engine, History, Selections)
            {
                Radius = 3,
                RealtimeUpdates = true,
                Strength = .5f,
                Falloff = 0
            };
        }

        public void ReplaceMesh()
        {
            replacement = Object.Instantiate(Mesh);
            replacement.normals = replacement.normals.Select(n => (n + Vector3.up * .01f).normalized).ToArray();
            Source.sharedMesh = replacement;
        }

        public void DenseMesh()
        {
            replacement = UnityHostPerformance.Grid(128, 128, -.5f, 1, 0, new Transform[0]);
            Source.sharedMesh = replacement;
            Camera.transform.position = new Vector3(0, 0, 5);
            Camera.transform.rotation = Quaternion.Euler(0, 180, 0);
        }

        public void Stroke()
        {
            Vector2 position = Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
            Paint.Process(Camera, new AuthorInput { Position = position, Down = true, Held = true });
            Paint.Process(Camera, new AuthorInput { Position = position, Up = true });
        }

        public void Dispose()
        {
            Paint.Dispose();
            Engine.Dispose();
            Object.DestroyImmediate(Root);
            Object.DestroyImmediate(Mesh);
            if (replacement != null)
                Object.DestroyImmediate(replacement);
        }
    }

    static void DeferredStrokes(Action<bool, string> check)
    {
        using (var f = new Fixture())
        using (var paint = new PaintSession(f.Engine, new History()))
            check(!paint.RealtimeUpdates, "author realtime deformation toggle defaults off");
        foreach (PaintField kind in Enum.GetValues(typeof(PaintField)))
            using (var f = new Fixture())
            {
                f.Binding.IgnoreVisibility = true;
                f.Binding.Follow.Enabled = true;
                f.Binding.Follow.Range = .2f;
                f.Binding.Follow.Nodes = 16;
                f.Binding.Follow.Thickness = 0;
                f.Binding.Parameters.Projection = .2f;
                f.Binding.Parameters.Width = .1f;
                f.Paint.RealtimeUpdates = false;
                f.Paint.Begin(f.Binding, kind, true);
                f.Paint.Tool = 2;
                f.Engine.Frame();
                var h = f.Engine.Target(f.Engine.State.Targets.Single());
                var original = (float[])f.Paint.Field.Values.Clone();
                var body = h.Output.vertices;
                int revision = f.Paint.Field.Revision;
                Vector2 point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
                for (int i = 0; i < 8; i++)
                {
                    f.Paint.SetValue = i % 2 == 0 ? .3f : .7f;
                    f.Paint.Process(f.Camera, new AuthorInput { Position = point, Down = i == 0, Held = true });
                    f.Engine.Frame();
                    check(f.Paint.PendingStroke && f.Paint.Field.Values.SequenceEqual(original) && f.Paint.Field.Revision == revision && f.Engine.BodySolves == 0 && f.Engine.Follow.Solves == 0 && h.Output.vertices.SequenceEqual(body), kind + " held stroke changes no committed field, solver or mesh");
                }

                check(!f.Paint.Values.SequenceEqual(original) && f.Paint.WeightRange.Contains("权重"), kind + " deferred weights remain available for heatmap preview");
                check(DocumentCodec.Clone(f.Engine.State).Field(f.Paint.Field.Id).Values.SequenceEqual(original), kind + " pending stroke is not accidentally serialized");
                var candidate = (float[])f.Paint.Values.Clone();
                f.Paint.Process(f.Camera, new AuthorInput { Position = point, Up = true });
                check(!f.Paint.PendingStroke && f.Paint.Field.Values.SequenceEqual(candidate) && f.Paint.Field.Revision == revision + 1, kind + " release commits exactly one field revision");
                f.Engine.Frame();
                check(f.Engine.BodySolves == 1 && f.Engine.Follow.Solves == 1, kind + " release refreshes body and follow once");
                f.Engine.Frame();
                check(f.Engine.BodySolves == 0 && f.Engine.Follow.Solves == 0, kind + " released stroke settles");
                f.History.Undo();
                check(f.Engine.State.Field(f.Paint.Field.Id).Values.SequenceEqual(original), kind + " deferred stroke undo restores original weights");
                f.History.Redo();
                check(f.Engine.State.Field(f.Paint.Field.Id).Values.SequenceEqual(candidate), kind + " deferred stroke redo restores committed weights");
            }

        using (var f = new Fixture())
        {
            f.Paint.RealtimeUpdates = false;
            f.Paint.Begin(f.Binding, PaintField.Pressure, true);
            f.Paint.Tool = 1;
            Vector2 point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
            f.Paint.Process(f.Camera, new AuthorInput { Position = point, Down = true, Held = true });
            var candidate = (float[])f.Paint.Values.Clone();
            f.Engine.State = DocumentCodec.Clone(f.Engine.State);
            f.Paint.SynchronizeField();
            check(f.Engine.State.Field(f.Paint.Field.Id).Values.SequenceEqual(candidate) && !f.Paint.PendingStroke, "compatible document replacement commits candidate to canonical field");
            f.Paint.Process(f.Camera, new AuthorInput { Position = point, Down = true, Held = true });
            var original = (float[])f.Paint.Field.Values.Clone();
            f.Binding.PressureId = Identity.New();
            f.Paint.ReleasePointer();
            check(!f.Paint.PendingStroke && f.Paint.Field.Values.SequenceEqual(original) && f.Paint.Issue != null, "ownership change cancels pending stroke without writing old indices");
        }

        foreach (PaintField kind in Enum.GetValues(typeof(PaintField)))
            using (var f = new Fixture())
            {
                f.Binding.IgnoreVisibility = true;
                f.Binding.Parameters.Projection = .2f;
                f.Paint.Begin(f.Binding, kind, true);
                f.Paint.RealtimeUpdates = true;
                f.Paint.Tool = 2;
                f.Paint.SetValue = .3f;
                f.Engine.Frame();
                var original = (float[])f.Paint.Field.Values.Clone();
                int revision = f.Paint.Field.Revision;
                Vector2 point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
                f.Paint.Process(f.Camera, new AuthorInput { Position = point, Down = true, Held = true });
                f.Engine.Frame();
                check(!f.Paint.PendingStroke && !f.Paint.Field.Values.SequenceEqual(original) && f.Paint.Field.Revision > revision && f.Engine.BodySolves == 1, kind + " enabled realtime toggle writes weights and refreshes before release");
                f.Paint.ReleasePointer();
                f.History.Undo();
                check(f.Engine.State.Field(f.Paint.Field.Id).Values.SequenceEqual(original), kind + " realtime stroke remains one undoable operation");
            }
    }

    static void SceneRestore(Action<bool, string> check)
    {
        using (var f = new Fixture())
        using (var view = new WorkspaceView())
        {
            f.Source.transform.localPosition = new Vector3(0, 0, -.001f);
            f.Binding.IgnoreVisibility = true;
            f.Engine.GpuEnabled = true;
            f.Engine.GpuShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            f.Engine.Frame();
            var target = f.Engine.State.Targets.Single();
            var context = new EditorBindingContext
            {
                MeshKey = target.Mesh.Key,
                TargetId = target.Id,
                BindingId = f.Binding.Id
            };
            check(context.Synchronize(f.Engine), "initial parameter context binds current records");
            var old = f.Binding;
            var saved = DocumentCodec.Clone(f.Engine.State);
            saved.Bindings[0].Parameters.Depth = .0071f;
            saved.Bindings[0].Parameters.Strength = .63f;
            saved.Bindings[0].Follow.Preserve = .78f;
            saved.Targets[0].CorrectiveSmoothing = .65f;
            var store = new FleshSqueeze.Persistence.Store(f.Engine);
            int generation = f.Engine.Generation;
            store.LoadScene(store.Unpack(store.Pack(saved)), true, new[] { target.Mesh.Owner });
            check(context.Synchronize(f.Engine) && f.Engine.Generation == generation, "saved scene refreshes parameter context without a native generation change");
            var current = f.Engine.State.Bindings.Single(b => b.Id == context.BindingId);
            view.ClearForm(false, "restore", 0);
            var form = new UiForm(view.Kit, view.DetailContent, () =>
            {
            }, () =>
            {
            });
            form.Number("saved depth", () => current.Parameters.Depth, v => current.Parameters.Depth = v, 0, 1, 100);
            form.Number("saved strength", () => current.Parameters.Strength, v => current.Parameters.Strength = v, 0, 10);
            form.Number("saved preservation", () => current.Follow.Preserve, v => current.Follow.Preserve = v, 0, 1);
            var restoredTarget = f.Engine.State.Targets.Single();
            var edits = new ParameterEdits();
            form.Number("矫正平滑 · 0 关闭", () => edits.Correction(restoredTarget), v => edits.EditCorrection(restoredTarget, v, false), 0, 1, 1, 0);
            form.Finish();
            var inputs = view.DetailContent.GetComponentsInChildren<InputField>();
            check(inputs[0].text == "0.71" && inputs[1].text == "0.63" && inputs[2].text == "0.78", "actual UGUI numeric controls display saved nondefault body and follow values");
            check(inputs[3].text == "0.65", "corrective UGUI slider displays saved target value");
            var slider = view.DetailContent.GetComponentsInChildren<Slider>().Last();
            slider.value = .8f;
            check(restoredTarget.CorrectiveSmoothing == .65f && edits.Correction(restoredTarget) == .8f, "actual corrective UGUI drag only updates the draft");
            var changes = edits.Commit(f.Engine.State);
            check(changes.Count == 1 && restoredTarget.CorrectiveSmoothing == .8f, "corrective slider release commits one target operation");
            changes[0].Apply(f.Engine.State, false);
            inputs[0].onEndEdit.Invoke("1.1");
            check(Math.Abs(current.Parameters.Depth - .011f) < 1e-7f && old.Parameters.Depth != current.Parameters.Depth, "rebound parameter input writes restored record instead of old default record");
            f.Engine.Frame();
            check(f.Engine.BodySolves == 1 && f.Engine.InspectResult(current.Id) != null, "restored scene resolves a current debug result");
            saved = DocumentCodec.Clone(f.Engine.State);
            saved.Bindings[0].Name = "restored source label";
            store.LoadScene(store.Unpack(store.Pack(saved)), true, new[] { target.Mesh.Owner });
            context.Synchronize(f.Engine);
            f.Engine.Frame();
            check(f.Engine.BodySolves == 1 && f.Engine.InspectResult(context.BindingId)?.Preview.Length == f.Mesh.vertexCount, "metadata-only saved scene restore rebuilds discarded GPU preview even when static math is unchanged");
            var result = f.Engine.InspectResult(context.BindingId);
            using (var overlay = new Overlay
            {
                Handle = f.Engine.Target(f.Engine.State.Targets.Single()),
                Values = result.Preview,
                WeightShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader")
            }

            )
            {
                overlay.UpdateMeshes();
                check(result.Preview.Any(v => v > 0) && overlay.ColorUploads == 1 && overlay.GeometryUploads == 1, "restored static heatmap has active scalars and uploads actual debug geometry");
            }

            check(!context.Synchronize(f.Engine), "idle parameter context does not rebuild the panel repeatedly");
            f.Engine.State = new DocumentState();
            context.Synchronize(f.Engine);
            saved.Targets[0].Id = Identity.New();
            saved.Bindings[0].TargetId = saved.Targets[0].Id;
            f.Engine.State = saved;
            check(context.Synchronize(f.Engine) && context.TargetId == saved.Targets[0].Id && context.BindingId == saved.Bindings[0].Id, "clear then restore reconnects saved target and source IDs");
        }
    }

    public static void Run(Action<bool, string> check)
    {
        BrushBehavior(check);
        DeferredStrokes(check);
        SceneRestore(check);
        var failures = new List<string>();
        Action<bool, string> record = (ok, message) =>
        {
            if (!ok)
                failures.Add(message);
            else
                check(true, message);
        };
        foreach (var kind in new[]
        {
            PaintField.Pressure,
            PaintField.Follow
        }

        )
        {
            using (var f = new Fixture())
            {
                f.Paint.Begin(f.Binding, kind, true);
                string signature = f.Paint.Handle.Signature;
                f.Paint.SelectCommand(1);
                f.Paint.Dispose();
                f.ReplaceMesh();
                f.Paint.Begin(f.Binding, kind, true);
                record(f.Paint.Handle.Signature != signature && f.Paint.SelectionStale && !f.Paint.Field.Paused, kind + " external mesh replacement maps field but leaves old selection isolated");
                f.Paint.SelectionOnly = false;
                f.Paint.Fill(0);
                record(f.Paint.Field.Values.All(v => v == 0), kind + " unrestricted clear works with stale selection");
                f.Paint.Fill(1);
                f.Paint.Tool = 1;
                f.Stroke();
                record(f.Paint.Field.Values.Any(v => v < .99f), kind + " unrestricted subtract stroke works with stale selection");
                f.Paint.Tool = 2;
                f.Paint.SetValue = .25f;
                f.Stroke();
                record(f.Paint.Field.Values.Any(v => v < .5f), kind + " unrestricted set stroke works with stale selection");
                f.Paint.SelectionOnly = true;
                var before = (float[])f.Paint.Field.Values.Clone();
                bool blocked = false;
                try
                {
                    f.Paint.Fill(0);
                }
                catch (InvalidOperationException)
                {
                    blocked = true;
                }

                record(blocked && before.SequenceEqual(f.Paint.Field.Values) && f.Paint.Issue != null, kind + " stale selected-only edit preserves field and gives a reason");
                f.Paint.SelectCommand(0);
                record(!f.Paint.SelectionStale, kind + " clearing old selection adopts current topology");
                blocked = false;
                try
                {
                    f.Paint.Fill(0);
                }
                catch (InvalidOperationException)
                {
                    blocked = true;
                }

                record(blocked && f.Paint.Issue.Contains("选区为空"), kind + " empty selected-only fill reports its restriction");
                f.Paint.SelectCommand(1);
                f.Paint.Fill(.5f);
                record(f.Paint.Field.Values.All(v => v == .5f), kind + " rebuilding selection restores selected-only painting");
            }

            using (var f = new Fixture())
            {
                f.Paint.Begin(f.Binding, kind, true);
                string fieldId = f.Paint.Field.Id;
                var old = f.Paint.Field;
                f.Engine.State = DocumentCopy.Clone(f.Engine.State);
                f.Paint.Fill(0);
                record(f.Engine.State.Field(fieldId).Values.All(v => v == 0), kind + " clear writes canonical document after load/copy replacement");
                record(ReferenceEquals(f.Paint.Field, f.Engine.State.Field(fieldId)) && !ReferenceEquals(old, f.Paint.Field), kind + " author display rebinds canonical field");
                record(old.Values.All(v => v == 1), kind + " obsolete field remains untouched");
                f.History.Undo();
                record(f.Engine.State.Field(fieldId).Values.All(v => v == 1), kind + " rebound fill undo uses canonical field");
                f.History.Redo();
                record(f.Engine.State.Field(fieldId).Values.All(v => v == 0), kind + " rebound fill redo uses canonical field");
                f.Paint.Tool = 0;
                f.Stroke();
                record(f.Engine.State.Field(fieldId).Values.Any(v => v > 0), kind + " brush updates rebound document");
                f.Engine.State.Field(fieldId).Paused = true;
                var before = (float[])f.Engine.State.Field(fieldId).Values.Clone();
                bool blocked = false;
                try
                {
                    f.Paint.Fill(0);
                }
                catch (InvalidOperationException)
                {
                    blocked = true;
                }

                record(blocked && before.SequenceEqual(f.Engine.State.Field(fieldId).Values), kind + " paused field never accepts a fill");
            }
        }

        check(failures.Count == 0, "Weight editing regressions: " + string.Join("; ", failures.ToArray()));
        FieldVariants(check);
        VisibilityCache(check);
        ParallelVisibility(check);
        WeightPixels(check);
        AuthorOcclusion(check);
    }

    static void BrushBehavior(Action<bool, string> check)
    {
        using (var f = new Fixture())
        {
            var p = f.Paint;
            p.Begin(f.Binding, PaintField.Protection, true);
            p.RealtimeUpdates = false;
            check(!f.Binding.Parameters.Protection, "entering paint does not enable disabled protection");
            var center = new Vector2(256,256);
            p.Process(f.Camera, new AuthorInput { Position = center, Down = true, Held = true });
            p.Process(f.Camera, new AuthorInput { Position = center + Vector2.right * 100, Held = true });
            p.Process(f.Camera, new AuthorInput { Position = center, Held = true });
            p.Process(f.Camera, new AuthorInput { Position = center, Up = true });
            check(p.Values.All(x => Math.Abs(x - .5f) < .0001f), "Mix caps repeat dabs within stroke");
            f.Stroke();
            check(p.Values.All(x => Math.Abs(x - .75f) < .0001f), "Mix next stroke starts from prior result");
            p.Gesture = 2;
            p.Radius = 2;
            f.Stroke();
            check(p.Selection.Count == 4 && p.Values.All(x => x == .75f), "brush select changes only mask");
            p.Gesture = 3;
            check(p.Radius == 3 && p.Sample(f.Camera, center) && p.SetValue == .75f, "sampling and independent brush radius");
            p.SetValue = 0;
            p.Tool = 9;
            p.Process(f.Camera, new AuthorInput { Position = center, Down = true, Held = true });
            p.Process(f.Camera, new AuthorInput { Position = center + Vector2.right * 128, Held = true });
            check(p.GradientActive && p.Values.Min() < .75f && p.Field.Values.All(x => x == .75f), "gradient overlay does not modify field");
            p.ReleasePointer();
            check(p.Values.All(x => x == .75f), "gradient cancellation restores original");
            p.Process(f.Camera, new AuthorInput { Position = center, Down = true, Held = true });
            p.Process(f.Camera, new AuthorInput { Position = center + Vector2.right * 128, Up = true });
            check(p.Values.Min() == .375f && p.Values.Max() == .75f && p.Selection.Count == 4, "linear gradient commits once without changing selection");
            f.History.Undo();
            check(p.Values.All(x => x == .75f), "gradient single undo");
            p.Tool = 4;
            p.Strength = 1;
            p.Field.Values[0] = .25f;
            f.Stroke();
            check(p.Values.All(x => x == .625f), "average uses pre-dab mean");
            p.Tool = 6;
            p.SetValue = .5f;
            f.Stroke();
            check(p.Values.All(x => x == .3125f), "multiply uses painted weight");
            p.Tool = 2;
            p.SetValue = 1;
            p.Strength = .5f;
            p.Accumulative = true;
            p.Fill(0);
            p.Process(f.Camera, new AuthorInput { Position = center, Down = true, Held = true });
            p.SuspendPointer();
            p.Process(f.Camera, new AuthorInput { Position = center, Held = true });
            p.Process(f.Camera, new AuthorInput { Position = center, Up = true });
            check(p.Values.All(x => x == .75f), "UI crossing resumes in same accumulated stroke");
            f.History.Undo();
            check(p.Values.All(x => x == 0), "single undo across UI");
            p.ScreenSpace = true;
            p.PixelRadius = 32;
            p.Process(f.Camera, new AuthorInput { Position = center });
            float r = p.Radius;
            f.Camera.orthographicSize *= 2;
            p.Process(f.Camera, new AuthorInput { Position = center });
            check(Math.Abs(p.Radius - r * 2) < .00001f, "pixel brush scales with zoom");
        }
    }

    static void FieldVariants(Action<bool, string> check)
    {
        using (var f = new Fixture())
        {
            f.Binding.Variants.Add(new SourceVariant { Mesh = f.Binding.Source.Copy() });
            foreach (var kind in new[]
            {
                PaintField.Pressure,
                PaintField.Protection,
                PaintField.Follow,
                PaintField.Rigidity,
                PaintField.Fixed
            }

            )
            {
                for (int variant = 0; variant < (kind == PaintField.Protection ? 1 : 2); variant++)
                {
                    f.Paint.Begin(f.Binding, kind, true, variant);
                    f.Paint.Fill(.25f);
                    string id = f.Paint.Field.Id;
                    check(f.Binding.FieldId(kind, variant) == id && f.Engine.State.Field(id).Values.All(v => v == .25f), kind + " variant " + variant + " canonical field mapping");
                    f.Paint.Dispose();
                }
            }

            f.Paint.Begin(f.Binding, PaintField.Follow, true);
            f.Engine.State = DocumentCopy.Clone(f.Engine.State);
            f.Paint.Tool = 1;
            Vector2 point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
            f.Paint.Process(f.Camera, new AuthorInput { Position = point, Held = true });
            check(f.Paint.Field.Values.All(v => v == .25f), "document rebind requires a fresh mouse press");
            f.Stroke();
            check(f.Paint.Field.Values.Any(v => v < .25f), "new press paints after document rebind");
            f.Binding.Follow.FollowId = null;
            bool blocked = false;
            try
            {
                f.Paint.Fill(0);
            }
            catch (InvalidOperationException)
            {
                blocked = true;
            }

            check(blocked && f.Paint.Issue.Contains("归属"), "changing field ownership rejects writes to old field");
        }
    }

    static bool Near(Color a, Color b, float tolerance = .06f)
    {
        return Math.Abs(a.r - b.r) < tolerance && Math.Abs(a.g - b.g) < tolerance && Math.Abs(a.b - b.b) < tolerance;
    }

    static void VisibilityCache(Action<bool, string> check)
    {
        using (var f = new Fixture())
        {
            f.Paint.Begin(f.Binding, PaintField.Pressure, true);
            Vector2 point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            var preview = new Dictionary<int, float>(f.Paint.Preview);
            int queries = f.Paint.VisibilityQueries;
            check(queries > 0 && preview.Count > 0, "initial hover validates visible vertices");
            f.Paint.Process(f.Camera, new AuthorInput { Position = point + Vector2.right * 10 });
            check(f.Paint.VisibilityQueries == queries && preview.Keys.All(i => f.Paint.Preview.ContainsKey(i)), "moving hover reuses exact visibility on unchanged display");
            check(f.Paint.FaceSpatialRebuilds == 0, "field painting does not build unused face index");
            f.Paint.Radius = 2.9f;
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            check(f.Paint.VisibilityQueries > queries, "radius-dependent visibility tolerance invalidates cache");
            queries = f.Paint.VisibilityQueries;
            f.Camera.transform.position += Vector3.right * .1f;
            point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            check(f.Paint.VisibilityQueries > queries, "camera movement invalidates visibility cache");
            queries = f.Paint.VisibilityQueries;
            f.Source.transform.localScale = new Vector3(-1, 1, 1);
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            check(f.Paint.VisibilityQueries > queries && f.Paint.SpatialRebuilds >= 2, "negative scale rebuilds index and visibility");
            f.Paint.Gesture = 2;
            f.Paint.SelectionRadius = 3;
            f.Paint.SetFaces(true);
            f.Stroke();
            check(f.Paint.FaceSpatialRebuilds == 1 && f.Paint.Selection.Count > 0, "face brush builds correct face index lazily");
        }
    }

    static void ParallelVisibility(Action<bool, string> check)
    {
        using (var f = new Fixture())
        {
            f.DenseMesh();
            f.Paint.Radius = .2f;
            f.Paint.Falloff = 2;
            f.Paint.Begin(f.Binding, PaintField.Pressure, true);
            f.Engine.Workers = 1;
            Vector2 point = f.Camera.WorldToScreenPoint(new Vector3(0, 0, -.05f));
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            var sequential = new Dictionary<int, float>(f.Paint.Preview);
            check(sequential.Count > 256, "dense visibility fixture exercises parallel threshold");
            f.Engine.Workers = 4;
            f.Paint.Radius = .201f;
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            f.Paint.Radius = .2f;
            f.Paint.Process(f.Camera, new AuthorInput { Position = point });
            check(sequential.Count == f.Paint.Preview.Count && sequential.All(p => f.Paint.Preview.ContainsKey(p.Key) && Math.Abs(f.Paint.Preview[p.Key] - p.Value) < 1e-6f), "parallel exact visibility equals sequential influence indices and weights");
        }
    }

    static void AuthorOcclusion(Action<bool, string> check)
    {
        using (var f = new Fixture())
        using (var overlay = new Overlay { Alpha = 1, EffectivePressure = false })
        {
            var sheet = new Mesh { name = "separate front and back author sheets" };
            var front = f.Mesh.vertices.Select(v => new Vector3(v.x, v.y, v.y * .05f)).ToArray();
            sheet.vertices = front.Concat(front.Select(v => v + Vector3.forward * .4f)).ToArray();
            sheet.triangles = f.Mesh.triangles.Concat(f.Mesh.triangles.Select(i => i + 4)).ToArray();
            sheet.RecalculateNormals();
            f.Source.sharedMesh = sheet;
            f.Paint.Begin(f.Binding, PaintField.Pressure, true);
            f.Paint.Gesture = 3;
            for (int i = 0; i < 8; i++) f.Paint.Field.Values[i] = i < 4 ? .25f : .75f;
            overlay.WeightShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader");
            overlay.Paint = f.Paint;
            overlay.Handle = f.Paint.Handle;
            overlay.Values = f.Paint.Values;
            var cover = new GameObject("unrelated foreground occluder");
            cover.transform.SetParent(f.Root.transform);
            cover.transform.position = new Vector3(0, 0, -.35f);
            cover.transform.localScale = Vector3.one * 2;
            cover.AddComponent<MeshFilter>().sharedMesh = f.Mesh;
            var coverRenderer = cover.AddComponent<MeshRenderer>();
            var coverMaterial = new Material(Shader.Find("Unlit/Color")) { color = new Color(.05f, .1f, .15f, 1) };
            coverRenderer.sharedMaterial = coverMaterial;
            var originalMaterials = coverRenderer.sharedMaterials;
            var rt = new RenderTexture(512, 512, 24);
            rt.Create();
            var image = new Texture2D(512, 512, TextureFormat.RGB24, false);
            var oldActive = RenderTexture.active;
            var oldMain = Camera.main;
            string oldTag = oldMain == null ? null : oldMain.tag;
            if (oldMain != null) oldMain.tag = "Untagged";
            f.Camera.tag = "MainCamera";
            f.Camera.targetTexture = rt;
            f.Camera.rect = new Rect(0, 0, 1, 1);
            f.Camera.clearFlags = CameraClearFlags.SolidColor;
            f.Camera.backgroundColor = Color.black;
            Camera.onPostRender += overlay.Render;
            Action render = () =>
            {
                f.Camera.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                image.Apply();
                RenderTexture.active = oldActive;
            };
            Func<Vector3, Color> pixel = p =>
            {
                var point = f.Camera.WorldToScreenPoint(f.Source.transform.TransformPoint(p));
                return image.GetPixel(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y));
            };
            try
            {
                check(overlay.AuthorThrough && overlay.CursorThrough && !f.Paint.BackFaces, "object and cursor occlusion bypass default on independently of through-selection");
                overlay.AuthorThrough = false;
                render();
                var ordinary = pixel(new Vector3(-.4f, .2f, .01f));
                check(ordinary.r < .2f && ordinary.g < .3f && ordinary.b < .4f && !overlay.HasAuthorDepth, "ordinary author overlay is actually hidden by foreground mesh");
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(UnityTestCompat.AssetsDirectory, "author-occluded.png"), image.EncodeToPNG());
                overlay.AuthorThrough = true;
                foreach (bool orthographic in new[] { true, false })
                {
                    f.Camera.orthographic = orthographic;
                    foreach (float scale in new[] { 1f, -1f })
                    {
                        f.Source.transform.localScale = new Vector3(scale, 1.2f, .8f);
                        foreach (var sample in new[] { new Vector3(-.4f, .2f, .01f), new Vector3(.4f, -.2f, -.01f) })
                        {
                            render();
                            var actual = pixel(sample);
                            check(Near(actual, Color.cyan, .08f), "author front layer crosses external occluder without rear yellow bleed ortho=" + orthographic + " scale=" + scale + " sample=" + sample + " actual=" + actual + " resource=" + overlay.ResourceIssue);
                        }
                    }
                }
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(UnityTestCompat.AssetsDirectory, "author-through.png"), image.EncodeToPNG());
                int uploads = overlay.GeometryUploads, colors = overlay.ColorUploads, passes = overlay.AuthorDepthPasses, allocations = overlay.AuthorDepthAllocations;
                for (int i = 0; i < 20; i++) f.Camera.Render();
                check(overlay.GeometryUploads == uploads && overlay.ColorUploads == colors && overlay.AuthorDepthPasses == passes && overlay.AuthorDepthAllocations == allocations, "idle through-preview reuses author-only depth, geometry and colors");
                f.Camera.rect = new Rect(.1f, .2f, .7f, .6f);
                render();
                check(Near(pixel(new Vector3(-.4f, .2f, .01f)), Color.cyan, .08f), "through-preview honors non-fullscreen camera viewport");
                f.Camera.rect = new Rect(0, 0, 1, 1);
                f.Camera.orthographic = true;
                f.Source.transform.localScale = Vector3.one;
                f.Paint.Radius = 1.6f;
                var hover = f.Camera.WorldToScreenPoint(f.Source.transform.position);
                f.Paint.Process(f.Camera, new AuthorInput { Position = hover });
                check(f.Paint.HasHit && f.Paint.Preview.Count > 0 && f.Paint.Preview.Keys.All(i => i < 4) && !f.Paint.BackFaces, "brush picks active surface through unrelated occluder without enabling rear paint");
                f.Paint.Tool = 2;
                f.Paint.SetValue = .5f;
                f.Paint.Strength = 1;
                f.Paint.Process(f.Camera, new AuthorInput { Position = hover, Down = true, Held = true });
                f.Paint.Process(f.Camera, new AuthorInput { Position = hover, Up = true });
                check(f.Paint.Field.Values.Take(4).All(v => v == .5f) && f.Paint.Field.Values.Skip(4).All(v => v == .75f), "actual stroke behind foreground edits only visible author layer values=" + string.Join(",", f.Paint.Field.Values.Select(v => v.ToString()).ToArray()));
                f.Paint.Radius = .45f;
                f.Paint.Process(f.Camera, new AuthorInput { Position = hover });
                overlay.AuthorThrough = false;
                Func<int> whiteRingPixels = () =>
                {
                    render();
                    var point = f.Camera.WorldToScreenPoint(f.Paint.HitWorld + Vector3.right * f.Paint.Radius);
                    int count = 0;
                    for (int y = -3; y <= 3; y++)
                        for (int x = -3; x <= 3; x++)
                        {
                            var c = image.GetPixel(Mathf.RoundToInt(point.x) + x, Mathf.RoundToInt(point.y) + y);
                            if (c.r > .8f && c.g > .8f && c.b > .8f) count++;
                        }
                    return count;
                };
                overlay.CursorThrough = false;
                check(whiteRingPixels() == 0, "ordinary brush ring is actually hidden by the foreground mesh");
                overlay.CursorThrough = true;
                check(whiteRingPixels() > 0, "brush ring crosses foreground even when object through-preview is off");
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(UnityTestCompat.AssetsDirectory, "author-cursor-through.png"), image.EncodeToPNG());
                overlay.AuthorThrough = true;
                f.Paint.Gesture = 1;
                render();
                check(overlay.Mode == 2 && overlay.HasAuthorDepth, "wire-only selection mode has filled author-depth surface");
                f.Paint.SelectCommand(1);
                f.Paint.BackFaces = true;
                render();
                check(overlay.SelectionRebuilds > 0 && coverRenderer.sharedMaterials.SequenceEqual(originalMaterials) && coverMaterial.color == new Color(.05f, .1f, .15f, 1), "through-selection preserves other renderer materials and remains independently selectable");
                f.Paint.BeginSelection(new[] { f.Binding.Source, f.Engine.State.Targets.Single().Mesh }, true);
                f.Paint.BackFaces = false;
                f.Paint.SelectCommand(0);
                overlay.Handle = f.Paint.Handle;
                overlay.Values = new float[overlay.Handle.Rest.Positions.Length];
                overlay.ValuesVersion++;
                overlay.CaptureGroup();
                render();
                var wireBefore = pixel(new Vector3(.4f, .4f, .02f));
                f.Paint.Members.Last().SelectCommand(1);
                overlay.CaptureGroup();
                render();
                var wireAfter = pixel(new Vector3(.4f, .4f, .02f));
                check(overlay.GroupLayerCount == 1 && Near(wireBefore, wireAfter, .015f) && wireAfter.b > wireAfter.r + .3f, "author group shares one depth buffer so selected rear member cannot overwrite front wire actual=" + wireAfter);
                passes = overlay.AuthorDepthPasses;
                f.Paint.SelectCommand(0);
                overlay.CaptureGroup();
                render();
                check(overlay.AuthorDepthPasses == passes, "group selection-only changes reuse the author depth surface");
                f.Paint.Dispose();
                overlay.SyncAuthor();
                check(!overlay.ThroughActive && !overlay.HasAuthorDepth && overlay.GroupLayerCount == 0 && overlay.Mode == 0 && overlay.Alpha == 1, "exit restores prior diagnostic mode and releases author/group depth");
                render();
                check(pixel(new Vector3(-.4f, .2f, .01f)).g < .3f, "after author exit unrelated occluder hides normal diagnostic overlay again");
            }
            finally
            {
                Camera.onPostRender -= overlay.Render;
                f.Camera.targetTexture = null;
                if (oldMain != null) oldMain.tag = oldTag;
                RenderTexture.active = oldActive;
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(coverMaterial);
                Object.DestroyImmediate(sheet);
            }
        }
    }

    static void WeightPixels(Action<bool, string> check)
    {
        using (var f = new Fixture())
        using (var overlay = new Overlay
        {
            Mode = 1,
            Alpha = 1
        }

        )
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader");
            check(shader != null && shader.isSupported, "weight ramp shader compiles on native KKS Unity version");
            overlay.WeightShader = shader;
            f.Paint.Begin(f.Binding, PaintField.Pressure, true);
            overlay.Handle = f.Paint.Handle;
            overlay.Values = new[]
            {
                0f,
                1f,
                1f,
                0f
            };
            var rt = new RenderTexture(512, 512, 24);
            rt.Create();
            var image = new Texture2D(512, 512, TextureFormat.RGB24, false);
            var oldActive = RenderTexture.active;
            var oldMain = Camera.main;
            string oldTag = oldMain == null ? null : oldMain.tag;
            if (oldMain != null)
                oldMain.tag = "Untagged";
            f.Camera.tag = "MainCamera";
            f.Camera.targetTexture = rt;
            f.Camera.rect = new Rect(0, 0, 1, 1);
            f.Camera.aspect = 1;
            f.Camera.clearFlags = CameraClearFlags.SolidColor;
            f.Camera.backgroundColor = Color.black;
            Camera.onPostRender += overlay.Render;
            var view = new WorkspaceView();
            try
            {
                f.Camera.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                image.Apply();
                string path = System.IO.Path.Combine(UnityTestCompat.AssetsDirectory, "weight-ramp.png");
                System.IO.File.WriteAllBytes(path, image.EncodeToPNG());
                foreach (int x in new[]
                {
                    129,
                    160,
                    192,
                    224,
                    256,
                    288,
                    320,
                    352,
                    382
                }

                )
                    check(Near(image.GetPixel(x, 256), WeightPalette.Evaluate((x + .5f - 128) / 256)), "coarse 0–1 triangle maps interpolated scalar to rainbow at x=" + x + " actual=" + image.GetPixel(x, 256) + " expected=" + WeightPalette.Evaluate((x + .5f - 128) / 256) + " uploads=" + overlay.ColorUploads + " resource=" + overlay.ResourceIssue);
                view.ShowAuthor(true);
                var toolbar = new AuthorToolbar(view.Kit, view.AuthorContent, f.Paint, a => a(), overlay.Ramp);
                var legend = view.AuthorContent.GetComponentInChildren<RawImage>();
                check(legend != null && legend.texture == overlay.Ramp && !legend.raycastTarget, "fixed author legend uses exact overlay ramp without intercepting input");
                var form = new UiForm(view.Kit, view.DetailContent, null, null);
                form.WeightLegend(overlay.Ramp);
                form.Finish();
                check(view.DetailContent.GetComponentInChildren<RawImage>().texture == overlay.Ramp, "diagnostic legend shares overlay texture");
                for (int i = 0; i <= 4; i++)
                    check(Near(WeightPalette.Evaluate(i * .25f), new[] { Color.blue, Color.cyan, Color.green, Color.yellow, Color.red }[i], .001f), "weight ramp knot " + i);
                foreach (var kind in new[]
                {
                    PaintField.Pressure,
                    PaintField.Follow
                }

                )
                {
                    f.Paint.Begin(f.Binding, kind, true);
                    foreach (float value in new[]
                    {
                        0f,
                        .25f,
                        .5f,
                        .75f,
                        1f
                    }

                    )
                    {
                        f.Paint.Fill(value);
                        overlay.Handle = f.Paint.Handle;
                        overlay.Values = f.Paint.Field.Values;
                        overlay.ValuesVersion++;
                        f.Camera.Render();
                        image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                        image.Apply();
                        check(Near(image.GetPixel(256, 256), WeightPalette.Evaluate(value)), kind + " filled " + value + " changes actual overlay pixels");
                    }
                }

                int uploads = overlay.ColorUploads;
                for (int i = 0; i < 40; i++)
                    f.Camera.Render();
                check(overlay.ColorUploads == uploads, "rainbow overlay keeps idle color upload cache");
                overlay.Mode = 5;
                for (int mask = 0; mask < 8; mask++)
                {
                    overlay.Values = new[] { (mask & 1) != 0 ? .001f : 0, (mask & 2) != 0 ? .01f : 0, (mask & 4) != 0 ? .1f : 0, (mask & 1) != 0 ? .001f : 0 };
                    overlay.ValuesVersion++;
                    f.Camera.Render();
                    image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                    image.Apply();
                    float u = (333.5f - 128) / 256, v = (221.5f - 128) / 256;
                    float coverage = ((mask & 1) != 0 ? 1 - u : 0) + ((mask & 2) != 0 ? u - v : 0) + ((mask & 4) != 0 ? v : 0);
                    Color expected = coverage >= .5f ? Color.red : Color.blue;
                    check(Near(image.GetPixel(333, 221), expected), "effective projection mask follows midpoint clipping for all positive pressure values case=" + mask);
                }
                uploads = overlay.ColorUploads;
                for (int i = 0; i < 20; i++) f.Camera.Render();
                check(overlay.ColorUploads == uploads, "effective pressure overlay remains cached while idle");
            }
            finally
            {
                Camera.onPostRender -= overlay.Render;
                f.Camera.targetTexture = null;
                if (oldMain != null)
                    oldMain.tag = oldTag;
                RenderTexture.active = oldActive;
                view.Dispose();
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(rt);
            }
        }
    }
}
