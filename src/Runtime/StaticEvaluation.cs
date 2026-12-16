using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FleshSqueeze.Core;

namespace FleshSqueeze.Runtime
{
    // Session cache, distinct from persistent bake layers. Intent changes invalidate
    // it; animated transforms and native shape weights deliberately do not.
    public sealed class StaticEvaluation
    {
        public sealed class Entry
        {
            public MeshHandle Handle;
            public ulong Stamp;
            public V3[] Delta;
            public int Version;
        }

        readonly Engine engine;
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        int version;
        public int Refreshes { get; private set; }

        public StaticEvaluation(Engine engine)
        {
            this.engine = engine;
        }

        public Entry Get(string id)
        {
            Entry e;
            return entries.TryGetValue(id, out e) ? e : null;
        }

        public void Refresh(string id)
        {
            entries.Remove(id);
        }

        public void Clear()
        {
            entries.Clear();
        }

        public bool Needs(TargetRecord target, MeshHandle h, Dictionary<string, List<MeshHandle>> sources)
        {
            var e = Get(target.Id);
            return e == null || e.Handle != h || e.Delta.Length != h.Rest.Positions.Length || e.Stamp != Stamp(target, h, sources);
        }

        public void Commit(TargetRecord target, MeshHandle h, V3[] delta, Dictionary<string, List<MeshHandle>> sources)
        {
            var bind = new V3[delta.Length];
            for (int i = 0; i < bind.Length; i++)
                bind[i] = h.BindDelta(i, delta[i]);
            entries[target.Id] = new Entry
            {
                Handle = h,
                Stamp = Stamp(target, h, sources),
                Delta = bind,
                Version = ++version
            };
            Refreshes++;
        }

        public ulong Stamp(TargetRecord t, MeshHandle h, Dictionary<string, List<MeshHandle>> sources)
        {
            var hash = new IntentHash();
            hash.Add(h.Signature);
            hash.Add(h.BasisVersion);
            hash.Add(h.EditWeld);
            hash.Add(t.Enabled);
            hash.Add(engine.Enabled);
            hash.Add(engine.OwnerEnabled(t.Mesh.Owner));
            hash.Add(t.Limit);
            hash.Add(t.CorrectiveSmoothing);
            hash.Add(engine.Catalog.Coordinate(t.Mesh.Owner));
            foreach (var op in engine.ActiveOperations(t))
            {
                hash.Add(op.Id);
                hash.Add(op.Weight);
            }

            foreach (var b in engine.State.Bindings)
            {
                if (b.TargetId != t.Id)
                    continue;
                hash.Add(b.Id);
                hash.Add(engine.Active(b));
                hash.Add(b.IgnoreVisibility);
                var p = b.Parameters;
                hash.Add(p.Strength);
                hash.Add(p.Depth);
                hash.Add(p.Transition);
                hash.Add(p.Bulge);
                hash.Add(p.Width);
                hash.Add(p.Projection);
                hash.Add(p.Smoothing);
                hash.Add(p.Iterations);
                hash.Add(p.Polynomial);
                hash.Add(p.Exponent);
                hash.Add(p.Pressure);
                hash.Add(p.PressureProjection);
                hash.Add(p.Protection);
                hash.Add(p.InvertProtection);
                hash.Add(p.OuterFeather);
                hash.Add(b.Source.Key);
                foreach (var v in b.Variants)
                    hash.Add(v.Mesh.Key);
                List<MeshHandle> list;
                if (sources.TryGetValue(b.Id, out list))
                    foreach (var source in list)
                    {
                        hash.Add(source.Renderer.GetInstanceID());
                        hash.Add(source.Signature);
                        hash.Add(source.BasisVersion);
                        hash.Add(source.EditWeld);
                        if (!b.IgnoreVisibility)
                            hash.Add(source.Visible);
                    }

                foreach (var id in b.FieldIds())
                {
                    hash.Add(id);
                    var f = engine.State.Field(id);
                    if (f == null)
                        continue;
                    hash.Add(f.Values);
                    hash.Add(f.Revision);
                    hash.Add(f.Signature);
                    hash.Add(f.Paused);
                }

                for (int part = 0; part <= b.Variants.Count; part++)
                {
                    var s = b.FollowAt(part);
                    hash.Add(s.Enabled);
                    hash.Add(s.Strength);
                    hash.Add(s.Range);
                    hash.Add(s.SetGap);
                    hash.Add(s.Gap);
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
                    foreach (var g in s.Groups)
                    {
                        hash.Add(g.Id);
                        hash.Add(g.MaskId);
                    }
                }
            }

            return hash.Value;
        }
    }

    // Avoid serializing meshes/fields or hashing their full arrays on every frame.
    public struct IntentHash
    {
        ulong value;
        public ulong Value
        {
            get
            {
                return value;
            }
        }

        public void AddFollowSolver(FollowSettings follow)
        {
            Add((int)follow.Algorithm);
            var s = follow.Shell;
            if (s == null) { Add(-1); return; }
            Add(s.SoftMin); Add(s.SoftMax); Add(s.HardMin); Add(s.HardMax);
            Add(s.Attachment); Add(s.Strain); Add(s.Bending); Add(s.Rigid); Add(s.Thickness); Add(s.Volume);
            Add(s.AreaFloor); Add(s.LinearIterations); Add(s.Tolerance);
            Add((int)s.Integration);
        }

        public void Add(int v)
        {
            unchecked
            {
                value = (value ^ (uint)v) * 1099511628211UL;
            }
        }

        public void Add(float v)
        {
            Add(v.GetHashCode());
        }

        public void Add(bool v)
        {
            Add(v ? 1 : 0);
        }

        public void Add(string v)
        {
            Add(v == null ? -1 : v.Length);
            if (v != null)
                foreach (char c in v)
                    Add((int)c);
        }

        public void Add(object v)
        {
            Add(v == null ? 0 : RuntimeHelpers.GetHashCode(v));
        }
    }
}
