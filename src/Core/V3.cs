using System;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;

namespace FleshSqueeze.Core
{
    [DataContract]
    public struct V3
    {
        [DataMember(Order = 0)]
        public float X;
        [DataMember(Order = 1)]
        public float Y;
        [DataMember(Order = 2)]
        public float Z;
        public V3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static V3 Zero
        {
            get
            {
                return new V3();
            }
        }

        public float LengthSquared
        {
            get
            {
                return X * X + Y * Y + Z * Z;
            }
        }

        public float Length
        {
            get
            {
                return (float)Math.Sqrt(LengthSquared);
            }
        }

        public V3 Normalized
        {
            get
            {
                float l = Length;
                return l > 1e-20f ? this / l : Zero;
            }
        }

        public bool IsFinite
        {
#if !KK
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
            get
            {
                return Numbers.Finite(X) && Numbers.Finite(Y) && Numbers.Finite(Z);
            }
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 operator +(V3 a, V3 b)
        {
            return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 operator -(V3 a, V3 b)
        {
            return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 operator -(V3 a)
        {
            return Zero - a;
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 operator *(V3 a, float b)
        {
            return new V3(a.X * b, a.Y * b, a.Z * b);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 operator *(float b, V3 a)
        {
            return a * b;
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 operator /(V3 a, float b)
        {
            return new V3(a.X / b, a.Y / b, a.Z / b);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static float Dot(V3 a, V3 b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 Cross(V3 a, V3 b)
        {
            return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 Min(V3 a, V3 b)
        {
            return new V3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 Max(V3 a, V3 b)
        {
            return new V3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public float Axis(int axis)
        {
            return axis == 0 ? X : axis == 1 ? Y : Z;
        }

        public override string ToString()
        {
            return string.Format("({0:G6}, {1:G6}, {2:G6})", X, Y, Z);
        }
    }

    public static class Numbers
    {
#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static bool Finite(float value)
        {
            return value >= -float.MaxValue && value <= float.MaxValue;
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static float Clamp(float x, float lo, float hi)
        {
            return x < lo ? lo : x > hi ? hi : x;
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static float Unit(float x)
        {
            return Clamp(x, 0, 1);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static float Smoother(float x)
        {
            x = Unit(x);
            return x * x * x * (x * (x * 6 - 15) + 10);
        }

#if !KK
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static V3 Limit(V3 v, float cap)
        {
            float l = v.Length;
            return cap > 0 && l > cap ? v * (cap / l) : v;
        }
    }
}
