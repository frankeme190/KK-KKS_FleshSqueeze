using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.Editing
{
    public sealed class MeshEditor
    {
        readonly Engine engine;
        readonly History history;
        public readonly SelectionSessions Selections;
        public string Status;
        public readonly SampleWindow BuildTiming = new SampleWindow();
        public MeshEditor(Engine value, History undo, SelectionSessions selections = null)
        {
            engine = value;
            history = undo;
            Selections = selections ?? new SelectionSessions();
        }

        public void Graph(string label, Action mutation, string mesh = null, bool settingsOnly = false)
        {
            var original = engine.State;
            var before = DocumentSnapshot.Capture(original, mesh, settingsOnly);
            DocumentPatch patch;
            engine.State = before.EditableCopy(original);
            try
            {
                mutation();
                patch = new DocumentPatch(before, before.Recapture(engine.State));
                if (patch.AddsPayload)
                    DocumentCodec.Encode(engine.State);
            }
            catch
            {
                var failed = engine.State;
                engine.State = original;
                try
                {
                    engine.Reconcile(failed, original, new DocumentPatch(before, before.Recapture(failed)));
                }
                catch
                {
                    engine.Release();
                }

                throw;
            }

            engine.State = original;
            Transaction(label, patch);
        }

        void Transaction(string label, DocumentState before, DocumentState after, Dictionary<string, SelectionSessions.Entry> beforeSelection = null, Dictionary<string, SelectionSessions.Entry> afterSelection = null, string validateTarget = null)
        {
            after.Validate();
            Transaction(label, new DocumentPatch(DocumentSnapshot.Capture(before), DocumentSnapshot.Capture(after)), beforeSelection, afterSelection, validateTarget);
        }

        void Transaction(string label, DocumentPatch patch, Dictionary<string, SelectionSessions.Entry> beforeSelection = null, Dictionary<string, SelectionSessions.Entry> afterSelection = null, string validateTarget = null, Action initialCommit = null, Action<bool> meshCommit = null, Action release = null, long nativeBytes = 0)
        {
            if (patch.Empty)
                return;
            var oldSelection = beforeSelection ?? new Dictionary<string, SelectionSessions.Entry>();
            var nextSelection = afterSelection ?? new Dictionary<string, SelectionSessions.Entry>();
            long historyBytes = nativeBytes + patch.Bytes + SelectionBytes(oldSelection) + SelectionBytes(nextSelection);
            if (historyBytes > history.MaxBytes)
                throw new InvalidOperationException("本次操作的撤销快照超过历史内存预算；请提高 HistoryMemoryMiB 后重试，原状态保持");
            Action<bool, Dictionary<string, SelectionSessions.Entry>> apply = (forward, selection) =>
            {
                var prior = engine.State;
                try
                {
                    engine.State = patch.Apply(prior, forward);
                    engine.Reconcile(prior, engine.State, patch);
                    if (meshCommit != null)
                        meshCommit(forward);
                    else if (initialCommit != null)
                    {
                        var commit = initialCommit;
                        initialCommit = null;
                        commit();
                    }
                    else if (validateTarget != null)
                        engine.Target(engine.State.Targets.Find(t => t.Id == validateTarget));
                    Selections.RestorePartial(selection);
                }
                catch
                {
                    var failed = engine.State;
                    engine.State = prior;
                    engine.Reconcile(failed, prior, patch);
                    if (meshCommit != null)
                        meshCommit(!forward);
                    throw;
                }
            };
            apply(true, nextSelection);
            history.Add(label, () =>
            {
                apply(false, oldSelection);
            }, () =>
            {
                apply(true, nextSelection);
            }, historyBytes, release);
        }

        static long SelectionBytes(Dictionary<string, SelectionSessions.Entry> state)
        {
            return state.Values.Sum(s => 256L + s.Mask.Indices.Count * 16L);
        }

        public void DeleteBinding(string id)
        {
            var record = engine.State.Bindings.Find(b => b.Id == id);
            if (record == null)
                return;
            var mesh = engine.State.Targets.Find(t => t.Id == record.TargetId).Mesh.Key;
            Graph("删除绑定", () =>
            {
                engine.State.Bindings.RemoveAll(b => b.Id == id);
                var used = new HashSet<string>(engine.State.Bindings.SelectMany(b => b.FieldIds()));
                engine.State.Fields.RemoveAll(f => !used.Contains(f.Id));
                engine.State.Targets.RemoveAll(t => t.Id == record.TargetId && t.Operations.Count == 0 && !engine.State.Bindings.Any(b => b.TargetId == t.Id));
            }, mesh);
        }

        public int[] AutoSelection(TargetRecord target, BindingRecord binding, float threshold)
        {
            var h = engine.Target(target);
            BindingState state;
            if (!engine.Bindings.TryGetValue(binding.Id, out state) || state.Result == null)
                throw new InvalidOperationException("先启用当前来源并生成预览");
            var input = h.Input;
            var positions = new V3[input.Positions.Length];
            for (int i = 0; i < positions.Length; i++)
                positions[i] = input.Positions[i] + state.Result.Delta[i];
            int faces = input.Triangles.Length / 3;
            var before = new V3[faces];
            var after = new V3[faces];
            var scores = new double[faces];
            var edges = new Dictionary<long, List<int>>();
            for (int f = 0; f < faces; f++)
            {
                int k = f * 3, a = input.Triangles[k], b = input.Triangles[k + 1], c = input.Triangles[k + 2];
                before[f] = V3.Cross(input.Positions[b] - input.Positions[a], input.Positions[c] - input.Positions[a]).Normalized;
                after[f] = V3.Cross(positions[b] - positions[a], positions[c] - positions[a]).Normalized;
                for (int j = 0; j < 3; j++)
                {
                    int x = input.Triangles[k + j], y = input.Triangles[k + (j + 1) % 3];
                    long key = ((long)Math.Min(x, y) << 32) | (uint)Math.Max(x, y);
                    List<int> neighbors;
                    if (!edges.TryGetValue(key, out neighbors))
                    {
                        neighbors = new List<int>();
                        edges.Add(key, neighbors);
                    }

                    neighbors.Add(f);
                }
            }

            foreach (var edge in edges)
            {
                if (edge.Value.Count != 2)
                    continue;
                int a = edge.Value[0], b = edge.Value[1], x = (int)(edge.Key >> 32), y = (int)edge.Key;
                if (before[a].LengthSquared < .5f || before[b].LengthSquared < .5f || after[a].LengthSquared < .5f || after[b].LengthSquared < .5f)
                    continue;
                var axis = (input.Positions[y] - input.Positions[x]).Normalized;
                var axisAfter = (positions[y] - positions[x]).Normalized;
                double angle = Math.Atan2(V3.Dot(axis, V3.Cross(before[a], before[b])), V3.Dot(before[a], before[b]));
                double changed = Math.Atan2(V3.Dot(axisAfter, V3.Cross(after[a], after[b])), V3.Dot(after[a], after[b])) - angle;
                changed = Math.Abs(Math.Atan2(Math.Sin(changed), Math.Cos(changed)));
                scores[a] = Math.Max(scores[a], changed);
                scores[b] = Math.Max(scores[b], changed);
            }

            var selected = new List<int>();
            for (int f = 0; f < faces; f++)
            {
                int k = f * 3;
                float mask = Math.Min(state.Result.Preview[input.Triangles[k]], Math.Min(state.Result.Preview[input.Triangles[k + 1]], state.Result.Preview[input.Triangles[k + 2]]));
                if (mask > threshold && scores[f] > Math.PI / 60 + 1e-8)
                    selected.Add(f);
            }

            Status = "自动选区 " + selected.Count + " / " + faces + " 面";
            return selected.ToArray();
        }

        IEnumerable<WeightField> FieldsOn(MeshLocator locator, DocumentState state)
        {
            var ids = new HashSet<string>();
            var record = state.Targets.Find(t => t.Mesh.Key == locator.Key);
            int slot = engine.Catalog.Coordinate(locator.Owner);
            bool scoped = record != null && record.Operations.Any(o => o.Scope == "coordinate");
            Func<BindingRecord, bool> active = b => !scoped || b.Scope != "coordinate" || b.Coordinate == slot;
            foreach (var b in state.Bindings)
            {
                if (!active(b)) continue;
                var t = state.Targets.Find(x => x.Id == b.TargetId);
                if (t.Mesh.Key == locator.Key)
                    ids.Add(b.ProtectionId);
                for (int part = 0; part <= b.Variants.Count; part++)
                    if (b.SourceAt(part).Key == locator.Key)
                        ids.UnionWith(b.SourceFieldIds(part));
            }

            var fields = state.Fields.Where(f => ids.Contains(f.Id)).ToArray();
            var result = new List<WeightField>();
            foreach (var field in fields)
            {
                bool external = state.Bindings.Any(b => !active(b) && b.FieldIds().Contains(field.Id) || b.ProtectionId == field.Id && state.Targets.Find(t => t.Id == b.TargetId).Mesh.Key != locator.Key || Enumerable.Range(0, b.Variants.Count + 1).Any(part => b.SourceAt(part).Key != locator.Key && b.SourceFieldIds(part).Contains(field.Id)));
                if (!external)
                {
                    result.Add(field);
                    continue;
                }

                var copyDocument = new DocumentState();
                copyDocument.Fields.Add(field);
                var copy = DocumentCodec.Clone(copyDocument).Fields[0];
                copy.Id = Identity.New();
                state.Fields.Add(copy);
                foreach (var b in state.Bindings)
                {
                    if (!active(b)) continue;
                    if (b.ProtectionId == field.Id && state.Targets.Find(t => t.Id == b.TargetId).Mesh.Key == locator.Key)
                        b.ProtectionId = copy.Id;
                    for (int part = 0; part <= b.Variants.Count; part++)
                        if (b.SourceAt(part).Key == locator.Key)
                            b.RemapSourceFields(part, id => id == field.Id ? copy.Id : id);
                }

                result.Add(copy);
            }

            return result;
        }

        public sealed class SubdivisionRequest
        {
            public MeshLocator Mesh;
            public int[] Faces;
        }

        sealed class SubdivisionItem : IDisposable
        {
            public TargetRecord Record;
            public int[] Faces;
            public Mesh Mesh, Before;
            public string InputSignature;
            public MeshHandle Original;
            public WeldMap Weld, BeforeWeld;
            public MeshHandle.PreparedGeometry Geometry, BeforeGeometry;
            public void Dispose()
            {
                MeshData.Destroy(Mesh);
                MeshData.Destroy(Before);
                Mesh = Before = null;
            }
        }

        sealed class SubdivisionDraft : IDisposable
        {
            public DocumentState After;
            public Dictionary<string, SelectionSessions.Entry> SelectionBefore, SelectionAfter;
            public readonly List<SubdivisionItem> Items = new List<SubdivisionItem>();
            public string ContextId;
            public DocumentSnapshot InputDocument;
            public DocumentPatch Patch;
            public int Generation, Levels, RepairFaces, Cuts;
            public void Dispose()
            {
                foreach (var item in Items)
                    item.Dispose();
                Items.Clear();
            }
        }

        SubdivisionDraft draft;
        IEnumerator<string> build;
        FleshSqueeze.Core.WorkCancellationSource subdivisionCancellation;
        public long CandidateMemoryBytes = 1024L * 1024 * 1024;
        public long CandidatePeakEstimate { get; private set; }
        public long CandidateHistoryBytes { get; private set; }

        void CheckCandidateMemory(long additional)
        {
            long retained = engine.ResidentMemoryEstimate + history.Bytes + draft.InputDocument.Bytes * 2;
            CandidatePeakEstimate = retained + additional;
            if (CandidatePeakEstimate > CandidateMemoryBytes)
                throw new InvalidOperationException("细分合计内存估计 " + (CandidatePeakEstimate / 1048576) + " MiB（运行网格、字段、历史及候选），超过预算 " + (CandidateMemoryBytes / 1048576) + " MiB；请缩小选区或调整预算，原网格保持");
        }
        public bool Building
        {
            get
            {
                return build != null;
            }
        }

        public bool Prepared
        {
            get
            {
                return draft != null && build == null;
            }
        }

        public string CandidateBoneNotice => Prepared ? BoneNotices(draft).Trim() : "";

        public bool PreparedFor(string targetId)
        {
            return Prepared && draft.ContextId == targetId;
        }

        public void CancelSubdivision()
        {
            if (subdivisionCancellation != null)
            {
                subdivisionCancellation.Cancel();
                subdivisionCancellation.Dispose();
                subdivisionCancellation = null;
            }

            if (build != null)
            {
                build.Dispose();
                build = null;
            }

            if (draft != null)
            {
                draft.Dispose();
                draft = null;
            }

            Status = "细分候选已取消，原网格与选区保持";
        }

        public void StartSubdivision(TargetRecord target, int[] faces, int levels)
        {
            StartSubdivision(new[] { new SubdivisionRequest { Mesh = target.Mesh, Faces = faces } }, levels, target.Id);
        }

        public void StartSubdivisionCuts(IEnumerable<SubdivisionRequest> requests, int cuts, string contextId)
        {
            if (cuts < 1 || cuts > 3) throw new ArgumentOutOfRangeException("cuts");
            StartSubdivision(requests, 1, contextId);
            draft.Cuts = cuts;
            Status = "正在构建单次 " + cuts + " 次切割的候选，选区每面约 " + ((cuts + 1) * (cuts + 1)) + " 面；旧网格保持，可取消";
        }

        public void StartSubdivision(IEnumerable<SubdivisionRequest> requests, int levels, string contextId)
        {
            CancelSubdivision();
            CandidateHistoryBytes = 0;
            if (levels < 1 || levels > 3)
                throw new ArgumentOutOfRangeException("levels");
            var inputs = requests.Where(r => r.Faces != null && r.Faces.Length > 0).ToArray();
            if (inputs.Length == 0)
                throw new InvalidOperationException("请先选择需要细分的面；没有选区的网格保持原样");
            if (inputs.Select(r => r.Mesh.Key).Distinct().Count() != inputs.Length)
                throw new InvalidOperationException("细分批次包含重复网格");
            var snapshot = DocumentSnapshot.CaptureMeshes(engine.State, inputs.Select(r => r.Mesh.Key));
            draft = new SubdivisionDraft
            {
                After = snapshot.EditableCopy(engine.State),
                SelectionBefore = new Dictionary<string, SelectionSessions.Entry>(),
                SelectionAfter = new Dictionary<string, SelectionSessions.Entry>(),
                ContextId = contextId,
                Generation = engine.Generation,
                Levels = levels,
                InputDocument = snapshot
            };
            try
            {
                var renderers = new HashSet<int>();
                foreach (var input in inputs)
                {
                    var entry = engine.Catalog.Resolve(input.Mesh);
                    if (entry == null || entry.Unavailable != null || !renderers.Add(entry.Renderer.GetInstanceID()))
                        throw new InvalidOperationException("细分网格未解析、不可编辑或重复；整批未提交");
                    var h = engine.Source(entry);
                    if (input.Faces.Any(f => f < 0 || f >= h.Rest.Triangles.Length / 3))
                        throw new InvalidOperationException("选区索引与网格不匹配；整批未提交");
                    var record = draft.After.Targets.Find(t => t.Mesh.Key == input.Mesh.Key);
                    if (record == null)
                    {
                        record = new TargetRecord
                        {
                            Mesh = input.Mesh.Copy(),
                            Name = entry.Label,
                            SourceOnly = true
                        };
                        record.Mesh.Signature = h.OriginalSignature;
                        draft.After.Targets.Add(record);
                    }

                    draft.Items.Add(new SubdivisionItem { Record = record, Faces = (int[])input.Faces.Clone(), InputSignature = h.Signature, Original = h, BeforeWeld = h.Weld });
                    string key = Selections.Key(engine, input.Mesh);
                    Selections.Get(key, h.Signature);
                    foreach (var pair in Selections.Snapshot(key))
                    {
                        draft.SelectionBefore.Add(pair.Key, pair.Value);
                        draft.SelectionAfter.Add(pair.Key, pair.Value.Copy());
                    }
                }

                subdivisionCancellation = new FleshSqueeze.Core.WorkCancellationSource();
                build = BuildSubdivisionBatch();
                Status = "正在准备 " + draft.Items.Count + " 个网格的细分候选，可取消；整批校验后提交";
            }
            catch
            {
                CancelSubdivision();
                throw;
            }
        }

        IEnumerator<string> BuildSubdivisionBatch()
        {
            CheckCandidateMemory(draft.Items.Sum(i => MeshData.MemoryBytes(i.Original.Basis) * 4 + i.Original.Rest.Positions.Length * 320L + i.Original.Rest.Triangles.Length * 128L));
            for (int i = 0; i < draft.Items.Count; i++)
            {
                yield return "准备单个网格候选，旧网格保持 · " + (i + 1) + "/" + draft.Items.Count;
                var item = draft.Items[i];
                if (item.Original.Replaced || item.Original.Signature != item.InputSignature)
                    throw new InvalidOperationException("候选输入已被替换，整批取消");
                item.Mesh = MeshData.Clone(item.Original.Basis);
                yield return "准备撤销网格，旧网格保持 · " + (i + 1) + "/" + draft.Items.Count;
                item.Before = MeshData.Clone(item.Original.Basis);
                using (var steps = BuildSubdivision(draft.Items[i]))
                    while (steps.MoveNext())
                        yield return steps.Current + " · 网格 " + (i + 1) + "/" + draft.Items.Count;
            }
            draft.After.Validate();
            CheckCandidateMemory(draft.Items.Sum(i => MeshData.MemoryBytes(i.Mesh) + MeshData.MemoryBytes(i.Before) + i.Geometry.MemoryBytes + i.BeforeGeometry.MemoryBytes) * 2);
            var candidateAfter = draft.After;
            var inputDocument = draft.InputDocument;
            var encoding = FleshSqueeze.Core.Work.Start(() =>
            {
                var patch = new DocumentPatch(inputDocument, inputDocument.Recapture(candidateAfter));
                var encoded = DocumentCodec.Encode(DocumentCodec.Clone(candidateAfter));
                return new SubdivisionPayload { Patch = patch, Bytes = encoded.LongLength };
            });
            while (!encoding.IsCompleted)
                yield return "校验保存大小，整批旧网格保持，可取消";
            var payload = encoding.GetResult();
            draft.Patch = payload.Patch;
            long bytes = payload.Bytes;
            CandidateHistoryBytes = draft.Patch.Bytes + SelectionBytes(draft.SelectionBefore) + SelectionBytes(draft.SelectionAfter)
                + draft.Items.Sum(i => MeshData.MemoryBytes(i.Mesh) + MeshData.MemoryBytes(i.Before) + i.Geometry.MemoryBytes + i.BeforeGeometry.MemoryBytes);
            if (CandidateHistoryBytes > history.MaxBytes)
                throw new InvalidOperationException("细分候选所需撤销快照 " + (CandidateHistoryBytes / 1048576) + " MiB 超过历史预算 " + (history.MaxBytes / 1048576) + " MiB；请缩小选区或调整 HistoryMemoryMiB，原网格保持");
            Status = "候选就绪：" + (draft.Cuts > 0 ? "单次 " + draft.Cuts + " 次切割；" : "连续 " + draft.Levels + " 轮；") + draft.Items.Count + " 个网格，合计 " + draft.Items.Sum(i => i.Mesh.vertexCount).ToString("N0") + " 顶点 / " + draft.Items.Sum(i => i.Mesh.triangles.Length / 3).ToString("N0") + " 三角面，边界修补 +" + draft.RepairFaces + " 面；存档 " + (bytes / 1048576f).ToString("F1") + " MiB，工作峰值估计 " + (CandidatePeakEstimate / 1048576) + " MiB。整批提交并作为一步撤销。" + (BoneNotices(draft).Length > 0 ? " KK 四骨近似显示，完整权重保留；可展开适配详情。" : "");
        }

        sealed class SubdivisionPayload
        {
            public DocumentPatch Patch;
            public long Bytes;
        }

        static string BoneNotices(SubdivisionDraft value)
        {
            return string.Concat(value.Items.Select(i => UnityMeshApi.BoneNotice(i.Mesh)).Where(s => s.Length > 0).Distinct().Select(s => "\n" + s).ToArray());
        }

        IEnumerator<string> BuildSubdivision(SubdivisionItem item)
        {
            var target = item.Record;
            var faces = item.Faces;
            var original = item.Original;
            var workingWeld = original.EditWeld;
            var physicalWeld = original.Weld;
            for (int level = 0; level < draft.Levels; level++)
            {
                yield return "构建细分 " + (level + 1) + " / " + draft.Levels;
                var surface = MeshData.Surface(item.Mesh, adjacency: false, seamAnalysis: false);
                var weld = workingWeld;
                var settings = draft.After.MeshSettings.Find(x => x.Mesh.Key == target.Mesh.Key && (x.Scope != "coordinate" || x.Coordinate == engine.Catalog.Coordinate(target.Mesh.Owner)));
                var groups = (int[])weld.Groups.Clone();
                var inputSignature = level == 0 ? item.InputSignature : draft.After.Targets.Find(t => t.Id == target.Id).Operations.Last().OutputSignature;
                var excluded = settings != null && settings.Signature == inputSignature ? new HashSet<int>(settings.Excluded) : new HashSet<int>();
                for (int i = 0; i < groups.Length; i++)
                    if (settings != null && !settings.Weld || excluded.Contains(groups[i]))
                        groups[i] = i;
                surface.SeamGroups = groups;
                var token = subdivisionCancellation.Token;
                var previous = engine.ActiveOperations(target).LastOrDefault();
                var inputParts = previous != null && previous.OutputSignature == inputSignature ? previous.OutputParts : null;
                var inputWork = inputParts == null ? MeshData.PrepareParts(item.Mesh, token) : null;
                var selected = faces;
                int cuts = draft.Cuts;
                var work = FleshSqueeze.Core.Work.Start(() => cuts > 0 ? Subdivision.BuildCuts(surface, selected, cuts, token)
                    : Subdivision.Build(surface, selected, token), token);
                while (!work.IsCompleted)
                    yield return "分析细分拓扑 " + (level + 1) + " / " + draft.Levels + "，可取消";
                var plan = work.GetResult();
                long estimate = (long)(MeshData.MemoryBytes(item.Mesh) * (double)plan.ParentA.Length / Math.Max(1, item.Mesh.vertexCount) * 4) + plan.ParentA.Length * 512L + plan.Triangles.Length * 128L;
                estimate += UnityMeshApi.SubdivisionBoneBytes(item.Mesh, plan.ParentA.Length);
                estimate += draft.Items.Where(i => i != item).Sum(i => MeshData.MemoryBytes(i.Mesh != null ? i.Mesh : i.Original.Basis) * 4 + i.Original.Rest.Positions.Length * 320L + i.Original.Rest.Triangles.Length * 128L);
                CheckCandidateMemory(estimate);
                yield return "构建完整网格属性 " + (level + 1) + " / " + draft.Levels + "；合计内存估计 " + (CandidatePeakEstimate / 1048576) + " MiB";
                Mesh next = null;
                using (var attributes = MeshData.SubdivideSteps(item.Mesh, plan, value => next = value, true).GetEnumerator())
                    while (attributes.MoveNext())
                        yield return "细分 " + (level + 1) + " / " + draft.Levels + "：" + attributes.Current + "，可取消";
                try
                {
                    yield return "校验网格签名 " + (level + 1) + " / " + draft.Levels;
                    var record = draft.After.Targets.Find(t => t.Id == target.Id);
                    var signatureWork = MeshData.PrepareSignatureAndParts(next, token);
                    while (!signatureWork.IsCompleted)
                        yield return "等待网格签名 " + (level + 1) + " / " + draft.Levels + "，可取消";
                    var signatures = signatureWork.GetResult();
                    var outputSignature = signatures[0];
                    if (inputWork != null)
                    {
                        while (!inputWork.IsCompleted) yield return "核对输入摘要";
                        inputParts = inputWork.GetResult();
                    }
                    var resolved = engine.Catalog.Resolve(target.Mesh);
                    string scope = resolved.Character == null ? "scene" : resolved.Category == "服装" || resolved.Category == "饰品" || target.Operations.Any(o => o.Scope == "coordinate") ? "coordinate" : "character";
                    if (engine.ActiveOperations(target).Any(o => o.Scope == "scene")) scope = "scene";
                    record.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = cuts > 0 ? 4 : 3, Cuts = cuts, WeldGroups = groups, InputParts = inputParts, OutputParts = signatures[1], InputSignature = inputSignature, OutputSignature = outputSignature, Faces = faces, Scope = scope, Coordinate = engine.Catalog.Coordinate(target.Mesh.Owner) });
                    yield return "映射绘制字段 " + (level + 1) + " / " + draft.Levels;
                    var nextSurface = MeshData.Surface(next, adjacency: false, seamAnalysis: false);
                    var regions = MeshData.Regions(next, original.Renderer as SkinnedMeshRenderer);
                    foreach (var field in FieldsOn(target.Mesh, draft.After))
                    {
                        if (field.Signature != inputSignature)
                            throw new InvalidOperationException("绘制字段与细分输入不匹配 " + target.Mesh.Key + " 槽 " + engine.Catalog.Coordinate(target.Mesh.Owner) + " 字段 " + field.Id + " 预期 " + inputSignature + " 实际 " + field.Signature);
                        field.Values = plan.Expand(field.Values);
                        field.Reference = nextSurface.Positions;
                        field.Normals = nextSurface.Normals;
                        field.Triangles = nextSurface.Triangles;
                        field.Signature = outputSignature;
                        field.Regions = regions;
                    }

                    foreach (var bake in draft.After.SourceBakes.Where(s => s.Mesh.Key == target.Mesh.Key && s.Signature == inputSignature))
                    {
                        bake.Delta = plan.Expand(bake.Delta);
                        bake.Signature = outputSignature;
                    }

                    var chosen = new HashSet<int>(faces);
                    yield return "继承选区与接缝 " + (level + 1) + " / " + draft.Levels;
                    draft.RepairFaces += plan.FaceParents.Count(p => !chosen.Contains(p)) - (surface.Triangles.Length / 3 - faces.Length);
                    faces = Enumerable.Range(0, plan.FaceParents.Length).Where(f => chosen.Contains(plan.FaceParents[f])).ToArray();
                    AdvanceSelection(draft.SelectionAfter, target.Mesh, inputSignature, outputSignature, plan);
                    if (settings != null)
                    {
                        var nextExcluded = new HashSet<int>(excluded);
                        var nextPhysical = physicalWeld.Expand(plan);
                        Func<int, bool> excludedParent = vertex => excluded.Contains(physicalWeld.Groups[vertex]);
                        for (int i = plan.OriginalCount; i < plan.ParentA.Length; i++)
                            if (plan.AllParents(i, excludedParent))
                                nextExcluded.Add(nextPhysical.Groups[i]);
                        settings.Excluded = nextExcluded.ToArray();
                        settings.Signature = outputSignature;
                    }

                    MeshData.Destroy(item.Mesh);
                    item.Mesh = next;
                    next = null;
                    workingWeld = new WeldMap(groups, weld.Tolerance).Expand(plan);
                    physicalWeld = physicalWeld.Expand(plan);
                    item.Weld = physicalWeld;
                }
                finally
                {
                    MeshData.Destroy(next);
                }
            }

            var finalSignature = draft.After.Targets.Find(t => t.Id == target.Id).Operations.Last().OutputSignature;
            yield return "读取空间索引快照，旧网格保持";
            var preparation = MeshHandle.PrepareGeometry(item.Mesh, finalSignature, engine.Workers);
            while (!preparation.IsCompleted)
                yield return "等待空间索引，可取消";
            item.Geometry = preparation.GetResult();
            var beforePreparation = MeshHandle.PrepareGeometry(item.Before, item.InputSignature, engine.Workers);
            while (!beforePreparation.IsCompleted)
                yield return "等待空间索引，准备整批撤销";
            item.BeforeGeometry = beforePreparation.GetResult();
        }

        void AdvanceSelection(Dictionary<string, SelectionSessions.Entry> entries, MeshLocator mesh, string input, string output, Subdivision plan)
        {
            string key = Selections.Key(engine, mesh);
            SelectionSessions.Entry entry;
            if (entries.TryGetValue(key, out entry) && entry.Signature == input)
            {
                if (plan != null)
                    entry.Mask = entry.Mask.Map(plan);
                entry.Signature = output;
            }
        }

        public void TickSubdivision()
        {
            if (build == null)
                return;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                if (draft.Generation != engine.Generation)
                    throw new InvalidOperationException("上下文已改变，细分候选已取消");
                do
                {
                    if (build.MoveNext())
                    {
                        Status = build.Current;
                        if (Status.StartsWith("分析细分拓扑") || Status.StartsWith("校验保存大小") || Status.StartsWith("等待空间索引") || Status.StartsWith("等待网格签名") || Status.StartsWith("准备单个") || Status.StartsWith("准备撤销"))
                            break;
                    }
                    else
                    {
                        build.Dispose();
                        build = null;
                        subdivisionCancellation.Dispose();
                        subdivisionCancellation = null;
                        break;
                    }
                }
                while ((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency < 3);
            }
            catch (Exception error)
            {
                CancelSubdivision();
                Status = "细分未提交：" + error.Message;
                throw;
            }
            finally
            {
                BuildTiming.Add((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
        }

        public void CommitSubdivision(string contextId = null)
        {
            if (contextId != null && !PreparedFor(contextId))
                throw new InvalidOperationException("细分候选属于另一目标、编辑模式、来源组或切割次数，请返回原设置后提交");
            if (!Prepared)
                throw new InvalidOperationException("细分候选尚未就绪");
            var ready = draft;
            try
            {
                if (ready.Generation != engine.Generation || !ready.InputDocument.Matches(engine.State) || ready.Items.Any(i => i.Original.Replaced || i.Original.Signature != i.InputSignature || engine.Catalog.Resolve(i.Record.Mesh)?.Renderer != i.Original.Renderer))
                    throw new InvalidOperationException("批次中有输入已改变，请重新分析；整批未提交");
                long nativeBytes = ready.Items.Sum(i => MeshData.MemoryBytes(i.Mesh) + MeshData.MemoryBytes(i.Before) + i.Geometry.MemoryBytes + i.BeforeGeometry.MemoryBytes);
                Transaction("整批局部细分 · " + (ready.Cuts > 0 ? ready.Cuts + " 次切割" : ready.Levels + " 轮") + " · " + ready.Items.Count + " 网格", ready.Patch, ready.SelectionBefore, ready.SelectionAfter, meshCommit: forward => CommitSubdivisionMeshes(ready, forward), release: ready.Dispose, nativeBytes: nativeBytes);
                Status = "已整批提交 " + ready.Items.Count + " 个网格的 " + (ready.Cuts > 0 ? ready.Cuts + " 次切割" : ready.Levels + " 轮细分") + "；选区、绘制和属性已继承，一步撤销" + (BoneNotices(ready).Length > 0 ? "；KK 四骨近似显示，完整权重保留，详情见诊断页" : "");
                draft = null; // history owns the immutable native snapshots until eviction
            }
            finally
            {
                if (draft != null)
                {
                    ready.Dispose();
                    draft = null;
                }
            }
        }

        void CommitSubdivisionMeshes(SubdivisionDraft ready, bool forward)
        {
            // Prepare every native object before switching any live renderer.
            var candidates = new List<Mesh>();
            var prepared = new List<MeshHandle.PreparedGeometry>();
            try
            {
                foreach (var item in ready.Items)
                {
                    var entry = engine.Catalog.Resolve(item.Record.Mesh);
                    if (entry == null || entry.Renderer != item.Original.Renderer || engine.Handle(entry, true).OriginalSignature != item.Original.OriginalSignature)
                        throw new InvalidOperationException("批次网格已替换，不能套用旧拓扑快照");
                    var candidate = MeshData.Clone(forward ? item.Mesh : item.Before);
                    candidates.Add(candidate);
                    prepared.Add((forward ? item.Geometry : item.BeforeGeometry).ForClone(candidate));
                }

                for (int i = 0; i < ready.Items.Count; i++)
                {
                    var item = ready.Items[i];
                    var record = engine.State.Targets.Find(t => t.Id == item.Record.Id);
                    if (record != null)
                        engine.CommitPrepared(record, candidates[i], forward ? item.Weld : item.BeforeWeld, prepared[i]);
                    else
                    {
                        // Undo creation of a source-only topology owner without releasing source follow ownership.
                        engine.Handle(engine.Catalog.Resolve(item.Record.Mesh), true).Commit(candidates[i], new Dictionary<string, float>(), item.BeforeWeld, prepared[i]);
                    }

                    candidates[i] = null;
                }
            }
            finally
            {
                foreach (var candidate in candidates)
                    MeshData.Destroy(candidate);
            }
        }

        public void Subdivide(TargetRecord target, int[] selection, int levels = 1)
        {
            StartSubdivision(target, selection, levels);
            while (Building)
                TickSubdivision();
            CommitSubdivision();
        }

        Surface ReferenceSource(MeshHandle source, MeshHandle target)
        {
            var reference = source.ReferenceWorld(target);
            var matrix = target.Renderer.transform.worldToLocalMatrix;
            var points = new V3[reference.Positions.Length];
            for (int i = 0; i < points.Length; i++)
                points[i] = MeshData.V(matrix.MultiplyPoint3x4(MeshData.V(reference.Positions[i])));
            return new Surface(points, reference.Triangles);
        }

        V3[] SolveReference(TargetRecord target, Surface surface, IEnumerable<BindingRecord> bindings)
        {
            var h = engine.Target(target);
            var sum = new V3[surface.Positions.Length];
            var bvh = new Bvh(surface);
            foreach (var binding in bindings.OrderBy(b => b.Id, StringComparer.Ordinal))
            {
                var locators = new List<SourceVariant>
                {
                    new SourceVariant
                    {
                        Mesh = binding.Source,
                        PressureId = binding.PressureId
                    }
                };
                locators.AddRange(binding.Variants);
                var positions = new List<V3>();
                var triangles = new List<int>();
                var pressure = new List<float>();
                var protect = binding.ProtectionId == null ? null : engine.EnsureField(binding.ProtectionId, h, 0);
                if (protect != null && protect.Paused)
                    throw new InvalidOperationException(protect.Reason);
                foreach (var variant in locators)
                {
                    var entry = engine.Catalog.Resolve(variant.Mesh);
                    if (entry == null)
                        continue;
                    var sh = engine.Source(entry);
                    if (!binding.IgnoreVisibility && !sh.Visible)
                        continue;
                    var field = variant.PressureId == null ? null : engine.EnsureField(variant.PressureId, sh, 1);
                    if (field != null && field.Paused)
                        throw new InvalidOperationException(field.Reason);
                    var source = ReferenceSource(sh, h);
                    int offset = positions.Count;
                    positions.AddRange(source.Positions);
                    foreach (int index in source.Triangles)
                        triangles.Add(index + offset);
                    pressure.AddRange(field == null ? new float[source.Positions.Length] : field.Values);
                }

                if (positions.Count == 0)
                    continue;
                var solved = new Solver().Evaluate(surface, bvh, new Surface(positions.ToArray(), triangles.ToArray()), binding.Parameters, pressure.ToArray(), protect != null ? protect.Values : null);
                for (int i = 0; i < sum.Length; i++)
                    sum[i] += solved.Delta[i];
            }

            h.EditWeld.Average(sum);
            if (target.CorrectiveSmoothing > 0)
                h.Correction().Apply(sum, target.CorrectiveSmoothing);
            for (int i = 0; i < sum.Length; i++)
                sum[i] = Numbers.Limit(sum[i], target.Limit);
            return sum;
        }

        public void Bake(TargetRecord target, BindingRecord current, bool all, bool blendShape, string name)
        {
            if (name == null || name.Trim().Length == 0)
                name = "FleshSqueeze";
            var h = engine.Target(target);
            if (engine.State.Bindings.Any(b => engine.Active(b) && (b.Source.Key == target.Mesh.Key || b.Variants.Any(v => v.Mesh.Key == target.Mesh.Key))))
                throw new InvalidOperationException("此目标同时向其他目标提供挤压输入。烘焙会改变其他目标的输入；请先停用这些绑定再烘焙，实时双重角色仍可使用。");
            var selected = engine.State.Bindings.Where(b => b.TargetId == target.Id && engine.Active(b) && (all || b.Id == current.Id)).ToArray();
            if (selected.Length == 0)
                throw new InvalidOperationException("没有启用的来源可烘焙");
            var active = engine.State.Bindings.Where(b => b.TargetId == target.Id && engine.Active(b)).ToArray();
            var remaining = active.Except(selected).ToArray();
            var rest = h.ReferenceSurface();
            var goal = SolveReference(target, rest, active);
            var delta = (V3[])goal.Clone();
            float tolerance = Math.Max(rest.Diagonal * 1e-6f, 2e-7f);
            float error = 0;
            int rounds = 0;
            var beforeNormals = new V3[rest.Positions.Length];
            new NormalBuffer(rest.Positions.Length, rest.Triangles).CalculateShading(rest.Positions, beforeNormals);
            for (int round = 0; round < 32; round++)
            {
                rounds = round + 1;
                var changed = DisplacedReference(rest, delta, beforeNormals);
                var live = SolveReference(target, changed, remaining);
                error = 0;
                for (int i = 0; i < delta.Length; i++)
                {
                    var residual = goal[i] - delta[i] - live[i];
                    error = Math.Max(error, residual.Length);
                    delta[i] += residual * .7f;
                }

                if (error < tolerance)
                    break;
            }

            var finalLive = SolveReference(target, DisplacedReference(rest, delta, beforeNormals), remaining);
            error = 0;
            for (int i = 0; i < delta.Length; i++)
                error = Math.Max(error, (goal[i] - delta[i] - finalLive[i]).Length);
            if (error > tolerance)
                throw new InvalidOperationException("剩余来源组合烘焙未收敛，未提交；误差 " + error.ToString("G5"));
            if (delta.All(d => d.Length <= Math.Max(rest.Diagonal * 1e-9f, 1e-10f)))
                throw new InvalidOperationException("参考姿态没有可烘焙位移，未关闭实时来源。请检查参考姿态接触范围、压力／保护和来源可见性；当前动态姿态的挤压可能与参考姿态不同。");
            var candidate = MeshData.Clone(h.Basis);
            var snapshot = DocumentSnapshot.Capture(engine.State);
            var after = snapshot.EditableCopy(engine.State);
            try
            {
                string shapeName = name + "_" + Identity.New().Substring(0, 8);
                V3[] dn, dt;
                MeshData.ShadingDelta(candidate, delta, out dn, out dt, h.EditWeld);
                if (blendShape)
                    candidate.AddBlendShapeFrame(shapeName, 100, MeshData.V(delta), MeshData.V(dn), MeshData.V(dt));
                else
                    MeshData.ApplyBasis(candidate, delta, dn, dt);
                MeshData.Validate(candidate);
                var record = after.Targets.Find(t => t.Id == target.Id);
                record.Operations.Add(new MeshOperation { Kind = blendShape ? "blendshape" : "basis", Name = shapeName, InputSignature = h.Signature, OutputSignature = MeshData.Signature(candidate), Delta = delta, DeltaNormals = dn, DeltaTangents = dt, Bindings = selected.Select(b => b.Id).ToArray(), Scope = engine.ActiveOperations(target).Any(o => o.Scope == "scene") || selected.Any(b => b.Scope == "scene") ? "scene" : target.Operations.Any(o => o.Scope == "coordinate") || selected.Any(b => b.Scope == "coordinate") ? "coordinate" : "character", Coordinate = engine.Catalog.Coordinate(target.Mesh.Owner) });
                var bodyOperation = record.Operations.Last();
                record.Operations.Last().Bake = new BakeEvidence
                {
                    ReferenceSignature = h.Signature,
                    InputFingerprint = snapshot.Fingerprint(),
                    Limit = target.Limit,
                    CorrectiveSmoothing = target.CorrectiveSmoothing,
                    Error = error,
                    Tolerance = tolerance,
                    Iterations = rounds,
                    SourceIds = active.Select(b => b.Id).ToArray(),
                    Parameters = active.Select(b => b.Parameters.Copy()).ToArray()
                };
                foreach (var b in after.Bindings)
                    if (selected.Any(s => s.Id == b.Id))
                        b.Enabled = false;
                var bakedReference = blendShape ? DisplacedReference(rest, delta, beforeNormals) : MeshData.Surface(candidate);
                var bakedRemaining = SolveReference(target, bakedReference, remaining);
                float sourceError = BakeSources(target, active, rest, goal, bakedReference, bakedRemaining, after, bodyOperation);
                var surface = MeshData.Surface(candidate);
                foreach (var f in FieldsOn(target.Mesh, after))
                {
                    f.Reference = (V3[])surface.Positions.Clone();
                    f.Normals = (V3[])surface.Normals.Clone();
                    f.Signature = MeshData.Signature(candidate);
                    f.Regions = MeshData.Regions(candidate, h.Renderer as SkinnedMeshRenderer);
                }

                foreach (var bake in after.SourceBakes.Where(s => s.Mesh.Key == target.Mesh.Key && s.Signature == h.Signature))
                    bake.Signature = MeshData.Signature(candidate);
                var selectionBefore = Selections.Snapshot(Selections.Key(engine, target.Mesh));
                var selectionAfter = Selections.Snapshot(Selections.Key(engine, target.Mesh));
                foreach (var settings in after.MeshSettings.Where(s => s.Mesh.Key == target.Mesh.Key && s.Signature == h.Signature))
                    settings.Signature = MeshData.Signature(candidate);
                AdvanceSelection(selectionAfter, target.Mesh, h.Signature, MeshData.Signature(candidate), null);
                DocumentCodec.Encode(after);
                Transaction("参考姿态烘焙", new DocumentPatch(snapshot, snapshot.Recapture(after)), selectionBefore, selectionAfter, target.Id);
                Status = (blendShape ? "形态键" : "基础网格") + "已烘焙 " + selected.Length + " 来源；身体组合误差 " + error.ToString("G5") + " / 容差 " + tolerance.ToString("G5") + "；来源跟随误差 " + sourceError.ToString("G5") + "。来源增量随此烘焙保存，剩余来源继续实时求解。";
            }
            finally
            {
                MeshData.Destroy(candidate);
            }
        }

        float BakeSources(TargetRecord target, BindingRecord[] active, Surface before, V3[] goal, Surface changed, V3[] remaining, DocumentState after, MeshOperation op)
        {
            var affected = new Dictionary<MeshHandle, MeshLocator>();
            foreach (var b in active)
                for (int part = 0; part <= b.Variants.Count; part++)
                {
                    var s = b.FollowAt(part);
                    if (!s.Enabled || s.Strength <= 0)
                        continue;
                    var locator = b.SourceAt(part);
                    var entry = engine.Catalog.Resolve(locator);
                    if (entry == null)
                        continue;
                    var h = engine.Source(entry);
                    if (!b.IgnoreVisibility && !h.Visible)
                        continue;
                    affected[h] = locator;
                    if (b.Scope == "scene" || locator.Owner != target.Mesh.Owner)
                        op.Scope = "scene";
                    else if (op.Scope != "scene" && b.Scope == "coordinate")
                        op.Scope = "coordinate";
                }

            if (affected.Count == 0)
                return 0;
            var inputs = new Dictionary<MeshHandle, Surface>();
            var deltas = new Dictionary<MeshHandle, V3[]>();
            foreach (var t in engine.State.Targets)
            {
                if (engine.Catalog.Resolve(t.Mesh) == null)
                    continue;
                var h = engine.Target(t);
                var input = t.Id == target.Id ? before : h.ReferenceSurface();
                inputs[h] = input;
                deltas[h] = t.Id == target.Id ? goal : SolveReference(t, input, engine.State.Bindings.Where(b => b.TargetId == t.Id && engine.Active(b)));
            }

            var desired = engine.Follow.Reference(engine.State, inputs, deltas);
            var targetHandle = engine.Target(target);
            inputs[targetHandle] = changed;
            deltas[targetHandle] = remaining;
            var layers = new Dictionary<MeshHandle, FollowBake>();
            foreach (var pair in affected)
            {
                if (!desired.ContainsKey(pair.Key))
                    continue;
                var layer = new FollowBake
                {
                    Mesh = pair.Value.Copy(),
                    TargetId = target.Id,
                    BodyOperationId = op.Id,
                    Signature = pair.Key.Signature,
                    Delta = new V3[pair.Key.Rest.Positions.Length]
                };
                after.SourceBakes.Add(layer);
                layers.Add(pair.Key, layer);
            }

            float worst = 0;
            for (int round = 0; round < 33; round++)
            {
                var evaluated = engine.Follow.Reference(after, inputs, deltas);
                worst = 0;
                bool converged = true;
                foreach (var pair in layers)
                {
                    var h = pair.Key;
                    var want = desired[h];
                    var actual = evaluated[h];
                    float tolerance = Math.Max(h.Rest.Diagonal * 1e-6f, 2e-7f);
                    for (int i = 0; i < want.Length; i++)
                    {
                        var residual = want[i] - actual[i];
                        worst = Math.Max(worst, residual.Length);
                        if (residual.Length > tolerance)
                            converged = false;
                        if (round < 32)
                            pair.Value.Delta[i] += residual * .7f;
                    }
                }

                if (converged)
                    return worst;
            }

            throw new InvalidOperationException("来源保形组合烘焙未收敛，身体与来源均未提交；误差 " + worst.ToString("G5"));
        }

        static Surface DisplacedReference(Surface reference, V3[] delta, V3[] beforeNormals)
        {
            var points = new V3[delta.Length];
            for (int i = 0; i < points.Length; i++)
                points[i] = reference.Positions[i] + delta[i];
            var normals = new V3[points.Length];
            new NormalBuffer(points.Length, reference.Triangles).CalculateShading(points, normals);
            for (int i = 0; i < normals.Length; i++)
                normals[i] = Shading.Rotate(reference.Normals[i], beforeNormals[i], normals[i]).Normalized;
            return new Surface(points, reference.Triangles, normals);
        }

        static V3[] CollapseVectors(Subdivision plan, V3[] values, out float error)
        {
            var result = new V3[plan.OriginalCount];
            error = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                var component = new float[values.Length];
                for (int i = 0; i < component.Length; i++)
                    component[i] = values[i].Axis(axis);
                float e;
                var collapsed = plan.Collapse(component, out e);
                error = Math.Max(error, e);
                for (int i = 0; i < result.Length; i++)
                {
                    if (axis == 0)
                        result[i].X = collapsed[i];
                    else if (axis == 1)
                        result[i].Y = collapsed[i];
                    else
                        result[i].Z = collapsed[i];
                }
            }

            return result;
        }

        delegate void RestoreCollector(DocumentState state, Dictionary<string, SelectionSessions.Entry> before, Dictionary<string, SelectionSessions.Entry> after, Mesh candidate, bool reliable);
        RestoreCollector restoreCollector;
        public void RestoreMeshes(IEnumerable<MeshLocator> meshes, bool acceptApproximation)
        {
            CancelSubdivision();
            var requested = meshes.GroupBy(m => m.Key).Select(g => g.First()).ToArray();
            foreach (var locator in requested)
                if (engine.Catalog.Resolve(locator) == null)
                    throw new InvalidOperationException("恢复组包含未解析网格；整批未提交");
            var records = requested.Select(m => engine.State.Targets.Find(t => t.Mesh.Key == m.Key)).Where(t => t != null && engine.ActiveOperations(t).Any(o => o.Kind == "subdivide")).ToArray();
            if (records.Length == 0)
                throw new InvalidOperationException("当前编辑模式没有可恢复的细分");
            var original = engine.State;
            var before = DocumentCodec.Clone(original);
            var ready = new SubdivisionDraft
            {
                After = DocumentCodec.Clone(original),
                SelectionBefore = new Dictionary<string, SelectionSessions.Entry>(),
                SelectionAfter = new Dictionary<string, SelectionSessions.Entry>()
            };
            bool reliable = true, transferred = false, finished = false;
            try
            {
                foreach (var record in records)
                {
                    var h = engine.Source(engine.Catalog.Resolve(record.Mesh));
                    var item = new SubdivisionItem
                    {
                        Record = record,
                        Original = h,
                        Before = MeshData.Clone(h.Basis),
                        BeforeWeld = h.Weld,
                        InputSignature = h.Signature
                    };
                    ready.Items.Add(item);
                    restoreCollector = (after, oldSelection, nextSelection, mesh, complete) =>
                    {
                        ready.After = after;
                        foreach (var pair in oldSelection)
                            ready.SelectionBefore[pair.Key] = pair.Value;
                        foreach (var pair in nextSelection)
                            ready.SelectionAfter[pair.Key] = pair.Value;
                        reliable &= complete;
                        if (mesh != null)
                            item.Mesh = MeshData.Clone(mesh);
                    };
                    engine.State = ready.After;
                    Restore(engine.State.Targets.Find(t => t.Id == record.Id), acceptApproximation);
                    engine.State = original;
                    if (!reliable)
                        break;
                    item.Weld = MeshData.BuildWeld(item.Mesh, MeshData.Surface(item.Mesh));
                    var next = ready.After.Targets.Find(t => t.Id == record.Id);
                    string signature = engine.ActiveOperations(next).Any() ? engine.ActiveOperations(next).Last().OutputSignature : h.OriginalSignature;
                    item.Geometry = MeshHandle.PrepareGeometry(item.Mesh, signature, engine.Workers).GetResult();
                    item.BeforeGeometry = MeshHandle.PrepareGeometry(item.Before, item.InputSignature, engine.Workers).GetResult();
                }

                restoreCollector = null;
                if (!reliable)
                {
                    var backedUp = DocumentCodec.Clone(before);
                    backedUp.Recoveries.Add(Persistence.Store.Snapshot(before, records[0].Id, "整批恢复未提交，至少一个网格映射误差超过容差；全部原状态备份"));
                    Transaction("保留整批恢复备份", before, backedUp);
                    Status = "整批恢复未提交，全部网格保持；已保存完整备份，可选择近似恢复";
                    finished = true;
                    return;
                }

                long nativeBytes = ready.Items.Sum(i => MeshData.MemoryBytes(i.Mesh) + MeshData.MemoryBytes(i.Before) + i.Geometry.MemoryBytes + i.BeforeGeometry.MemoryBytes);
                Transaction("整批恢复细分 · " + records.Length + " 网格", new DocumentPatch(DocumentSnapshot.Capture(before), DocumentSnapshot.Capture(ready.After)), ready.SelectionBefore, ready.SelectionAfter, meshCommit: forward => CommitSubdivisionMeshes(ready, forward), release: ready.Dispose, nativeBytes: nativeBytes);
                Status = "已整批恢复 " + records.Length + " 个网格，绘制和烘焙已映射；一步撤销，完整备份保留";
                transferred = finished = true;
            }
            finally
            {
                if (!finished)
                    engine.State = original;
                restoreCollector = null;
                if (!transferred)
                {
                    ready.Dispose();
                }
            }
        }

        public void Restore(TargetRecord target, bool acceptApproximation)
        {
            var h = engine.Target(target);
            var before = DocumentCodec.Clone(engine.State);
            var after = DocumentCodec.Clone(engine.State);
            var record = after.Targets.Find(t => t.Id == target.Id);
            var active = engine.ActiveOperations(target).ToArray();
            var plans = new List<Subdivision>();
            var deltas = new Dictionary<string, V3[]>();
            var normals = new Dictionary<string, V3[]>();
            var tangents = new Dictionary<string, V3[]>();
            var probe = MeshData.Clone(h.Original);
            try
            {
                foreach (var op in active)
                {
                    if (op.Kind == "subdivide")
                    {
                        var plan = MeshData.ReplaySubdivision(probe, op);
                        plans.Add(plan);
                        foreach (string key in deltas.Keys.ToArray())
                        {
                            deltas[key] = plan.Expand(deltas[key]);
                            normals[key] = plan.Expand(normals[key]);
                            tangents[key] = plan.Expand(tangents[key]);
                        }

                        var next = MeshData.Subdivide(probe, plan, op.Algorithm >= 3);
                        MeshData.Destroy(probe);
                        probe = next;
                    }
                    else
                    {
                        deltas[op.Id] = (V3[])op.Delta.Clone();
                        normals[op.Id] = op.DeltaNormals == null ? new V3[op.Delta.Length] : (V3[])op.DeltaNormals.Clone();
                        tangents[op.Id] = op.DeltaTangents == null ? new V3[op.Delta.Length] : (V3[])op.DeltaTangents.Clone();
                        if (op.Kind == "basis")
                            MeshData.ApplyBasis(probe, op.Delta, op.DeltaNormals, op.DeltaTangents);
                        else
                            probe.AddBlendShapeFrame(op.Name, 100, MeshData.V(op.Delta), MeshData.V(normals[op.Id]), MeshData.V(tangents[op.Id]));
                    }
                }

                if (plans.Count == 0)
                    throw new InvalidOperationException("目标没有局部细分");
                float weightError = 0, geometryError = 0, shadingError = 0;
                var fields = FieldsOn(target.Mesh, after).ToArray();
                var matched = fields.Where(f => f.Signature == h.Signature).ToArray();
                var sourceBakes = after.SourceBakes.Where(s => s.Mesh.Key == target.Mesh.Key && s.Signature == h.Signature).ToArray();
                foreach (var bake in sourceBakes)
                    for (int j = plans.Count - 1; j >= 0; j--)
                    {
                        float e;
                        bake.Delta = CollapseVectors(plans[j], bake.Delta, out e);
                        geometryError = Math.Max(geometryError, e);
                    }

                foreach (var f in matched)
                    for (int j = plans.Count - 1; j >= 0; j--)
                    {
                        float e;
                        f.Values = plans[j].Collapse(f.Values, out e);
                        for (int i = 0; i < f.Values.Length; i++)
                            f.Values[i] = Numbers.Unit(f.Values[i]);
                        weightError = Math.Max(weightError, e);
                    }

                for (int j = plans.Count - 1; j >= 0; j--)
                    foreach (var key in deltas.Keys.ToArray())
                    {
                        float e;
                        deltas[key] = CollapseVectors(plans[j], deltas[key], out e);
                        geometryError = Math.Max(geometryError, e);
                        normals[key] = CollapseVectors(plans[j], normals[key], out e);
                        shadingError = Math.Max(shadingError, e);
                        tangents[key] = CollapseVectors(plans[j], tangents[key], out e);
                        shadingError = Math.Max(shadingError, e);
                    }

                if (!acceptApproximation && (weightError > .05f || shadingError > .05f || geometryError > Math.Max(h.Rest.Diagonal * 1e-4f, 2e-7f)))
                {
                    var retainedState = DocumentCodec.Clone(before);
                    retainedState.Recoveries.Add(Persistence.Store.Snapshot(before, target.Id, "近似恢复未提交；当前细分与后续编辑完整备份"));
                    if (restoreCollector != null)
                        restoreCollector(retainedState, new Dictionary<string, SelectionSessions.Entry>(), new Dictionary<string, SelectionSessions.Entry>(), null, false);
                    else
                        Transaction("保留恢复备份", before, retainedState);
                    Status = "恢复未提交：权重误差 " + weightError.ToString("G4") + "，几何误差 " + geometryError.ToString("G4") + "，法线／切线误差 " + shadingError.ToString("G4") + "。可选择保留备份后近似恢复。";
                    return;
                }

                after.Recoveries.Add(Persistence.Store.Snapshot(before, target.Id, "恢复细分；权重误差 " + weightError + "，几何误差 " + geometryError + "，法线／切线误差 " + shadingError));
                var activeIds = new HashSet<string>(active.Select(o => o.Id));
                var retained = record.Operations.Where(o => !activeIds.Contains(o.Id)).ToArray();
                foreach (var op in retained)
                {
                    op.Paused = true;
                    op.Reason = "另一衣装的拓扑恢复改变输入；历史已保留，恢复备份可找回完整分支";
                }

                record.Operations.Clear();
                var rebuilt = MeshData.Clone(h.Original);
                try
                {
                    foreach (var prior in active.Where(o => o.Kind != "subdivide"))
                    {
                        string input = MeshData.Signature(rebuilt);
                        var delta = deltas[prior.Id];
                        var dn = normals[prior.Id];
                        var dt = tangents[prior.Id];
                        if (prior.Kind == "basis")
                            MeshData.ApplyBasis(rebuilt, delta, dn, dt);
                        else
                            rebuilt.AddBlendShapeFrame(prior.Name, 100, MeshData.V(delta), MeshData.V(dn), MeshData.V(dt));
                        record.Operations.Add(new MeshOperation { Id = prior.Id, Kind = prior.Kind, Name = prior.Name, InputSignature = input, OutputSignature = MeshData.Signature(rebuilt), Delta = delta, DeltaNormals = dn, DeltaTangents = dt, Scope = prior.Scope, Coordinate = prior.Coordinate, Bindings = prior.Bindings, Weight = prior.Weight });
                    }

                    record.Operations.AddRange(retained);
                    MeshData.Validate(rebuilt);
                    var surface = MeshData.Surface(rebuilt);
                    string signature = MeshData.Signature(rebuilt);
                    foreach (var bake in sourceBakes)
                        bake.Signature = signature;
                    var restoredWeld = MeshData.BuildWeld(rebuilt, surface);
                    foreach (var settings in after.MeshSettings.Where(s => s.Mesh.Key == target.Mesh.Key && s.Signature == h.Signature))
                    {
                        settings.Excluded = settings.Excluded.Where(i => i >= 0 && i < restoredWeld.Groups.Length).Select(i => restoredWeld.Groups[i]).Distinct().ToArray();
                        settings.Signature = signature;
                    }

                    foreach (var f in matched)
                    {
                        f.Reference = (V3[])surface.Positions.Clone();
                        f.Normals = (V3[])surface.Normals.Clone();
                        f.Triangles = (int[])surface.Triangles.Clone();
                        f.Signature = signature;
                        f.Regions = MeshData.Regions(rebuilt, h.Renderer as SkinnedMeshRenderer);
                    }

                    foreach (var f in fields.Except(matched))
                    {
                        f.Paused = true;
                        f.Reason = "其他拓扑的绘制已保留；将在匹配网格时恢复或尝试重投影";
                    }

                    var selectionBefore = Selections.Snapshot(Selections.Key(engine, target.Mesh));
                    var selectionAfter = Selections.Snapshot(Selections.Key(engine, target.Mesh));
                    SelectionSessions.Entry entry;
                    if (selectionAfter.TryGetValue(Selections.Key(engine, target.Mesh), out entry) && entry.Signature == h.Signature)
                    {
                        for (int j = plans.Count - 1; j >= 0; j--)
                        {
                            var mapped = new SelectionMask
                            {
                                Faces = entry.Mask.Faces
                            };
                            foreach (int index in entry.Mask.Indices)
                                if (mapped.Faces)
                                    mapped.Indices.Add(plans[j].FaceParents[index]);
                                else
                                {
                                    for (int slot = 0; slot < plans[j].ParentCount; slot++)
                                        if (plans[j].Weight(index, slot) > 0)
                                            mapped.Indices.Add(plans[j].Parent(index, slot));
                                }

                            entry.Mask = mapped;
                        }

                        entry.Signature = signature;
                    }

                    if (restoreCollector != null)
                        restoreCollector(after, selectionBefore, selectionAfter, rebuilt, true);
                    else
                        Transaction("恢复细分", before, after, selectionBefore, selectionAfter, target.Id);
                    Status = "已恢复并保留位置、法线与切线增量；完整备份已保存" + (retained.Length > 0 ? "；其他衣装历史已暂停并保留" : "");
                }
                finally
                {
                    MeshData.Destroy(rebuilt);
                }
            }
            finally
            {
                MeshData.Destroy(probe);
            }
        }
    }
}
