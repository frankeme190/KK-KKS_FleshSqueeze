using System;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using UnityEngine;

namespace FleshSqueeze.Backends
{
    public static class GpuCheck
    {
        public static void Run(ComputeShader shader)
        {
            var surface = new Surface(new[] { V3.Zero, new V3(.01f, 0, 0), new V3(0, .01f, 0) }, new[] { 0, 1, 2 });
            using (var target = new GpuTarget(shader, surface, new Bvh(surface)))
            using (var binding = new GpuBinding(shader, target, surface))
            {
                target.Update(surface, 1);
                var p = new Parameters();
                var result = binding.Evaluate(surface, p, null, null);
                for (int i = 0; i < result.Delta.Length; i++)
                    if ((result.Delta[i] - new V3(0, 0, -.002f)).Length > 2e-7f)
                        throw new InvalidOperationException("GPU initialization math check failed");
                p.Strength = 0;
                result = binding.Evaluate(surface, p, null, null);
                foreach (var d in result.Delta)
                    if (d.LengthSquared != 0)
                        throw new InvalidOperationException("GPU initialization zero-strength check failed");
                p.Strength = 1;
                p.Pressure = p.PressureProjection = true;
                p.Smoothing = 0;
                p.Iterations = 0;
                result = binding.Evaluate(surface, p, new[] { 1f, 0f, 0f }, null);
                if (Math.Abs(result.Distance[1] - .005f) > 2e-7f || Math.Abs(result.Scalar[1] - p.Curve(.005f)) > 2e-7f)
                    throw new InvalidOperationException("GPU projection clip check failed; update DLL and assets together");
                p.Exponent = 24;
                result = binding.Evaluate(surface, p, new[] { 1f, 0f, 0f }, null);
                if (Math.Abs(result.Scalar[1] - p.Curve(.005f)) > 2e-7f)
                    throw new InvalidOperationException("GPU exponent 24 check failed; update DLL and assets together");
            }
        }
    }
}
