using System;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed partial class GlobalShell
    {
        // A fixed stiffness convention, never a proxy or a reduction of solver vertices.
        // Integrating over the whole surface contributes 256 reference units at any density.
        public const double MaterialReferenceUnits = 256;
        public double IntegratedAttachmentWeight { get; private set; }
        bool Integrated => settings.Integration == ShellIntegration.Area;
        double Measure(int vertex) => Integrated ? vertexMeasures[vertex] : 1;

        void UpdateMeasures()
        {
            Array.Clear(vertexMeasures, 0, vertexMeasures.Length);
            double area = 0;
            for (int i = 0; i < faces.Length; i++)
            {
                var f = faces[i]; area += f.Area;
                float third = (float)(f.Area / 3);
                vertexMeasures[f.A] += third; vertexMeasures[f.B] += third; vertexMeasures[f.C] += third;
            }
            double referenceArea = area > 0 ? area / MaterialReferenceUnits : 1;
            for (int i = 0; i < vertexMeasures.Length; i++)
                vertexMeasures[i] = vertexMeasures[i] > 0 ? (float)(vertexMeasures[i] / referenceArea) : 1;
            for (int i = 0; i < hinges.Length; i++)
            {
                var h = hinges[i]; var e = Input[h.B] - Input[h.A]; var axis = e.Normalized;
                var u = Input[h.C] - Input[h.A]; u -= axis * V3.Dot(u, axis);
                var v = Input[h.D] - Input[h.A]; v -= axis * V3.Dot(v, axis);
                var du = V3.Cross(axis, u) * .5f; var dv = V3.Cross(axis, v) * -.5f;
                double projectionNorm = ShellMath.Dot(du, du) + ShellMath.Dot(dv, dv) - ShellMath.Dot(du + dv, du + dv) * .25;
                double adjacentArea = e.Length * (u.Length + v.Length) * .5;
                // Convert the rest-dihedral edge/dual-area energy to our centered
                // position projection metric. The rest metric is cached with topology.
                h.Measure = referenceArea * ShellMath.Dot(e, e) / Math.Max(1e-30, adjacentArea * 4 * projectionNorm);
                hinges[i] = h;
            }
        }

        V3 MaterialCenter(V3[] values, int[] ids)
        {
            if (!Integrated) return Center(values, ids);
            var sum = new ShellVector(); double total = 0;
            for (int j = 0; j < ids.Length; j++) { double w = vertexMeasures[ids[j]]; sum += new ShellVector(values[ids[j]]) * w; total += w; }
            return (sum * (1 / total)).Float();
        }
    }
}
