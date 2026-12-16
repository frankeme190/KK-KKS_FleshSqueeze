using System;
using System.Linq;
using FleshSqueeze.Core;

static class DocumentPatchTests
{
    public static void Run(Action<bool, string> check)
    {
        var state = new DocumentState();
        var a = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "a",
                Path = "body"
            }
        };
        var b = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "b",
                Path = "body"
            }
        };
        state.Targets.Add(a);
        state.Targets.Add(b);
        var field = new WeightField
        {
            Signature = "mesh",
            Values = new float[3],
            Reference = new[]
            {
                new V3(),
                new V3(1, 0, 0),
                new V3(0, 1, 0)
            },
            Triangles = new[]
            {
                0,
                1,
                2
            }
        };
        var copy = new WeightField
        {
            Signature = field.Signature,
            Values = new[]
            {
                .2f,
                .3f,
                .4f
            },
            Reference = (V3[])field.Reference.Clone(),
            Triangles = (int[])field.Triangles.Clone()
        };
        state.Fields.Add(field);
        state.Fields.Add(copy);
        var binding = new BindingRecord
        {
            TargetId = a.Id,
            Owner = "a",
            Source = a.Mesh.Copy(),
            ProtectionId = field.Id
        };
        state.Bindings.Add(binding);
        var other = new BindingRecord
        {
            TargetId = b.Id,
            Owner = "b",
            Source = b.Mesh.Copy(),
            ProtectionId = copy.Id
        };
        state.Bindings.Add(other);
        state.Validate();
        var snapshot = DocumentSnapshot.Capture(state, a.Mesh.Key);
        var edited = snapshot.EditableCopy(state);
        edited.Targets[0].Limit = .01f;
        edited.Fields[0].Values[0] = .8f;
        check(a.Limit == 0 && field.Values[0] == 0 && ReferenceEquals(edited.Targets[1], b), "candidate clones dependencies and retains unrelated identity");
        var patch = new DocumentPatch(snapshot, snapshot.Recapture(edited));
        b.Limit = .03f;
        copy.Values[0] = .9f;
        check(snapshot.Matches(state), "unrelated edits do not expire candidate");
        var applied = patch.Apply(state, true);
        check(applied.Targets[0].Limit == .01f && applied.Fields[0].Values[0] == .8f && ReferenceEquals(applied.Targets[1], b) && ReferenceEquals(applied.Fields[1], copy), "record patch preserves unrelated objects");
        var restored = patch.Apply(applied, false);
        check(restored.Targets[0].Limit == 0 && restored.Fields[0].Values[0] == 0 && restored.Fields[1].Values[0] == .9f, "patch undo keeps independent subsequent edits");
        field.Values[0] = .1f;
        check(!snapshot.Matches(state), "dependency field edits expire candidate");
        var settings = DocumentSnapshot.Capture(state, a.Mesh.Key, true);
        state.MeshSettings.Add(new MeshEditSettings { Mesh = a.Mesh.Copy(), Weld = false });
        var weld = new DocumentPatch(settings, settings.Recapture(state));
        check(weld.Bytes < 2048 && !weld.TargetIds.Any() && !weld.BindingIds.Any(), "settings history excludes geometry and bindings");
        check(weld.Apply(state, false).MeshSettings.Count == 0 && weld.Apply(state, true).MeshSettings.Count == 1, "settings addition roundtrip");
        var loaded = DocumentCodec.Clone(state);
        check(new TargetRecord().Static && Math.Abs(new Parameters().OuterFeather - .003f) < 1e-9f, "new record defaults are static and 0.3 displayed feather");
        var serialized = DocumentCodec.Decode(DocumentCodec.Encode(state));
        var quick = DocumentCodec.Clone(state);
        check(DocumentCodec.Encode(serialized).SequenceEqual(DocumentCodec.Encode(quick)), "fast in-memory copy preserves serialized model bytes");
        quick.Fields[0].Values[0] = .19f;
        quick.Fields[0].Reference[0] = new V3(17, 0, 0);
        check(state.Fields[0].Values[0] != .19f && state.Fields[0].Reference[0].X != 17, "fast copy isolates weights and reference geometry from source");
        check(ReferenceEquals(loaded.Fields[0].Reference, loaded.Fields[1].Reference) && ReferenceEquals(loaded.Fields[0].Triangles, loaded.Fields[1].Triangles), "schema 2 read shares matching reference geometry");
        check(!ReferenceEquals(loaded.Fields[0].Values, loaded.Fields[1].Values), "independent pressure/protection weights never aliased");
        var bad = DocumentCodec.Clone(state);
        bad.Fields[1].Reference = (V3[])bad.Fields[1].Reference.Clone();
        bad.Fields[1].Reference[0] = new V3(9, 0, 0);
        ReferenceGeometry.Share(bad);
        check(!ReferenceEquals(bad.Fields[0].Reference, bad.Fields[1].Reference), "signature alone cannot alias mismatching geometry");
        bad.Fields[0].Triangles = new[]
        {
            0,
            1,
            9
        };
        bool rejected = false;
        try
        {
            bad.Validate();
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        check(rejected, "field validation rejects invalid indices without constructing adjacency");
    }
}
