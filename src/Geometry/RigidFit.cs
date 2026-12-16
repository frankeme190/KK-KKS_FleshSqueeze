using System;
using System.Runtime.CompilerServices;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public struct Rotation
    {
        public float W, X, Y, Z;
        public Rotation(float w, float x, float y, float z)
        {
            W = w;
            X = x;
            Y = y;
            Z = z;
        }

        public static Rotation Identity
        {
            get
            {
                return new Rotation(1, 0, 0, 0);
            }
        }

        public Rotation Conjugate
        {
            get
            {
                return new Rotation(W, -X, -Y, -Z);
            }
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static float Dot(Rotation a, Rotation b)
        {
            return a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static Rotation operator +(Rotation a, Rotation b)
        {
            return new Rotation(a.W + b.W, a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static Rotation operator *(Rotation a, float s)
        {
            return new Rotation(a.W * s, a.X * s, a.Y * s, a.Z * s);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static Rotation operator *(Rotation a, Rotation b)
        {
            return new Rotation(a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z, a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y, a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X, a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W);
        }

        public Rotation Normalized
        {
            get
            {
                float length = (float)Math.Sqrt(Dot(this, this));
                return length > 1e-12f ? this * (1 / length) : Identity;
            }
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public V3 Apply(V3 p)
        {
            float tx = (Y * p.Z - Z * p.Y) * 2, ty = (Z * p.X - X * p.Z) * 2, tz = (X * p.Y - Y * p.X) * 2;
            return new V3(p.X + tx * W + (Y * tz - Z * ty), p.Y + ty * W + (Z * tx - X * tz), p.Z + tz * W + (X * ty - Y * tx));
        }
    }

    public struct RigidTransform
    {
        public Rotation R;
        public V3 T;
        public V3 Apply(V3 p)
        {
            return R.Apply(p) + T;
        }

        public static V3 Blend(V3 p, Rotation[] rotations, Rotation[] duals, int[] indices, float[] weights)
        {
            Rotation rotation;
            return Blend(p, rotations, duals, indices, weights, out rotation);
        }

        public static V3 Blend(V3 p, Rotation[] rotations, Rotation[] duals, int[] indices, float[] weights, out Rotation rotation)
        {
            rotation = Rotation.Identity;
            var reference = rotations[indices[0]];
            float w = 0, x = 0, y = 0, z = 0, dw = 0, dx = 0, dy = 0, dz = 0;
            for (int k = 0; k < indices.Length; k++)
            {
                int i = indices[k];
                var r = rotations[i];
                var d = duals[i];
                float a = weights[k] * (Rotation.Dot(reference, r) < 0 ? -1 : 1);
                w += r.W * a;
                x += r.X * a;
                y += r.Y * a;
                z += r.Z * a;
                dw += d.W * a;
                dx += d.X * a;
                dy += d.Y * a;
                dz += d.Z * a;
            }

            float length = (float)Math.Sqrt(w * w + x * x + y * y + z * z);
            if (length < 1e-10f)
                return p;
            float inv = 1 / length;
            var real = new Rotation(w * inv, x * inv, y * inv, z * inv);
            rotation = real;
            var dual = new Rotation(dw * inv, dx * inv, dy * inv, dz * inv);
            dual += real * -Rotation.Dot(real, dual);
            var t = (dual * real.Conjugate) * 2;
            return real.Apply(p) + new V3(t.X, t.Y, t.Z);
        }

        public static V3 Blend(V3 p, RigidTransform[] transforms, int[] indices, float[] weights)
        {
            var reference = transforms[indices[0]].R;
            var real = new Rotation();
            var dual = new Rotation();
            for (int k = 0; k < indices.Length; k++)
            {
                var tr = transforms[indices[k]];
                float weight = weights[k] * (Rotation.Dot(reference, tr.R) < 0 ? -1 : 1);
                real += tr.R * weight;
                dual += (new Rotation(0, tr.T.X, tr.T.Y, tr.T.Z) * tr.R) * (weight * .5f);
            }

            float length = (float)Math.Sqrt(Rotation.Dot(real, real));
            if (length < 1e-10f)
                return p;
            real = real * (1 / length);
            dual = dual * (1 / length);
            dual += real * -Rotation.Dot(real, dual);
            var translation = (dual * real.Conjugate) * 2;
            return real.Apply(p) + new V3(translation.X, translation.Y, translation.Z);
        }
    }

    // Proper rotation fit (Horn's symmetric quaternion eigenproblem). No scale or reflection.
    public sealed class RigidFit
    {
        readonly double[] h = new double[9], a = new double[16], v = new double[16];
        public void Clear()
        {
            Array.Clear(h, 0, h.Length);
        }

        public void Add(V3 x, V3 y, float weight = 1)
        {
            double a = x.X * (double)weight, b = x.Y * (double)weight, c = x.Z * (double)weight;
            h[0] += a * y.X;
            h[1] += a * y.Y;
            h[2] += a * y.Z;
            h[3] += b * y.X;
            h[4] += b * y.Y;
            h[5] += b * y.Z;
            h[6] += c * y.X;
            h[7] += c * y.Y;
            h[8] += c * y.Z;
        }

        public Rotation Solve()
        {
            a[0] = h[0] + h[4] + h[8];
            a[1] = a[4] = h[5] - h[7];
            a[2] = a[8] = h[6] - h[2];
            a[3] = a[12] = h[1] - h[3];
            a[5] = h[0] - h[4] - h[8];
            a[6] = a[9] = h[1] + h[3];
            a[7] = a[13] = h[2] + h[6];
            a[10] = -h[0] + h[4] - h[8];
            a[11] = a[14] = h[5] + h[7];
            a[15] = -h[0] - h[4] + h[8];
            Array.Clear(v, 0, v.Length);
            for (int i = 0; i < 4; i++)
                v[i * 4 + i] = 1;
            double scale = 0;
            foreach (double value in h)
                scale += Math.Abs(value);
            if (scale < 1e-24)
                return Rotation.Identity;
            for (int sweep = 0; sweep < 12; sweep++)
            {
                bool changed = false;
                for (int p = 0; p < 3; p++)
                    for (int q = p + 1; q < 4; q++)
                    {
                        double apq = a[p * 4 + q];
                        if (Math.Abs(apq) < scale * 1e-12)
                            continue;
                        changed = true;
                        double tau = (a[q * 4 + q] - a[p * 4 + p]) / (2 * apq);
                        double tangent = (tau >= 0 ? 1 : -1) / (Math.Abs(tau) + Math.Sqrt(1 + tau * tau));
                        double c = 1 / Math.Sqrt(1 + tangent * tangent), s = tangent * c;
                        double app = a[p * 4 + p], aqq = a[q * 4 + q];
                        a[p * 4 + p] = c * c * app - 2 * s * c * apq + s * s * aqq;
                        a[q * 4 + q] = s * s * app + 2 * s * c * apq + c * c * aqq;
                        a[p * 4 + q] = a[q * 4 + p] = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            if (k != p && k != q)
                            {
                                double x = a[k * 4 + p], y = a[k * 4 + q];
                                a[k * 4 + p] = a[p * 4 + k] = c * x - s * y;
                                a[k * 4 + q] = a[q * 4 + k] = s * x + c * y;
                            }

                            double vx = v[k * 4 + p], vy = v[k * 4 + q];
                            v[k * 4 + p] = c * vx - s * vy;
                            v[k * 4 + q] = s * vx + c * vy;
                        }
                    }

                if (!changed)
                    break;
            }

            int best = 0;
            for (int i = 1; i < 4; i++)
                if (a[i * 4 + i] > a[best * 4 + best])
                    best = i;
            return new Rotation((float)v[best], (float)v[4 + best], (float)v[8 + best], (float)v[12 + best]).Normalized;
        }

        public RigidTransform Fit(V3[] input, V3[] desired, int[] indices, float[] weights = null)
        {
            V3 from = V3.Zero, to = V3.Zero;
            float sum = 0;
            foreach (int i in indices)
            {
                float weight = weights == null ? 1 : weights[i];
                from += input[i] * weight;
                to += desired[i] * weight;
                sum += weight;
            }

            if (sum < 1e-10f)
                return new RigidTransform
                {
                    R = Rotation.Identity
                };
            from /= sum;
            to /= sum;
            Clear();
            foreach (int i in indices)
                Add(input[i] - from, desired[i] - to, weights == null ? 1 : weights[i]);
            var r = Solve();
            return new RigidTransform
            {
                R = r,
                T = to - r.Apply(from)
            };
        }
    }
}
