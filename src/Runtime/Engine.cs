using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Backends;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    public sealed class BindingState
    {
        public Solver Solver = new Solver();
        public Surface Source;
        public SolveResult Result;
        public string Error;
        public float[] Pressure;
        public string Topology;
        public GpuBinding Gpu;
        public GpuTarget GpuDestination;
    }

    public sealed partial class Engine : IDisposable
    {
        public DocumentState State = new DocumentState();
        public readonly Catalog Catalog = new Catalog();
        public readonly FollowRuntime Follow;
        public readonly StaticEvaluation Static;
        public Engine()
        {
            Follow = new FollowRuntime(this);
            Static = new StaticEvaluation(this);
            Catalog.RequiredMeshes = () => State.Targets.Select(t => t.Mesh).Concat(State.Bindings.Select(b => b.Source)).Concat(State.Bindings.SelectMany(b => b.Variants.Select(v => v.Mesh))).Concat(State.SourceBakes.Select(s => s.Mesh));
        }

        public readonly Dictionary<string, BindingState> Bindings = new Dictionary<string, BindingState>();
        readonly Dictionary<int, MeshHandle> handles = new Dictionary<int, MeshHandle>();
        public string BoneDiagnostics()
        {
            var lines = new List<string>();
            foreach (var handle in handles.Values)
            {
                string notice = UnityMeshApi.BoneNotice(handle.Basis);
                if (notice.Length > 0 && handle.Renderer != null)
                    lines.Add(handle.Renderer.name + "：" + notice);
            }
            return lines.Count == 0 ? "当前已解析网格无需四骨适配。" : string.Join("\n", lines.ToArray());
        }
        public string MeasureBoneApproximation()
        {
            var lines = new List<string>();
            foreach (var handle in handles.Values)
            {
                string result = handle.MeasureBoneApproximation();
                if (result != null) lines.Add(result);
            }
            return lines.Count == 0 ? "当前已解析网格无需四骨适配。" : string.Join("\n", lines.ToArray());
        }
        readonly Dictionary<string, V3[]> sums = new Dictionary<string, V3[]>();
        readonly Dictionary<string, GpuAccumulator> gpuSums = new Dictionary<string, GpuAccumulator>();
        public string InspectBinding;
        public int SolveReadbacks;
        public int OutputReadbacks;
        // Catalog/resolve, input capture, source preparation, solve submission, final output.
        public readonly double[] StageMilliseconds = new double[5];
        readonly Dictionary<string, MeshHandle> frameTargets = new Dictionary<string, MeshHandle>();
        readonly Dictionary<string, List<MeshHandle>> frameSources = new Dictionary<string, List<MeshHandle>>();
        readonly HashSet<MeshHandle> frameNeeded = new HashSet<MeshHandle>();
        readonly List<MeshHandle> frameOutputs = new List<MeshHandle>();
        readonly Dictionary<MeshHandle, TargetRecord> frameStaticOutputs = new Dictionary<MeshHandle, TargetRecord>();
        readonly HashSet<string> frameActiveTargets = new HashSet<string>();
        readonly HashSet<string> frameSolveTargets = new HashSet<string>();
        public int BodySolves { get; private set; }
        public int GpuBodySolves { get; private set; }

        readonly Dictionary<string, string> replayed = new Dictionary<string, string>();
        public readonly HashSet<string> PausedOwners = new HashSet<string>();
        public bool Enabled = true;
        public double LastMilliseconds, AverageMilliseconds, PeakMilliseconds;
        public int Frames, Generation;
        public readonly SampleWindow Timing = new SampleWindow();
        public long PeakManagedBytes;
        int gcStart = GC.CollectionCount(0);
        public int GcCollections
        {
            get
            {
                return GC.CollectionCount(0) - gcStart;
            }
        }

        public int Workers = Math.Min(6, Environment.ProcessorCount);
        public string LastError;
        public ComputeShader GpuShader;
        public bool GpuEnabled = true;
        public string SaveNotice = "当前为内存状态；请使用宿主保存角色卡、坐标卡或场景。预设导出不会保存卡。";
        public string BackendStatus = "CPU 精确";
        sealed class GpuFailure : Exception
        {
            public GpuFailure(Exception e) : base(e.Message, e)
            {
            }
        }

        public bool OwnerEnabled(string owner)
        {
            var settings = State.Owners.Find(s => s.Owner == owner);
            return settings == null || settings.Enabled;
        }

        public void SetOwner(string owner, bool enabled)
        {
            var settings = State.Owners.Find(s => s.Owner == owner);
            if (settings == null)
            {
                settings = new OwnerSettings
                {
                    Owner = owner
                };
                State.Owners.Add(settings);
            }

            settings.Enabled = enabled;
        }

        public MeshHandle Handle(MeshEntry entry, bool target = false)
        {
            if (entry == null || entry.Renderer == null)
                throw new InvalidOperationException("Mesh not resolved");
            MeshHandle h;
            int id = entry.Renderer.GetInstanceID();
            if (handles.TryGetValue(id, out h) && h.Replaced)
            {
                h.Dispose();
                handles.Remove(id);
                h = null;
                foreach (var t in State.Targets.Where(t => t.Mesh.Key == entry.Locator.Key))
                    replayed.Remove(t.Id);
            }

            if (h == null)
            {
                h = new MeshHandle(entry.Renderer)
                {
                    PickNeeded = false,
                    Profile = true
                };
                handles.Add(id, h);
            }

            h.Target |= target;
            h.ConfigureWeld(Settings(entry.Locator, false));
            return h;
        }

        public MeshEditSettings Settings(MeshLocator mesh, bool create)
        {
            int coordinate = Catalog.Coordinate(mesh.Owner);
            var settings = State.MeshSettings.Find(s => s.Mesh.Key == mesh.Key && (s.Scope != "coordinate" || s.Coordinate == coordinate));
            if (settings == null && !create)
            {
                var resolved = Catalog.Resolve(mesh);
                if (resolved != null)
                    settings = State.MeshSettings.Find(s => (s.Scope != "coordinate" || s.Coordinate == coordinate) && Catalog.Resolve(s.Mesh) != null && Catalog.Resolve(s.Mesh).Renderer == resolved.Renderer);
            }

            if (settings == null && create)
            {
                var entry = Catalog.Resolve(mesh);
                string scope = entry != null && entry.Character == null ? "scene" : entry != null && (entry.Category == "服装" || entry.Category == "饰品") ? "coordinate" : "character";
                settings = new MeshEditSettings
                {
                    Mesh = mesh.Copy(),
                    Scope = scope,
                    Coordinate = scope == "coordinate" ? coordinate : 0
                };
                State.MeshSettings.Add(settings);
            }

            return settings;
        }

        public MeshHandle Target(TargetRecord target)
        {
            if (rebuildTarget == target.Id)
                CancelRebuild();
            var h = Handle(Catalog.Resolve(target.Mesh), true);
            string token = ReplayToken(target, h);
            string prior;
            if (!replayed.TryGetValue(target.Id, out prior) || prior != token)
            {
                if (ActiveOperations(target).Any() || h.Signature != h.OriginalSignature)
                    h.Replay(ActiveOperations(target));
                replayed[target.Id] = token;
            }

            foreach (var op in ActiveOperations(target).Where(o => o.Kind == "blendshape"))
                h.SetBakeWeight(op.Name, op.Weight);
            return h;
        }

        public void CommitPrepared(TargetRecord target, Mesh candidate, WeldMap weld, MeshHandle.PreparedGeometry geometry)
        {
            var h = Handle(Catalog.Resolve(target.Mesh), true);
            var weights = ActiveOperations(target).Where(o => o.Kind == "blendshape").ToDictionary(o => o.Name, o => o.Weight);
            h.Commit(candidate, weights, weld, geometry);
            replayed[target.Id] = ReplayToken(target, h);
        }

        string ReplayToken(TargetRecord target, MeshHandle h)
        {
            return h.Identity + ":" + h.OriginalSignature + ":" + string.Join(",", ActiveOperations(target).Select(o => o.Id).ToArray());
        }

        public IEnumerable<MeshOperation> ActiveOperations(TargetRecord t)
        {
            return t.Operations.Where(o => !o.Paused && (o.Scope != "coordinate" || o.Coordinate == Catalog.Coordinate(t.Mesh.Owner)));
        }

        public bool Active(BindingRecord b)
        {
            return b.Enabled && (b.Scope != "coordinate" || b.Coordinate == Catalog.Coordinate(b.Owner));
        }

        public WeightField EnsureField(string id, MeshHandle handle, float initial = 0)
        {
            WeightField f = State.Field(id);
            if (f == null)
            {
                f = new WeightField();
                SetReference(f, handle);
                f.Values = Enumerable.Repeat(initial, handle.Rest.Positions.Length).ToArray();
                State.Fields.Add(f);
            }
            else if (f.Signature != handle.Signature)
            {
                if (f.Backups == null)
                    f.Backups = new List<WeightBackup>();
                var backup = f.Backups.LastOrDefault(v => v.Signature == handle.Signature);
                if (backup != null)
                {
                    Backup(f, "切换回已有网格版本");
                    f.Values = (float[])backup.Values.Clone();
                    SetReference(f, handle);
                    return f;
                }

                float confidence;
                var old = new Surface(f.Reference, f.Triangles, f.Normals);
                var mapped = FieldTransfer.Project(old, f.Values, handle.Rest, out confidence, f.Regions, handle.Regions);
                if (confidence < .98f)
                {
                    f.Paused = true;
                    f.Reason = "重投影可信度 " + confidence.ToString("P1") + "；保留原始绘制数据";
                    return f;
                }

                Backup(f, "拓扑重投影");
                f.Values = mapped;
                SetReference(f, handle);
            }
            else
            {
                f.Paused = false;
                f.Reason = null;
            }

            return f;
        }

        public static void Backup(WeightField f, string reason)
        {
            if (f.Backups == null)
                f.Backups = new List<WeightBackup>();
            f.Backups.RemoveAll(v => v.Signature == f.Signature);
            f.Backups.Add(new WeightBackup { Values = (float[])f.Values.Clone(), Reference = f.Reference, Triangles = f.Triangles, Normals = f.Normals, Regions = f.Regions, Signature = f.Signature, Reason = reason });
        }

        public static void SetReference(WeightField f, MeshHandle h)
        {
            f.Signature = h.Signature;
            // Reference geometry belongs to this immutable basis version; weights stay independent.
            f.Reference = h.Rest.Positions;
            f.Normals = h.Rest.Normals;
            f.Triangles = h.Rest.Triangles;
            f.Regions = h.Regions;
            f.Paused = false;
            f.Reason = null;
        }

        public TargetRecord RecordFor(MeshEntry entry)
        {
            return State.Targets.Find(t => t.Mesh.Key == entry.Key) ??
                State.Targets.Find(t => t.Mesh.Owner == entry.Locator.Owner && Catalog.Resolve(t.Mesh)?.Renderer == entry.Renderer);
        }

        public TargetRecord MeshRecord(MeshEntry entry, bool sourceOnly = true)
        {
            if (entry == null)
                throw new InvalidOperationException("编辑网格未解析");
            var record = RecordFor(entry);
            if (record == null)
            {
                var h = Handle(entry, true);
                record = new TargetRecord
                {
                    Mesh = entry.Locator.Copy(),
                    Name = entry.Label,
                    SourceOnly = sourceOnly
                };
                record.Mesh.Signature = h.OriginalSignature;
                State.Targets.Add(record);
            }
            else if (!sourceOnly)
                record.SourceOnly = false;
            return record;
        }

        public MeshHandle Source(MeshEntry entry)
        {
            var record = entry == null ? null : RecordFor(entry);
            return record == null ? Handle(entry) : Target(record);
        }

        public MeshHandle RuntimeSource(MeshEntry entry)
        {
            var record = entry == null ? null : RecordFor(entry);
            return record == null ? Handle(entry) : RuntimeTarget(record);
        }

        public bool GroupReady(BindingRecord binding)
        {
            if (!binding.SourceGroup)
                return true;
            for (int part = 0; part <= binding.Variants.Count; part++)
            {
                var locator = binding.SourceAt(part);
                if (Catalog.Resolve(locator) == null)
                    return false;
                var record = State.Targets.Find(t => t.Mesh.Key == locator.Key);
                if (record != null && !Ready(record))
                    return false;
            }

            return true;
        }

        public string BindingStatus(BindingRecord binding, bool detailed = false)
        {
            int resolved = 0, hidden = 0, waiting = 0;
            bool paused = false;
            var notes = new List<string>();
            for (int part = 0; part <= binding.Variants.Count; part++)
            {
                var locator = binding.SourceAt(part);
                var entry = Catalog.Resolve(locator);
                string issue = null;
                if (entry == null || entry.Renderer == null)
                    issue = "未解析，保留原数据";
                else
                {
                    resolved++;
                    var record = State.Targets.Find(t => t.Mesh.Key == locator.Key);
                    if (record != null && !Ready(record))
                    {
                        waiting++;
                        issue = "等待拓扑重建";
                    }
                    else if (entry.Unavailable != null)
                        issue = entry.Unavailable;
                    else if (!binding.IgnoreVisibility && (!entry.Renderer.enabled || !entry.Renderer.gameObject.activeInHierarchy))
                    {
                        hidden++;
                        issue = "当前隐藏，暂不参与";
                    }
                    foreach (var id in binding.SourceFieldIds(part))
                    {
                        var field = State.Field(id);
                        if (field != null && field.Paused)
                        {
                            paused = true;
                            issue = "绘制数据暂停：" + field.Reason;
                        }
                    }
                }
                if (detailed || issue != null)
                    notes.Add((entry != null && entry.Renderer != null ? entry.Renderer.name : locator.Path) + "：" + (issue ?? "已解析"));
            }
            string scope = binding.Scope == "scene" ? "Studio 场景" : binding.Scope == "coordinate" ? "坐标 " + binding.Coordinate : "角色卡";
            var target = State.Targets.Find(t => t.Id == binding.TargetId);
            var protection = State.Field(binding.ProtectionId);
            paused |= protection != null && protection.Paused;
            string phase = !Enabled ? "插件已关闭" : !binding.Enabled ? "已关闭" : target == null ? "目标记录缺失" : Catalog.Resolve(target.Mesh) == null ? "目标未解析，保留数据" : !target.Enabled ? "目标已关闭" : !OwnerEnabled(binding.Owner) ? "所属对象已关闭" : !Active(binding) ? "其他衣装绑定" : resolved < binding.Variants.Count + 1 ? binding.SourceGroup ? "缺失成员，整组暂停" : "部分来源未解析" : paused ? "绘制失配，暂停使用" : waiting > 0 || !Ready(target) ? "等待重建" : hidden == resolved ? "来源全部隐藏" : target.Static && Static.Get(target.Id) == null ? "静态效果待计算" : "已解析";
            if (detailed && protection != null && protection.Paused)
                notes.Add("目标保护：" + protection.Reason);
            BindingState runtime;
            if (Bindings.TryGetValue(binding.Id, out runtime) && runtime.Error != null)
            {
                if (phase == "已解析")
                    phase = "求解暂停：" + runtime.Error;
                if (detailed)
                    notes.Add("运行链：" + runtime.Error);
            }
            string text = resolved + "/" + (binding.Variants.Count + 1) + " 已解析 · " + scope + (binding.AutomaticScope ? "（自动）" : "（手动）") + " · " + phase;
            return detailed && notes.Count > 0 ? text + "\n" + string.Join("\n", notes.ToArray()) : text;
        }

        public long ResidentMemoryEstimate
        {
            get
            {
                long bytes = handles.Values.Sum(h => h.ResidentMemoryEstimate);
                foreach (var f in State.Fields)
                {
                    bytes += (f.Values == null ? 0 : f.Values.Length * 36L) + (f.Triangles == null ? 0 : f.Triangles.Length * 4L);
                    foreach (var b in f.Backups)
                        bytes += (b.Values == null ? 0 : b.Values.Length * 36L) + (b.Triangles == null ? 0 : b.Triangles.Length * 4L);
                }
                foreach (var t in State.Targets)
                    foreach (var op in t.Operations)
                        bytes += (op.Delta == null ? 0 : op.Delta.Length * 36L) + (op.Faces == null ? 0 : op.Faces.Length * 4L) + (op.WeldGroups == null ? 0 : op.WeldGroups.Length * 4L);
                bytes += State.SourceBakes.Sum(b => b.Delta == null ? 0 : b.Delta.Length * 12L);
                bytes += State.Recoveries.Sum(r => r.Snapshot == null ? 0 : (long)r.Snapshot.Length);
                return bytes;
            }
        }

        public BindingRecord AddGroup(MeshEntry target, IEnumerable<MeshEntry> sources)
        {
            var members = sources.ToArray();
            if (members.Length == 0 || members.Any(e => e == null || e.Renderer == null || e.Key == target.Key) || members.Select(e => e.Renderer.GetInstanceID()).Distinct().Count() != members.Length)
                throw new InvalidOperationException("请选择不同于目标的有效来源网格，来源组不能重复包含同一个网格");
            var binding = Add(target, members[0]);
            binding.SourceGroup = true;
            AddGroupMembers(binding, members.Skip(1));
            binding.Name = members.Length == 1 ? members[0].Label : "来源组 · " + members.Length + " 网格";
            return binding;
        }

        public void AddGroupMembers(BindingRecord binding, IEnumerable<MeshEntry> sources)
        {
            var target = State.Targets.Find(t => t.Id == binding.TargetId);
            var members = sources.ToArray();
            var present = new HashSet<int>();
            for (int part = 0; part <= binding.Variants.Count; part++)
            {
                var e = Catalog.Resolve(binding.SourceAt(part));
                if (e != null && e.Renderer != null)
                    present.Add(e.Renderer.GetInstanceID());
            }

            foreach (var entry in members)
            {
                if (entry == null || entry.Key == target.Mesh.Key || !present.Add(entry.Renderer.GetInstanceID()))
                    throw new InvalidOperationException("来源组存在重复或无效网格");
                string scope = BindingScope(Catalog.Resolve(target.Mesh), entry);
                if (!binding.AutomaticScope && scope == "scene")
                    binding.Scope = "scene";
                else if (!binding.AutomaticScope && scope == "coordinate" && binding.Scope != "scene")
                    binding.Scope = "coordinate";
                var h = Source(entry);
                var locator = (RecordFor(entry)?.Mesh ?? entry.Locator).Copy();
                locator.Signature = h.OriginalSignature;
                var follow = new FollowSettings
                {
                    Enabled = true,
                    StableContact = true,
                    BalancedConstraints = true
                };
                if (binding.SourceGroup)
                    follow.CopyParametersFrom(binding.FollowAt(0));
                binding.Variants.Add(new SourceVariant { Mesh = locator, Name = entry.Label, PressureId = EnsureField(null, h, 1).Id, Follow = follow });
            }

            binding.SynchronizeGroupParameters();
            RefreshBindingScope(binding);
        }

        public void RemoveGroupMember(BindingRecord binding, int part)
        {
            if (binding.Variants.Count == 0)
                throw new InvalidOperationException("来源组至少保留一个网格；请删除整个绑定");
            if (part == 0)
            {
                var next = binding.Variants[0];
                binding.Source = next.Mesh;
                binding.PressureId = next.PressureId;
                binding.Follow = next.Follow;
                binding.Variants.RemoveAt(0);
            }
            else
                binding.Variants.RemoveAt(part - 1);
            var used = new HashSet<string>(State.Bindings.SelectMany(b => b.FieldIds()));
            State.Fields.RemoveAll(f => !used.Contains(f.Id));
            RefreshBindingScope(binding);
        }

        public bool RefreshBindingScope(BindingRecord binding)
        {
            if (!binding.AutomaticScope)
                return false;
            var target = State.Targets.Find(t => t.Id == binding.TargetId);
            var entry = target == null ? null : Catalog.Resolve(target.Mesh);
            if (entry == null)
                return false;
            string scope = "character";
            for (int part = 0; part <= binding.Variants.Count; part++)
            {
                var source = Catalog.Resolve(binding.SourceAt(part));
                if (source == null)
                    return false; // unresolved members retain their last valid save ownership
                string member = BindingScope(entry, source);
                if (member == "scene" || member == "coordinate" && scope == "character")
                    scope = member;
            }
            bool changed = binding.Scope != scope;
            binding.Scope = scope;
            if (scope == "coordinate")
                binding.Coordinate = Catalog.Coordinate(binding.Owner);
            return changed;
        }

        public void ReplaceGroupMember(BindingRecord binding, int part, MeshEntry entry)
        {
            if (part < 0 || part > binding.Variants.Count)
                throw new InvalidOperationException("来源成员已变化，请重新选择需要修复的成员");
            var target = State.Targets.Find(t => t.Id == binding.TargetId);
            if (entry == null || entry.Renderer == null || target == null || entry.Key == target.Mesh.Key)
                throw new InvalidOperationException("请选择不同于目标的有效来源网格");
            var targetEntry = Catalog.Resolve(target.Mesh);
            if (targetEntry == null)
                throw new InvalidOperationException("目标尚未解析，请等待目标恢复后再重新绑定");
            string scope = BindingScope(targetEntry, entry);
            if (!binding.AutomaticScope && (scope == "scene" || scope == "coordinate" && binding.Scope == "character"))
            {
                binding.Scope = scope;
                binding.Coordinate = Catalog.Coordinate(binding.Owner);
            }
            for (int i = 0; i <= binding.Variants.Count; i++)
                if (i != part && Catalog.Resolve(binding.SourceAt(i))?.Renderer == entry.Renderer)
                    throw new InvalidOperationException("该网格已在来源组内");
            var handle = Source(entry);
            var locator = (RecordFor(entry)?.Mesh ?? entry.Locator).Copy();
            locator.Signature = handle.OriginalSignature;
            if (part == 0)
                binding.Source = locator;
            else
            {
                binding.Variants[part - 1].Mesh = locator;
                binding.Variants[part - 1].Name = entry.Label;
            }
            foreach (var id in binding.SourceFieldIds(part))
                EnsureField(id, handle, id == binding.FieldId(PaintField.Pressure, part) || id == binding.FieldId(PaintField.Follow, part) ? 1 : 0);
            RefreshBindingScope(binding);
        }

        internal static string BindingScope(MeshEntry target, MeshEntry source)
        {
            string scope = target.Character == null || source.Character == null || target.Locator.Owner != source.Locator.Owner ? "scene" : target.Category == "服装" || target.Category == "饰品" || source.Category == "服装" || source.Category == "饰品" ? "coordinate" : "character";
            if (scope == "scene" && !KKAPI.Studio.StudioAPI.InsideStudio)
                throw new InvalidOperationException("跨角色及场景绑定在 Studio 中保存");
            return scope;
        }

        public BindingRecord Add(MeshEntry target, MeshEntry source)
        {
            if (target.Locator.Key == source.Locator.Key)
                throw new InvalidOperationException("来源与目标必须是不同网格");
            var t = MeshRecord(target, false);
            string scope = BindingScope(target, source);
            var b = new BindingRecord
            {
                TargetId = t.Id,
                Source = (RecordFor(source)?.Mesh ?? source.Locator).Copy(),
                Owner = t.Mesh.Owner,
                Scope = scope,
                AutomaticScope = true,
                Coordinate = Catalog.Coordinate(t.Mesh.Owner),
                Name = source.Label
            };
            var sh = Source(source);
            b.Source.Signature = sh.OriginalSignature;
            b.PressureId = EnsureField(null, sh, 1).Id;
            b.Parameters.PressureProjection = true;
            b.Parameters.Pressure = b.Parameters.Protection = true;
            b.Follow.Enabled = true;
            b.Follow.StableContact = b.Follow.BalancedConstraints = true;
            b.ProtectionId = EnsureField(null, Target(t), 0).Id;
            State.Bindings.Add(b);
            return b;
        }

        public void Frame()
        {
            bool useGpu = GpuEnabled && GpuShader != null;
            try
            {
                FrameCore(useGpu);
            }
            catch (GpuFailure failure)
            {
                GpuEnabled = false;
                BackendStatus = "GPU 失败，已退回 CPU：" + failure.Message;
                foreach (var binding in Bindings.Values)
                {
                    if (binding.Gpu != null)
                        binding.Gpu.Dispose();
                    binding.Gpu = null;
                    binding.GpuDestination = null;
                }

                FrameCore(false);
            }

            foreach (var h in handles.Values)
                if (h.DisplayNeeded && !h.PickNeeded && !h.RuntimeDisplayNeeded)
                    h.CaptureDisplayOnly(false);
        }

        public void RefreshPresentation()
        {
            foreach (var h in handles.Values) h.RefreshPresentation();
        }

        public SolveResult InspectResult(string bindingId)
        {
            BindingState state;
            if (bindingId == null || !Bindings.TryGetValue(bindingId, out state))
                return null;
            if (state.Result == null && state.Gpu != null)
            {
                state.Result = state.Gpu.ReadResult();
                if (state.Result != null)
                    SolveReadbacks++;
            }

            return state.Result;
        }

        void FrameCore(bool useGpu)
        {
            TickRebuild();
            foreach (var pair in Bindings)
            {
                var record = State.Bindings.Find(b => b.Id == pair.Key);
                if (record == null || !State.Targets.Any(t => t.Id == record.TargetId && t.Static))
                    pair.Value.Result = null;
            }

            SolveReadbacks = 0;
            OutputReadbacks = 0;
            Array.Clear(StageMilliseconds, 0, StageMilliseconds.Length);
            frameOutputs.Clear();
            frameStaticOutputs.Clear();
            frameActiveTargets.Clear();
            frameSolveTargets.Clear();
            foreach (var h in handles.Values)
                h.RuntimeDisplayNeeded = false;
            BodySolves = 0;
            GpuBodySolves = 0;
            var watch = Stopwatch.StartNew();
            var targets = frameTargets;
            targets.Clear();
            var sources = frameSources;
            foreach (var list in sources.Values)
                list.Clear();
            var needed = frameNeeded;
            needed.Clear();
            foreach (var t in State.Targets)
            {
                try
                {
                    var h = RuntimeTarget(t);
                    if (h == null)
                        continue;
                    if (t.SourceOnly)
                    {
                        if (h.PickNeeded)
                            needed.Add(h);
                        continue;
                    }

                    targets[t.Id] = h;
                    bool live = Enabled && t.Enabled && OwnerEnabled(t.Mesh.Owner) && State.Bindings.Any(b => b.TargetId == t.Id && Active(b) && b.Parameters.Strength != 0);
                    if (live)
                        frameActiveTargets.Add(t.Id);
                    if (h.PickNeeded || live && !t.Static)
                        needed.Add(h);
                }
                catch (Exception e)
                {
                    LastError = t.Name + ": " + e.Message;
                }
            }

            foreach (var b in State.Bindings)
            {
                if (!Active(b) || !frameActiveTargets.Contains(b.TargetId))
                {
                    BindingState inactive;
                    if (Bindings.TryGetValue(b.Id, out inactive))
                        inactive.Result = null;
                    continue;
                }

                BindingState bs;
                if (!Bindings.TryGetValue(b.Id, out bs))
                {
                    bs = new BindingState();
                    Bindings[b.Id] = bs;
                }

                try
                {
                    List<MeshHandle> list;
                    if (!sources.TryGetValue(b.Id, out list))
                        sources[b.Id] = list = new List<MeshHandle>();
                    var primary = Catalog.Resolve(b.Source);
                    if (primary == null && b.SourceGroup)
                        throw new InvalidOperationException("来源组成员未解析，绑定已暂停并保留数据");
                    if (primary != null)
                    {
                        var h = RuntimeSource(primary);
                        if (h == null)
                            throw new InvalidOperationException("来源拓扑正在重建，绑定等待完整来源组");
                        list.Add(h);
                        if (!State.Targets.Find(t => t.Id == b.TargetId).Static)
                            needed.Add(h);
                    }

                    foreach (var variant in b.Variants)
                    {
                        var entry = Catalog.Resolve(variant.Mesh);
                        if (entry == null)
                        {
                            if (b.SourceGroup)
                                throw new InvalidOperationException("来源组成员未解析，绑定已暂停并保留数据");
                            continue;
                        }

                        var vh = RuntimeSource(entry);
                        if (vh == null)
                            throw new InvalidOperationException("来源拓扑正在重建，绑定等待完整来源组");
                        list.Add(vh);
                        if (!State.Targets.Find(t => t.Id == b.TargetId).Static)
                            needed.Add(vh);
                    }

                    if (list.Count == 0)
                        throw new InvalidOperationException("所有来源网格均未解析");
                    sources[b.Id] = list;
                    bs.Error = null;
                }
                catch (Exception e)
                {
                    sources.Remove(b.Id);
                    bs.Error = e.Message;
                }
            }

            foreach (var t in State.Targets)
            {
                MeshHandle h;
                if (!targets.TryGetValue(t.Id, out h))
                    continue;
                if (!t.Static || !frameActiveTargets.Contains(t.Id))
                    Static.Refresh(t.Id);
                if (frameActiveTargets.Contains(t.Id) && (!t.Static || Static.Needs(t, h, sources)))
                {
                    frameSolveTargets.Add(t.Id);
                    needed.Add(h);
                    foreach (var b in State.Bindings)
                    {
                        List<MeshHandle> list;
                        if (b.TargetId == t.Id)
                        {
                            BindingState bs;
                            if (Bindings.TryGetValue(b.Id, out bs))
                                bs.Result = null;
                            if (sources.TryGetValue(b.Id, out list))
                                foreach (var source in list)
                                    needed.Add(source);
                        }
                    }
                }
            }

            Follow.Prepare(targets, needed, frameActiveTargets, frameSolveTargets);
            // New handles/providers may only become available during this frame's rebuild.
            if (useGpu && needed.Any(h => MeshInterop.RequiresCpu(h.Renderer)))
            {
                useGpu = false;
                BackendStatus = "物理代理采用精确 CPU 姿态适配；GPU 偏好保留";
            }
            StageMilliseconds[0] = watch.Elapsed.TotalMilliseconds;
            double phaseStart = watch.Elapsed.TotalMilliseconds;
            // All samplers read owned baselines before any output is written, including cyclic bindings.
            foreach (var h in needed)
                try
                {
                    h.Workers = Workers;
                    h.Capture(!useGpu || State.Targets.Any(t => t.Static && frameSolveTargets.Contains(t.Id) && targets.ContainsKey(t.Id) && targets[t.Id] == h));
                }
                catch (Exception e)
                {
                    h.Error = e.Message;
                    LastError = e.Message;
                    h.ResetLive();
                }

            StageMilliseconds[1] = watch.Elapsed.TotalMilliseconds - phaseStart;
            foreach (var t in State.Targets)
            {
                MeshHandle h;
                if (!targets.TryGetValue(t.Id, out h) || h.Error != null)
                    continue;
                V3[] sum;
                if (!sums.TryGetValue(t.Id, out sum) || sum.Length != h.Rest.Positions.Length)
                {
                    sum = new V3[h.Rest.Positions.Length];
                    sums[t.Id] = sum;
                }

                if (!frameActiveTargets.Contains(t.Id))
                {
                    Array.Clear(sum, 0, sum.Length);
                    if (Follow.Receives(h))
                        continue;
                    h.ResetLive();
                    if (h.PickNeeded)
                        h.Apply(sum);
                    continue;
                }

                if (t.Static && !frameSolveTargets.Contains(t.Id))
                {
                    var cached = Static.Get(t.Id);
                    if (Follow.Receives(h))
                        for (int i = 0; i < sum.Length; i++)
                            Follow.BodyDelta(h)[i] = h.PoseDelta(i, cached.Delta[i]);
                    else
                        h.ApplyFixed(cached.Delta);
                    continue;
                }

                Array.Clear(sum, 0, sum.Length);
                bool targetGpu = useGpu;
                GpuAccumulator accumulation = null;
                if (targetGpu)
                {
                    try
                    {
                        if (!gpuSums.TryGetValue(t.Id, out accumulation) || accumulation.Count != sum.Length)
                        {
                            if (accumulation != null)
                                accumulation.Dispose();
                            gpuSums[t.Id] = accumulation = new GpuAccumulator(GpuShader, sum.Length);
                        }

                        accumulation.Clear();
                    }
                    catch (Exception e)
                    {
                        throw new GpuFailure(e);
                    }
                }

                if (Enabled && t.Enabled && OwnerEnabled(t.Mesh.Owner))
                    foreach (var b in State.Bindings.Where(x => x.TargetId == t.Id && Active(x)).OrderBy(x => x.Id, StringComparer.Ordinal))
                    {
                        List<MeshHandle> sourceHandles;
                        if (!sources.TryGetValue(b.Id, out sourceHandles))
                            continue;
                        var bs = Bindings[b.Id];
                        try
                        {
                            double preparationStart = watch.Elapsed.TotalMilliseconds;
                            var gf = b.ProtectionId == null ? null : EnsureField(b.ProtectionId, h, 0);
                            if (gf != null && gf.Paused)
                            {
                                bs.Error = gf.Reason;
                                continue;
                            }

                            var visible = sourceHandles.Where(sh => sh.Error == null && (b.IgnoreVisibility || sh.Visible)).ToArray();
                            if (visible.Length == 0)
                                continue;
                            string topology = string.Join("|", visible.Select(sh => sh.Renderer.GetInstanceID() + ":" + sh.Signature).ToArray());
                            if (bs.Topology != topology)
                            {
                                if (bs.Gpu != null)
                                {
                                    bs.Gpu.Dispose();
                                    bs.Gpu = null;
                                    bs.GpuDestination = null;
                                }

                                int count = visible.Sum(sh => sh.Input.Positions.Length), offset = 0;
                                var triangles = new List<int>();
                                foreach (var sh in visible)
                                {
                                    foreach (int index in sh.Input.Triangles)
                                        triangles.Add(index + offset);
                                    offset += sh.Input.Positions.Length;
                                }

                                bs.Source = new Surface(new V3[count], triangles.ToArray());
                                bs.Pressure = new float[count];
                                bs.Topology = topology;
                            }

                            int start = 0;
                            foreach (var sh in visible)
                            {
                                string pressureId = Catalog.Resolve(b.Source) != null && Catalog.Resolve(b.Source).Renderer == sh.Renderer ? b.PressureId : b.Variants.First(v => Catalog.Resolve(v.Mesh) != null && Catalog.Resolve(v.Mesh).Renderer == sh.Renderer).PressureId;
                                var pf = pressureId == null ? null : EnsureField(pressureId, sh, 1);
                                if (pf != null && pf.Paused)
                                    throw new InvalidOperationException(pf.Reason);
                                var transform = h.Renderer.transform.worldToLocalMatrix * sh.Renderer.transform.localToWorldMatrix;
                                for (int i = 0; i < sh.Input.Positions.Length; i++)
                                {
                                    bs.Source.Positions[start + i] = MeshData.V(transform.MultiplyPoint3x4(MeshData.V(sh.Input.Positions[i])));
                                    bs.Pressure[start + i] = pf == null ? 0 : pf.Values[i];
                                }

                                start += sh.Input.Positions.Length;
                            }

                            bs.Solver.MaxWorkers = Workers;
                            StageMilliseconds[2] += watch.Elapsed.TotalMilliseconds - preparationStart;
                            double solveStart = watch.Elapsed.TotalMilliseconds;
                            if (targetGpu)
                            {
                                try
                                {
                                    var destination = h.Gpu(GpuShader).Target;
                                    if (bs.Gpu == null || bs.GpuDestination != destination)
                                    {
                                        if (bs.Gpu != null)
                                            bs.Gpu.Dispose();
                                        bs.Gpu = new GpuBinding(GpuShader, destination, bs.Source);
                                        bs.GpuDestination = destination;
                                    }

                                    bs.Result = bs.Gpu.Evaluate(bs.Source, b.Parameters, bs.Pressure, gf != null ? gf.Values : null, b.Id == InspectBinding);
                                    if (bs.Gpu.UsedCpuFallback)
                                        accumulation.Add(bs.Result.Delta);
                                    else
                                    {
                                        GpuBodySolves++;
                                        accumulation.Add(bs.Gpu.ResultBuffer);
                                        if (bs.Result != null)
                                            SolveReadbacks++;
                                    }
                                }
                                catch (Exception error)
                                {
                                    throw new GpuFailure(error);
                                }
                            }
                            else
                                bs.Result = bs.Solver.Evaluate(h.Input, h.Bvh, bs.Source, b.Parameters, bs.Pressure, gf != null ? gf.Values : null);
                            if (!targetGpu)
                                for (int i = 0; i < sum.Length; i++)
                                    sum[i] += bs.Result.Delta[i];
                            BodySolves++;
                            bs.Error = null;
                            StageMilliseconds[3] += watch.Elapsed.TotalMilliseconds - solveStart;
                        }
                        catch (GpuFailure)
                        {
                            throw;
                        }
                        catch (Exception e)
                        {
                            bs.Error = e.Message;
                            LastError = e.Message;
                        }
                    }

                double outputStart = watch.Elapsed.TotalMilliseconds;
                if (targetGpu)
                {
                    try
                    {
                        accumulation.Finish(h.EditWeld, t.Limit, t.CorrectiveSmoothing > 0 ? h.Correction() : null, t.CorrectiveSmoothing);
                    }
                    catch (Exception e)
                    {
                        throw new GpuFailure(e);
                    }
                }

                if (!targetGpu)
                {
                    h.EditWeld.Average(sum);
                    if (t.CorrectiveSmoothing > 0)
                        h.Correction().Apply(sum, t.CorrectiveSmoothing);
                    for (int i = 0; i < sum.Length; i++)
                        sum[i] = Numbers.Limit(sum[i], t.Limit);
                    if (t.Static)
                        Static.Commit(t, h, sum, sources);
                }

                try
                {
                    if (targetGpu)
                    {
                        try
                        {
                            h.SubmitGpu(accumulation, GpuShader);
                            frameOutputs.Add(h);
                            if (t.Static)
                                frameStaticOutputs.Add(h, t);
                        }
                        catch (Exception error)
                        {
                            throw new GpuFailure(error);
                        }
                    }
                    else if (Follow.Receives(h))
                        Array.Copy(sum, Follow.BodyDelta(h), sum.Length);
                    else if (t.Static)
                        h.ApplyFixed(Static.Get(t.Id).Delta);
                    else
                        h.Apply(sum);
                }
                catch (GpuFailure)
                {
                    throw;
                }
                catch (Exception e)
                {
                    h.Error = e.Message;
                    LastError = e.Message;
                    h.ResetLive();
                }

                StageMilliseconds[4] += watch.Elapsed.TotalMilliseconds - outputStart;
            }

            // All targets submit before the first wait; results still reach native meshes in this frame.
            double readStart = watch.Elapsed.TotalMilliseconds;
            foreach (var h in frameOutputs)
            {
                try
                {
                    TargetRecord target;
                    bool frozen = frameStaticOutputs.TryGetValue(h, out target);
                    if (frozen)
                    {
                        var delta = sums[target.Id];
                        bool following = Follow.Receives(h);
                        if (following)
                            h.ReadGpuDelta(delta);
                        else
                            h.CompleteGpu(delta);
                        // Read the precise finalized delta with the vertex output once;
                        // deriving it from displayed positions would lose tiny increments.
                        Static.Commit(target, h, delta, sources);
                        if (following)
                            Array.Copy(delta, Follow.BodyDelta(h), delta.Length);
                        else
                            h.CacheFixedOutput(Static.Get(target.Id).Delta);
                    }
                    else if (Follow.Receives(h))
                        h.ReadGpuDelta(Follow.BodyDelta(h));
                    else
                        h.CompleteGpu();
                    OutputReadbacks++;
                }
                catch (Exception e)
                {
                    throw new GpuFailure(e);
                }
            }

            StageMilliseconds[4] += watch.Elapsed.TotalMilliseconds - readStart;
            Follow.Apply();
            if (Follow.Error != null)
                LastError = Follow.Error;
            foreach (var pair in handles.Where(p => p.Value.Renderer == null).ToArray())
            {
                pair.Value.Dispose();
                handles.Remove(pair.Key);
            }

            watch.Stop();
            LastMilliseconds = watch.Elapsed.TotalMilliseconds;
            AverageMilliseconds = Frames++ == 0 ? LastMilliseconds : AverageMilliseconds * .95 + LastMilliseconds * .05;
            PeakMilliseconds = Math.Max(PeakMilliseconds, LastMilliseconds);
            Timing.Add(LastMilliseconds);
            if (Frames % 60 == 0)
                PeakManagedBytes = Math.Max(PeakManagedBytes, GC.GetTotalMemory(false));
        }

        public void Invalidate()
        {
            Static.Clear();
            Generation++;
            CancelRebuild();
            foreach (var binding in Bindings.Values)
                if (binding.Gpu != null)
                    binding.Gpu.Dispose();
            Bindings.Clear();
        }

        public void Reconcile(DocumentState before, DocumentState after, DocumentPatch patch)
        {
            var targets = new HashSet<string>(patch.TargetIds.Where(id => !SameRecipe(before.Targets.Find(t => t.Id == id), after.Targets.Find(t => t.Id == id))));
            if (targets.Contains(rebuildTarget))
                CancelRebuild();
            var meshes = before.Targets.Concat(after.Targets).Where(t => targets.Contains(t.Id)).Select(t => t.Mesh.Key).Distinct().ToArray();
            var affected = new HashSet<string>(patch.BindingIds);
            foreach (var b in before.Bindings.Concat(after.Bindings))
                if (targets.Contains(b.TargetId) || meshes.Contains(b.Source.Key) || b.Variants.Any(v => meshes.Contains(v.Mesh.Key)))
                    affected.Add(b.Id);
            foreach (string id in affected)
            {
                foreach (var record in before.Bindings.Concat(after.Bindings).Where(record => record.Id == id))
                    Static.Refresh(record.TargetId);
                BindingState b;
                if (Bindings.TryGetValue(id, out b))
                {
                    if (b.Gpu != null)
                        b.Gpu.Dispose();
                    Bindings.Remove(id);
                }

                frameSources.Remove(id);
            }

            foreach (string id in targets)
            {
                Static.Refresh(id);
                GpuAccumulator sum;
                if (gpuSums.TryGetValue(id, out sum))
                    sum.Dispose();
                gpuSums.Remove(id);
                sums.Remove(id);
                replayed.Remove(id);
                rebuildFailures.Remove(id);
                frameTargets.Remove(id);
            }

            foreach (string key in meshes)
            {
                var entry = Catalog.Resolve(key);
                if (entry == null || entry.Renderer == null)
                    continue;
                int id = entry.Renderer.GetInstanceID();
                MeshHandle h;
                if (handles.TryGetValue(id, out h))
                {
                    if (!h.Replaced && after.Targets.Any(t => t.Mesh.Key == key))
                        continue;
                    h.Dispose();
                    handles.Remove(id);
                }
            }
        // A local edit does not change the scene generation or unrelated resource ownership.
        }

        static bool SameRecipe(TargetRecord a, TargetRecord b)
        {
            if (a == null || b == null || a.Mesh.Key != b.Mesh.Key || a.Mesh.Signature != b.Mesh.Signature || a.Operations.Count != b.Operations.Count)
                return false;
            for (int i = 0; i < a.Operations.Count; i++)
            {
                var x = a.Operations[i];
                var y = b.Operations[i];
                if (x.Id != y.Id || x.Kind != y.Kind || x.Name != y.Name || x.Algorithm != y.Algorithm || x.Cuts != y.Cuts || x.InputSignature != y.InputSignature || x.OutputSignature != y.OutputSignature || x.Paused != y.Paused || x.Scope != y.Scope || x.Coordinate != y.Coordinate)
                    return false;
            }

            return true;
        }

        public void Release()
        {
            CancelRebuild();
            Static.Clear();
            Follow.Clear();
            foreach (var sum in gpuSums.Values)
                sum.Dispose();
            gpuSums.Clear();
            frameSources.Clear();
            frameTargets.Clear();
            frameNeeded.Clear();
            frameOutputs.Clear();
            foreach (var h in handles.Values)
                h.Dispose();
            handles.Clear();
            replayed.Clear();
            foreach (var binding in Bindings.Values)
                if (binding.Gpu != null)
                    binding.Gpu.Dispose();
            Bindings.Clear();
            sums.Clear();
            Generation++;
        }

        public void ResetMetrics()
        {
            Frames = 0;
            Timing.Clear();
            PeakManagedBytes = 0;
            gcStart = GC.CollectionCount(0);
            LastMilliseconds = AverageMilliseconds = PeakMilliseconds = 0;
        }

        public void Dispose()
        {
            Release();
        }
    }
}
