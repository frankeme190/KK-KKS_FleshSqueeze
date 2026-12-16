using System;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using UnityEngine;

namespace FleshSqueeze.Backends
{
    // Read back only control-point contacts, reusing the body's current GPU BVH.
    public sealed class GpuFollowQuery : GpuResources
    {
        public readonly GpuTarget Target;
        readonly ComputeBuffer points, hits;
        readonly int kernel, count;
        public GpuFollowQuery(ComputeShader asset, GpuTarget target, int count)
        {
            this.count = count;
            Target = target;
            try
            {
                shader = UnityEngine.Object.Instantiate(asset);
                points = Empty(count, 12);
                hits = Empty(count, 32);
                var seeds = Data(Enumerable.Repeat(-1, count).ToArray(), 4);
                kernel = Bind("FollowNearest", "_FollowPoints", points, "_FollowHits", hits, "_FollowSeeds", seeds, "_TargetNodes", target.Nodes, "_TargetFaces", target.Faces, "_TargetTriangles", target.Triangles, "_TargetPositions", target.Positions);
                shader.SetInt("_FollowCount", count);
                shader.SetInt("_TargetFaceCount", target.FaceCount);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Nearest(V3[] values, Matrix4x4 matrix, float range, SurfaceHit[] result)
        {
            if (values.Length != count || result.Length != count)
                throw new InvalidOperationException("Follow query size mismatch");
            if (count == 0)
                return;
            points.SetData(values);
            shader.SetVector("_FollowX", matrix.GetRow(0));
            shader.SetVector("_FollowY", matrix.GetRow(1));
            shader.SetVector("_FollowZ", matrix.GetRow(2));
            shader.SetFloat("_FollowRange", range);
            Dispatch(kernel, count);
            hits.GetData(result);
            foreach (var hit in result)
                if (hit.Face >= Target.FaceCount || hit.Valid && (!hit.Position.IsFinite || !hit.Barycentric.IsFinite || !Numbers.Finite(hit.DistanceSquared)))
                    throw new InvalidOperationException("Invalid GPU follow contact");
        }
    }
}
