using System;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public static class ShellMath
    {
        public static double Dot(V3 a, V3 b) => (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z;
        public static double Wrap(double angle)
        {
            while (angle > Math.PI) angle -= 2 * Math.PI;
            while (angle < -Math.PI) angle += 2 * Math.PI;
            return angle;
        }
        // 3x2 SVD through the symmetric 2x2 Gram matrix. Both principal stretches
        // and shear are treated, unlike three independent edge-length springs.
        public static void Strain(V3 f0, V3 f1, float minimum, float maximum, out V3 p0, out V3 p1, out float small, out float large, out float shear)
        {
            double a = Dot(f0, f0), b = Dot(f0, f1), c = Dot(f1, f1);
            double disc = Math.Sqrt(Math.Max(0, (a - c) * (a - c) + 4 * b * b));
            double s0 = Math.Sqrt(Math.Max(0, (a + c + disc) * .5));
            double s1 = s0 > 1e-30 ? CrossLength(f0, f1) / s0 : 0;
            small = (float)s1; large = (float)s0;
            shear = (float)(Math.Abs(b) / Math.Max(1e-30, Math.Sqrt(a * c)));
            if (s1 >= minimum && s0 <= maximum) { p0 = f0; p1 = f1; return; }
            double co = disc > 1e-30 ? Math.Sqrt(Math.Max(0, Math.Min(1, .5 * (1 + (a - c) / disc)))) : 1;
            double si = disc > 1e-30 ? Math.Sqrt(Math.Max(0, Math.Min(1, .5 * (1 - (a - c) / disc)))) * (b < 0 ? -1 : 1) : 0;
            var u0 = f0 * (float)co + f1 * (float)si;
            var u1 = f1 * (float)co - f0 * (float)si;
            u0 = s0 > 1e-20 ? u0 / (float)s0 : new V3(1, 0, 0);
            if (s1 > 1e-20) u1 /= (float)s1;
            else
            {
                var normal = V3.Cross(f0, f1).Normalized;
                if (normal.LengthSquared < .5f) normal = V3.Cross(u0, Math.Abs(u0.X) < .8f ? new V3(1, 0, 0) : new V3(0, 1, 0)).Normalized;
                u1 = V3.Cross(normal, u0).Normalized;
            }
            double t0 = Math.Max(minimum, Math.Min(maximum, s0)), t1 = Math.Max(minimum, Math.Min(maximum, s1));
            p0 = u0 * (float)(t0 * co) - u1 * (float)(t1 * si);
            p1 = u0 * (float)(t0 * si) + u1 * (float)(t1 * co);
        }
        public static void Spectrum(V3 f0, V3 f1, out float low, out float high, out float shear)
        {
            double a = Dot(f0, f0), b = Dot(f0, f1), c = Dot(f1, f1);
            double disc = Math.Sqrt(Math.Max(0, (a - c) * (a - c) + 4 * b * b));
            double largest = Math.Sqrt(Math.Max(0, (a + c + disc) * .5));
            low = (float)(largest > 1e-30 ? CrossLength(f0, f1) / largest : 0); high = (float)largest;
            shear = (float)(Math.Abs(b) / Math.Max(1e-30, Math.Sqrt(a * c)));
        }
        static double CrossLength(V3 a, V3 b)
        {
            double x = (double)a.Y * b.Z - (double)a.Z * b.Y, y = (double)a.Z * b.X - (double)a.X * b.Z, z = (double)a.X * b.Y - (double)a.Y * b.X;
            return Math.Sqrt(x * x + y * y + z * z);
        }
        public static float Select(float[] values, int count, int index)
        {
            int left = 0, right = count - 1;
            while (left < right)
            {
                float pivot = values[left + (right - left) / 2]; int lower = left, upper = right, i = left;
                while (i <= upper)
                {
                    if (values[i] < pivot) { float x = values[lower]; values[lower++] = values[i]; values[i++] = x; }
                    else if (values[i] > pivot) { float x = values[upper]; values[upper--] = values[i]; values[i] = x; }
                    else i++;
                }
                if (index < lower) right = lower - 1; else if (index > upper) left = upper + 1; else return pivot;
            }
            return values[index];
        }
        public static double HingeAngle(V3 a, V3 b, V3 c, V3 d)
        {
            var edge = (b - a).Normalized;
            var u = c - a; u -= edge * V3.Dot(u, edge);
            var v = d - a; v -= edge * V3.Dot(v, edge);
            return Math.Atan2(Dot(edge, V3.Cross(u, v)), Dot(u, v));
        }
        public static V3 Rotate(V3 point, V3 axis, double angle)
        {
            float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
            return point * c + V3.Cross(axis, point) * s + axis * (V3.Dot(axis, point) * (1 - c));
        }
        // First entry into q(t)<=0, including an interior crossing when q(1)>0.
        public static double FirstRoot(double a, double b, double c)
        {
            if (c <= 0) return 0;
            double scale = Math.Max(Math.Abs(a), Math.Max(Math.Abs(b), Math.Abs(c)));
            if (scale == 0) return 0;
            a /= scale; b /= scale; c /= scale;
            if (Math.Abs(a) < 1e-15) return b < 0 ? -c / b : double.PositiveInfinity;
            double discriminant = b * b - 4 * a * c;
            if (discriminant < 0) return double.PositiveInfinity;
            double q = -.5 * (b + (b >= 0 ? 1 : -1) * Math.Sqrt(discriminant));
            if (Math.Abs(q) < 1e-30) return double.PositiveInfinity;
            double r0 = q / a, r1 = c / q, root = double.PositiveInfinity;
            if (r0 > 0) root = r0;
            if (r1 > 0) root = Math.Min(root, r1);
            return root;
        }
        public static void AreaPolynomial(V3 a, V3 b, V3 c, V3 da, V3 db, V3 dc, out double q2, out double q1, out double q0)
        {
            AreaCoefficients((double)b.X - a.X, (double)b.Y - a.Y, (double)b.Z - a.Z, (double)c.X - a.X, (double)c.Y - a.Y, (double)c.Z - a.Z,
                (double)db.X - da.X, (double)db.Y - da.Y, (double)db.Z - da.Z, (double)dc.X - da.X, (double)dc.Y - da.Y, (double)dc.Z - da.Z, out q2, out q1, out q0);
        }
        public static void AreaEndpoints(V3 a, V3 b, V3 c, V3 nextA, V3 nextB, V3 nextC, out double q2, out double q1, out double q0)
        {
            // Guard the actual float endpoints. A rounded PCG increment need not
            // reconstruct the same mesh when added to a distant world-space origin.
            double ex = (double)b.X - a.X, ey = (double)b.Y - a.Y, ez = (double)b.Z - a.Z;
            double fx = (double)c.X - a.X, fy = (double)c.Y - a.Y, fz = (double)c.Z - a.Z;
            AreaCoefficients(ex, ey, ez, fx, fy, fz, (double)nextB.X - nextA.X - ex, (double)nextB.Y - nextA.Y - ey, (double)nextB.Z - nextA.Z - ez,
                (double)nextC.X - nextA.X - fx, (double)nextC.Y - nextA.Y - fy, (double)nextC.Z - nextA.Z - fz, out q2, out q1, out q0);
        }
        static void AreaCoefficients(double ex, double ey, double ez, double fx, double fy, double fz, double dx, double dy, double dz, double gx, double gy, double gz, out double q2, out double q1, out double q0)
        {
            double nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx;
            q0 = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            double ax = dy * gz - dz * gy, ay = dz * gx - dx * gz, az = dx * gy - dy * gx;
            double bx = dy * fz - dz * fy + ey * gz - ez * gy, by = dz * fx - dx * fz + ez * gx - ex * gz, bz = dx * fy - dy * fx + ex * gy - ey * gx;
            q2 = (ax * nx + ay * ny + az * nz) / q0; q1 = (bx * nx + by * ny + bz * nz) / q0;
        }
        public static double PathMinimum(double a, double b, double c, double end)
        {
            double minimum = Math.Min(c, c + b * end + a * end * end);
            if (a > 0) { double t = -b / (2 * a); if (t > 0 && t < end) minimum = Math.Min(minimum, c + b * t + a * t * t); }
            return minimum;
        }
        public static double AreaStep(V3 a, V3 b, V3 c, V3 da, V3 db, V3 dc, double inputDoubleArea, double floor)
        {
            double q2, q1, q0; AreaPolynomial(a, b, c, da, db, dc, out q2, out q1, out q0);
            if (!(q0 > 0)) return 0;
            double constant = q0 - inputDoubleArea * floor;
            return PathMinimum(q2, q1, constant, 1) > 0 ? double.PositiveInfinity : FirstRoot(q2, q1, constant);
        }
        public static Rotation Fraction(Rotation rotation, double fraction)
        {
            if (rotation.W < 0) rotation = rotation * -1;
            double angle = Math.Acos(Math.Max(-1, Math.Min(1, rotation.W))), sine = Math.Sin(angle);
            if (sine < 1e-12) return Rotation.Identity;
            double k = Math.Sin(angle * fraction) / sine;
            return new Rotation((float)Math.Cos(angle * fraction), (float)(rotation.X * k), (float)(rotation.Y * k), (float)(rotation.Z * k)).Normalized;
        }
    }
}
