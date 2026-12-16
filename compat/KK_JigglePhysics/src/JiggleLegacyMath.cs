using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleLegacyMath
    {
        public static Quaternion Normalize(Quaternion value)
        {
            float length = Mathf.Sqrt(value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w);
            if (length < Mathf.Epsilon) return Quaternion.identity;
            return new Quaternion(value.x / length, value.y / length, value.z / length, value.w / length);
        }

        public static bool IsNullOrWhiteSpace(string value)
        {
            if (value == null) return true;
            for (int i = 0; i < value.Length; i++) if (!char.IsWhiteSpace(value[i])) return false;
            return true;
        }
    }
}
