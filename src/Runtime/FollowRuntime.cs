using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Backends;
using FleshSqueeze.Geometry;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    // Every driver is frozen before any receiver is written. Source output is never pressure input.
    public sealed class FollowRuntime
    {
        readonly Engine engine;
        readonly Dictionary<MeshHandle, Receiver> receivers = new Dictionary<MeshHandle, Receiver>();
        readonly Dictionary<MeshHandle, Body> bodies = new Dictionary<MeshHandle, Body>();
        readonly HashSet<MeshHandle> current = new HashSet<MeshHandle>();
        readonly HashSet<MeshHandle> frozen = new HashSet<MeshHandle>();
        readonly HashSet<MeshHandle> normalBodies = new HashSet<MeshHandle>();
        readonly FleshSqueeze.Core.WorkOptions parallel = new FleshSqueeze.Core.WorkOptions();
        FollowMaterials materials;
        DocumentState materialState;
        int materialGeneration = -1, materialCatalog = -1, materialMembers;
        string MaterialKey(BindingRecord b, int part)
        {
            var mesh = b.SourceAt(part);
            if (b.Scope == "coordinate" && b.Coordinate != engine.Catalog.Coordinate(b.Owner)) return "inactive:" + b.Coordinate + ":" + mesh.Key;
            var entry = engine.Catalog.Resolve(mesh);
            return entry != null ? "renderer:" + entry.Renderer.GetInstanceID() : "missing:" + mesh.Key;
        }
        void EnsureMaterials()
        {
            int count = 0; foreach (var b in engine.State.Bindings) count += b.Variants.Count + 1;
            if (materialState == engine.State && materialGeneration == engine.Generation && materialCatalog == engine.Catalog.Revision && materialMembers == count) return;
            materials = new FollowMaterials(engine.State, MaterialKey); materials.Unify(); materialState = engine.State;
            materialGeneration = engine.Generation; materialCatalog = engine.Catalog.Revision; materialMembers = count;
        }
        public List<FollowMaterialMember> MaterialScope(BindingRecord binding, int part) { EnsureMaterials(); return materials.Scope(binding, part); }
        public FollowSettings Material(BindingRecord binding, int part) { EnsureMaterials(); return materials.Material(binding, part); }
        void Rows(int count, Action<int> row)
        {
            int parts = count >= 4096 ? Math.Max(1, Math.Min(8, engine.Workers)) : 1;
            if (parts == 1)
            {
                for (int i = 0; i < count; i++)
                    row(i);
                return;
            }

            parallel.MaxDegreeOfParallelism = parts;
            FleshSqueeze.Core.Work.For(0, parts, parallel, part =>
            {
                for (int i = count * part / parts; i < count * (part + 1) / parts; i++)
                    row(i);
            });
        }

        public double Milliseconds;
        public int QueryReadbacks;
        public int Solves { get; private set; }

        // Body snapshots, base/world preparation, graph/fields, contacts, deformation, native output.
        public readonly double[] StageMilliseconds = new double[10];
        public string Error;
        public int Count
        {
            get
            {
                return current.Count;
            }
        }

        public IEnumerable<FollowMetrics> Metrics
        {
            get
            {
                return current.Select(h => receivers[h]).Where(r => r.HasSolver).Select(r => r.Metrics);
            }
        }

        public FollowRuntime(Engine engine)
        {
            this.engine = engine;
        }

        public string Diagnostic(string bindingId, Renderer member = null)
        {
            var text = new System.Text.StringBuilder();
            foreach (var h in current)
            {
                if (member != null && h.Renderer != member)
                    continue;
                var receiver = receivers[h];
                if (!receiver.HasSolver || !receiver.Drivers.Any(d => d.Binding.Id == bindingId))
                    continue;
                var m = receiver.Metrics;
                if (receiver.UseShell)
                {
                    var q = receiver.Shell.Quality;
                    text.AppendLine(h.Renderer.name + " · Global Shell · " + receiver.Shell.Input.Length + " 逻辑顶点");
                    text.AppendLine("翻面 " + q.FlippedTriangles + " · 路径面积比 " + q.MinimumSignedAreaRatio.ToString("F4") + " · 面积最小 " + q.MinimumArea.ToString("G3") + " · 长宽比 " + q.MaximumAspect.ToString("F2"));
                    text.AppendLine("应变 " + q.MinimumSingular.ToString("F3") + "～" + q.MaximumSingular.ToString("F3") + " · 剪切 " + q.MaximumShear.ToString("F3") + " · 曲率均值/最大 ° " + (q.MeanBendingError * 180 / Math.PI).ToString("F2") + "/" + (q.MaximumBendingError * 180 / Math.PI).ToString("F2"));
                    text.AppendLine("贴合 mean/p95/max ×100 " + (q.AttachmentMean * 100).ToString("F3") + "/" + (q.AttachmentP95 * 100).ToString("F3") + "/" + (q.AttachmentMax * 100).ToString("F3") + " · 刚性误差 ×100 " + (q.RigidError * 100).ToString("F3"));
                    text.AppendLine("局部/全局/安全/质量统计 ms " + q.LocalMilliseconds.ToString("F2") + "/" + q.GlobalMilliseconds.ToString("F2") + "/" + q.SafetyMilliseconds.ToString("F2") + "/" + q.QualityMilliseconds.ToString("F2") + " · 总计 " + q.TotalMilliseconds.ToString("F2") + " · p95/p99 " + receiver.Shell.Timing.Percentile(.95).ToString("F2") + "/" + receiver.Shell.Timing.Percentile(.99).ToString("F2"));
                    text.AppendLine("目标/矩阵/汇总/写回 ms " + q.AttachmentMilliseconds.ToString("F2") + "/" + q.SystemMilliseconds.ToString("F2") + "/" + q.AssemblyMilliseconds.ToString("F2") + "/" + q.WritebackMilliseconds.ToString("F2") + (q.Cached ? " · 结果缓存复用" : ""));
                    text.AppendLine("线性残差 " + q.LinearResidual.ToString("G3") + " · 数值矩阵更新 " + q.SystemUpdates + " · 限步/拒绝 " + q.RejectedSteps);
                    if (q.BadFace >= 0) text.AppendLine("非法输入面 " + q.BadFace + "，当前跟随暂停");
                    if (receiver.Shell.Warning != null) text.AppendLine(receiver.Shell.Warning);
                    if (receiver.MixedAlgorithms) text.AppendLine("同网格绑定混选算法：统一采用 Global Shell；A/B 请将该网格所有绑定切换一致");
                }
                else text.AppendLine(h.Renderer.name + " · Legacy · " + m.Nodes + " 控制点 / " + m.DetailContacts + " 顶点贴合约束");
                text.AppendLine("贴合误差 ×100 " + (m.ContactError * 100).ToString("F3") + " · 边长变化 " + m.MaxStretch.ToString("P1") + " · 刚性区域 " + m.RigidGroups + (receiver.UseShell ? " / 含固定点 " : " / 锁定 ") + m.PinnedRigidGroups);
                text.AppendLine("厚度误差 ×100 " + (m.ThicknessError * 100).ToString("F3") + " · 闭合体积误差 " + m.VolumeError.ToString("P1"));
                var contacts = receiver.Contacts.Values.ToArray();
                text.AppendLine("稳定保留 " + contacts.Sum(c => c.RetainedContacts) + " · 跨壳层拒绝 " + contacts.Sum(c => c.RejectedContacts) + " · 约束轮数 " + m.ConstraintIterations);
                if (receiver.Drivers.Select(d => d.Binding.Id).Distinct().Count() > 1)
                    text.AppendLine("该网格由多个绑定共同驱动，以上为最终合成残差");
            }
            return text.Length == 0 ? "当前来源没有跟随输出；请检查开关、可见性和跟随权重" : text.ToString().TrimEnd();
        }

        public int[] RigidVertices(MeshHandle source, bool pinnedOnly)
        {
            Receiver receiver;
            if (source == null || !current.Contains(source) || !receivers.TryGetValue(source, out receiver) || !receiver.HasSolver)
                throw new InvalidOperationException("当前来源尚无有效跟随输出，请先启用跟随并刷新一次");
            return receiver.UseShell ? receiver.Shell.RigidVertices(pinnedOnly) : receiver.Graph.RigidVertices(pinnedOnly);
        }

        sealed class Driver
        {
            public BindingRecord Binding;
            public FollowSettings Settings;
            public TargetRecord Target;
            public MeshHandle Body;
            public bool Live;
            public string Key;
            public FollowAttachment Attachment;
            public float[] Follow, Rigidity, Fixed;
        }

        sealed class Body : IFollowQuery, IDisposable
        {
            public FollowRuntime Owner;
            public MeshHandle Handle;
            public readonly FollowSurface Frame = new FollowSurface();
            readonly Dictionary<int, GpuFollowQuery> queries = new Dictionary<int, GpuFollowQuery>();
            GpuTarget destination;
            public Matrix4x4 QueryMatrix;
            public Surface Input;
            public Bvh Bvh;
            public V3[] Final;
            public string Signature;
            public int InputVersion = -1;
            public Matrix4x4 Matrix;
            public bool NormalsReady;
            public void Nearest(V3[] points, float range, SurfaceHit[] hits)
            {
                try
                {
                    var target = Handle.Gpu(Owner.engine.GpuShader).Target;
                    if (destination != target)
                    {
                        Dispose();
                        destination = target;
                    }

                    GpuFollowQuery query;
                    if (!queries.TryGetValue(points.Length, out query) || query.Target != target)
                    {
                        if (query != null)
                            query.Dispose();
                        queries[points.Length] = query = new GpuFollowQuery(Owner.engine.GpuShader, target, points.Length);
                    }

                    query.Nearest(points, QueryMatrix, range, hits);
                    Owner.QueryReadbacks++;
                }
                catch (Exception e)
                {
                    Owner.engine.GpuEnabled = false;
                    Owner.engine.LastError = "来源查询已回退 CPU：" + e.Message;
                    Owner.engine.BackendStatus = Owner.engine.LastError;
                    Dispose();
                    Owner.Freeze(Handle, true);
                    for (int i = 0; i < points.Length; i++)
                        hits[i] = Bvh.Nearest(points[i], range);
                }
            }

            public void Dispose()
            {
                foreach (var query in queries.Values)
                    query.Dispose();
                queries.Clear();
            }
        }

        sealed class Receiver
        {
            public Surface ReferenceWorld;
            public readonly List<Driver> Drivers = new List<Driver>();
            public readonly Dictionary<string, Driver> Known = new Dictionary<string, Driver>();
            public readonly Dictionary<ContactKey, FollowAttachment> Contacts = new Dictionary<ContactKey, FollowAttachment>();
            public readonly List<float[]> Groups = new List<float[]>();
            public readonly List<FollowBake> Bakes = new List<FollowBake>();
            public V3[] BodyDelta, World, Total, Addition;
            public FollowGraph Graph;
            public GlobalShell Shell;
            public bool UseShell, MixedAlgorithms;
            public bool HasSolver => UseShell ? Shell != null : Graph != null;
            public FollowMetrics Metrics => UseShell ? Shell.Metrics : Graph.Metrics;
            public int[] Logical => UseShell ? Shell.Logical : Graph.Logical;
            public V3[] Input => UseShell ? Shell.Input : Graph.Input;
            public V3[] Output => UseShell ? Shell.Output : Graph.Output;
            public V3[] LastLegalDelta;
            public string LastLegalSignature;
            public int LastLegalBasis;
            public WeldMap Weld;
            public string Signature;
            public int NodeBudget;
            public float ThicknessRange;
            public V3[] StaticDelta;
            public ulong StaticStamp, PendingStamp;
            public bool RefreshStatic;
            public bool FrozenOnly;
        }

        struct ContactKey : IEquatable<ContactKey>
        {
            public MeshHandle Body;
            public bool Stable;
            public float Range;
            public bool Equals(ContactKey other) => Body == other.Body && Stable == other.Stable && Range == other.Range;
            public override bool Equals(object other) => other is ContactKey && Equals((ContactKey)other);
            public override int GetHashCode() => Body.GetHashCode() ^ Range.GetHashCode() ^ (Stable ? 7919 : 0);
        }

        public void ResetContacts(string bindingId)
        {
            foreach (var receiver in receivers.Values)
                if (receiver.Drivers.Any(d => d.Binding.Id == bindingId))
                {
                    foreach (var attachment in receiver.Contacts.Values)
                        attachment.ResetCorrespondence();
                    receiver.StaticDelta = null;
                    foreach (var driver in receiver.Drivers)
                        engine.Static.Refresh(driver.Target.Id);
                }
        }

        public bool Receives(MeshHandle h)
        {
            return current.Contains(h);
        }

        public V3[] BodyDelta(MeshHandle h)
        {
            return receivers[h].BodyDelta;
        }

        public void Prepare(Dictionary<string, MeshHandle> targets, HashSet<MeshHandle> needed, HashSet<string> active, HashSet<string> solving)
        {
            EnsureMaterials();
            Error = null;
            Milliseconds = 0;
            QueryReadbacks = 0;
            Solves = 0;
            Array.Clear(StageMilliseconds, 0, StageMilliseconds.Length);
            current.Clear();
            foreach (var receiver in receivers.Values)
            {
                receiver.Drivers.Clear();
                receiver.Bakes.Clear();
            }

            foreach (var b in engine.State.Bindings)
            {
                if (b.Scope == "coordinate" && b.Coordinate != engine.Catalog.Coordinate(b.Owner))
                    continue;
                MeshHandle body;
                if (!targets.TryGetValue(b.TargetId, out body))
                    continue;
                var t = engine.State.Targets.Find(v => v.Id == b.TargetId);
                if (!engine.GroupReady(b))
                    continue;
                for (int part = 0; part <= b.Variants.Count; part++)
                {
                    var settings = b.FollowAt(part);
                    bool live = engine.Active(b) && active.Contains(t.Id) && settings.Enabled && settings.Strength > 0;
                    if (!live)
                        continue;
                    try
                    {
                        var entry = engine.Catalog.Resolve(b.SourceAt(part));
                        if (entry == null)
                            continue;
                        var h = engine.RuntimeSource(entry);
                        if (h == null)
                            continue;
                        h.Target = true;
                        if (!b.IgnoreVisibility && !h.Visible)
                            continue;
                        var receiver = Receive(h);
                        string key = b.Id + ":" + part;
                        Driver driver;
                        if (!receiver.Known.TryGetValue(key, out driver))
                            receiver.Known[key] = driver = new Driver();
                        driver.Binding = b;
                        if (driver.Settings == null) driver.Settings = settings.Copy();
                        FollowMaterials.Copy(materials.Material(key), driver.Settings);
                        FollowMaterials.Contact(settings, driver.Settings);
                        driver.Target = t;
                        driver.Body = body;
                        driver.Live = live;
                        driver.Key = key;
                        receiver.Drivers.Add(driver);
                    }
                    catch (Exception e)
                    {
                        Error = "来源跟随：" + e.Message;
                    }
                }
            }

            foreach (var bake in engine.State.SourceBakes)
            {
                var target = engine.State.Targets.Find(t => t.Id == bake.TargetId);
                if (target == null || BakeWeight(target, bake) == 0)
                    continue;
                try
                {
                    var entry = engine.Catalog.Resolve(bake.Mesh);
                    if (entry == null)
                    {
                        Error = "来源烘焙网格未解析；记录已保留";
                        continue;
                    }

                    var h = engine.RuntimeSource(entry);
                    if (h == null)
                        continue;
                    h.Target = true;
                    Receive(h).Bakes.Add(bake);
                }
                catch (Exception e)
                {
                    Error = "来源烘焙：" + e.Message;
                }
            }

            foreach (var h in current)
            {
                var r = receivers[h];
                bool frozenOnly = r.Drivers.Count > 0 && r.Drivers.All(d => d.Target.Static) && r.Bakes.Count == 0 && !targets.ContainsValue(h);
                if (!frozenOnly || !r.FrozenOnly)
                    Array.Clear(r.BodyDelta, 0, r.BodyDelta.Length);
                r.FrozenOnly = frozenOnly;
                UpdateStaticStamp(h, r);
                if (!frozenOnly || r.RefreshStatic || r.Drivers.Any(d => solving.Contains(d.Target.Id)))
                {
                    needed.Add(h);
                    foreach (var d in r.Drivers)
                    {
                        needed.Add(d.Body);
                        d.Body.RuntimeDisplayNeeded = true;
                    }
                }
                else if (h.PickNeeded)
                    needed.Add(h);
            }

            foreach (var h in receivers.Keys.Where(h => !current.Contains(h)).ToArray())
            {
                if (h.Renderer != null && h.Basis != null && !h.Replaced && !targets.ContainsValue(h))
                    h.ResetLive();
                receivers.Remove(h);
            }

            foreach (var h in bodies.Keys.Where(h => h.Renderer == null || !targets.ContainsValue(h)).ToArray())
            {
                bodies[h].Dispose();
                bodies.Remove(h);
            }
        }

        Receiver Receive(MeshHandle h)
        {
            Receiver receiver;
            if (!receivers.TryGetValue(h, out receiver))
                receivers[h] = receiver = new Receiver();
            if (receiver.BodyDelta == null || receiver.BodyDelta.Length != h.Rest.Positions.Length)
            {
                int n = h.Rest.Positions.Length;
                receiver.BodyDelta = new V3[n];
                receiver.World = new V3[n];
                receiver.Total = new V3[n];
                receiver.Addition = new V3[n];
            }

            current.Add(h);
            return receiver;
        }

        float BakeWeight(TargetRecord t, FollowBake bake)
        {
            var op = engine.ActiveOperations(t).FirstOrDefault(v => v.Id == bake.BodyOperationId);
            return op == null ? 0 : op.Kind == "blendshape" ? op.Weight / 100 : 1;
        }

        Body Freeze(MeshHandle h, bool cpu = false)
        {
            Body body;
            if (!bodies.TryGetValue(h, out body))
                bodies[h] = body = new Body
                {
                    Owner = this,
                    Handle = h
                };
            var matrix = h.Renderer.transform.localToWorldMatrix;
            body.Frame.SeamGroups = h.EditWeld.Groups;
            if (!cpu && engine.GpuEnabled && engine.GpuShader != null)
            {
                var view = body.Frame;
                var nm = matrix.inverse.transpose;
                view.Input = h.Input;
                view.Final = h.DisplayPositions;
                view.Delta = Receives(h) ? BodyDelta(h) : null;
                view.Local = true;
                view.Query = body;
                body.QueryMatrix = matrix;
                view.X = new V3(matrix.m00, matrix.m01, matrix.m02);
                view.Y = new V3(matrix.m10, matrix.m11, matrix.m12);
                view.Z = new V3(matrix.m20, matrix.m21, matrix.m22);
                view.Offset = new V3(matrix.m03, matrix.m13, matrix.m23);
                view.NX = new V3(nm.m00, nm.m01, nm.m02);
                view.NY = new V3(nm.m10, nm.m11, nm.m12);
                view.NZ = new V3(nm.m20, nm.m21, nm.m22);
                return body;
            }

            if (body.Signature != h.Signature)
            {
                body.Input = new Surface(new V3[h.Input.Positions.Length], h.Input.Triangles, new V3[h.Input.Positions.Length], h.Input.Neighbors);
                body.Final = new V3[h.Input.Positions.Length];
                body.Bvh = null;
                body.Signature = h.Signature;
                body.InputVersion = -1;
            }

            if (body.InputVersion != h.InputVersion || body.Matrix != matrix)
            {
                var input = h.Input.Positions;
                var output = body.Input.Positions;
                Rows(input.Length, i => output[i] = Point(ref matrix, input[i]));
                if (body.Bvh == null)
                    body.Bvh = new Bvh(body.Input);
                else
                    body.Bvh.Refit();
                body.InputVersion = h.InputVersion;
                body.Matrix = matrix;
                body.NormalsReady = false;
            }

            if (!body.NormalsReady && normalBodies.Contains(h))
            {
                var nm = matrix.inverse.transpose;
                var input = h.Input.Normals;
                var output = body.Input.Normals;
                Rows(input.Length, i =>
                {
                    var n = input[i];
                    output[i] = new V3(nm.m00 * n.X + nm.m01 * n.Y + nm.m02 * n.Z, nm.m10 * n.X + nm.m11 * n.Y + nm.m12 * n.Z, nm.m20 * n.X + nm.m21 * n.Y + nm.m22 * n.Z).Normalized;
                });
                body.NormalsReady = true;
            }

            var own = Receives(h) ? BodyDelta(h) : null;
            var finalInput = own == null ? h.DisplayPositions : h.Input.Positions;
            var final = body.Final;
            Rows(final.Length, i => final[i] = Point(ref matrix, own == null ? finalInput[i] : finalInput[i] + own[i]));
            body.Frame.Input = body.Input;
            body.Frame.Bvh = body.Bvh;
            body.Frame.Final = body.Final;
            body.Frame.Delta = null;
            body.Frame.Local = false;
            body.Frame.Query = null;
            return body;
        }

        void UpdateStaticStamp(MeshHandle h, Receiver r)
        {
            var hash = new IntentHash();
            hash.Add(h.Signature);
            hash.Add(h.BasisVersion);
            hash.Add(h.EditWeld);
            hash.Add(r.FrozenOnly);
            foreach (var d in r.Drivers)
            {
                hash.Add(d.Key);
                var s = d.Settings;
                hash.Add(s.Preserve);
                hash.Add(s.Thickness);
                hash.Add(s.ThicknessRange);
                hash.Add(s.Volume);
                hash.Add(s.MaxMove);
                hash.Add(s.Nodes);
                hash.Add(s.Iterations);
                hash.Add(s.Correction);
                hash.Add(s.StableContact);
                hash.Add(s.BalancedConstraints);
                hash.AddFollowSolver(s);
                foreach (string id in s.FieldIds())
                {
                    hash.Add(id);
                    var field = engine.State.Field(id);
                    if (field == null)
                        continue;
                    hash.Add(field.Values);
                    hash.Add(field.Revision);
                    hash.Add(field.Paused);
                }

                if (d.Target.Static)
                {
                    var cached = engine.Static.Get(d.Target.Id);
                    hash.Add(cached == null ? -1 : cached.Version);
                }
            }

            r.PendingStamp = hash.Value;
            r.RefreshStatic = r.Drivers.Any(d => d.Target.Static) && (r.StaticDelta == null || r.StaticDelta.Length != h.Rest.Positions.Length || r.StaticStamp != r.PendingStamp);
        }

        public void Apply()
        {
            if (current.Count == 0)
                return;
            var watch = Stopwatch.StartNew();
            // Freeze first, including meshes which are both receivers and body targets.
            frozen.Clear();
            normalBodies.Clear();
            foreach (var h in current)
            {
                var r = receivers[h];
                UpdateStaticStamp(h, r);
            }

            foreach (var h in current)
                foreach (var driver in receivers[h].Drivers)
                    if (driver.Settings.SetGap && (!driver.Target.Static || receivers[h].RefreshStatic))
                        normalBodies.Add(driver.Body);
            foreach (var h in current)
                foreach (var driver in receivers[h].Drivers)
                    if ((!driver.Target.Static || receivers[h].RefreshStatic) && frozen.Add(driver.Body))
                        Freeze(driver.Body);
            StageMilliseconds[0] = watch.Elapsed.TotalMilliseconds;
            foreach (var h in current)
            {
                var r = receivers[h];
                try
                {
                    if (r.FrozenOnly && !r.RefreshStatic && h.Error == null)
                    {
                        h.ApplyFixed(r.StaticDelta);
                        continue;
                    }

                    double phase = watch.Elapsed.TotalMilliseconds;
                    if (h.Error != null)
                        throw new InvalidOperationException(h.Error);
                    Array.Copy(r.BodyDelta, r.Total, r.Total.Length);
                    foreach (var bake in r.Bakes)
                    {
                        float weight = BakeWeight(engine.State.Targets.Find(t => t.Id == bake.TargetId), bake);
                        if (weight == 0)
                            continue;
                        if (bake.Signature != h.Signature || bake.Delta.Length != r.Total.Length)
                            throw new InvalidOperationException("来源烘焙与网格不匹配；保留记录并暂停跟随");
                        for (int i = 0; i < r.Total.Length; i++)
                            r.Total[i] += h.PoseDelta(i, bake.Delta[i]) * weight;
                    }

                    var matrix = h.Renderer.transform.localToWorldMatrix;
                    for (int i = 0; i < r.World.Length; i++)
                        r.World[i] = Point(ref matrix, h.Input.Positions[i] + r.Total[i]);
                    StageMilliseconds[1] += watch.Elapsed.TotalMilliseconds - phase;
                    var inverse = matrix.inverse;
                    Array.Clear(r.Addition, 0, r.Addition.Length);
                    if (r.Drivers.Any(d => d.Target.Static))
                    {
                        if (r.RefreshStatic)
                        {
                            Solve(h, r, true);
                            var candidate = new V3[r.Total.Length];
                            for (int i = 0; i < candidate.Length; i++)
                            {
                                int logical = r.Logical[i];
                                var delta = MeshData.V(inverse.MultiplyVector(MeshData.V(r.Output[logical] - r.Input[logical])));
                                var bind = h.BindDelta(i, delta);
                                if (!bind.IsFinite)
                                    throw new InvalidOperationException("Invalid static follow delta");
                                candidate[i] = bind;
                            }

                            r.StaticDelta = candidate;
                            r.StaticStamp = r.PendingStamp;
                        }

                        for (int i = 0; i < r.Total.Length; i++)
                        {
                            r.Addition[i] = h.PoseDelta(i, r.StaticDelta[i]);
                            r.World[i] = Point(ref matrix, h.Input.Positions[i] + r.Total[i] + r.Addition[i]);
                        }
                    }

                    bool liveFollow = r.Drivers.Any(d => !d.Target.Static);
                    if (liveFollow)
                        Solve(h, r, false);
                    phase = watch.Elapsed.TotalMilliseconds;
                    bool staticOutput = !liveFollow && r.Bakes.Count == 0 && r.Drivers.Count > 0 && r.BodyDelta.All(v => v.LengthSquared <= 1e-24f);
                    if (r.Drivers.Count > 0)
                    {
                        float targetLimit = 0;
                        foreach (var target in engine.State.Targets)
                        {
                            var entry = engine.Catalog.Resolve(target.Mesh);
                            if (entry != null && entry.Renderer == h.Renderer)
                                targetLimit = target.Limit;
                        }

                        float mixedLimit = 0;
                        if (liveFollow && r.Drivers.Any(d => d.Target.Static))
                            foreach (var driver in r.Drivers)
                                if (driver.Settings.MaxMove > 0)
                                    mixedLimit = mixedLimit > 0 ? Math.Min(mixedLimit, driver.Settings.MaxMove) : driver.Settings.MaxMove;
                        bool mixedConflict = false;
                        for (int i = 0; i < r.Total.Length; i++)
                        {
                            if (liveFollow)
                            {
                                int logical = r.Logical[i];
                                r.Addition[i] += MeshData.V(inverse.MultiplyVector(MeshData.V(r.Output[logical] - r.Input[logical])));
                            }

                            if (mixedLimit > 0 && matrix.MultiplyVector(MeshData.V(r.Addition[i])).magnitude > mixedLimit + Math.Max(1e-8f, mixedLimit * 1e-5f))
                                mixedConflict = true;
                        }

                        if (mixedConflict)
                        {
                            // Reject the live phase as a whole, retaining frozen geometry.
                            // Clamping individual vertices could shear rigid groups.
                            Error = "混合来源实时跟随已暂停：合成位移超过共享上限；保留静态结果";
                            for (int i = 0; i < r.Addition.Length; i++)
                                r.Addition[i] = h.PoseDelta(i, r.StaticDelta[i]);
                        }

                        bool capConflict = false;
                        for (int i = 0; i < r.Total.Length; i++)
                            if (targetLimit > 0 && (r.BodyDelta[i] + r.Addition[i]).Length > targetLimit + Math.Max(1e-8f, targetLimit * 1e-5f))
                                capConflict = true;
                        // Per-vertex clamping would shear rigid regions. If the source is itself a
                        // limited target, keep that target's result and pause the conflicting follow.
                        if (capConflict)
                        {
                            Error = "双重角色来源跟随已暂停：与该网格的目标总位移上限冲突；保留目标结果";
                            staticOutput = false;
                        }
                        else
                            for (int i = 0; i < r.Total.Length; i++)
                                r.Total[i] += r.Addition[i];
                    }

                    // Follow already produces the full CPU delta. Native output avoids an extra
                    // GPU submit/wait per source; skin inverses are prepared lazily for this frame.
                    if (staticOutput)
                        h.ApplyFixed(r.StaticDelta);
                    else
                        h.Apply(r.Total);
                    if (r.UseShell && r.Shell != null)
                    {
                        if (r.LastLegalDelta == null || r.LastLegalDelta.Length != r.Total.Length) r.LastLegalDelta = new V3[r.Total.Length];
                        if (h.CopyOwnBindDelta(r.LastLegalDelta)) { r.LastLegalSignature = h.Signature; r.LastLegalBasis = h.BasisVersion; }
                        r.Shell.RecordWriteback(watch.Elapsed.TotalMilliseconds - phase);
                    }
                    StageMilliseconds[5] += watch.Elapsed.TotalMilliseconds - phase;
                }
                catch (Exception e)
                {
                    Error = "来源跟随已暂停：" + e.Message;
                    if (e is ShellGeometryException && r.UseShell && r.LastLegalDelta != null && r.LastLegalSignature == h.Signature && r.LastLegalBasis == h.BasisVersion)
                        h.ApplyFixed(r.LastLegalDelta);
                    else h.Apply(r.BodyDelta);
                }
            }

            Milliseconds = watch.Elapsed.TotalMilliseconds;
        }

        void Solve(MeshHandle h, Receiver r, bool staticPhase = false, bool reference = false)
        {
            var watch = Stopwatch.StartNew();
            int nodes = 0, iterations = 1;
            float thicknessRange = 0, preserve = 0, thickness = 0, volume = 0, limit = 0, correction = 0;
            bool live = false, balanced = false;
            r.Groups.Clear();
            foreach (var driver in r.Drivers)
            {
                if (!driver.Live)
                    continue;
                live |= reference || driver.Target.Static == staticPhase;
                var s = driver.Settings;
                nodes = Math.Max(nodes, s.Nodes);
                iterations = Math.Max(iterations, s.Iterations);
                thicknessRange = Math.Max(thicknessRange, s.ThicknessRange);
                preserve = Math.Max(preserve, s.Preserve);
                thickness = Math.Max(thickness, s.Thickness);
                volume = Math.Max(volume, s.Volume);
                correction = Math.Max(correction, s.Correction);
                balanced |= s.BalancedConstraints;
                if (s.MaxMove > 0)
                    limit = limit > 0 ? Math.Min(limit, s.MaxMove) : s.MaxMove;
                driver.Follow = Field(s.FollowId, h);
                driver.Rigidity = Field(s.RigidityId, h);
                driver.Fixed = Field(s.FixedId, h);
                foreach (var group in s.Groups)
                    r.Groups.Add(Field(group.MaskId, h));
            }

            if (!live)
                return;
            bool useShell = false, useLegacy = false;
            foreach (var d in r.Drivers)
                if (d.Live) { useShell |= d.Settings.Algorithm == FollowAlgorithm.GlobalShell; useLegacy |= d.Settings.Algorithm == FollowAlgorithm.LegacyGraph; }
            bool changed = r.Signature != h.Signature || r.Weld != h.EditWeld || r.NodeBudget != nodes || r.ThicknessRange != thicknessRange;
            if (changed)
            {
                r.Graph = null; r.Shell = null;
                r.Signature = h.Signature; r.Weld = h.EditWeld; r.NodeBudget = nodes; r.ThicknessRange = thicknessRange;
            }
            if (changed || r.UseShell != useShell)
            {
                r.Contacts.Clear();
                foreach (var d in r.Known.Values) d.Attachment = null;
            }
            r.UseShell = useShell; r.MixedAlgorithms = useShell && useLegacy;
            var anchor = r.Drivers.Count > 0 ? r.Drivers[0].Body : h;
            if (useShell && r.Shell == null) r.Shell = new GlobalShell(r.ReferenceWorld ?? h.ReferenceWorld(anchor), h.EditWeld, nodes, thicknessRange);
            if (!useShell && r.Graph == null) r.Graph = new FollowGraph(r.ReferenceWorld ?? h.ReferenceWorld(anchor), h.EditWeld, nodes, thicknessRange);
            if (useShell) r.Shell.Begin(r.World); else r.Graph.Begin(r.World);
            StageMilliseconds[2] += watch.Elapsed.TotalMilliseconds;
            double phase = watch.Elapsed.TotalMilliseconds;
            foreach (var d in r.Drivers)
            {
                if (!d.Live) continue;
                bool drives = reference || d.Target.Static == staticPhase;
                if (useShell) r.Shell.AddFields(d.Follow, d.Rigidity, d.Fixed, drives ? d.Settings.Strength : 0, d.Settings.Shell);
                else r.Graph.AddFields(d.Follow, d.Rigidity, d.Fixed, drives ? d.Settings.Strength : 0);
                if (!drives) continue;
                FollowAttachment attachment;
                var key = new ContactKey { Body = d.Body, Stable = d.Settings.StableContact, Range = d.Settings.Range };
                if (!r.Contacts.TryGetValue(key, out attachment))
                    r.Contacts[key] = attachment = new FollowAttachment(useShell ? r.Shell.Input.Length : r.Graph.Nodes.Length);
                d.Attachment = attachment; attachment.MaxWorkers = engine.Workers;
                var body = bodies[d.Body];
                if (useShell) attachment.Project(r.Shell, body.Frame, d.Settings, d.Follow);
                else attachment.Project(r.Graph, body.Frame, d.Settings, d.Follow);
            }
            double attachmentTime = watch.Elapsed.TotalMilliseconds - phase;
            StageMilliseconds[3] += attachmentTime; phase = watch.Elapsed.TotalMilliseconds;
            if (useShell)
            {
                r.Shell.SetRigidGroups(r.Groups); r.Shell.MaxWorkers = engine.Workers;
                r.Shell.Quality.AttachmentMilliseconds = attachmentTime;
                r.Shell.Solve(preserve, thickness, volume, iterations, limit, correction);
                StageMilliseconds[6] += r.Shell.Quality.LocalMilliseconds;
                StageMilliseconds[7] += r.Shell.Quality.GlobalMilliseconds;
                StageMilliseconds[8] += r.Shell.Quality.SystemMilliseconds;
                StageMilliseconds[9] += r.Shell.Quality.SafetyMilliseconds;
            }
            else
            {
                r.Graph.SetRigidGroups(r.Groups); r.Graph.MaxWorkers = engine.Workers;
                r.Graph.Solve(preserve, thickness, volume, iterations, limit, correction, balanced);
                for (int i = 0; i < 4; i++) StageMilliseconds[i + 6] += r.Graph.SolveMilliseconds[i];
            }
            Solves++; StageMilliseconds[4] += watch.Elapsed.TotalMilliseconds - phase;
        }

        float[] Field(string id, MeshHandle h)
        {
            if (id == null)
                return null;
            var field = engine.EnsureField(id, h);
            if (field.Paused)
                throw new InvalidOperationException(field.Reason);
            return field.Values;
        }

#if !KK
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
#endif
        static V3 Point(ref Matrix4x4 m, V3 p)
        {
            return new V3(m.m00 * p.X + m.m01 * p.Y + m.m02 * p.Z + m.m03, m.m10 * p.X + m.m11 * p.Y + m.m12 * p.Z + m.m13, m.m20 * p.X + m.m21 * p.Y + m.m22 * p.Z + m.m23);
        }

        public Dictionary<MeshHandle, V3[]> Reference(DocumentState state, Dictionary<MeshHandle, Surface> inputs, Dictionary<MeshHandle, V3[]> deltas)
        {
            var sandbox = new FollowRuntime(engine);
            var targetHandles = new Dictionary<string, MeshHandle>();
            foreach (var t in state.Targets)
            {
                var original = engine.State.Targets.Find(v => v.Id == t.Id);
                var entry = engine.Catalog.Resolve(t.Mesh);
                if (entry == null)
                    continue;
                var h = original == null ? engine.Handle(entry) : engine.Target(original);
                targetHandles[t.Id] = h;
                Surface input;
                if (!inputs.TryGetValue(h, out input))
                    input = h.ReferenceSurface();
                var matrix = h.Renderer.transform.localToWorldMatrix;
                var normalMatrix = matrix.inverse.transpose;
                var body = new Body
                {
                    Signature = h.Signature
                };
                body.Input = new Surface(input.Positions.Select(p => Point(ref matrix, p)).ToArray(), input.Triangles, input.Normals.Select(n => MeshData.V(normalMatrix.MultiplyVector(MeshData.V(n)).normalized)).ToArray());
                body.Bvh = new Bvh(body.Input);
                body.Final = (V3[])body.Input.Positions.Clone();
                V3[] delta;
                if (deltas.TryGetValue(h, out delta))
                    for (int i = 0; i < delta.Length; i++)
                        body.Final[i] = Point(ref matrix, input.Positions[i] + delta[i]);
                body.Frame.Input = body.Input;
                body.Frame.Bvh = body.Bvh;
                body.Frame.Final = body.Final;
                sandbox.bodies[h] = body;
            }

            foreach (var b in state.Bindings)
            {
                if (!engine.Active(b))
                    continue;
                MeshHandle body;
                if (!targetHandles.TryGetValue(b.TargetId, out body))
                    continue;
                for (int part = 0; part <= b.Variants.Count; part++)
                {
                    var s = b.FollowAt(part);
                    if (!s.Enabled || s.Strength <= 0)
                        continue;
                    var entry = engine.Catalog.Resolve(b.SourceAt(part));
                    if (entry == null)
                        continue;
                    var h = engine.Source(entry);
                    if (!b.IgnoreVisibility && !h.Visible)
                        continue;
                    var r = sandbox.Receive(h);
                    var driver = new Driver
                    {
                        Binding = b,
                        Settings = s.Copy(),
                        Target = state.Targets.Find(t => t.Id == b.TargetId),
                        Body = body,
                        Live = true
                    };
                    FollowMaterials.Copy(Material(b, part), driver.Settings);
                    r.Drivers.Add(driver);
                    r.Known.Add(b.Id + ":" + part, driver);
                }
            }

            foreach (var bake in state.SourceBakes)
            {
                var t = state.Targets.Find(v => v.Id == bake.TargetId);
                if (t == null || BakeWeight(t, bake) == 0)
                    continue;
                var entry = engine.Catalog.Resolve(bake.Mesh);
                if (entry == null)
                    continue;
                sandbox.Receive(engine.Source(entry)).Bakes.Add(bake);
            }

            var result = new Dictionary<MeshHandle, V3[]>();
            foreach (var pair in sandbox.receivers)
            {
                var h = pair.Key;
                var r = pair.Value;
                var anchor = r.Drivers.Count > 0 ? r.Drivers[0].Body : r.Bakes.Count > 0 && targetHandles.ContainsKey(r.Bakes[0].TargetId) ? targetHandles[r.Bakes[0].TargetId] : h;
                Surface input;
                if (!inputs.TryGetValue(h, out input))
                    input = h.ReferenceSurface();
                V3[] delta;
                if (deltas.TryGetValue(h, out delta))
                    Array.Copy(delta, r.Total, delta.Length);
                foreach (var bake in r.Bakes)
                {
                    if (bake.Delta.Length != r.Total.Length)
                        throw new InvalidOperationException("来源烘焙拓扑不匹配");
                    float weight = BakeWeight(state.Targets.Find(t => t.Id == bake.TargetId), bake);
                    for (int i = 0; i < r.Total.Length; i++)
                        r.Total[i] += bake.Delta[i] * weight;
                }

                var world = h.ReferenceWorld(anchor, input);
                r.ReferenceWorld = world;
                var baseDelta = h.ReferenceDelta(anchor, r.Total, true);
                for (int i = 0; i < r.World.Length; i++)
                    r.World[i] = world.Positions[i] + baseDelta[i];
                sandbox.Solve(h, r, false, true);
                if (r.HasSolver)
                {
                    var extra = new V3[r.Total.Length];
                    for (int i = 0; i < r.Total.Length; i++)
                    {
                        int v = r.Logical[i];
                        extra[i] = r.Output[v] - r.Input[v];
                    }

                    extra = h.ReferenceDelta(anchor, extra, false);
                    for (int i = 0; i < r.Total.Length; i++)
                        r.Total[i] += extra[i];
                }

                result[h] = r.Total;
            }

            return result;
        }

        public void Clear()
        {
            foreach (var body in bodies.Values)
                body.Dispose();
            receivers.Clear();
            bodies.Clear();
            current.Clear();
            Error = null;
            Milliseconds = 0;
            QueryReadbacks = 0;
        }
    }
}
