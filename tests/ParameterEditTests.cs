using System;
using System.Linq;
using FleshSqueeze.Core;

static class ParameterEditTests
{
    public static void Run(Action<bool, string> check)
    {
        var state = new DocumentState();
        var target = new TargetRecord { Mesh = new MeshLocator { Owner = "self", Path = "body" } };
        var binding = new BindingRecord { TargetId = target.Id, Owner = "self", Source = new MeshLocator { Owner = "self", Path = "cloth" }, AutomaticScope = true, SourceGroup = true };
        state.Fields.Add(new WeightField { Id = "independent", Signature = "cloth", Values = new[] { 1f, 1f, 1f }, Reference = new[] { V3.Zero, new V3(1, 0, 0), new V3(0, 1, 0) }, Triangles = new[] { 0, 1, 2 } });
        binding.Variants.Add(new SourceVariant { Mesh = new MeshLocator { Owner = "self", Path = "ribbon" }, PressureId = "independent", Follow = new FollowSettings { FollowId = "independent" } });
        state.Targets.Add(target);
        state.Bindings.Add(binding);
        var edits = new ParameterEdits();
        float initial = binding.Parameters.Depth;
        for (int i = 1; i <= 100; i++)
            edits.Edit(binding, p => p.Depth = .001f * i, false);
        check(edits.Pending && binding.Parameters.Depth == initial && Math.Abs(edits.Body(binding).Depth - .1f) < 1e-6f, "100 slider updates only change the draft and preserve runtime intent");
        var saved = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(saved.Bindings[0].Parameters.Depth == initial, "uncommitted draft is separate from persistent data");
        var changes = edits.Commit(state);
        check(changes.Count == 1 && !edits.Pending && Math.Abs(binding.Parameters.Depth - .1f) < 1e-6f, "one slider gesture commits the final value once");
        changes[0].Apply(state, false);
        check(binding.Parameters.Depth == initial, "gesture undo restores the actual starting value");
        changes[0].Apply(state, true);
        check(Math.Abs(binding.Parameters.Depth - .1f) < 1e-6f, "gesture redo restores the committed value");
        edits.EditFollow(binding, 0, s => s.Strength = .4f, false);
        check(binding.Follow.Strength == 1 && binding.Variants[0].Follow.Strength == 1 && edits.Follow(binding, 0).Strength == .4f, "group follow draft does not partially update runtime members");
        changes = edits.Commit(state);
        check(binding.Follow.Strength == .4f && binding.Variants[0].Follow.Strength == .4f && binding.Variants[0].Follow.FollowId == "independent", "group commit synchronizes coefficients and preserves independent fields");
        changes[0].Apply(state, false);
        check(binding.Variants[0].Follow.Strength == 1 && binding.Variants[0].Follow.FollowId == "independent", "follow undo preserves member-owned data");
        edits.EditLimit(target, .02f, false);
        check(target.Limit == 0 && edits.Limit(target) == .02f, "target displacement cap also uses a separate draft");
        changes = edits.Commit(state);
        changes[0].Apply(state, false);
        check(target.Limit == 0, "cap commit participates in ordered undo");
        target.Limit = .015f;
        for (int i = 1; i <= 100; i++)
            edits.EditCorrection(target, i / 100f, false);
        check(target.CorrectiveSmoothing == 0 && edits.Correction(target) == 1 && target.Limit == .015f, "corrective slider keeps target intent unchanged throughout a drag");
        changes = edits.Commit(state);
        check(changes.Count == 1 && target.CorrectiveSmoothing == 1 && target.Limit == .015f, "corrective gesture commits once without resetting the displacement cap");
        changes[0].Apply(state, false);
        check(target.CorrectiveSmoothing == 0 && target.Limit == .015f, "corrective smoothing undo restores target values");
        changes[0].Apply(state, true);
        edits.EditLimit(target, .03f, false);
        changes = edits.Commit(state);
        check(target.CorrectiveSmoothing == 1 && target.Limit == .03f, "cap edits preserve corrective smoothing");
        edits.EditCorrection(target, .4f, true);
        check(target.CorrectiveSmoothing == .4f, "optional live preview applies corrective smoothing");
        changes = edits.Commit(state);
        changes[0].Apply(state, false);
        check(target.CorrectiveSmoothing == 1, "live corrective preview retains its original value for undo");
        check(DocumentCodec.Decode(DocumentCodec.Encode(state)).Targets[0].CorrectiveSmoothing == 1, "corrective value roundtrips through shared optional schema data");
        var targetReplacement = DocumentCopy.Record(target);
        edits.EditCorrection(target, .5f, false);
        state.Targets[0] = targetReplacement;
        check(edits.Commit(state).Count == 0 && targetReplacement.CorrectiveSmoothing == 1, "host-replaced target discards stale corrective draft");
        edits.Edit(binding, p => p.Depth = .05f, true);
        check(binding.Parameters.Depth == .05f, "optional continuous preview applies intermediate values");
        changes = edits.Commit(state);
        changes[0].Apply(state, false);
        check(Math.Abs(binding.Parameters.Depth - .1f) < 1e-6f, "continuous preview retains the first value for undo");
        edits.Edit(binding, p => p.Depth = .9f, false);
        var replacement = DocumentCopy.Record(binding);
        replacement.Parameters.Depth = .2f;
        state.Bindings[0] = replacement;
        check(edits.Commit(state).Count == 0 && replacement.Parameters.Depth == .2f, "host load replacing an equal-ID record discards the stale draft");
        edits.Edit(replacement, p => p.Depth = .2f, false);
        check(edits.Commit(state).Count == 0, "unchanged gestures do not consume undo history");
        var portable = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(portable.Bindings[0].AutomaticScope, "automatic ownership persists through the shared optional schema field");
        replacement.AutomaticScope = false;
        portable = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(!portable.Bindings[0].AutomaticScope, "legacy and manual ownership remain manual after save roundtrip");
        check(!portable.Bindings[0].Follow.StableContact && !portable.Bindings[0].Follow.BalancedConstraints, "missing optional follow policy fields retain the legacy algorithm");
        replacement.Follow.StableContact = replacement.Follow.BalancedConstraints = true;
        replacement.SynchronizeGroupParameters();
        portable = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(portable.Schema == 3 && portable.Bindings[0].Follow.StableContact && portable.Bindings[0].Follow.BalancedConstraints && portable.Bindings[0].Variants[0].Follow.StableContact && portable.Bindings[0].Variants[0].Follow.FollowId == "independent", "new policy flags roundtrip in optional schema 3 fields with independent member masks retained");
    }
}
