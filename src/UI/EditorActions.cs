using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.UI
{
    public sealed partial class EditorWindow
    {
        bool appendGroup;
        void ResetSources()
        {
            appendGroup = false;
            replaceSourcePart = -1;
            sourceKey = null;
            sourceKeys.Clear();
            sourceSearch = "";
            view.SourceSearch.SetTextWithoutNotify("");
            preview.Clear();
        }

        void OpenSources(bool append = false, int replace = -1)
        {
            CommitParameters();
            ExitPaint();
            ResetSources();
            appendGroup = append;
            replaceSourcePart = replace;
            view.ShowSources(true);
            listsDirty = true;
        }

        void SubmitSources(bool variant)
        {
            var target = engine.Catalog.Resolve(meshKey);
            var entries = sourceKeys.Select(key => engine.Catalog.Resolve(key)).ToArray();
            var prior = bindingId;
            int part = replaceSourcePart;
            plugin.Store.Trace("bind begin " + meshKey + " selected=" + entries.Length + " part=" + part);
            Act(() =>
            {
                if (!view.ModalOpen || target == null || target.Renderer == null || engine.Catalog.Resolve(meshKey)?.Renderer != target.Renderer ||
                    prior != bindingId || part != replaceSourcePart || entries.Length != sourceKeys.Count ||
                    entries.Any(e => e == null || e.Renderer == null || !sourceKeys.Contains(e.Key) || engine.Catalog.Resolve(e.Key)?.Renderer != e.Renderer || target.Renderer == e.Renderer))
                    throw new InvalidOperationException("目标或来源已变更，请重新确认候选");
                if (variant) AddVariant(); else AddBinding();
                engine.LastError = null;
                plugin.Store.Trace("bind committed " + bindingId + " target=" + targetId);
            });
        }

        MeshEntry[] SelectedSources()
        {
            var entries = sourceKeys.OrderBy(k => k, StringComparer.Ordinal).Select(k => engine.Catalog.Resolve(k)).ToArray();
            if (entries.Length == 0 || entries.Any(e => e == null || e.Key == meshKey || !engine.Catalog.CanBrowse(e) || e.Unavailable != null))
                throw new InvalidOperationException("请勾选有效来源；隐藏或已离开工作区的网格需重新选择");
            return entries;
        }

        void AddBinding()
        {
            var target = engine.Catalog.Resolve(meshKey);
            if (target == null)
                throw new InvalidOperationException("请先选择目标网格");
            var sources = SelectedSources();
            ExitPaint();
            BindingRecord created = null;
            editor.Graph("创建来源组绑定", () => created = engine.AddGroup(target, sources), engine.RecordFor(target)?.Mesh.Key ?? target.Key);
            targetId = created.TargetId;
            bindingId = created.Id;
            meshKey = Target.Mesh.Key;
            view.ShowSources(false);
            sourceKeys.Clear();
            preview.Clear();
        }

        void AddVariant()
        {
            if (Binding == null)
                throw new InvalidOperationException("请先选择来源组绑定");
            var sources = SelectedSources();
            ExitPaint();
            if (replaceSourcePart >= 0)
            {
                if (sources.Length != 1)
                    throw new InvalidOperationException("重新绑定一个成员时，请只勾选一个网格");
                int member = replaceSourcePart;
                editor.Graph("重新绑定来源成员", () => engine.ReplaceGroupMember(Binding, member, sources[0]), Target.Mesh.Key);
                replaceSourcePart = -1;
                view.ShowSources(false);
                sourceKeys.Clear();
                preview.Clear();
                status = "来源成员已重新绑定；绘制数据按可信度重投影，不可靠数据保留并暂停";
                return;
            }
            editor.Graph("向来源组加入网格", () =>
            {
                Binding.SourceGroup = true;
                engine.AddGroupMembers(Binding, sources);
            }, Target.Mesh.Key);
            view.ShowSources(false);
            sourceKeys.Clear();
            preview.Clear();
        }

        void SuggestSource()
        {
            var target = engine.Catalog.Resolve(meshKey);
            if (target == null)
                throw new InvalidOperationException("请先选择目标");
            var bounds = target.Renderer.bounds;
            bounds.Expand(.04f);
            var candidate = engine.Catalog.Entries.Where(e => engine.Catalog.CanBrowse(e) && e.Key != meshKey && e.Unavailable == null && bounds.Intersects(e.Renderer.bounds)).OrderBy(e => e.Character == target.Character && (e.Category == "服装" || e.Category == "饰品") ? 0 : 1).ThenBy(e => (e.Renderer.bounds.center - bounds.center).sqrMagnitude).FirstOrDefault();
            if (candidate == null)
            {
                status = "当前扫描范围内没有附近的可见来源；可选中其他工作区节点或开启全部对象";
                return;
            }

            sourceKey = candidate.Key;
            sourceKeys.Add(candidate.Key);
            sourceSearch = "";
            view.SourceSearch.SetTextWithoutNotify("");
            status = "候选：" + candidate.Label + "。检查后点击确认绑定。";
        }

        void DuplicateBinding()
        {
            var source = Binding;
            var d = new DocumentState();
            d.Targets.Add(new TargetRecord { Id = source.TargetId, Mesh = Target.Mesh.Copy() });
            d.Bindings.Add(source);
            var ids = new HashSet<string>(source.FieldIds());
            d.Fields.AddRange(engine.State.Fields.Where(f => ids.Contains(f.Id)));
            var copy = DocumentCodec.Clone(d);
            var map = new Dictionary<string, string>();
            foreach (var f in copy.Fields)
            {
                string old = f.Id;
                f.Id = Identity.New();
                map[old] = f.Id;
                engine.State.Fields.Add(f);
            }

            var b = copy.Bindings[0];
            b.Id = Identity.New();
            b.Name += " 副本";
            b.RemapFields(id => map[id]);
            engine.State.Bindings.Add(b);
            bindingId = b.Id;
        }

        void CommitParameters()
        {
            foreach (var change in parameterEdits.Commit(engine.State))
            {
                var entry = change;
                History.Add(entry.Label, () => { entry.Apply(engine.State, false); dirty = true; }, () => { entry.Apply(engine.State, true); dirty = true; });
            }
        }

        public void FlushAuthorEdits()
        {
            CommitParameters();
            Paint.ReleasePointer();
        }

        string BindingDiagnostic()
        {
            var text = new System.Text.StringBuilder();
            text.AppendLine("Selected target=" + targetId + " / binding=" + bindingId + " / mode=" + (Target != null && Target.Static ? "static" : "live") + " / pending parameters=" + parameterEdits.Pending);
            foreach (var t in engine.State.Targets)
            {
                text.AppendLine("Target " + t.Id + " / mesh=" + t.Mesh.Key + " / signature=" + t.Mesh.Signature + " / sourceOnly=" + t.SourceOnly + " / enabled=" + t.Enabled + " / static=" + t.Static + " / cap=" + t.Limit + " / correctiveSmoothing=" + t.CorrectiveSmoothing + " / ready=" + engine.Ready(t));
                foreach (var op in t.Operations)
                    text.AppendLine("Operation " + op.Id + " / kind=" + op.Kind + " / scope=" + op.Scope + " / coordinate=" + op.Coordinate + " / algorithm=" + op.Algorithm + " / input=" + op.InputSignature + " / output=" + op.OutputSignature + " / weight=" + op.Weight + " / paused=" + op.Paused);
            }
            foreach (var b in engine.State.Bindings)
            {
                var p = b.Parameters;
                text.AppendLine("Binding " + b.Id + " / target=" + b.TargetId + " / name=" + b.Name);
                text.AppendLine(engine.BindingStatus(b, true));
                text.AppendLine("Squeeze strength=" + p.Strength + " depth=" + p.Depth + " bulge=" + p.Bulge + " width=" + p.Width + " transition=" + p.Transition + " feather=" + p.OuterFeather + " crop=" + p.PressureProjection + " polynomial=" + p.Polynomial + " exponent=" + p.Exponent + " smoothing=" + p.Smoothing + " iterations=" + p.Iterations);
                for (int part = 0; part <= b.Variants.Count; part++)
                {
                    var s = b.FollowAt(part);
                    text.AppendLine("Member " + b.SourceAt(part).Key + " / signature=" + b.SourceAt(part).Signature + " / follow=" + s.Enabled + " / strength=" + s.Strength + " / range=" + s.Range + " / preserve=" + s.Preserve + " / correction=" + s.Correction + " / stable=" + s.StableContact + " / balanced=" + s.BalancedConstraints + " / nodes=" + s.Nodes + " / iterations=" + s.Iterations + " / thickness=" + s.Thickness + " / thicknessRange=" + s.ThicknessRange + " / volume=" + s.Volume + " / cap=" + s.MaxMove + " / setGap=" + s.SetGap + " / gap=" + s.Gap + " / rigidRegions=" + s.Groups.Count);
                    foreach (string id in b.SourceFieldIds(part))
                    {
                        var f = engine.State.Field(id);
                        if (f != null)
                            text.AppendLine("Field " + id + " / signature=" + f.Signature + " / count=" + f.Values.Length + " / revision=" + f.Revision + " / paused=" + f.Paused + " / reason=" + f.Reason);
                    }
                }
                text.AppendLine(engine.Follow.Diagnostic(b.Id));
            }
            foreach (var f in engine.State.Fields)
                text.AppendLine("Document field " + f.Id + " / count=" + f.Values.Length + " / range=" + (f.Values.Length == 0 ? "empty" : f.Values.Min() + ".." + f.Values.Max()) + " / zeros=" + f.Values.Count(v => v == 0) + " / paused=" + f.Paused + " / backups=" + f.Backups.Count + " / reason=" + f.Reason);
            text.AppendLine("Candidate peak estimate=" + editor.CandidatePeakEstimate + " / history=" + History.Bytes + " / retained mesh/field estimate=" + engine.ResidentMemoryEstimate);
            return text.ToString();
        }
        void CopyField(string id, bool shared)
        {
            ExitPaint();
            var f = engine.State.Field(id);
            if (f == null)
                throw new InvalidOperationException("复制数据已不存在");
            if (shared)
            {
                var h = PaintHandle();
                if (f.Signature != h.Signature)
                    throw new InvalidOperationException("共享要求相同网格签名；请使用独立粘贴并重投影");
            }

            string result = id;
            if (!shared)
            {
                var d = new DocumentState();
                d.Fields.Add(f);
                var copy = DocumentCodec.Clone(d).Fields[0];
                copy.Id = Identity.New();
                engine.State.Fields.Add(copy);
                result = copy.Id;
            }

            Binding.SetField((PaintField)paintKind, paintVariant, result);
        }

        void AcceptProjection(WeightField field)
        {
            var h = PaintHandle();
            float confidence;
            var values = Core.FieldTransfer.Project(new Geometry.Surface(field.Reference, field.Triangles, field.Normals), field.Values, h.Rest, out confidence);
            Engine.Backup(field, field.Reason);
            field.Values = values;
            Engine.SetReference(field, h);
        }

        MeshHandle PaintHandle()
        {
            var locator = paintKind == 1 ? Target.Mesh : Binding.SourceAt(paintVariant);
            var target = engine.State.Targets.Find(t => t.Mesh.Key == locator.Key);
            return target == null ? engine.Handle(engine.Catalog.Resolve(locator)) : engine.Target(target);
        }

        void AddRigidRegion()
        {
            if (Paint.Handle == null || Paint.Field == null || Paint.Kind == PaintField.Protection || Paint.SelectionStale || Paint.Selection.Count == 0)
                throw new InvalidOperationException("请在来源网格上选择刚性组区域");
            var selected = Paint.Selection.ToArray();
            var h = Paint.Handle;
            int variant = paintVariant;
            ExitPaint();
            editor.Graph("创建来源刚性组", () =>
            {
                var settings = Binding.FollowAt(variant);
                var field = engine.EnsureField(null, h);
                foreach (int i in selected)
                    field.Values[i] = 1;
                foreach (var group in h.EditWeld.Members)
                    if (group.Any(i => field.Values[i] > 0))
                        foreach (int i in group)
                            field.Values[i] = 1;
                settings.Groups.Add(new RigidRegion { Name = "刚性组 " + (settings.Groups.Count + 1), MaskId = field.Id });
            }, Target.Mesh.Key);
        }

        void SelectRigidRegion(bool pinned)
        {
            if (Paint.Handle == null || Paint.SelectionStale)
                throw new InvalidOperationException("请先进入当前来源绘制");
            Paint.ReleasePointer();
            var mask = new FleshSqueeze.Geometry.SelectionMask();
            mask.Indices.UnionWith(engine.Follow.RigidVertices(Paint.Handle, pinned));
            if (Paint.Faces)
            {
                var faces = new FleshSqueeze.Geometry.SelectionMask { Faces = true };
                faces.Indices.UnionWith(mask.FaceIndices(Paint.Handle.Rest.Triangles));
                mask = faces;
            }
            selections.Change(Paint.SelectionKey, Paint.Handle.Signature, mask, History, pinned ? MaterialSettings(Binding).Algorithm == FollowAlgorithm.GlobalShell ? "查看含固定点的刚性区域" : "查看锁定区域" : "查看刚性区域");
            Paint.Gesture = 0;
            status = "实际" + (pinned ? "锁定" : "刚性") + "区域已显示为选区，可撤销；绘制权重保持";
        }
    }
}
