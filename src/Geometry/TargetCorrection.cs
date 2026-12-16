using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    // Filter the added displacement, never the character's original surface.
    public sealed class TargetCorrection
    {
        public const int Rounds = 4;
        public const float Step = .5f, MaximumChange = .8f;
        public readonly int[][] SourceNeighbors, Neighbors;
        public readonly WeldMap Weld;
        V3[] a, b;

        public TargetCorrection(int[][] neighbors, WeldMap weld)
        {
            if (neighbors.Length != weld.Groups.Length)
                throw new ArgumentException("Correction topology mismatch");
            SourceNeighbors = neighbors;
            Weld = weld;
            var logical = new HashSet<int>[neighbors.Length];
            for (int i = 0; i < neighbors.Length; i++)
            {
                int group = weld.Groups[i];
                if (logical[group] == null)
                    logical[group] = new HashSet<int>();
                foreach (int j in neighbors[i])
                    if (weld.Groups[j] != group)
                        logical[group].Add(weld.Groups[j]);
            }
            Neighbors = new int[neighbors.Length][];
            for (int i = 0; i < neighbors.Length; i++)
                if (weld.Groups[i] == i)
                {
                    var row = new int[logical[i].Count];
                    logical[i].CopyTo(row);
                    Array.Sort(row);
                    Neighbors[i] = row;
                }
            for (int i = 0; i < neighbors.Length; i++)
                Neighbors[i] = Neighbors[weld.Groups[i]];
        }

        public void Apply(V3[] delta, float strength)
        {
            if (delta.Length != Neighbors.Length)
                throw new ArgumentException("Correction displacement count mismatch");
            strength = Numbers.Unit(strength);
            if (strength == 0)
                return;
            if (a == null)
            {
                a = new V3[delta.Length];
                b = new V3[delta.Length];
            }
            // Paired positive/negative diffusion damps sharp changes while retaining
            // the broad deformation. Zero displacement locks protection and support.
            V3[] read = delta, write = a;
            for (int pass = 0; pass < Rounds * 2; pass++)
            {
                float step = (pass & 1) == 0 ? Step : -Step;
                for (int i = 0; i < delta.Length; i++)
                {
                    var row = Neighbors[i];
                    var value = read[i];
                    if (delta[i].LengthSquared > 1e-24f && row.Length > 0)
                    {
                        var mean = V3.Zero;
                        foreach (int j in row)
                            mean += read[j];
                        value += (mean / row.Length - value) * step;
                    }
                    write[i] = value;
                }
                read = write;
                write = write == a ? b : a;
            }
            for (int i = 0; i < delta.Length; i++)
                delta[i] += Numbers.Limit(read[i] - delta[i], delta[i].Length * MaximumChange) * strength;
        }
    }
}
