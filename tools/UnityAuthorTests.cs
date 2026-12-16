using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using FleshSqueeze.Editing;
using UnityEngine;
using Object = UnityEngine.Object;
using FleshSqueeze.UI;

public static class UnityAuthorTests
{
    static Action<bool, string> check;
    static Vector2 Screen(Camera camera, Vector3 p)
    {
        return camera.WorldToScreenPoint(p);
    }

    static void Box(PaintSession paint, Camera camera, Vector2 a, Vector2 b)
    {
        paint.Process(camera, new AuthorInput { Position = a, Down = true, Held = true });
        paint.Process(camera, new AuthorInput { Position = b, Held = true });
        paint.Process(camera, new AuthorInput { Position = b, Up = true });
    }

    public static void Run(Action<bool, string> assert)
    {
        check = assert;
        var root = new GameObject("Author fixture");
        var mesh = new Mesh
        {
            name = "two separated sheets"
        };
        mesh.vertices = new[]
        {
            new Vector3(-1, -1, 0),
            new Vector3(1, -1, 0),
            new Vector3(1, 1, 0),
            new Vector3(-1, 1, 0),
            new Vector3(-1, -1, .3f),
            new Vector3(1, -1, .3f),
            new Vector3(1, 1, .3f),
            new Vector3(-1, 1, .3f)
        };
        mesh.triangles = new[]
        {
            0,
            2,
            1,
            0,
            3,
            2,
            4,
            6,
            5,
            4,
            7,
            6
        };
        mesh.RecalculateNormals();
        for (int channel = 0; channel < UnityMeshApi.UvChannels; channel++)
            mesh.SetUVs(channel, mesh.vertices.Select(p => new Vector4(p.x, p.y, channel, .5f)).ToList());
        mesh.AddBlendShapeFrame("native", 100, new Vector3[8], new Vector3[8], new Vector3[8]);
        var targetGo = new GameObject("target");
        targetGo.transform.SetParent(root.transform);
        targetGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = targetGo.AddComponent<MeshRenderer>();
        var sourceGo = new GameObject("source");
        sourceGo.transform.SetParent(root.transform);
        sourceGo.transform.localPosition = Vector3.forward * -.05f;
        sourceGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var sourceRenderer = sourceGo.AddComponent<MeshRenderer>();
        var cameraGo = new GameObject("Author camera");
        var camera = cameraGo.AddComponent<Camera>();
        camera.transform.position = new Vector3(0, 0, -5);
        camera.orthographic = true;
        camera.orthographicSize = 2;
        camera.aspect = 1;
        camera.pixelRect = new Rect(0, 0, 512, 512);
        var engine = new Engine
        {
            GpuEnabled = false
        };
        var history = new History();
        var sessions = new SelectionSessions();
        var paint = new PaintSession(engine, history, sessions);
        var editor = new MeshEditor(engine, history, sessions);
        try
        {
            int scans = 0;
            while (engine.Catalog.Busy && scans++ < 10000)
                engine.Catalog.Tick();
            var targetEntry = engine.Catalog.Entries.Single(e => e.Renderer == renderer);
            var sourceEntry = engine.Catalog.Entries.Single(e => e.Renderer == sourceRenderer);
            var target = new TargetRecord
            {
                Mesh = targetEntry.Locator.Copy()
            };
            engine.State.Targets.Add(target);
            var binding = new BindingRecord
            {
                TargetId = target.Id,
                Source = sourceEntry.Locator.Copy(),
                Owner = target.Mesh.Owner,
                Scope = "scene"
            };
            binding.Parameters.Strength = 0;
            engine.State.Bindings.Add(binding);
            engine.Frame();
            paint.BeginSelection(target, true);
            paint.SetFaces(true);
            history.Clear();
            var lo = Screen(camera, new Vector3(-1.3f, -1.3f, 0));
            var hi = Screen(camera, new Vector3(1.3f, 1.3f, 0));
            for (int direction = 0; direction < 4; direction++)
            {
                var a = new Vector2((direction & 1) == 0 ? lo.x : hi.x, (direction & 2) == 0 ? lo.y : hi.y);
                var b = new Vector2((direction & 1) == 0 ? hi.x : lo.x, (direction & 2) == 0 ? hi.y : lo.y);
                Box(paint, camera, a, b);
                check(paint.State.Mask.Indices.SetEquals(new[] { 0, 1 }), "box direction " + direction + " selects only visible sheet from empty start");
            }

            paint.BackFaces = true;
            Box(paint, camera, lo, hi);
            check(paint.State.Mask.Indices.Count == 4, "through box includes occluded faces");
            history.Undo();
            check(paint.State.Mask.Indices.Count == 2, "selection undo restores previous mask");
            history.Redo();
            check(paint.State.Mask.Indices.Count == 4, "selection redo restores through mask");
            paint.SetFaces(false);
            check(paint.Selection.Count == 8, "face to vertex conversion");
            paint.SetFaces(true);
            check(paint.State.Mask.Indices.Count == 4, "vertex to face conversion");
            paint.BackFaces = false;
            targetGo.transform.localScale = new Vector3(-.7f, 1.2f, .5f);
            engine.Frame();
            Box(paint, camera, lo, hi);
            check(paint.State.Mask.Indices.SetEquals(new[] { 0, 1 }), "negative nonuniform scale uses displayed normals for visibility");
            targetGo.transform.localScale = Vector3.one;
            engine.Frame();
            paint.BackFaces = true;
            Box(paint, camera, lo, hi);
            paint.Process(camera, new AuthorInput { Position = lo, Down = true, Held = true });
            paint.Process(camera, new AuthorInput { Position = hi, Held = true, Control = true });
            check(!paint.BoxActive && paint.State.Mask.Indices.Count == 4, "camera takeover cancels uncommitted box");
            paint.Dispose();
            paint.Begin(binding, false, true);
            paint.SelectionOnly = false;
            paint.Radius = 2;
            paint.FollowRadius = false;
            paint.HalfDepth = .1f;
            paint.BackFaces = true;
            paint.Tool = 0; // additive overlap test
            string fieldId = paint.Field.Id;
            var center = Screen(camera, Vector3.zero);
            paint.Process(camera, new AuthorInput { Position = center, Down = true, Held = true });
            paint.Process(camera, new AuthorInput { Position = center, Up = true });
            check(paint.Field.Values.Take(4).All(v => v > 0) && paint.Field.Values.Skip(4).All(v => v == 0), "normal brush writes front layer within depth only");
            var old = (float[])paint.Field.Values.Clone();
            paint.Process(camera, new AuthorInput { Position = center, Down = true, Held = true, Control = true });
            paint.Process(camera, new AuthorInput { Position = center, Held = true });
            check(old.SequenceEqual(paint.Field.Values), "Ctrl release requires new pointer down");
            paint.Process(camera, new AuthorInput { Position = center, Down = true, Held = true, Blocked = true });
            paint.Process(camera, new AuthorInput { Position = center, Held = true });
            check(old.SequenceEqual(paint.Field.Values), "UI-origin drag never paints after leaving UI");
            paint.Process(camera, new AuthorInput { Position = center });
            int preview = paint.PreviewRevision;
            paint.Process(camera, new AuthorInput { Position = center });
            check(paint.PreviewRevision == preview, "paused brush footprint is cached without losing preview identity");
            paint.HalfDepth = .4f;
            paint.Process(camera, new AuthorInput { Position = center });
            check(paint.Preview.Keys.Any(i => i >= 4), "independent depth change invalidates brush cache");
            paint.FollowRadius = false;
            paint.HalfDepth = .1f;
            paint.Mirror = true;
            paint.Process(camera, new AuthorInput { Position = center });
            var expected = paint.Preview.ToDictionary(x => x.Key, x => x.Value);
            paint.Process(camera, new AuthorInput { Position = center, Down = true, Held = true });
            paint.Process(camera, new AuthorInput { Position = center, Up = true });
            check(expected.All(x => Math.Abs(paint.Field.Values[x.Key] - old[x.Key] - x.Value * paint.Strength) < 1e-6f), "mirrored overlapping brush footprint applies once per vertex");
            history.Undo();
            paint.Mirror = false;
            CaptureAuthor(paint, camera, renderer, sourceRenderer);
            paint.Dispose();
            history.Undo();
            check(engine.State.Field(fieldId).Values.All(v => v == 0), "single stroke undo");
            history.Redo();
            check(engine.State.Field(fieldId).Values.SequenceEqual(old), "single stroke redo");
            var h = engine.Target(target);
            string signature = h.Signature;
            string key = sessions.Key(engine, target.Mesh);
            var mask = new SelectionMask
            {
                Faces = true
            };
            mask.Indices.UnionWith(new[] { 0, 1 });
            sessions.Set(key, signature, mask);
            editor.StartSubdivision(target, new[] { 0, 1 }, 3);
            editor.TickSubdivision();
            editor.CancelSubdivision();
            check(engine.Target(target).Signature == signature && sessions.Get(key, signature).Mask.Indices.Count == 2, "cancel candidate leaves live mesh and selection intact");
            editor.Subdivide(target, new[] { 0, 1 }, 3);
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            h = engine.Target(target);
            check(h.Rest.Positions.Length > 8 && sessions.Get(key, h.Signature).Mask.Indices.Count == 128, "three-level transaction preserves selected children");
            check(h.Basis.blendShapeCount == 1 && h.Basis.GetUVs4(UnityMeshApi.UvChannels - 1).Count == h.Basis.vertexCount, "multi-level native shape and final supported UV channel preserved");
            string divided = h.Signature;
            history.Undo();
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            h = engine.Target(target);
            check(h.Signature == signature && sessions.Get(key, signature).Mask.Indices.Count == 2, "topology undo restores mesh and selection");
            history.Undo();
            check(engine.State.Field(fieldId).Values.All(v => v == 0), "weight history before topology remains undoable");
            history.Redo();
            history.Redo();
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            check(engine.Target(target).Signature == divided, "deterministic topology redo");
            var saved = DocumentCodec.Clone(engine.State);
            engine.Release();
            engine.State = saved;
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            check(engine.Target(target).Signature == divided, "schema 2 deterministic saved replay");
            editor.Restore(target, true);
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            check(engine.Target(target).Rest.Positions.Length == 8 && engine.State.Recoveries.Count > 0, "restore preserves recovery snapshot");
            history.Undo();
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            check(engine.Target(target).Signature == divided, "restore undo returns complete topology");
            long budget = history.MaxBytes;
            history.MaxBytes = 1;
            bool rejected = false;
            try
            {
                editor.Graph("over budget", () => engine.State.Targets[0].Limit = .01f);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            check(rejected && engine.State.Targets[0].Limit == 0, "over-budget structural transaction leaves document unchanged");
            history.MaxBytes = budget;
            paint.Begin(binding, false, false);
            paint.Gesture = 1;
            paint.Process(camera, new AuthorInput { Position = new Vector2(1, 1), Down = true, Held = true });
            check(paint.Phase == AuthorPhase.Selecting && paint.BoxActive, "box drag owns selection input state");
            paint.ReleasePointer();
            check(paint.Phase == AuthorPhase.AwaitPress && !paint.BoxActive, "tool switch cancels pending rectangle and requires fresh press");
            paint.Process(camera, new AuthorInput { Position = new Vector2(20, 20), Held = true });
            check(!paint.BoxActive && paint.Phase == AuthorPhase.AwaitPress, "held mouse cannot restart after tool switch");
            paint.Dispose();
            target = engine.State.Targets.Find(t => t.Id == target.Id);
            string currentSignature = engine.Target(target).Signature;
            editor.StartSubdivision(target, new[] { 0 }, 1);
            while (editor.Building)
                editor.TickSubdivision();
            engine.State.Targets[0].Limit = .003f;
            rejected = false;
            try
            {
                editor.CommitSubdivision();
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            check(rejected && engine.Target(target).Signature == currentSignature && engine.State.Targets[0].Limit == .003f, "stale candidate never overwrites newer parameters");
            var bounded = new History
            {
                MaxBytes = 20
            };
            bounded.Add("a", () =>
            {
            }, () =>
            {
            }, 15);
            bounded.Add("b", () =>
            {
            }, () =>
            {
            }, 15);
            check(bounded.Bytes == 15 && bounded.Notice != null, "history memory eviction is bounded and announced");
            WeldAttributes();
            WeldRuntime();
            ScopedEdits();
        }
        finally
        {
            paint.Dispose();
            editor.CancelSubdivision();
            engine.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(cameraGo);
            Object.DestroyImmediate(mesh);
        }
    }

    static void ScopedEdits()
    {
        var root = new GameObject("Scoped edit fixture");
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
        mesh.RecalculateNormals();
        var renderers = new MeshRenderer[4];
        for (int i = 0; i < 4; i++)
        {
            var go = new GameObject("part" + i);
            go.transform.SetParent(root.transform);
            go.transform.localPosition = new Vector3(i / 2 * 3, 0, i % 2 * .001f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderers[i] = go.AddComponent<MeshRenderer>();
        }

        var e = new Engine
        {
            GpuEnabled = true,
            GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute")
        };
        var history = new History();
        var editor = new MeshEditor(e, history);
        try
        {
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var entries = renderers.Select(r => e.Catalog.Entries.Single(x => x.Renderer == r)).ToArray();
            var a = e.Add(entries[0], entries[1]);
            var b = e.Add(entries[2], entries[3]);
            foreach (var item in e.State.Targets)
                item.Static = false;
            e.Frame();
            var ta = e.State.Targets.Find(t => t.Id == a.TargetId);
            var tb = e.State.Targets.Find(t => t.Id == b.TargetId);
            var ha = e.Target(ta);
            var hb = e.Target(tb);
            var gpuB = e.Bindings[b.Id].Gpu;
            var bvhB = hb.Bvh;
            int generation = e.Generation;
            int pose = ha.InputVersion;
            ha.Capture(false);
            ha.Capture(false);
            check(ha.InputVersion == pose && ReferenceEquals(ha.Rest.Neighbors, ha.Input.Neighbors) && ReferenceEquals(ha.Rest.Neighbors, ha.Pick.Neighbors), "unchanged input keeps pose version and immutable adjacency is shared");
            editor.Graph("local weld", () => e.Settings(ta.Mesh, true).Weld = false, ta.Mesh.Key, true);
            e.Frame();
            check(e.Target(ta) == ha && e.Target(tb) == hb && hb.Bvh == bvhB && e.Bindings[b.Id].Gpu == gpuB && e.Generation == generation, "local weld retains both mesh handles and unrelated GPU/BVH resources");
            check(e.Settings(ta.Mesh, false).Weld == false, "scoped settings commit");
            history.Undo();
            history.Redo();
            check(e.Target(tb) == hb && e.Settings(ta.Mesh, false).Weld == false, "settings undo/redo preserves unrelated runtime");
            editor.StartSubdivision(ta, new[] { 0 }, 1);
            while (editor.Building)
                editor.TickSubdivision();
            bool wrongTarget = false;
            try
            {
                editor.CommitSubdivision(tb.Id);
            }
            catch (InvalidOperationException)
            {
                wrongTarget = true;
            }

            check(wrongTarget && editor.PreparedFor(ta.Id) && !editor.PreparedFor(tb.Id), "switching target keeps candidate but rejects committing from another target context");
            editor.Graph("unrelated limit", () => e.State.Targets.Find(t => t.Id == tb.Id).Limit = .003f, tb.Mesh.Key);
            e.State.Field(b.ProtectionId).Values[0] = .7f;
            string otherKey = editor.Selections.Key(e, tb.Mesh);
            var mask = new SelectionMask();
            mask.Indices.Add(1);
            editor.Selections.Set(otherKey, hb.Signature, mask);
            editor.CommitSubdivision();
            ta = e.State.Targets.Find(t => t.Id == ta.Id);
            check(e.Target(ta).Rest.Positions.Length == 6 && e.Target(tb) == hb && e.Bindings[b.Id].Gpu == gpuB, "subdivision accepts unrelated edits without rebuilding their resources");
            check(e.Target(ta) == ha && ha.TopologyVersion > 1, "owned mesh keeps identity while topology revision advances");
            history.Undo();
            check(e.State.Targets.Find(t => t.Id == tb.Id).Limit == .003f && e.State.Field(b.ProtectionId).Values[0] == .7f && editor.Selections.Get(otherKey, hb.Signature).Mask.Indices.Contains(1), "topology undo retains unrelated newer parameters, weights and selection");
            ta = e.State.Targets.Find(t => t.Id == ta.Id);
            bool failed = false;
            try
            {
                editor.Graph("invalid", () => e.State.Targets.Find(t => t.Id == ta.Id).Limit = -1, ta.Mesh.Key);
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }

            check(failed && e.State.Targets.Find(t => t.Id == ta.Id).Limit == 0 && e.Target(tb) == hb, "failed local edit rolls back only its records");
            int fieldCount = e.State.Fields.Count;
            failed = false;
            try
            {
                editor.Graph("partial allocation", () =>
                {
                    e.State.Fields.Add(new WeightField());
                    throw new InvalidOperationException("injected after allocation");
                }, ta.Mesh.Key);
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }

            check(failed && e.State.Fields.Count == fieldCount && e.Target(tb) == hb, "failed scoped mutation discards unreferenced newly allocated records");
            e.Enabled = false;
            e.Frame();
            int captures = hb.CaptureVersion;
            var originalOutput = hb.Output;
            e.Frame();
            check(hb.CaptureVersion == captures && hb.Output == originalOutput && e.OutputReadbacks == 0 && e.SolveReadbacks == 0, "disabled idle engine reuses native base output without sampling or GPU readback");
            e.Enabled = true;
            e.Frame();
            check(e.OutputReadbacks == 2 && e.LastError == null, "reenabling submits both targets and completes in the same frame");
        }
        finally
        {
            editor.CancelSubdivision();
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }
    }

    static List<Vector4> GetUVs4(this Mesh mesh, int channel)
    {
        var result = new List<Vector4>();
        mesh.GetUVs(channel, result);
        return result;
    }

    static void WeldAttributes()
    {
        var mesh = new Mesh();
        mesh.vertices = new[]
        {
            Vector3.zero,
            Vector3.right,
            Vector3.up,
            Vector3.right,
            Vector3.one - Vector3.forward,
            Vector3.up
        };
        mesh.triangles = new[]
        {
            0,
            1,
            2,
            3,
            4,
            5
        };
        mesh.RecalculateNormals();
        string topology = MeshData.TopologySignature(mesh);
        string attributes = MeshData.Signature(mesh);
        mesh.uv = mesh.vertices.Select(v => new Vector2(v.x, v.y)).ToArray();
        check(MeshData.TopologySignature(mesh) == topology && MeshData.Signature(mesh) != attributes, "attribute-only change preserves topology identity but changes full checksum");
        try
        {
            check(MeshData.BuildWeld(mesh, MeshData.Surface(mesh)).Count == 2, "native attribute-compatible seam recognized");
            mesh.AddBlendShapeFrame("normalOnly", 100, new Vector3[6], Enumerable.Repeat(Vector3.right * .5f, 6).ToArray(), new Vector3[6]);
            var normalGo = new GameObject("normal-only input fixture");
            normalGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var normalRenderer = normalGo.AddComponent<MeshRenderer>();
            using (var handle = new MeshHandle(normalRenderer))
            {
                handle.Capture(false);
                int input = handle.InputVersion, display = handle.DisplayVersion;
                var positions = (V3[])handle.DisplayPositions.Clone();
                handle.SetBakeWeight("normalOnly", 100);
                handle.Capture(false);
                check(handle.InputVersion > input && handle.DisplayVersion > display && positions.SequenceEqual(handle.DisplayPositions), "normal-only shape advances input and display versions without moving vertices");
            }

            Object.DestroyImmediate(normalGo);
            mesh.ClearBlendShapes();
            var seam = MeshData.BuildWeld(mesh, MeshData.Surface(mesh));
            var displacement = new V3[6];
            displacement[0] = new V3(0, 0, .1f);
            V3[] normals, tangents;
            MeshData.ShadingDelta(mesh, displacement, out normals, out tangents, seam);
            check((normals[1] - normals[3]).Length < 1e-6f, "baked smooth seam normal correction remains continuous");
            var delta = new Vector3[6];
            delta[3] = Vector3.forward * .02f;
            mesh.AddBlendShapeFrame("split", 100, delta, new Vector3[6], new Vector3[6]);
            check(MeshData.BuildWeld(mesh, MeshData.Surface(mesh)).Count == 0, "native incompatible morph prevents edge welding");
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    static void WeldRuntime()
    {
        var mesh = new Mesh
        {
            name = "runtime seam"
        };
        mesh.vertices = new[]
        {
            Vector3.zero,
            Vector3.right,
            Vector3.up,
            Vector3.right,
            new Vector3(1, 1, 0),
            Vector3.up
        };
        mesh.triangles = new[]
        {
            0,
            1,
            2,
            3,
            4,
            5
        };
        mesh.RecalculateNormals();
        var root = new GameObject("weld runtime fixture");
        var targetGo = new GameObject("target");
        targetGo.transform.SetParent(root.transform);
        targetGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = targetGo.AddComponent<MeshRenderer>();
        var sourceGo = new GameObject("source");
        sourceGo.transform.SetParent(root.transform);
        sourceGo.transform.localPosition = new Vector3(0, 0, .001f);
        sourceGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var sourceRenderer = sourceGo.AddComponent<MeshRenderer>();
        var e = new Engine
        {
            GpuEnabled = false
        };
        var history = new History();
        var editor = new MeshEditor(e, history);
        try
        {
            while (e.Catalog.Busy)
                e.Catalog.Tick();
            var t = new TargetRecord
            {
                Mesh = e.Catalog.Entries.Single(x => x.Renderer == renderer).Locator.Copy(),
                Static = false,
                Limit = .002f
            };
            e.State.Targets.Add(t);
            var b = new BindingRecord
            {
                TargetId = t.Id,
                Source = e.Catalog.Entries.Single(x => x.Renderer == sourceRenderer).Locator.Copy(),
                Owner = t.Mesh.Owner,
                Scope = "scene"
            };
            b.Parameters.Depth = .02f;
            b.Parameters.Protection = true;
            b.Parameters.Smoothing = 0;
            e.State.Bindings.Add(b);
            var protection = e.EnsureField(null, e.Target(t));
            protection.Values[3] = 1;
            b.ProtectionId = protection.Id;
            var second = new BindingRecord
            {
                TargetId = t.Id,
                Source = b.Source.Copy(),
                Owner = t.Mesh.Owner,
                Scope = "scene",
                Parameters = b.Parameters.Copy(),
                ProtectionId = protection.Id
            };
            e.State.Bindings.Add(second);
            e.Frame();
            var h = e.Target(t);
            var cpu = (V3[])h.DisplayPositions.Clone();
            check(cpu[0].Length > .0001f && (cpu[1] - cpu[3]).Length < 1e-7f && protection.Values[3] == 1 && protection.Values[1] == 0, "runtime weld averages conflicting displacement without rewriting old weights");
            check(cpu.Zip(h.Rest.Positions, (a, c) => (a - c).Length).All(d => d <= .002001f), "total displacement cap follows seam averaging");
            e.GpuShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
            e.GpuEnabled = true;
            e.Frame();
            check(e.LastError == null && e.SolveReadbacks == 0 && e.OutputReadbacks == 1 && cpu.Zip(e.Target(t).DisplayPositions, (a, c) => (a - c).Length).Max() < 1e-6f, "GPU seams/cap stay on device; only final output reads once and matches CPU");
            e.InspectBinding = b.Id;
            e.Frame();
            check(e.SolveReadbacks == 1 && e.OutputReadbacks == 1 && e.Bindings[b.Id].Result != null, "inspected binding alone permits additional preview readback");
            e.InspectBinding = null;
            t.Static = true;
            e.GpuEnabled = false;
            e.Frame();
            var staticCpu = e.Static.Get(t.Id).Delta;
            e.GpuEnabled = true;
            e.Static.Refresh(t.Id);
            e.Frame();
            check(e.LastError == null && e.GpuBodySolves == 2 && e.SolveReadbacks == 0 && e.OutputReadbacks == 1 && staticCpu.Zip(e.Static.Get(t.Id).Delta, (a, c) => (a - c).Length).Max() < 1e-6f, "static GPU freezes finalized multiple-source seam average and cap with one target readback");
            check(cpu.Zip(h.DisplayPositions, (a, c) => (a - c).Length).Max() < 1e-6f && protection.Values[3] == 1, "static GPU keeps conflicting old seam weights and original visible shape");
            e.Frame();
            check(e.GpuBodySolves == 0 && e.OutputReadbacks == 0, "static multi-source GPU cache avoids idle readbacks");
            t.Static = false;
            e.GpuEnabled = false;
            e.Frame();
            foreach (bool all in new[]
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
                    editor.Bake(t, b, all, blend, "test");
                    t = e.State.Targets.Single();
                    var evidence = t.Operations.Last().Bake;
                    check(evidence != null && evidence.Error <= evidence.Tolerance && evidence.SourceIds.Length == 2 && evidence.InputFingerprint.Length == 64 && !ReferenceEquals(evidence.Parameters[0], b.Parameters), "bake stores independent parameters and verified reference residual");
                    e.Frame();
                    check(cpu.Zip(e.Target(t).DisplayPositions, (a, c) => (a - c).Length).Max() < 2e-6f, "reference bake plus remaining sources matches live welded output all=" + all + " shape=" + blend);
                    history.Undo();
                    t = e.State.Targets.Single();
                    b = e.State.Bindings.Find(x => x.Id == b.Id);
                    e.Frame();
                }

            e.State.Bindings.ForEach(x => x.Enabled = false);
            e.Frame();
            check(e.Target(t).DisplayPositions.Zip(e.Target(t).Rest.Positions, (a, c) => (a - c).Length).All(d => d == 0), "zero live effect preserves original seam input");
            var settings = e.Settings(t.Mesh, true);
            settings.Signature = e.Target(t).Signature;
            settings.Excluded = new[]
            {
                1,
                2
            };
            editor.Subdivide(t, new[] { 0, 1 }, 2);
            t = e.State.Targets.Single();
            check(e.Target(t).Weld.Count > 2 && e.Target(t).EditWeld.Count == 0, "excluded seam groups propagate across multiple subdivision levels");
            var lineage = MeshData.BuildWeld(mesh, MeshData.Surface(mesh));
            var replayMesh = Object.Instantiate(mesh);
            try
            {
                foreach (var operation in t.Operations.Where(o => o.Kind == "subdivide"))
                {
                    var plan = MeshData.ReplaySubdivision(replayMesh, operation);
                    lineage = lineage.Expand(plan);
                    var next = MeshData.Subdivide(replayMesh, plan);
                    Object.DestroyImmediate(replayMesh);
                    replayMesh = next;
                }

                check(lineage.Groups.SequenceEqual(e.Target(t).Weld.Groups), "runtime weld identity follows exact subdivision lineage");
            }
            finally
            {
                Object.DestroyImmediate(replayMesh);
            }

            history.Undo();
            history.Redo();
            t = e.State.Targets.Single();
            check(lineage.Groups.SequenceEqual(e.Target(t).Weld.Groups) && e.Target(t).EditWeld.Count == 0, "weld lineage and exclusions survive topology undo and redo");
            editor.Restore(t, true);
            t = e.State.Targets.Single();
            check(e.Target(t).EditWeld.Count == 0 && e.Settings(t.Mesh, false).Signature == e.Target(t).Signature, "restore maps seam exclusions to original topology");
            e.State.Bindings.ForEach(x => x.Enabled = true);
            b = e.State.Bindings.First();
            editor.Bake(t, b, true, true, "excluded");
            t = e.State.Targets.Single();
            check(e.Target(t).EditWeld.Count == 0, "baking retains excluded seam identity");
            history.Undo();
            t = e.State.Targets.Single();
            var oldSurface = MeshData.Surface(mesh);
            var legacy = Subdivision.Build(oldSurface, new[] { 0 });
            var candidate = MeshData.Subdivide(mesh, legacy);
            try
            {
                t.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 0, Faces = new[] { 0 }, InputSignature = MeshData.Signature(mesh), OutputSignature = MeshData.Signature(candidate), Scope = "scene" });
                e.State.Schema = 1;
                var migrated = DocumentCodec.Decode(DocumentCodec.Encode(e.State));
                e.Release();
                e.State = migrated;
                check(e.Target(e.State.Targets.Single()).Signature == MeshData.Signature(candidate) && e.State.Recoveries.Count > 0, "schema1 subdivision replays legacy vertex ordering with recovery");
            }
            finally
            {
                Object.DestroyImmediate(candidate);
            }
        }
        finally
        {
            editor.CancelSubdivision();
            e.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }
    }

    static void CaptureAuthor(PaintSession paint, Camera camera, MeshRenderer renderer, MeshRenderer source)
    {
        string path = UnityTestCompat.AssetsDirectory;
        var texture = new RenderTexture(1440, 960, 24);
        texture.Create();
        var uiCameraGo = new GameObject("author UI capture");
        var uiCamera = uiCameraGo.AddComponent<Camera>();
        uiCamera.targetTexture = texture;
        uiCamera.orthographic = true;
        uiCamera.transform.position = new Vector3(0, 0, -10);
        uiCamera.nearClipPlane = .1f;
        uiCamera.farClipPlane = 100;
        uiCamera.clearFlags = CameraClearFlags.SolidColor;
        uiCamera.backgroundColor = UiKit.Hex(0x0b1018);
        var view = new WorkspaceView();
        view.Canvas.renderMode = RenderMode.ScreenSpaceCamera;
        view.Canvas.worldCamera = uiCamera;
        view.Canvas.planeDistance = 1;
        view.Show(true);
        view.Geometry = new Rect(40, 40, 1240, 820);
        view.ShowAuthor(true);
        view.SetTabs(1, true);
        view.Context.text = "目标保护 · two separated sheets";
        var legendTexture = WeightPalette.CreateTexture();
        var toolbar = new AuthorToolbar(view.Kit, view.AuthorContent, paint, a => a(), legendTexture);
        toolbar.Refresh();
        var form = new UiForm(view.Kit, view.DetailContent, null, null);
        form.Section("法线投射笔刷", "隔离测试夹具 · 半径与深度使用世界空间距离");
        form.Number("半径", () => paint.Radius, v => paint.Radius = v, .00001f, 10);
        form.Number("半深度", () => paint.Depth, v =>
        {
            paint.FollowRadius = false;
            paint.HalfDepth = v;
        }, .00001f, 10);
        form.Note("目标保护 · 冷色 0 → 暖色 1\n金色：选区；弱金色：遮挡选区\nShift 加选 · Alt 减选 · Ctrl 临时相机", 72);
        form.Finish();
        foreach (var node in view.Root.GetComponentsInChildren<Transform>(true))
            node.gameObject.layer = 5;
        uiCamera.cullingMask = 1 << 5;
        try
        {
            view.Tick(1);
            Canvas.ForceUpdateCanvases();
            view.Tick(1);
            Canvas.ForceUpdateCanvases();
            uiCamera.Render();
            SaveImage(texture, System.IO.Path.Combine(path, "ui-author.png"));
            view.Geometry = new Rect(20, 20, 900, 540);
            view.Tick(1);
            Canvas.ForceUpdateCanvases();
            view.Tick(1);
            Canvas.ForceUpdateCanvases();
            check(view.DetailContent.rect.width > 350, "compact author inspector remains readable");
            uiCamera.Render();
            SaveImage(texture, System.IO.Path.Combine(path, "ui-author-compact.png"));
        }
        finally
        {
            view.Dispose();
            Object.DestroyImmediate(legendTexture);
            Object.DestroyImmediate(uiCameraGo);
            Object.DestroyImmediate(texture);
        }

        var rt = new RenderTexture(512, 512, 24);
        rt.Create();
        var previous = camera.targetTexture;
        var tag = camera.tag;
        var material = new Material(Shader.Find("Unlit/Color"));
        material.color = new Color(.4f, .35f, .3f);
        var original = renderer.sharedMaterial;
        renderer.sharedMaterial = material;
        source.enabled = false;
        camera.targetTexture = rt;
        camera.tag = "MainCamera";
        var overlay = new Overlay
        {
            Handle = paint.Handle,
            Paint = paint,
            Values = paint.Field.Values,
            Mode = 3
        };
        Camera.CameraCallback draw = c => overlay.Render(c);
        Camera.onPostRender += draw;
        try
        {
            camera.Render();
            SaveImage(rt, System.IO.Path.Combine(path, "author-normal-brush.png"));
        }
        finally
        {
            Camera.onPostRender -= draw;
            overlay.Dispose();
            renderer.sharedMaterial = original;
            source.enabled = true;
            camera.tag = tag;
            camera.targetTexture = previous;
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(rt);
        }
    }

    static void SaveImage(RenderTexture rt, string path)
    {
        var old = RenderTexture.active;
        RenderTexture.active = rt;
        var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        shot.Apply();
        System.IO.File.WriteAllBytes(path, shot.EncodeToPNG());
        Object.DestroyImmediate(shot);
        RenderTexture.active = old;
    }
}
