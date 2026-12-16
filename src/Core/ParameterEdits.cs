using System;
using System.Collections.Generic;
using System.Linq;

namespace FleshSqueeze.Core
{
    // Small author drafts keep expensive runtime intent unchanged until a gesture ends.
    public sealed class ParameterEdits
    {
        BindingRecord binding;
        TargetRecord target;
        Parameters beforeBody, body;
        FollowSettings beforeFollow, follow;
        List<FollowMaterialChange> sharedMaterials;
        int part;
        float beforeLimit, limit;
        float beforeCorrection, correction;
        public bool Pending => beforeBody != null || beforeFollow != null || target != null;

        public Parameters Body(BindingRecord value) => binding == value && body != null ? body : value.Parameters;
        public FollowSettings Follow(BindingRecord value, int member) => binding == value && follow != null && member == part ? follow : value.FollowAt(member);
        public FollowSettings Material(BindingRecord value, int member, FollowSettings material) => binding == value && follow != null && member == part ? follow : material;
        public float Limit(TargetRecord value) => target == value ? limit : value.Limit;
        public float Correction(TargetRecord value) => target == value ? correction : value.CorrectiveSmoothing;

        void Bind(BindingRecord value)
        {
            if (binding != null && binding != value)
                throw new InvalidOperationException("请先结束当前参数调整");
            binding = value;
        }

        public void Edit(BindingRecord value, Action<Parameters> write, bool live)
        {
            Bind(value);
            if (beforeBody == null)
            {
                beforeBody = value.Parameters.Copy();
                body = beforeBody.Copy();
            }
            write(body);
            if (live)
                value.Parameters = body.Copy();
        }

        public void EditFollow(BindingRecord value, int member, Action<FollowSettings> write, bool live, List<FollowMaterialMember> scope = null)
        {
            Bind(value);
            if (beforeFollow != null && part != member)
                throw new InvalidOperationException("请先结束当前来源部件调整");
            if (beforeFollow == null)
            {
                part = member;
                beforeFollow = value.FollowAt(member).Copy();
                follow = beforeFollow.Copy();
                if (scope != null)
                {
                    sharedMaterials = new List<FollowMaterialChange>();
                    foreach (var m in scope) sharedMaterials.Add(new FollowMaterialChange { BindingId = m.Binding.Id, Part = m.Part, Before = m.Settings.Copy() });
                    FollowMaterials.Copy(scope[0].Settings, follow);
                }
            }
            write(follow);
            if (live)
            {
                value.FollowAt(member).CopyParametersFrom(follow);
                value.SynchronizeGroupParameters();
                if (scope != null && !FollowMaterials.Same(beforeFollow, follow)) foreach (var m in scope) FollowMaterials.Copy(follow, m.Settings);
            }
        }

        void BeginTarget(TargetRecord value)
        {
            if (target != null && target != value)
                throw new InvalidOperationException("请先结束当前目标调整");
            if (target == null)
            {
                target = value;
                beforeLimit = value.Limit;
                limit = beforeLimit;
                beforeCorrection = value.CorrectiveSmoothing;
                correction = beforeCorrection;
            }
        }

        public void EditLimit(TargetRecord value, float next, bool live)
        {
            BeginTarget(value);
            limit = next;
            if (live)
                value.Limit = next;
        }

        public void EditCorrection(TargetRecord value, float next, bool live)
        {
            BeginTarget(value);
            correction = Numbers.Unit(next);
            if (live)
                value.CorrectiveSmoothing = correction;
        }

        public List<ParameterChange> Commit(DocumentState state)
        {
            var result = new List<ParameterChange>();
            if (binding != null && state.Bindings.Find(b => b.Id == binding.Id) == binding)
            {
                if (beforeBody != null && !Same(beforeBody, body))
                    result.Add(new ParameterChange { BindingId = binding.Id, BeforeBody = beforeBody, AfterBody = body.Copy(), Label = "勒肉参数" });
                if (beforeFollow != null && !Same(beforeFollow, follow))
                {
                    List<FollowMaterialChange> materialChanges = null;
                    if (sharedMaterials != null && !FollowMaterials.Same(beforeFollow, follow))
                    {
                        materialChanges = sharedMaterials;
                        foreach (var c in materialChanges) c.After = follow.Copy();
                    }
                    result.Add(new ParameterChange { BindingId = binding.Id, Part = part, BeforeFollow = beforeFollow, AfterFollow = follow.Copy(), SharedMaterials = materialChanges, Label = materialChanges != null && materialChanges.Count > 1 ? "共享来源材料（" + materialChanges.Count + " 个部件）" : "来源跟随参数" });
                }
            }
            if (target != null && state.Targets.Find(t => t.Id == target.Id) == target && (beforeLimit != limit || beforeCorrection != correction))
                result.Add(new ParameterChange { TargetId = target.Id, BeforeLimit = beforeLimit, AfterLimit = limit, BeforeCorrection = beforeCorrection, AfterCorrection = correction, Label = beforeCorrection != correction ? "目标矫正平滑" : "目标位移上限" });
            foreach (var change in result)
                change.Apply(state, true);
            Clear();
            return result;
        }

        static bool Same(object a, object b)
        {
            long bytes;
            return DocumentCopy.Digest(a, out bytes).SequenceEqual(DocumentCopy.Digest(b, out bytes));
        }

        public void Clear()
        {
            binding = null;
            target = null;
            beforeBody = body = null;
            beforeFollow = follow = null;
            sharedMaterials = null;
        }
    }

    public sealed class ParameterChange
    {
        public string BindingId, TargetId, Label;
        public int Part;
        public Parameters BeforeBody, AfterBody;
        public FollowSettings BeforeFollow, AfterFollow;
        public List<FollowMaterialChange> SharedMaterials;
        public float BeforeLimit, AfterLimit;
        public float BeforeCorrection, AfterCorrection;
        public void Apply(DocumentState state, bool forward)
        {
            var b = state.Bindings.Find(v => v.Id == BindingId);
            if (b != null)
            {
                if (BeforeBody != null)
                    b.Parameters = (forward ? AfterBody : BeforeBody).Copy();
                if (BeforeFollow != null && Part <= b.Variants.Count)
                {
                    b.FollowAt(Part).CopyParametersFrom(forward ? AfterFollow : BeforeFollow);
                    b.SynchronizeGroupParameters();
                }
            }
            var t = state.Targets.Find(v => v.Id == TargetId);
            if (SharedMaterials != null) foreach (var change in SharedMaterials) change.Apply(state, forward);
            if (t != null)
            {
                t.Limit = forward ? AfterLimit : BeforeLimit;
                t.CorrectiveSmoothing = forward ? AfterCorrection : BeforeCorrection;
            }
        }
    }
}
