using System;
using System.Collections.Generic;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed class NormalBuffer
    {
        readonly int[] triangles;
        readonly int[][] incident;
        readonly V3[] faces;
        readonly WorkOptions options = new WorkOptions();
        public NormalBuffer(int count, int[] indices)
        {
            triangles = indices;
            faces = new V3[indices.Length / 3];
            var sizes = new int[count];
            foreach (int vertex in indices) sizes[vertex]++;
            incident = new int[count][];
            for (int i = 0; i < count; i++) incident[i] = new int[sizes[i]];
            // Include repeated corners so degenerates have the same summation semantics.
            for (int f = 0; f < faces.Length; f++)
                for (int j = 0; j < 3; j++)
                {
                    int vertex = indices[f * 3 + j];
                    incident[vertex][incident[vertex].Length - sizes[vertex]--] = f;
                }
        }

        NormalBuffer(int[] triangles, int[][] incident)
        {
            this.triangles = triangles;
            this.incident = incident;
            faces = new V3[triangles.Length / 3];
        }

        public NormalBuffer CloneBuffers()
        {
            return new NormalBuffer(triangles, incident);
        }

        void Rows(int count, int workers, Action<int> action)
        {
            if (workers > 1 && count >= 4096)
            {
                options.MaxDegreeOfParallelism = workers;
                Work.For(0, count, options, action);
            }
            else
                for (int i = 0; i < count; i++)
                    action(i);
        }

        public void Calculate(V3[] positions, V3[] output, int workers = 1)
        {
            Rows(faces.Length, workers, f =>
            {
                int k = f * 3;
                var a = positions[triangles[k]];
                faces[f] = V3.Cross(positions[triangles[k + 1]] - a, positions[triangles[k + 2]] - a);
            });
            Rows(output.Length, workers, i =>
            {
                var sum = V3.Zero;
                foreach (int f in incident[i])
                    sum += faces[f];
                output[i] = sum.Normalized;
            });
        }

        public void CalculateShading(V3[] positions, V3[] output, int workers = 1)
        {
            Rows(output.Length, workers, i =>
            {
                var sum = V3.Zero;
                foreach (int f in incident[i])
                {
                    int k = f * 3;
                    int corner = triangles[k] == i ? k : triangles[k + 1] == i ? k + 1 : k + 2;
                    int next = k + (corner - k + 1) % 3;
                    int last = k + (corner - k + 2) % 3;
                    sum += Shading.Corner(positions[i], positions[triangles[next]], positions[triangles[last]]);
                }

                output[i] = sum.Normalized;
            });
        }
    }
}
