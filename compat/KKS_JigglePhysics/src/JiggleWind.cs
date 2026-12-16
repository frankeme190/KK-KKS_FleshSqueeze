using System;
using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleWind
    {
        public static Vector3 GetForce(Vector3 position, Vector3 direction, float speed, float turbulenceScale, float evolution)
        {
            if (speed <= 0f)
                return Vector3.zero;
            position = ToBlender(position);
            direction = direction.sqrMagnitude > 0.0000001f ? ToBlender(direction).normalized : Vector3.right;
            if (turbulenceScale <= 0f)
                return ToUnity(direction * speed);

            float inverseScale = 1f / turbulenceScale;
            Vector3 offset = direction * speed * evolution;
            float x = position.x * inverseScale + offset.x;
            float y = position.y * inverseScale + offset.y;
            float z = position.z * inverseScale + offset.z;
            float noise = evolution > 0f ? Noise4D(x, y, z, evolution) : Noise3D(x, y, z);
            float turbulence = noise * 2f - 1f;
            float turbulenceX = Noise3D(x + 100f, y, z) * 2f - 1f;
            float turbulenceY = Noise3D(x, y + 100f, z) * 2f - 1f;

            Vector3 up = Vector3.forward;
            if (Mathf.Abs(Vector3.Dot(direction, up)) > 0.99f)
                up = Vector3.right;
            Vector3 perpendicular1 = Vector3.Cross(direction, up).normalized;
            Vector3 perpendicular2 = Vector3.Cross(direction, perpendicular1).normalized;
            Vector3 blenderForce = direction * speed * (1f + turbulence * 0.5f)
                + perpendicular1 * turbulenceX * speed * 0.3f
                + perpendicular2 * turbulenceY * speed * 0.3f;
            return ToUnity(blenderForce);
        }

        internal static float Noise3D(float x, float y, float z)
        {
            int xi = Floor(x); int yi = Floor(y); int zi = Floor(z);
            float u = Smooth(x - xi); float v = Smooth(y - yi); float w = Smooth(z - zi);
            float x00 = Lerp(Hash(xi, yi, zi, 0), Hash(xi + 1, yi, zi, 0), u);
            float x10 = Lerp(Hash(xi, yi + 1, zi, 0), Hash(xi + 1, yi + 1, zi, 0), u);
            float x01 = Lerp(Hash(xi, yi, zi + 1, 0), Hash(xi + 1, yi, zi + 1, 0), u);
            float x11 = Lerp(Hash(xi, yi + 1, zi + 1, 0), Hash(xi + 1, yi + 1, zi + 1, 0), u);
            return Lerp(Lerp(x00, x10, v), Lerp(x01, x11, v), w);
        }

        internal static float Noise4D(float x, float y, float z, float w)
        {
            int wi = Floor(w);
            float t = Smooth(w - wi);
            return Lerp(Noise3DSlice(x, y, z, wi), Noise3DSlice(x, y, z, wi + 1), t);
        }

        private static float Noise3DSlice(float x, float y, float z, int w)
        {
            int xi = Floor(x); int yi = Floor(y); int zi = Floor(z);
            float u = Smooth(x - xi); float v = Smooth(y - yi); float s = Smooth(z - zi);
            float x00 = Lerp(Hash(xi, yi, zi, w), Hash(xi + 1, yi, zi, w), u);
            float x10 = Lerp(Hash(xi, yi + 1, zi, w), Hash(xi + 1, yi + 1, zi, w), u);
            float x01 = Lerp(Hash(xi, yi, zi + 1, w), Hash(xi + 1, yi, zi + 1, w), u);
            float x11 = Lerp(Hash(xi, yi + 1, zi + 1, w), Hash(xi + 1, yi + 1, zi + 1, w), u);
            return Lerp(Lerp(x00, x10, v), Lerp(x01, x11, v), s);
        }

        private static float Hash(int x, int y, int z, int w)
        {
            double n = Math.Sin(x * 12.9898 + y * 78.233 + z * 37.719 + w * 17.389) * 43758.5453;
            return (float)(n - Math.Floor(n));
        }

        private static int Floor(float value) { return (int)Math.Floor(value); }
        private static float Smooth(float value) { return value * value * (3f - 2f * value); }
        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        private static Vector3 ToBlender(Vector3 value) { return new Vector3(value.x, value.z, value.y); }
        private static Vector3 ToUnity(Vector3 value) { return new Vector3(value.x, value.z, value.y); }
    }
}
