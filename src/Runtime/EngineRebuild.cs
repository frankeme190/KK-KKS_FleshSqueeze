using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    public sealed partial class Engine
    {
        IEnumerator<string> rebuild;
        MeshHandle rebuildHandle;
        string rebuildTarget, rebuildToken;
        int rebuildGeneration;
        readonly Dictionary<string, string> rebuildFailures = new Dictionary<string, string>();
        public bool Rebuilding
        {
            get
            {
                return rebuild != null;
            }
        }

        public string RebuildStatus { get; private set; }
        public int Rebuilds { get; private set; }
        public int RebuildReuse { get; private set; }

        public readonly Core.SampleWindow RebuildTiming = new Core.SampleWindow();
        public bool Ready(Core.TargetRecord target)
        {
            var entry = target != null ? Catalog.Resolve(target.Mesh) : null;
            MeshHandle h;
            string token;
            return entry != null && entry.Renderer != null && handles.TryGetValue(entry.Renderer.GetInstanceID(), out h) && !h.Replaced && replayed.TryGetValue(target.Id, out token) && token == ReplayToken(target, h);
        }

        MeshHandle RuntimeTarget(Core.TargetRecord target)
        {
            var entry = Catalog.Resolve(target.Mesh);
            if (entry == null || entry.Renderer == null)
                return null;
            MeshHandle h;
            // Do not synchronously initialize all high-density characters in one frame.
            if (rebuild != null && rebuildTarget != target.Id && !handles.TryGetValue(entry.Renderer.GetInstanceID(), out h))
                return null;
            h = Handle(entry, true);
            string token = ReplayToken(target, h), prior;
            if (replayed.TryGetValue(target.Id, out prior) && prior == token)
            {
                foreach (var op in ActiveOperations(target).Where(o => o.Kind == "blendshape"))
                    h.SetBakeWeight(op.Name, op.Weight);
                return h;
            }

            if (rebuildFailures.TryGetValue(target.Id, out prior) && prior == token)
                return null;
            if (rebuild != null)
                return null;
            var operations = ActiveOperations(target).ToArray();
            if (operations.Length == 0 && h.Signature == h.OriginalSignature)
            {
                replayed[target.Id] = token;
                return h;
            }

            rebuildTarget = target.Id;
            rebuildToken = token;
            rebuildHandle = h;
            rebuildGeneration = Generation;
            var finalSignature = operations.Length == 0 ? h.OriginalSignature : operations.Last().OutputSignature;
            bool chainValid = true;
            string priorSignature = h.OriginalSignature;
            foreach (var op in operations)
            {
                if (op.InputSignature != priorSignature) chainValid = false;
                priorSignature = op.OutputSignature;
            }
            var template = !chainValid ? null : handles.Values.FirstOrDefault(v => v != h && !v.Replaced && v.Target && v.OriginalSignature == h.OriginalSignature && v.Signature == finalSignature);
            rebuild = template != null ? ReuseBasis(h, template, operations).GetEnumerator() : h.ReplaySteps(operations).GetEnumerator();
            RebuildStatus = "重建 " + target.Name + "，旧网格保持";
            return null;
        }

        IEnumerable<string> ReuseBasis(MeshHandle h, MeshHandle template, Core.MeshOperation[] operations)
        {
            yield return "复用已校验的相同网格";
            string signature = operations.Length == 0 ? h.OriginalSignature : operations.Last().OutputSignature;
            if (template.Basis == null || template.OriginalSignature != h.OriginalSignature || template.Signature != signature)
            {
                foreach (var step in h.ReplaySteps(operations))
                    yield return step;
                yield break;
            }

            // A different target may commit a topology edit while preparation waits.
            var lineage = template.Weld;
            var weights = new Dictionary<string, float>();
            foreach (var op in operations.Where(o => o.Kind == "blendshape"))
                weights[op.Name] = op.Weight;
            var candidate = MeshData.Clone(template.Basis);
            bool transferred = false;
            try
            {
                var preparation = MeshHandle.PrepareGeometry(candidate, signature, Workers);
                while (!preparation.IsCompleted)
                    yield return "等待空间索引";
                h.Commit(candidate, weights, lineage, preparation.GetResult());
                transferred = true;
                RebuildReuse++;
            }
            finally
            {
                if (!transferred)
                    MeshData.Destroy(candidate);
            }
        }

        void TickRebuild()
        {
            if (rebuild == null)
                return;
            var target = State.Targets.Find(t => t.Id == rebuildTarget);
            var entry = target != null ? Catalog.Resolve(target.Mesh) : null;
            if (Generation != rebuildGeneration || target == null || entry == null || entry.Renderer != rebuildHandle.Renderer || rebuildHandle.Replaced || ReplayToken(target, rebuildHandle) != rebuildToken)
            {
                CancelRebuild();
                return;
            }

            var watch = Stopwatch.StartNew();
            try
            {
                do
                {
                    if (!rebuild.MoveNext())
                    {
                        replayed[rebuildTarget] = rebuildToken;
                        rebuild.Dispose();
                        rebuild = null;
                        rebuildTarget = null;
                        rebuildHandle = null;
                        RebuildStatus = null;
                        Rebuilds++;
                        break;
                    }

                    RebuildStatus = "重建 " + target.Name + "：" + rebuild.Current;
                    if (rebuild.Current.StartsWith("等待空间索引"))
                        break;
                }
                while (watch.Elapsed.TotalMilliseconds < 3);
            }
            catch (Exception ex)
            {
                rebuildFailures[rebuildTarget] = rebuildToken;
                LastError = "重建失败，存档数据保留：" + ex.Message;
                CancelRebuild(false);
            }
            finally
            {
                RebuildTiming.Add(watch.Elapsed.TotalMilliseconds);
            }
        }

        void CancelRebuild(bool clearFailures = true)
        {
            if (rebuild != null)
                rebuild.Dispose();
            rebuild = null;
            rebuildTarget = null;
            rebuildHandle = null;
            RebuildStatus = null;
            if (clearFailures)
                rebuildFailures.Clear();
        }
    }
}
