using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.Backends
{
    public abstract class GpuResources : IDisposable
    {
        protected readonly List<ComputeBuffer> buffers = new List<ComputeBuffer>();
        protected ComputeShader shader;
        protected ComputeBuffer Empty(int count, int stride)
        {
            var b = new ComputeBuffer(Math.Max(1, count), stride);
            buffers.Add(b);
            return b;
        }

        protected ComputeBuffer Data<T>(T[] values, int stride)
            where T : struct
        {
            var b = Empty(values.Length, stride);
            if (values.Length > 0)
                b.SetData(values);
            return b;
        }

        protected int Bind(string kernel, params object[] namesAndBuffers)
        {
            int k = shader.FindKernel(kernel);
            for (int i = 0; i < namesAndBuffers.Length; i += 2)
                shader.SetBuffer(k, (string)namesAndBuffers[i], (ComputeBuffer)namesAndBuffers[i + 1]);
            return k;
        }

        protected void Dispatch(int kernel, int count)
        {
            if (count > 0)
                shader.Dispatch(kernel, (count + 63) / 64, 1, 1);
        }

        public virtual void Dispose()
        {
            foreach (var b in buffers)
                b.Release();
            buffers.Clear();
            if (shader != null)
            {
                MeshData.Destroy(shader);
                shader = null;
            }
        }

        public static void Adjacency(int[][] rows, out Int2[] ranges, out int[] indices)
        {
            var list = new List<int>();
            ranges = new Int2[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                ranges[i] = new Int2(list.Count, rows[i].Length);
                list.AddRange(rows[i]);
            }

            indices = list.ToArray();
        }
    }

    public sealed class GpuTarget : GpuResources
    {
        public readonly Surface CpuSurface;
        public readonly Bvh CpuBvh;
        public readonly int Count, FaceCount, NodeCount, Depth;
        public readonly ComputeBuffer Positions, Normals, Triangles, Nodes, Faces, Ranges, Neighbors;
        readonly int leaves, parents;
        int epoch = int.MinValue;
        public GpuTarget(ComputeShader asset, Surface input, Bvh bvh)
        {
            try
            {
                CpuSurface = input;
                CpuBvh = bvh;
                shader = UnityEngine.Object.Instantiate(asset);
                Count = input.Positions.Length;
                FaceCount = input.Triangles.Length / 3;
                var layout = bvh.Export();
                NodeCount = layout.Nodes.Length;
                Depth = layout.MaxDepth;
                if (Depth >= 63)
                    throw new InvalidOperationException("GPU query stack capacity exceeded; CPU required");
                Positions = Data(input.Positions, 12);
                Normals = Data(input.Normals, 12);
                Triangles = Data(input.Triangles, 4);
                Nodes = Data(layout.Nodes, 48);
                Faces = Data(layout.Faces, 4);
                Int2[] ranges;
                int[] neighbors;
                Adjacency(input.Neighbors, out ranges, out neighbors);
                Ranges = Data(ranges, 8);
                Neighbors = Data(neighbors, 4);
                shader.SetInt("_TargetCount", Count);
                shader.SetInt("_TargetFaceCount", FaceCount);
                shader.SetInt("_TargetNodeCount", NodeCount);
                leaves = Bind("RefitTargetLeaves", "_TargetNodes", Nodes, "_TargetPositions", Positions, "_TargetTriangles", Triangles, "_TargetFaces", Faces);
                parents = Bind("RefitTargetParents", "_TargetNodes", Nodes);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Update(Surface input, int serial)
        {
            if (epoch == serial)
                return;
            if (Count > 0)
            {
                Positions.SetData(input.Positions);
                Normals.SetData(input.Normals);
            }

            Dispatch(leaves, NodeCount);
            for (int d = Depth - 1; d >= 0; d--)
            {
                shader.SetInt("_RefitDepth", d);
                Dispatch(parents, NodeCount);
            }

            epoch = serial;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GpuResult
    {
        public V3 Delta;
        public float Preview, Distance, Scalar;
        public int Covered, Padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GpuVertex
    {
        public V3 Position, Normal;
        public Vector4 Tangent;
        public V3 Display, PickNormal, Delta;
        public uint Changed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GpuBone
    {
        public Vector4 R0, R1, R2;
    }

    public sealed class GpuBinding : GpuResources
    {
        readonly Solver preciseFallback = new Solver
        {
            MaxWorkers = Math.Min(6, Environment.ProcessorCount)
        };
        public bool UsedCpuFallback { get; private set; }

        public ComputeBuffer ResultBuffer
        {
            get
            {
                return resultBuffer;
            }
        }

        readonly GpuTarget target;
        readonly int count, nodeCount, depth, faceCount;
        readonly ComputeBuffer positions, triangles, nodes, faces, projected, cropped, mask, pressure, protection, covered, raw, distance, pressureAt, scalarA, scalarB, resultBuffer;
        readonly GpuResult[] read;
        readonly SolveResult result;
        bool hasResult;
        readonly int project, filter, leaves, parents, curve, blur, compose;
        static readonly int[] Zero =
        {
            0
        };
        public GpuBinding(ComputeShader asset, GpuTarget destination, Surface source)
        {
            target = destination;
            count = source.Positions.Length;
            faceCount = source.Triangles.Length / 3;
            try
            {
                shader = UnityEngine.Object.Instantiate(asset);
                var layout = new Bvh(source).Export();
                nodeCount = layout.Nodes.Length;
                depth = layout.MaxDepth;
                if (depth >= 63)
                    throw new InvalidOperationException("GPU coverage stack capacity exceeded; CPU required");
                positions = Data(source.Positions, 12);
                triangles = Data(source.Triangles, 4);
                nodes = Data(layout.Nodes, 48);
                faces = Data(layout.Faces, 4);
                projected = Empty(count, 12);
                cropped = Empty(faceCount, 64);
                mask = Empty(faceCount, 4);
                pressure = Data(new float[count], 4);
                protection = Data(new float[target.Count], 4);
                covered = Data(Zero, 4);
                raw = Empty(target.Count, 4);
                distance = Empty(target.Count, 4);
                pressureAt = Empty(target.Count, 4);
                scalarA = Empty(target.Count, 4);
                scalarB = Empty(target.Count, 4);
                resultBuffer = Empty(target.Count, 32);
                read = new GpuResult[target.Count];
                result = new SolveResult
                {
                    Delta = new V3[target.Count],
                    Preview = new float[target.Count],
                    Distance = new float[target.Count],
                    Scalar = new float[target.Count]
                };
                shader.SetInt("_TargetCount", target.Count);
                shader.SetInt("_TargetFaceCount", target.FaceCount);
                shader.SetInt("_TargetNodeCount", target.NodeCount);
                shader.SetInt("_SourceCount", count);
                shader.SetInt("_SourceFaceCount", faceCount);
                shader.SetInt("_CoverNodeCount", nodeCount);
                object[] query =
                {
                    "_TargetNodes",
                    target.Nodes,
                    "_TargetFaces",
                    target.Faces,
                    "_TargetTriangles",
                    target.Triangles,
                    "_TargetPositions",
                    target.Positions,
                    "_CoverNodes",
                    nodes,
                    "_CoverFaces",
                    faces,
                    "_SourceTriangles",
                    triangles,
                    "_Projected",
                    projected,
                    "_FaceMask",
                    mask
                };
                var projectionSeeds = Data(Enumerable.Repeat(-1, count).ToArray(), 4);
                var filterSeeds = Data(Enumerable.Repeat(-1, faceCount).ToArray(), 4);
                var distanceSeeds = Data(Enumerable.Repeat(-1, target.Count).ToArray(), 4);
                project = Bind("Project", query.Concat(new object[] { "_SourcePositions", positions, "_ProjectionSeeds", projectionSeeds }).ToArray());
                filter = Bind("FilterFaces", query.Concat(new object[] { "_CroppedFacesWrite", cropped, "_SourcePositions", positions, "_Pressure", pressure, "_Covered", covered, "_FilterSeeds", filterSeeds }).ToArray());
                leaves = Bind("RefitCoverLeaves", "_CoverNodes", nodes, "_CoverFaces", faces, "_SourceTriangles", triangles, "_Projected", projected, "_CroppedFaces", cropped, "_FaceMask", mask);
                parents = Bind("RefitCoverParents", "_CoverNodes", nodes);
                curve = Bind("DistanceCurve", query.Concat(new object[] { "_CroppedFaces", cropped, "_Pressure", pressure, "_Raw", raw, "_Distance", distance, "_PressureAt", pressureAt, "_ScalarWrite", scalarA, "_DistanceSeeds", distanceSeeds }).ToArray());
                blur = Bind("Blur", "_NeighborRanges", target.Ranges, "_Neighbors", target.Neighbors, "_ScalarRead", scalarA, "_ScalarWrite", scalarB);
                compose = Bind("Compose", "_TargetNormals", target.Normals, "_Raw", raw, "_Distance", distance, "_PressureAt", pressureAt, "_Protection", protection, "_ScalarRead", scalarA, "_Results", resultBuffer, "_Covered", covered);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public SolveResult Evaluate(Surface source, Parameters p, float[] sourcePressure, float[] targetProtection, bool readback = true)
        {
            p.Validate();
            UsedCpuFallback = p.Polynomial && p.Exponent < 1.5f;
            // The normalized polynomial peak becomes ill-conditioned near n=1. GPU
            // distance rounding at the support boundary can exceed the original tolerance.
            if (UsedCpuFallback)
            {
                target.CpuBvh.Refit();
                return preciseFallback.Evaluate(target.CpuSurface, target.CpuBvh, source, p, sourcePressure, targetProtection);
            }

            if (target.Count == 0)
                return result;
            if (count > 0)
                positions.SetData(source.Positions);
            bool hasPressure = sourcePressure != null && sourcePressure.Length == count, hasProtection = targetProtection != null && targetProtection.Length == target.Count;
            if (hasPressure && count > 0)
                pressure.SetData(sourcePressure);
            if (hasProtection)
                protection.SetData(targetProtection);
            covered.SetData(Zero);
            shader.SetInt("_HasPressure", hasPressure ? 1 : 0);
            shader.SetInt("_HasProtection", hasProtection ? 1 : 0);
            shader.SetInt("_UsePressure", p.Pressure ? 1 : 0);
            shader.SetInt("_ClipPressure", p.Pressure && p.PressureProjection ? 1 : 0);
            shader.SetInt("_UseProtection", p.Protection ? 1 : 0);
            shader.SetInt("_InvertProtection", p.InvertProtection ? 1 : 0);
            shader.SetInt("_Polynomial", p.Polynomial ? 1 : 0);
            shader.SetInt("_Iterations", p.Iterations);
            shader.SetFloat("_Strength", p.Strength);
            shader.SetFloat("_Depth", p.Depth);
            shader.SetFloat("_Bulge", p.Bulge);
            shader.SetFloat("_Transition", p.Transition);
            shader.SetFloat("_Width", p.Width);
            shader.SetFloat("_OuterFeather", p.OuterFeather);
            shader.SetFloat("_Projection", p.Projection);
            shader.SetFloat("_Smoothing", p.Smoothing);
            shader.SetFloat("_Exponent", p.Exponent);
            Dispatch(project, count);
            Dispatch(filter, faceCount);
            Dispatch(leaves, nodeCount);
            for (int d = depth - 1; d >= 0; d--)
            {
                shader.SetInt("_RefitDepth", d);
                Dispatch(parents, nodeCount);
            }

            shader.SetBuffer(curve, "_ScalarWrite", scalarA);
            Dispatch(curve, target.Count);
            ComputeBuffer readScalar = scalarA, writeScalar = scalarB;
            for (int round = 0; round < (p.Smoothing > 0 ? p.Iterations : 0); round++)
            {
                shader.SetBuffer(blur, "_ScalarRead", readScalar);
                shader.SetBuffer(blur, "_ScalarWrite", writeScalar);
                Dispatch(blur, target.Count);
                var swap = readScalar;
                readScalar = writeScalar;
                writeScalar = swap;
            }

            shader.SetBuffer(compose, "_ScalarRead", readScalar);
            Dispatch(compose, target.Count);
            hasResult = true;
            if (!readback)
                return null;
            return ReadResult();
        }

        public SolveResult ReadResult()
        {
            if (!hasResult || UsedCpuFallback)
                return null;
            resultBuffer.GetData(read);
            for (int i = 0; i < read.Length; i++)
            {
                if (!read[i].Delta.IsFinite || !Numbers.Finite(read[i].Preview) || !Numbers.Finite(read[i].Scalar))
                    throw new InvalidOperationException("Non-finite GPU solve result");
                result.Delta[i] = read[i].Delta;
                result.Preview[i] = read[i].Preview;
                result.Distance[i] = read[i].Distance;
                result.Scalar[i] = read[i].Scalar;
            }

            result.CoveredFaces = read[0].Covered;
            return result;
        }
    }

    public sealed class GpuMesh : GpuResources
    {
        public readonly GpuTarget Target;
        readonly ComputeBuffer delta, bones, output, restTangents, changedBuffer;
        readonly uint[] changedValue = new uint[1];
        readonly GpuBone[] boneData;
        readonly GpuVertex[] read;
        readonly int positionKernel, normalKernel;
        readonly MeshHandle handle;
        public GpuMesh(ComputeShader asset, MeshHandle handle, int[][] indices, float[][] weights, Matrix4x4[] matrices)
        {
            this.handle = handle;
            try
            {
                shader = UnityEngine.Object.Instantiate(asset);
                Target = new GpuTarget(asset, handle.Input, handle.Bvh);
                int count = Target.Count;
                var restPositions = Data(handle.Rest.Positions, 12);
                var restNormals = Data(handle.Rest.Normals, 12);
                var shadingReference = Data(handle.ShadingReference, 12);
                var originalTangents = handle.Basis.tangents;
                restTangents = Data(originalTangents.Length == count ? originalTangents : new Vector4[count], 16);
                Int2[] ranges;
                int[] flat;
                Adjacency(indices, out ranges, out flat);
                var boneRanges = Data(ranges, 8);
                var boneIndices = Data(flat, 4);
                var boneWeights = Data(weights.SelectMany(v => v).ToArray(), 4);
                boneData = new GpuBone[matrices.Length];
                bones = Empty(matrices.Length, 48);
                var incident = new List<int>[count];
                for (int i = 0; i < count; i++)
                    incident[i] = new List<int>();
                for (int f = 0; f < Target.FaceCount; f++)
                    for (int j = 0; j < 3; j++)
                        incident[handle.Input.Triangles[f * 3 + j]].Add(f);
                Adjacency(incident.Select(v => v.ToArray()).ToArray(), out ranges, out flat);
                var faceRanges = Data(ranges, 8);
                var incidentFaces = Data(flat, 4);
                delta = Empty(count, 12);
                output = Empty(count, Marshal.SizeOf(typeof(GpuVertex)));
                changedBuffer = Empty(1, 4);
                read = new GpuVertex[count];
                shader.SetInt("_TargetCount", count);
                shader.SetInt("_TargetFaceCount", Target.FaceCount);
                shader.SetInt("_IsSkinned", handle.Renderer is SkinnedMeshRenderer ? 1 : 0);
                shader.SetInt("_HasTangents", originalTangents.Length == count ? 1 : 0);
                object[] inverse =
                {
                    "_Bones",
                    bones,
                    "_BoneRanges",
                    boneRanges,
                    "_BoneIndices",
                    boneIndices,
                    "_BoneWeights",
                    boneWeights
                };
                positionKernel = Bind("OutputPositions", inverse.Concat(new object[] { "_RestPositions", restPositions, "_RestNormals", restNormals, "_RestTangents", restTangents, "_TargetPositions", Target.Positions, "_TargetNormals", Target.Normals, "_Delta", delta, "_Output", output }).ToArray());
                normalKernel = Bind("OutputNormals", "_RestNormals", restNormals, "_RestTangents", restTangents, "_ShadingReference", shadingReference, "_TargetPositions", Target.Positions, "_TargetNormals", Target.Normals, "_TargetTriangles", Target.Triangles, "_FaceRanges", faceRanges, "_IncidentFaces", incidentFaces, "_Output", output);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public GpuVertex[] Apply(V3[] values, Matrix4x4[] matrices, int maxInfluences, bool changed)
        {
            if (values.Length > 0)
                delta.SetData(values);
            changedValue[0] = changed ? 1u : 0u;
            changedBuffer.SetData(changedValue);
            return Apply(delta, changedBuffer, matrices, maxInfluences);
        }

        public GpuVertex[] Apply(ComputeBuffer values, ComputeBuffer changed, Matrix4x4[] matrices, int maxInfluences)
        {
            Submit(values, changed, matrices, maxInfluences);
            return Read();
        }

        public void Submit(ComputeBuffer values, ComputeBuffer changed, Matrix4x4[] matrices, int maxInfluences)
        {
            for (int i = 0; i < boneData.Length; i++)
            {
                var m = matrices[i];
                boneData[i] = new GpuBone
                {
                    R0 = new Vector4(m.m00, m.m01, m.m02, m.m03),
                    R1 = new Vector4(m.m10, m.m11, m.m12, m.m13),
                    R2 = new Vector4(m.m20, m.m21, m.m22, m.m23)
                };
            }

            if (boneData.Length > 0)
                bones.SetData(boneData);
            if (Target.Count == 0)
                return;
            shader.SetBuffer(positionKernel, "_Delta", values);
            shader.SetBuffer(positionKernel, "_OutputChanged", changed);
            shader.SetBuffer(normalKernel, "_OutputChanged", changed);
            shader.SetInt("_MaxInfluences", maxInfluences);
            shader.SetInt("_PickNeeded", handle.PickNeeded ? 1 : 0);
            Dispatch(positionKernel, Target.Count);
            Dispatch(normalKernel, Target.Count);
        }

        public GpuVertex[] Read()
        {
            if (Target.Count > 0)
                output.GetData(read);
            return read;
        }

        public void SetTangents(Vector4[] values)
        {
            if (values.Length == Target.Count && values.Length > 0)
                restTangents.SetData(values);
        }

        public override void Dispose()
        {
            if (Target != null)
                Target.Dispose();
            base.Dispose();
        }
    }
}
