using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    // Double precision Krylov buffers; the native mesh boundary remains V3/float.
    internal struct ShellVector
    {
        public double X, Y, Z;
        public ShellVector(double x, double y, double z) { X = x; Y = y; Z = z; }
        public ShellVector(V3 v) { X = v.X; Y = v.Y; Z = v.Z; }
        public V3 Float() => new V3((float)X, (float)Y, (float)Z);
        public static ShellVector operator +(ShellVector a, ShellVector b) => new ShellVector(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static ShellVector operator -(ShellVector a, ShellVector b) => new ShellVector(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static ShellVector operator *(ShellVector a, double b) => new ShellVector(a.X * b, a.Y * b, a.Z * b);
        public static double Dot(ShellVector a, ShellVector b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }

    internal sealed class ShellLinearSystem
    {
        public readonly int[] Rows, Columns, Diagonal;
        public readonly double[] Values, InverseDiagonal;
        public readonly bool[] Pinned;
        public readonly ShellVector[] Right, Delta;
        readonly ShellVector[] residual, direction, z, product;
        public int[][] Groups = new int[0][];
        public double[] GroupWeights = new double[0];
        public bool[] GroupCentered = new bool[0];
        public float[] VertexMeasures;
        double[] groupMeasures = new double[0];
        public double Residual;
        public int Iterations;

        public ShellLinearSystem(int count, int[] triangles, int[] hinges, int[] thickness)
        {
            var rows = new SortedDictionary<int, byte>[count];
            for (int i = 0; i < count; i++) { rows[i] = new SortedDictionary<int, byte>(); rows[i][i] = 0; }
            Connect(rows, triangles, 3); Connect(rows, hinges, 4); Connect(rows, thickness, 4);
            Rows = new int[count + 1];
            for (int i = 0; i < count; i++) Rows[i + 1] = Rows[i] + rows[i].Count;
            Columns = new int[Rows[count]]; Diagonal = new int[count];
            for (int i = 0; i < count; i++)
            {
                int k = Rows[i];
                foreach (int j in rows[i].Keys) { Columns[k] = j; if (i == j) Diagonal[i] = k; k++; }
            }
            Values = new double[Columns.Length]; InverseDiagonal = new double[count]; Pinned = new bool[count];
            Right = new ShellVector[count]; Delta = new ShellVector[count];
            residual = new ShellVector[count]; direction = new ShellVector[count]; z = new ShellVector[count]; product = new ShellVector[count];
        }
        static void Connect(SortedDictionary<int, byte>[] rows, int[] blocks, int size)
        {
            for (int k = 0; k < blocks.Length; k += size)
                for (int i = 0; i < size; i++)
                    for (int j = 0; j < size; j++) rows[blocks[k + i]][blocks[k + j]] = 0;
        }
        public int[] Slots(int[] blocks, int size)
        {
            var slots = new int[blocks.Length * size];
            for (int k = 0; k < blocks.Length; k += size)
                for (int i = 0; i < size; i++)
                    for (int j = 0; j < size; j++)
                    {
                        int row = blocks[k + i];
                        slots[k * size + i * size + j] = Array.BinarySearch(Columns, Rows[row], Rows[row + 1] - Rows[row], blocks[k + j]);
                    }
            return slots;
        }
        public void PrepareDiagonal()
        {
            if (groupMeasures.Length != Groups.Length) groupMeasures = new double[Groups.Length];
            for (int i = 0; i < InverseDiagonal.Length; i++) InverseDiagonal[i] = Values[Diagonal[i]];
            for (int g = 0; g < Groups.Length; g++)
            {
                var ids = Groups[g]; double total = 0;
                for (int j = 0; j < ids.Length; j++) total += VertexMeasures == null ? 1 : VertexMeasures[ids[j]];
                groupMeasures[g] = total;
                for (int j = 0; j < ids.Length; j++)
                {
                    double m = VertexMeasures == null ? 1 : VertexMeasures[ids[j]];
                    InverseDiagonal[ids[j]] += GroupWeights[g] * m * (GroupCentered[g] ? 1 - m / total : 1);
                }
            }
            for (int i = 0; i < InverseDiagonal.Length; i++) InverseDiagonal[i] = 1 / Math.Max(1e-18, InverseDiagonal[i]);
        }
        public void Multiply(ShellVector[] x, ShellVector[] result)
        {
            for (int i = 0; i < x.Length; i++)
            {
                double sx = 0, sy = 0, sz = 0;
                if (!Pinned[i])
                    for (int k = Rows[i]; k < Rows[i + 1]; k++)
                    {
                        int column = Columns[k]; if (Pinned[column]) continue;
                        double w = Values[k]; sx += x[column].X * w; sy += x[column].Y * w; sz += x[column].Z * w;
                    }
                result[i] = new ShellVector(sx, sy, sz);
            }
            // Centered rigid/volume blocks are diagonal minus rank one, never a dense clique.
            for (int g = 0; g < Groups.Length; g++)
            {
                var ids = Groups[g]; double w = GroupWeights[g];
                if (w == 0) continue;
                var mean = new ShellVector();
                if (GroupCentered[g]) for (int j = 0; j < ids.Length; j++) if (!Pinned[ids[j]]) mean += x[ids[j]] * (VertexMeasures == null ? 1 : VertexMeasures[ids[j]]);
                mean = mean * (1.0 / groupMeasures[g]);
                for (int j = 0; j < ids.Length; j++)
                    if (!Pinned[ids[j]]) result[ids[j]] += (x[ids[j]] - mean) * (w * (VertexMeasures == null ? 1 : VertexMeasures[ids[j]]));
            }
        }
        public void Solve(int maximum, double tolerance)
        {
            Multiply(Delta, product); double norm = 0, rz = 0;
            for (int i = 0; i < Delta.Length; i++)
            {
                if (Pinned[i]) { Delta[i] = new ShellVector(); residual[i] = z[i] = direction[i] = new ShellVector(); continue; }
                double rx = Right[i].X - product[i].X, ry = Right[i].Y - product[i].Y, rr = Right[i].Z - product[i].Z, inverse = InverseDiagonal[i];
                residual[i] = new ShellVector(rx, ry, rr); z[i] = direction[i] = new ShellVector(rx * inverse, ry * inverse, rr * inverse);
                norm += Right[i].X * Right[i].X + Right[i].Y * Right[i].Y + Right[i].Z * Right[i].Z;
                rz += (rx * rx + ry * ry + rr * rr) * inverse;
            }
            norm = Math.Max(norm, 1e-30); Iterations = 0;
            for (int step = 0; step < maximum; step++)
            {
                double rr = 0;
                for (int i = 0; i < Delta.Length; i++) rr += residual[i].X * residual[i].X + residual[i].Y * residual[i].Y + residual[i].Z * residual[i].Z;
                Residual = Math.Sqrt(rr / norm); if (Residual <= tolerance || rz <= 1e-30) break;
                Multiply(direction, product); double denominator = 0;
                for (int i = 0; i < Delta.Length; i++) denominator += direction[i].X * product[i].X + direction[i].Y * product[i].Y + direction[i].Z * product[i].Z;
                if (!(denominator > 0) || double.IsNaN(denominator) || double.IsInfinity(denominator)) break;
                double alpha = rz / denominator, next = 0;
                for (int i = 0; i < Delta.Length; i++)
                {
                    Delta[i].X += direction[i].X * alpha; Delta[i].Y += direction[i].Y * alpha; Delta[i].Z += direction[i].Z * alpha;
                    residual[i].X -= product[i].X * alpha; residual[i].Y -= product[i].Y * alpha; residual[i].Z -= product[i].Z * alpha;
                    double inverse = InverseDiagonal[i]; z[i].X = residual[i].X * inverse; z[i].Y = residual[i].Y * inverse; z[i].Z = residual[i].Z * inverse;
                    next += residual[i].X * z[i].X + residual[i].Y * z[i].Y + residual[i].Z * z[i].Z;
                }
                double beta = next / rz;
                for (int i = 0; i < Delta.Length; i++) { direction[i].X = z[i].X + direction[i].X * beta; direction[i].Y = z[i].Y + direction[i].Y * beta; direction[i].Z = z[i].Z + direction[i].Z * beta; }
                rz = next; Iterations++;
            }
            double final = 0; for (int i = 0; i < Delta.Length; i++) final += residual[i].X * residual[i].X + residual[i].Y * residual[i].Y + residual[i].Z * residual[i].Z;
            Residual = Math.Sqrt(final / norm);
        }
        public double Quadratic(ShellVector[] delta)
        {
            Multiply(delta, product); double energy = 0;
            for (int i = 0; i < delta.Length; i++) energy += .5 * ShellVector.Dot(delta[i], product[i]) - ShellVector.Dot(delta[i], Right[i]);
            return energy;
        }
    }
}
