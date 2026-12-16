using System;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using System.Collections.Generic;
using UnityEngine;

namespace FleshSqueeze.Backends
{
    public sealed class GpuAccumulator : GpuResources
    {
        public readonly int Count;
        readonly ComputeBuffer sum, cpu;
        public readonly ComputeBuffer Final, Changed;
        readonly ComputeBuffer weldRanges, weldMembers;
        readonly int clear, add, addCpu, finalize;
        WeldMap lastWeld;
        TargetCorrection lastCorrection;
        ComputeBuffer correctionRanges, correctionNeighbors, correctionA, correctionB;
        int correct, resolve;
        public GpuAccumulator(ComputeShader asset, int count)
        {
            Count = count;
            try
            {
                shader = UnityEngine.Object.Instantiate(asset);
                shader.SetInt("_TargetCount", count);
                sum = Empty(count, 12);
                cpu = Empty(count, 12);
                Final = Empty(count, 12);
                Changed = Empty(1, 4);
                weldRanges = Empty(count, 8);
                weldMembers = Empty(count, 4);
                clear = Bind("ClearSum", "_Sum", sum, "_OutputChanged", Changed);
                add = Bind("AddResult", "_Sum", sum);
                addCpu = Bind("AddCpuDelta", "_Sum", sum, "_CpuDelta", cpu);
                finalize = Bind("FinalizeSum", "_Sum", sum, "_FinalSum", Final, "_OutputChanged", Changed, "_WeldRanges", weldRanges, "_WeldMembers", weldMembers);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Clear()
        {
            Dispatch(clear, Count);
        }

        public void Add(ComputeBuffer result)
        {
            shader.SetBuffer(add, "_Results", result);
            Dispatch(add, Count);
        }

        public void Add(V3[] values)
        {
            if (Count > 0)
                cpu.SetData(values);
            Dispatch(addCpu, Count);
        }

        public void Read(V3[] values, bool finalized = false)
        {
            if (Count > 0)
                (finalized ? Final : sum).GetData(values);
            foreach (var v in values)
                if (!v.IsFinite)
                    throw new InvalidOperationException("Non-finite GPU accumulated displacement");
        }

        public void Finish(WeldMap weld, float limit, TargetCorrection correction = null, float strength = 0)
        {
            if (lastWeld != weld)
            {
                var ranges = new Int2[Count];
                var members = new List<int>();
                foreach (var group in weld.Joined)
                {
                    var range = new Int2(members.Count, group.Length);
                    foreach (int i in group)
                        ranges[i] = range;
                    members.AddRange(group);
                }

                if (Count > 0)
                    weldRanges.SetData(ranges);
                if (members.Count > 0)
                    weldMembers.SetData(members.ToArray());
                lastWeld = weld;
            }

            shader.SetFloat("_TotalLimit", correction != null && strength > 0 ? 0 : limit);
            Dispatch(finalize, Count);
            if (correction == null || strength <= 0)
                return;
            if (correctionA == null)
            {
                correctionA = Empty(Count, 12);
                correctionB = Empty(Count, 12);
                correctionRanges = Empty(Count, 8);
                correct = Bind("CorrectTargetDelta", "_CorrectionBase", Final, "_CorrectionRanges", correctionRanges);
                resolve = Bind("ResolveTargetCorrection", "_FinalSum", Final, "_OutputChanged", Changed);
            }
            if (lastCorrection != correction)
            {
                if (correction.Neighbors.Length != Count || correction.Weld != weld)
                    throw new InvalidOperationException("GPU correction topology mismatch");
                Int2[] ranges;
                int[] indices;
                Adjacency(correction.Neighbors, out ranges, out indices);
                if (correctionNeighbors != null)
                {
                    buffers.Remove(correctionNeighbors);
                    correctionNeighbors.Release();
                }
                correctionNeighbors = Data(indices, 4);
                if (Count > 0)
                    correctionRanges.SetData(ranges);
                shader.SetBuffer(correct, "_CorrectionNeighbors", correctionNeighbors);
                lastCorrection = correction;
            }
            ComputeBuffer read = Final, write = correctionA;
            for (int pass = 0; pass < TargetCorrection.Rounds * 2; pass++)
            {
                shader.SetFloat("_CorrectionStep", (pass & 1) == 0 ? TargetCorrection.Step : -TargetCorrection.Step);
                shader.SetBuffer(correct, "_CorrectionRead", read);
                shader.SetBuffer(correct, "_CorrectionWrite", write);
                Dispatch(correct, Count);
                read = write;
                write = write == correctionA ? correctionB : correctionA;
            }
            shader.SetFloat("_CorrectionStrength", Numbers.Unit(strength));
            shader.SetFloat("_CorrectionMaximumChange", TargetCorrection.MaximumChange);
            shader.SetFloat("_TotalLimit", limit);
            shader.SetBuffer(resolve, "_CorrectionRead", read);
            Dispatch(resolve, Count);
        }
    }
}
