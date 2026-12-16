using System;
using System.Collections.Generic;
using FleshSqueeze.Geometry;

namespace FleshSqueeze.Core
{
    public sealed class SolveResult
    {
        public V3[] Delta;
        public float[] Preview, Distance, Scalar;
        public int CoveredFaces;
    }

    public sealed class Solver
    {
        V3[] projected;
        V3[] cropped;
        int[] cropSeeds, cropSizes;
        ProjectionRegion[] cropRegions;
        int[] selected;
        float[] original, scratch, pressure;
        Surface cover;
        Bvh coverBvh;
        SolveResult result;
        int[] projectionSeed, coverageSeed;
        bool[] faceSelected, vertexSelected;
        readonly List<int> faceBuffer = new List<int>();
        public bool Profile;
        public readonly double[] StageMilliseconds = new double[4];
        public int MaxWorkers = 1, WorkThreshold = 4096;
        readonly FleshSqueeze.Core.WorkOptions options = new FleshSqueeze.Core.WorkOptions();
        void Rows(int count, Action<int> action)
        {
            if (MaxWorkers <= 1 || count < WorkThreshold)
            {
                for (int i = 0; i < count; i++)
                    action(i);
            }
            else
            {
                options.MaxDegreeOfParallelism = Math.Max(1, Math.Min(16, MaxWorkers));
                FleshSqueeze.Core.Work.For(0, count, options, action);
            }
        }

        public SolveResult Evaluate(Surface target, Bvh targetBvh, Surface source, Parameters parameters, float[] sourcePressure, float[] targetProtection)
        {
            long tick = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            parameters.Validate();
            int n = target.Positions.Length;
            if (result == null || result.Delta.Length != n)
            {
                result = new SolveResult
                {
                    Delta = new V3[n],
                    Preview = new float[n],
                    Distance = new float[n],
                    Scalar = new float[n]
                };
                original = new float[n];
                scratch = new float[n];
                pressure = new float[n];
                coverageSeed = new int[n];
                for (int i = 0; i < n; i++)
                    coverageSeed[i] = -1;
            }

            if (projected == null || projected.Length != source.Positions.Length)
            {
                projected = new V3[source.Positions.Length];
                projectionSeed = new int[projected.Length];
                vertexSelected = new bool[projected.Length];
                for (int i = 0; i < projected.Length; i++)
                    projectionSeed[i] = -1;
            }

            var faces = faceBuffer;
            faces.Clear();
            int faceCount = source.Triangles.Length / 3;
            if (faceSelected == null || faceSelected.Length != faceCount)
                faceSelected = new bool[faceCount];
            Array.Clear(vertexSelected, 0, vertexSelected.Length);
            bool cropPressure = parameters.Pressure && parameters.PressureProjection;
            int coveredFaces = 0;
            if (cropPressure)
            {
                if (cropped == null || cropped.Length != faceCount * 4)
                {
                    cropped = new V3[faceCount * 4];
                    cropSeeds = new int[cropped.Length];
                    cropSizes = new int[faceCount];
                    cropRegions = new ProjectionRegion[faceCount];
                    for (int i = 0; i < cropSeeds.Length; i++)
                        cropSeeds[i] = -1;
                }

                Rows(faceCount, face =>
                {
                    faceSelected[face] = false;
                    cropSizes[face] = 0;
                    if (sourcePressure == null || sourcePressure.Length != source.Positions.Length)
                        return;
                    int k = face * 3, a = source.Triangles[k], b = source.Triangles[k + 1], c = source.Triangles[k + 2];
                    var region = ProjectionRegion.Clip(source.Positions[a], source.Positions[b], source.Positions[c], sourcePressure[a], sourcePressure[b], sourcePressure[c]);
                    if (region.Count == 0)
                        return;
                    V3 center = V3.Zero;
                    for (int j = 0; j < region.Count; j++)
                        center += region.Point(j);
                    var hit = targetBvh.Nearest(center / region.Count);
                    if (!hit.Valid || hit.DistanceSquared >= parameters.Projection * parameters.Projection)
                        return;
                    cropRegions[face] = region;
                    cropSizes[face] = region.Count;
                    faceSelected[face] = true;
                });
                for (int face = 0; face < faceCount; face++)
                    if (faceSelected[face])
                    {
                        coveredFaces++;
                        int k = face * 4;
                        for (int j = 0; j < 3; j++)
                            vertexSelected[source.Triangles[face * 3 + j]] = true;
                        faces.Add(k);
                        faces.Add(k + 1);
                        faces.Add(k + 2);
                        if (cropSizes[face] == 4)
                        {
                            faces.Add(k);
                            faces.Add(k + 2);
                            faces.Add(k + 3);
                        }
                    }
            }
            else
            {
                Rows(faceCount, face =>
                {
                    int k = face * 3;
                    faceSelected[face] = false;
                    int a = source.Triangles[k], b = source.Triangles[k + 1], c = source.Triangles[k + 2];
                    if (parameters.Pressure)
                    {
                        if (sourcePressure == null || sourcePressure.Length != source.Positions.Length)
                            return;
                        float average = (sourcePressure[a] + sourcePressure[b] + sourcePressure[c]) / 3;
                        var h = targetBvh.Nearest((source.Positions[a] + source.Positions[b] + source.Positions[c]) / 3);
                        if (average <= 1e-6f || !h.Valid || h.DistanceSquared >= parameters.Projection * parameters.Projection)
                            return;
                    }

                    faceSelected[face] = true;
                });
                for (int face = 0; face < faceCount; face++)
                    if (faceSelected[face])
                    {
                        coveredFaces++;
                        for (int j = 0; j < 3; j++)
                        {
                            int index = source.Triangles[face * 3 + j];
                            faces.Add(index);
                            vertexSelected[index] = true;
                        }
                    }
            }

            Rows(projected.Length, i =>
            {
                if (!vertexSelected[i])
                    return;
                var h = targetBvh.Nearest(source.Positions[i], float.PositiveInfinity, projectionSeed[i]);
                projectionSeed[i] = h.Face;
                projected[i] = h.Valid ? h.Position : source.Positions[i];
            });
            if (cropPressure)
                Rows(faceCount, face =>
                {
                    if (!faceSelected[face])
                        return;
                    var region = cropRegions[face];
                    int k = face * 3;
                    for (int j = 0; j < region.Count; j++)
                    {
                        int index = face * 4 + j;
                        var p = region.Point(j);
                        bool originalVertex = false;
                        for (int corner = 0; corner < 3; corner++)
                        {
                            int v = source.Triangles[k + corner];
                            if ((source.Positions[v] - p).LengthSquared != 0)
                                continue;
                            cropped[index] = projected[v];
                            originalVertex = true;
                            break;
                        }

                        if (originalVertex)
                            continue;
                        var hit = targetBvh.Nearest(p, float.PositiveInfinity, cropSeeds[index]);
                        cropSeeds[index] = hit.Face;
                        cropped[index] = hit.Valid ? hit.Position : p;
                    }
                });
            var coverPositions = cropPressure ? cropped : projected;
            if (Profile)
                StageMilliseconds[0] = Elapsed(ref tick);
            bool same = selected != null && selected.Length == faces.Count;
            if (same)
                for (int i = 0; i < selected.Length; i++)
                    if (selected[i] != faces[i])
                    {
                        same = false;
                        break;
                    }

            if (!same || cover == null || cover.Positions != coverPositions)
            {
                selected = faces.ToArray();
                cover = new Surface(coverPositions, selected);
                coverBvh = new Bvh(cover);
            }
            else
                coverBvh.Refit();
            result.CoveredFaces = coveredFaces;
            if (Profile)
                StageMilliseconds[1] = Elapsed(ref tick);
            Rows(n, i =>
            {
                var h = coverBvh.Nearest(target.Positions[i], parameters.DistanceRange, coverageSeed[i]);
                coverageSeed[i] = h.Face;
                float d = h.Valid ? (float)Math.Sqrt(h.DistanceSquared) : float.PositiveInfinity;
                result.Distance[i] = d;
                original[i] = h.Valid ? parameters.Curve(d) : 0;
                pressure[i] = 1;
                if (parameters.Pressure && !cropPressure)
                {
                    if (!h.Valid)
                        pressure[i] = 0;
                    else
                    {
                        int k = h.Face * 3;
                        pressure[i] = Numbers.Unit(sourcePressure[selected[k]] * h.Barycentric.X + sourcePressure[selected[k + 1]] * h.Barycentric.Y + sourcePressure[selected[k + 2]] * h.Barycentric.Z);
                    }
                }

                result.Scalar[i] = original[i];
            });
            if (Profile)
                StageMilliseconds[2] = Elapsed(ref tick);
            for (int round = 0; round < (parameters.Smoothing > 0 ? parameters.Iterations : 0); round++)
            {
                Rows(n, i =>
                {
                    float sum = result.Scalar[i];
                    foreach (int other in target.Neighbors[i])
                        sum += result.Scalar[other];
                    scratch[i] = sum / (target.Neighbors[i].Length + 1);
                });
                var swap = result.Scalar;
                result.Scalar = scratch;
                scratch = swap;
            }

            float r = Math.Max(parameters.Transition, 1e-6f), w = Math.Max(parameters.Width, 1e-6f), range = parameters.DistanceRange, edge = .5f * Math.Min(r, w) + parameters.OuterFeather, mix = parameters.Iterations > 0 ? parameters.Smoothing : 0;
            Rows(n, i =>
            {
                float d = result.Distance[i], e = d < range ? 1 - Numbers.Smoother((d - (range - edge)) / edge) : 0;
                float g = 1;
                if (parameters.Protection && targetProtection != null && targetProtection.Length == n)
                    g = parameters.InvertProtection ? Numbers.Unit(targetProtection[i]) : 1 - Numbers.Unit(targetProtection[i]);
                float q = (original[i] + mix * (result.Scalar[i] * e - original[i])) * pressure[i] * g;
                result.Scalar[i] = q;
                result.Delta[i] = target.Normals[i] * q;
                result.Preview[i] = parameters.Range(d) * pressure[i] * g;
            });
            if (Profile)
                StageMilliseconds[3] = Elapsed(ref tick);
            return result;
        }

        static double Elapsed(ref long tick)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double value = (now - tick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            tick = now;
            return value;
        }
    }

    public static class FieldTransfer
    {
        public static float[] Project(Surface oldSurface, float[] values, Surface newSurface, out float confidence, string[] oldRegions = null, string[] newRegions = null)
        {
            if (values.Length != oldSurface.Positions.Length)
                throw new ArgumentException("Weight count differs");
            var bvh = new Bvh(oldSurface);
            var output = new float[newSurface.Positions.Length];
            int good = 0;
            float tolerance = Math.Max(oldSurface.Diagonal * .02f, 1e-5f);
            for (int i = 0; i < output.Length; i++)
            {
                var h = bvh.Nearest(newSurface.Positions[i]);
                if (!h.Valid)
                    continue;
                int k = h.Face * 3;
                var t = oldSurface.Triangles;
                output[i] = Numbers.Unit(values[t[k]] * h.Barycentric.X + values[t[k + 1]] * h.Barycentric.Y + values[t[k + 2]] * h.Barycentric.Z);
                var normal = oldSurface.Normals[t[k]] * h.Barycentric.X + oldSurface.Normals[t[k + 1]] * h.Barycentric.Y + oldSurface.Normals[t[k + 2]] * h.Barycentric.Z;
                int dominant = h.Barycentric.X >= h.Barycentric.Y && h.Barycentric.X >= h.Barycentric.Z ? t[k] : h.Barycentric.Y >= h.Barycentric.Z ? t[k + 1] : t[k + 2];
                bool region = oldRegions == null || newRegions == null || oldRegions[dominant] == newRegions[i];
                if (region && h.DistanceSquared < tolerance * tolerance && V3.Dot(normal.Normalized, newSurface.Normals[i]) > .5f)
                    good++;
            }

            confidence = output.Length == 0 ? 0 : (float)good / output.Length;
            return output;
        }
    }
}
