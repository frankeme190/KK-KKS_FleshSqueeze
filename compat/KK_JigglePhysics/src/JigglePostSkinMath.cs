using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JigglePostSkinMath
    {
        public static void Accumulate(
            ref Vector3 outputPosition,
            ref Vector3 outputNormal,
            ref Vector3 outputTangent,
            ref float totalWeight,
            Vector3 basePosition,
            Vector3 baseNormal,
            Vector3 baseTangent,
            Matrix4x4 delta,
            float weight)
        {
            Accumulate(ref outputPosition, ref outputNormal, ref outputTangent, ref totalWeight,
                basePosition, baseNormal, baseTangent, delta, delta.inverse.transpose, weight);
        }

        public static void Accumulate(
            ref Vector3 outputPosition,
            ref Vector3 outputNormal,
            ref Vector3 outputTangent,
            ref float totalWeight,
            Vector3 basePosition,
            Vector3 baseNormal,
            Vector3 baseTangent,
            Matrix4x4 delta,
            Matrix4x4 normalDelta,
            float weight)
        {
            Accumulate(ref outputPosition, ref outputNormal, ref outputTangent, ref totalWeight,
                basePosition, baseNormal, baseTangent, ref delta, ref normalDelta, weight);
        }

        public static void Accumulate(
            ref Vector3 outputPosition,
            ref Vector3 outputNormal,
            ref Vector3 outputTangent,
            ref float totalWeight,
            Vector3 basePosition,
            Vector3 baseNormal,
            Vector3 baseTangent,
            ref Matrix4x4 delta,
            ref Matrix4x4 normalDelta,
            float weight)
        {
            if (weight <= 0.0001f)
                return;
            outputPosition += delta.MultiplyPoint3x4(basePosition) * weight;
            if (baseNormal.sqrMagnitude > 0.0000001f)
            {
                Vector3 transformedNormal = normalDelta.MultiplyVector(baseNormal);
                outputNormal += (transformedNormal.sqrMagnitude > 0.0000001f
                    ? transformedNormal.normalized : baseNormal.normalized) * weight;
            }
            if (baseTangent.sqrMagnitude > 0.0000001f)
                outputTangent += JiggleMatrixUtil.TransformDirection(delta, baseTangent) * weight;
            totalWeight += weight;
        }

        public static Vector3 OrthogonalizeTangent(Vector3 tangent, Vector3 normal)
        {
            if (tangent.sqrMagnitude <= 0.0000001f)
                return Vector3.right;
            tangent.Normalize();
            if (normal.sqrMagnitude > 0.0000001f)
            {
                normal.Normalize();
                tangent -= normal * Vector3.Dot(tangent, normal);
                if (tangent.sqrMagnitude <= 0.0000001f)
                    tangent = Mathf.Abs(Vector3.Dot(normal, Vector3.right)) < 0.99f
                        ? Vector3.Cross(normal, Vector3.right)
                        : Vector3.Cross(normal, Vector3.up);
                tangent.Normalize();
            }
            return tangent;
        }
    }
}
