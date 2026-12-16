using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleCollisionMath
    {
        private const float Epsilon = 0.000001f;

        public static bool IsEligible(bool enabled, bool marked, bool onlyMarked)
        {
            return enabled && (!onlyMarked || marked);
        }

        public static Vector3 ClosestPointSphere(Vector3 point, Vector3 center, float radius)
        {
            Vector3 offset = point - center;
            return offset.sqrMagnitude > Epsilon ? center + offset.normalized * Mathf.Max(0f, radius) : center;
        }

        public static Vector3 ClosestPointCapsule(Vector3 point, Vector3 a, Vector3 b, float radius)
        {
            Vector3 segment = b - a;
            float denominator = segment.sqrMagnitude;
            Vector3 center = denominator > Epsilon
                ? a + segment * Mathf.Clamp01(Vector3.Dot(point - a, segment) / denominator)
                : a;
            return ClosestPointSphere(point, center, radius);
        }

        public static Vector3 ClosestPointBox(Vector3 point, Matrix4x4 matrix, Vector3 center, Vector3 size)
        {
            return ClosestPointBox(point, matrix, matrix.inverse, center, size);
        }

        public static Vector3 ClosestPointBox(Vector3 point, Matrix4x4 matrix, Matrix4x4 inverse, Vector3 center, Vector3 size)
        {
            Vector3 local = inverse.MultiplyPoint3x4(point);
            Vector3 extent = size * 0.5f;
            local.x = Mathf.Clamp(local.x, center.x - extent.x, center.x + extent.x);
            local.y = Mathf.Clamp(local.y, center.y - extent.y, center.y + extent.y);
            local.z = Mathf.Clamp(local.z, center.z - extent.z, center.z + extent.z);
            return matrix.MultiplyPoint3x4(local);
        }

        public static bool ProjectOutsideSphere(
            Vector3 point,
            Vector3 center,
            float colliderRadius,
            float particleRadius,
            Vector3 fallbackDirection,
            out Vector3 projected)
        {
            float targetRadius = Mathf.Max(0f, colliderRadius) + Mathf.Max(0f, particleRadius);
            Vector3 offset = point - center;
            float distance = offset.magnitude;
            if (distance >= targetRadius)
            {
                projected = point;
                return false;
            }
            Vector3 direction = distance > Epsilon
                ? offset / distance
                : SafeDirection(fallbackDirection, Vector3.up);
            projected = center + direction * targetRadius;
            return true;
        }

        public static bool ProjectOutsideCapsule(
            Vector3 point,
            Vector3 a,
            Vector3 b,
            float colliderRadius,
            float particleRadius,
            Vector3 fallbackDirection,
            out Vector3 projected)
        {
            Vector3 segment = b - a;
            float denominator = segment.sqrMagnitude;
            Vector3 center = denominator > Epsilon
                ? a + segment * Mathf.Clamp01(Vector3.Dot(point - a, segment) / denominator)
                : a;
            return ProjectOutsideSphere(
                point, center, colliderRadius, particleRadius, fallbackDirection, out projected);
        }

        public static bool ProjectOutsideBox(
            Vector3 point,
            Matrix4x4 matrix,
            Vector3 center,
            Vector3 size,
            float particleRadius,
            out Vector3 projected)
        {
            return ProjectOutsideBox(point, matrix, matrix.inverse, center, size, particleRadius, out projected);
        }

        public static bool ProjectOutsideBox(Vector3 point, Matrix4x4 matrix, Matrix4x4 inverse,
            Vector3 center, Vector3 size, float particleRadius, out Vector3 projected)
        {
            Vector3 local = inverse.MultiplyPoint3x4(point);
            Vector3 extent = size * 0.5f;
            Vector3 minimum = center - extent;
            Vector3 maximum = center + extent;
            bool inside = local.x >= minimum.x && local.x <= maximum.x
                && local.y >= minimum.y && local.y <= maximum.y
                && local.z >= minimum.z && local.z <= maximum.z;
            if (!inside)
            {
                Vector3 closestLocal = new Vector3(
                    Mathf.Clamp(local.x, minimum.x, maximum.x),
                    Mathf.Clamp(local.y, minimum.y, maximum.y),
                    Mathf.Clamp(local.z, minimum.z, maximum.z));
                Vector3 closest = matrix.MultiplyPoint3x4(closestLocal);
                Vector3 offset = point - closest;
                float distance = offset.magnitude;
                if (distance >= particleRadius)
                {
                    projected = point;
                    return false;
                }
                Vector3 direction = distance > Epsilon
                    ? offset / distance
                    : SafeDirection(point - JiggleMatrixUtil.Position(matrix), Vector3.up);
                projected = closest + direction * Mathf.Max(0f, particleRadius);
                return true;
            }

            Vector3 facePoint = local;
            Vector3 localNormal = Vector3.left;
            float bestDistance = float.MaxValue;
            SelectFace(point, matrix, local, 0, minimum.x, Vector3.left, ref bestDistance, ref facePoint, ref localNormal);
            SelectFace(point, matrix, local, 0, maximum.x, Vector3.right, ref bestDistance, ref facePoint, ref localNormal);
            SelectFace(point, matrix, local, 1, minimum.y, Vector3.down, ref bestDistance, ref facePoint, ref localNormal);
            SelectFace(point, matrix, local, 1, maximum.y, Vector3.up, ref bestDistance, ref facePoint, ref localNormal);
            SelectFace(point, matrix, local, 2, minimum.z, Vector3.back, ref bestDistance, ref facePoint, ref localNormal);
            SelectFace(point, matrix, local, 2, maximum.z, Vector3.forward, ref bestDistance, ref facePoint, ref localNormal);
            Vector3 surface = matrix.MultiplyPoint3x4(facePoint);
            Vector3 worldNormal = inverse.transpose.MultiplyVector(localNormal).normalized;
            projected = surface + worldNormal * Mathf.Max(0f, particleRadius);
            return true;
        }

        private static void SelectFace(
            Vector3 worldPoint,
            Matrix4x4 matrix,
            Vector3 localPoint,
            int axis,
            float coordinate,
            Vector3 normal,
            ref float bestDistance,
            ref Vector3 facePoint,
            ref Vector3 faceNormal)
        {
            Vector3 candidate = localPoint;
            if (axis == 0) candidate.x = coordinate;
            else if (axis == 1) candidate.y = coordinate;
            else candidate.z = coordinate;
            float distance = (matrix.MultiplyPoint3x4(candidate) - worldPoint).sqrMagnitude;
            if (distance >= bestDistance)
                return;
            bestDistance = distance;
            facePoint = candidate;
            faceNormal = normal;
        }

        private static Vector3 SafeDirection(Vector3 value, Vector3 fallback)
        {
            if (value.sqrMagnitude > Epsilon)
                return value.normalized;
            return fallback.sqrMagnitude > Epsilon ? fallback.normalized : Vector3.up;
        }
    }
}
