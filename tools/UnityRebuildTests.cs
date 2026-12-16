using System;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using FleshSqueeze.Editing;
using FleshSqueeze.Persistence;
using FleshSqueeze.UI;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityRebuildTests
{
    public static void Ready(Engine e)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (timeout.Elapsed.TotalSeconds < 10)
        {
            e.Frame();
            if (e.State.Targets.All(e.Ready))
                return;
            System.Threading.Thread.Sleep(1);
        }

        throw new Exception("Rebuild did not complete: " + e.LastError);
    }

    static Renderer Part(GameObject parent, string name, Mesh mesh)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        return go.AddComponent<MeshRenderer>();
    }

    static void Scan(Engine e)
    {
        e.Catalog.Refresh();
        while (e.Catalog.Busy)
            e.Catalog.Tick();
    }

    public static void Run(Action<bool, string> check)
    {
        var root = new GameObject("rebuild/outfit regression");
        var character = root.AddComponent<ChaControl>();
        var mesh = UnityHostPerformance.Grid(4, 4, -.5f, 1, 0, new Transform[0]);
        var source = UnityHostPerformance.Grid(4, 4, -.3f, .6f, .003f, new Transform[0]);
        var otherSource = UnityHostPerformance.Grid(3, 3, -.2f, .4f, .008f, new Transform[0]);
        var e = new Engine
        {
            GpuEnabled = false
        };
        var history = new History();
        var editor = new MeshEditor(e, history);
        var paint = new PaintSession(e, history, editor.Selections);
        var overlay = new Overlay();
        GameObject copy = null;
        try
        {
            string owner = Catalog.CharacterOwner(character);
            e.Catalog.Owners[owner] = root.transform;
            var body = Part(root, "body", mesh);
            var cloth = Part(root, "ct_cloth", source);
            Scan(e);
            var b = e.Add(e.Catalog.Entries.Single(x => x.Renderer == body), e.Catalog.Entries.Single(x => x.Renderer == cloth));
            for (int cycle = 0; cycle < 10; cycle++)
            {
                var old = b;
                editor.DeleteBinding(b.Id);
                check(e.State.Bindings.Count == 0 && e.State.Field(old.PressureId) == null, "last binding removed " + cycle);
                var targetEntry = e.Catalog.Entries.Single(x => x.Renderer == body);
                var sourceEntry = e.Catalog.Entries.Single(x => x.Renderer == cloth);
                editor.Graph("rebind", () => e.AddGroup(targetEntry, new[] { sourceEntry }), targetEntry.Key);
                b = e.State.Bindings.Single();
                check(b.Id != old.Id && b.PressureId != old.PressureId, "fresh rebind " + cycle);
            }
            history.Clear();
            b.Scope = "coordinate";
            b.Coordinate = 0;
            b.IgnoreVisibility = true;
            var t = e.State.Targets.Single();
            check(t.Static && Math.Abs(b.Parameters.OuterFeather * 100 - .3f) < 1e-7f, "new author defaults: static and displayed feather 0.3");
            b.Parameters.Depth = .025f;
            Ready(e);
            var h = e.Target(t);
            check(h.DisplayPositions.Zip(h.Input.Positions, (a, c) => (a - c).Length).Max() > .001f, "outfit 0 has squeeze before bake");
            var savedPressure = e.State.Field(b.PressureId).Values;
            savedPressure[0] = .57f;
            string id = b.Id;
            character.fileStatus.coordinateType = 1;
            Object.DestroyImmediate(cloth.gameObject);
            cloth = Part(root, "ct_cloth", otherSource);
            Scan(e);
            e.Invalidate();
            Ready(e);
            check(e.State.Bindings.Single().Id == id && !e.Active(b), "outfit switch preserves unsaved binding identity and disables different slot");
            character.fileStatus.coordinateType = 0;
            Object.DestroyImmediate(cloth.gameObject);
            new GameObject("unrelated inserted child").transform.SetParent(root.transform);
            cloth = Part(root, "ct_cloth", source);
            Scan(e);
            e.Invalidate();
            Ready(e);
            check(e.Target(t) == h && e.Catalog.Resolve(b.Source).Renderer == cloth && e.State.Field(b.PressureId).Values[0] == .57f && h.DisplayPositions.Zip(h.Input.Positions, (a, c) => (a - c).Length).Max() > .001f, "returning outfit resolves recreated renderer, preserves weights, and restores squeeze");
            paint.Begin(b, false, false);
            overlay.Handle = paint.Handle;
            overlay.Paint = paint;
            overlay.Values = paint.Field.Values;
            e.Frame();
            overlay.UpdateMeshes();
            int geometry = overlay.GeometryUploads, colors = overlay.ColorUploads, selection = overlay.SelectionRebuilds;
            for (int i = 0; i < 40; i++)
            {
                e.Frame();
                overlay.UpdateMeshes();
            }

            check(overlay.GeometryUploads == geometry && overlay.ColorUploads == colors && overlay.SelectionRebuilds == selection, "paused unchanged author view does not upload geometry/colors/selection");
            check(overlay.WireIndices < h.Rest.Triangles.Length * 2, "wireframe caches unique edges without interior duplicates");
            paint.Fill(.4f);
            e.Frame();
            overlay.UpdateMeshes();
            check(overlay.ColorUploads == colors + 1 && overlay.SelectionRebuilds == selection, "weight update does not rebuild selection indices");
            paint.SelectCommand(0);
            overlay.UpdateMeshes();
            check(overlay.SelectionRebuilds == selection + 1, "selection change invalidates selection layer alone");
            paint.Dispose();
            editor.Subdivide(t, new[] { 0, 1 }, 2);
            t = e.State.Targets.Single();
            b = e.State.Bindings.Single();
            h = e.Target(t);
            e.Frame();
            string signature = h.Signature;
            check(signature == UnityLegacySignature.Signature(h.Basis), "optimized full mesh signature is byte-identical to preview.7");
            var editedUv = MeshData.Clone(h.Basis);
            try
            {
                var uv = new Vector2[editedUv.vertexCount];
                uv[0] += Vector2.one;
                editedUv.uv = uv;
                check(MeshData.Difference(editedUv, t.Operations.Last().OutputParts) == "差异 UV", "signature diagnostics distinguish UV from topology");
            }
            finally { MeshData.Destroy(editedUv); }
            int rebuilds = e.Rebuilds;
            e.Invalidate();
            e.Frame();
            check(e.Ready(t) && e.Target(t) == h && e.Rebuilds == rebuilds, "discovery refresh does not replay unchanged subdivision");
            var store = new Store(e);
            var originalIntent = DocumentCodec.Clone(e.State);
            var firstIntent = DocumentCodec.Clone(e.State);
            firstIntent.Bindings[0].Parameters.Depth = .08f;
            store.QueueScene(store.Pack(firstIntent), new System.Collections.Generic.Dictionary<string, string> { { owner, owner } }, false);
            store.QueueScene(store.Pack(originalIntent), new System.Collections.Generic.Dictionary<string, string> { { owner, owner } }, false);
            store.QueueCharacter(owner, store.Pack(new DocumentState()), false, true);
            bool after = false;
            store.AfterLoads(() => after = true);
            check(store.Loading && !after, "host callbacks queue decode and dependent actions without synchronous mutation");
            store.FlushLoads();
            check(after && !store.Loading && e.State.Bindings.Single().Parameters.Depth == .025f, "scene wins over delayed empty initial card and dependent copy waits for commit");
            Scan(e);
            Ready(e);
            t = e.State.Targets.Single();
            b = e.State.Bindings.Single();
            h = e.Target(t);
            var coord = store.Pack(store.Character(owner, true));
            store.QueueCharacter(owner, coord, true);
            character.fileStatus.coordinateType = 1;
            store.FlushLoads();
            check(e.State.Bindings.Single().Id == b.Id, "obsolete coordinate decode cannot overwrite a different active slot");
            character.fileStatus.coordinateType = 0;
            store.QueueCharacter(owner, coord, true);
            store.CancelLoads();
            check(!store.Loading && e.State.Bindings.Single().Id == b.Id, "scene clear cancels pending loads without replacing intent");
            var data = store.Select(x => true, x => true, x => true);
            copy = new GameObject("copied character");
            var copiedCharacter = copy.AddComponent<ChaControl>();
            string copiedOwner = Catalog.CharacterOwner(copiedCharacter);
            e.Catalog.Owners[copiedOwner] = copy.transform;
            var copiedBody = Part(copy, "body", mesh);
            Part(copy, "ct_cloth", source);
            Store.RemapOwners(data, new System.Collections.Generic.Dictionary<string, string> { { owner, copiedOwner } });
            Scan(e);
            store.LoadScene(data, false, new[] { copiedOwner });
            var copiedTarget = e.State.Targets.Single(x => x.Mesh.Owner == copiedOwner);
            check(e.Ready(t) && e.Target(t) == h, "copy merge retains existing subdivided target handle");
            e.Frame();
            check(e.Rebuilding && !e.Ready(copiedTarget) && MeshData.Get(copiedBody) == mesh, "copy rebuild keeps original renderer until validated candidate ready");
            Ready(e);
            check(e.RebuildReuse == 1 && e.Target(copiedTarget).Signature == signature, "copied character reuses exact verified topology with owned mesh clone");
            check(MeshData.Get(body) != MeshData.Get(copiedBody), "copied outputs never alias native mutable meshes");
            store.RemoveOwner(copiedOwner);
            store.LoadScene(data, false, new[] { copiedOwner });
            copiedTarget = e.State.Targets.Single(x => x.Mesh.Owner == copiedOwner);
            e.Frame();
            check(e.Rebuilding && !e.Ready(copiedTarget), "second copy is pending before template edit");
            editor.Subdivide(e.State.Targets.Single(x => x.Mesh.Owner == owner), new[] { 0 }, 1);
            Ready(e);
            check(e.Target(copiedTarget).Signature == signature && e.Target(e.State.Targets.Single(x => x.Mesh.Owner == owner)).Signature != signature, "changed reuse template falls back to the copied recipe without adopting new topology");
            history.Undo();
            Ready(e);
            t = e.State.Targets.Single(x => x.Mesh.Owner == owner);
            h = e.Target(t);
            check(h.Signature == signature && e.Target(copiedTarget).Signature == signature, "template topology undo preserves restored copy identity and geometry");
            e.Release();
            e.Frame();
            check(e.Rebuilding, "saved topology schedules incremental replay");
            e.Invalidate();
            check(!e.Rebuilding && MeshData.Get(body) == mesh, "reload invalidation cancels stale candidate without renderer write");
            Ready(e);
            check(e.State.Targets.All(e.Ready) && e.Target(e.State.Targets.Single(x => x.Mesh.Owner == owner)).Signature == signature, "incremental restore completes deterministic full-attribute replay");
            store.RemoveOwner(copiedOwner);
            Object.DestroyImmediate(copy);
            copy = null;
            Object.DestroyImmediate(body.gameObject);
            Object.DestroyImmediate(cloth.gameObject);
            Scan(e);
            editor.DeleteBinding(b.Id);
            check(e.State.Bindings.Count == 0, "unresolved target/source binding remains deletable by stable ID");
            history.Undo();
            check(e.State.Bindings.Single().Id == b.Id, "unresolved binding deletion can be undone without native renderer");
            history.Redo();
            check(e.State.Bindings.Count == 0, "unresolved binding deletion can be redone");
        }
        finally
        {
            paint.Dispose();
            overlay.Dispose();
            editor.CancelSubdivision();
            e.Dispose();
            if (copy != null)
                Object.DestroyImmediate(copy);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(otherSource);
        }
    }
}
