using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class SourceGroupTests
{
    public static void Run(Action<bool, string> check)
    {
        var state = new DocumentState();
        var body = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "self",
                Path = "body"
            }
        };
        state.Targets.Add(body);
        var binding = new BindingRecord
        {
            TargetId = body.Id,
            Owner = "self",
            SourceGroup = true,
            Source = new MeshLocator
            {
                Owner = "self",
                Path = "cloth"
            },
            Scope = "coordinate",
            Coordinate = 0
        };
        var field = new WeightField
        {
            Signature = "source",
            Values = new[]
            {
                .2f,
                .4f,
                .8f
            },
            Reference = new[]
            {
                V3.Zero,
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
        state.Fields.Add(field);
        binding.PressureId = field.Id;
        binding.Follow.FollowId = field.Id;
        var second = DocumentCopy.Record(field);
        second.Id = Identity.New();
        state.Fields.Add(second);
        binding.Variants.Add(new SourceVariant { Mesh = new MeshLocator { Owner = "self", Path = "ribbon" }, PressureId = second.Id, Follow = new FollowSettings { FollowId = second.Id, Strength = .2f } });
        state.Bindings.Add(binding);
        var sourceRecord = new TargetRecord
        {
            SourceOnly = true,
            Mesh = binding.Source.Copy(),
            Name = "source topology"
        };
        sourceRecord.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 2, InputSignature = "source", OutputSignature = "subdivided", Faces = new[] { 0 }, WeldGroups = new[] { 0, 1, 2 }, Scope = "coordinate", Coordinate = 0 });
        state.Targets.Add(sourceRecord);
        binding.Follow.Strength = .7f;
        binding.Follow.Groups.Add(new RigidRegion { MaskId = field.Id });
        binding.Variants[0].Follow.Groups.Add(new RigidRegion { MaskId = second.Id });
        state.Validate();
        check(binding.Variants[0].Follow.Strength == .7f && binding.Variants[0].Follow.FollowId == second.Id && binding.Variants[0].Follow.Groups[0].MaskId == second.Id, "shared coefficients preserve independent fields and rigid regions");
        var bytes = DocumentCodec.Encode(state);
        var copy = DocumentCodec.Decode(bytes);
        check(copy.Bindings[0].SourceGroup && copy.Targets[1].SourceOnly && copy.Targets[1].Operations[0].WeldGroups.SequenceEqual(new[] { 0, 1, 2 }), "new group and source topology flags survive FSQ payload");
        check(DocumentCodec.Encode(copy).SequenceEqual(bytes), "group payload roundtrip is stable");
        check(!new BindingRecord().SourceGroup && !new TargetRecord().SourceOnly, "legacy records keep their original target and independent follow semantics");
        var old = DocumentCodec.Clone(state);
        old.Bindings[0].SourceGroup = false;
        old.Bindings[0].Variants[0].Follow.Strength = .1f;
        var oldCopy = DocumentCodec.Decode(DocumentCodec.Encode(old));
        check(oldCopy.Bindings[0].Variants[0].Follow.Strength == .1f && oldCopy.Bindings[0].Follow.Strength == .7f, "old multi-part follow settings do not silently become shared");
        var batch = DocumentSnapshot.CaptureMeshes(state, new[] { body.Mesh.Key, sourceRecord.Mesh.Key });
        var after = batch.EditableCopy(state);
        after.Targets[0].Limit = .03f;
        after.Targets[1].Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 2, InputSignature = "subdivided", OutputSignature = "twice", Faces = new[] { 0 }, WeldGroups = new[] { 0, 1, 2 }, Scope = "coordinate", Coordinate = 0 });
        after.Fields[1].Values[0] = .9f;
        var unrelated = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "other",
                Path = "body"
            }
        };
        state.Targets.Add(unrelated);
        var patch = new DocumentPatch(batch, batch.Recapture(after));
        check(batch.Matches(state), "multi-mesh snapshot ignores unrelated additions");
        var applied = patch.Apply(state, true);
        check(applied.Targets[0].Limit == .03f && applied.Targets[1].Operations.Count == 2 && applied.Fields[1].Values[0] == .9f && ReferenceEquals(applied.Targets[2], unrelated), "batch patch includes all mesh dependencies and preserves unrelated identity");
        var undone = patch.Apply(applied, false);
        check(undone.Targets[0].Limit == 0 && undone.Targets[1].Operations.Count == 1 && undone.Fields[1].Values[0] == .2f, "batch patch undo restores every changed record");
        state.Fields[1].Values[1] = .6f;
        check(!batch.Matches(state), "source member field mutation invalidates the entire batch");
        var surface = new Surface(new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0) }, new[] { 0, 1, 2 });
        var bvh = new Bvh(surface);
        var moved = new Surface(surface.Positions.Select(p => p + new V3(0, 0, 3)).ToArray(), surface.Triangles);
        var clone = bvh.CloneFor(moved);
        clone.Refit();
        check(Math.Abs(clone.Nearest(new V3(.2f, .2f, 2)).Position.Z - 3) < 1e-6f && bvh.Nearest(new V3(.2f, .2f, 2)).Position.Z == 0, "cloned BVH refits independent bounds without changing immutable template");
        var normals = new NormalBuffer(3, surface.Triangles);
        var normalClone = normals.CloneBuffers();
        var a = new V3[3];
        var b = new V3[3];
        normals.Calculate(surface.Positions, a);
        normalClone.Calculate(moved.Positions, b);
        check(a.SequenceEqual(b), "independent normal buffers share immutable incident topology");
    }
}
