using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleMatrixUtil
    {
        private const float Epsilon = 0.0000001f;

        public static Vector3 Position(Matrix4x4 matrix)
        {
            Vector4 column = matrix.GetColumn(3);
            return new Vector3(column.x, column.y, column.z);
        }

        public static Quaternion Rotation(Matrix4x4 matrix)
        {
            Vector3 forward = Column(matrix, 2);
            Vector3 up = Column(matrix, 1);
            if (forward.sqrMagnitude <= Epsilon)
                forward = Vector3.forward;
            if (up.sqrMagnitude <= Epsilon)
                up = Vector3.up;
            forward.Normalize();
            up -= forward * Vector3.Dot(up, forward);
            if (up.sqrMagnitude <= Epsilon)
                up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) < 0.99f ? Vector3.up : Vector3.right;
            up.Normalize();
            return Quaternion.LookRotation(forward, up);
        }

        public static Vector3 Scale(Matrix4x4 matrix)
        {
            Vector3 x = Column(matrix, 0);
            Vector3 y = Column(matrix, 1);
            Vector3 z = Column(matrix, 2);
            Vector3 scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            if (matrix.determinant < 0f)
                scale.x = -scale.x;
            return scale;
        }

        public static Matrix4x4 ApplyRigidPose(
            Matrix4x4 animated,
            Vector3 animatedPosition,
            Quaternion animatedRotation,
            Vector3 simulatedPosition,
            Quaternion simulatedRotation)
        {
            Quaternion rotationDelta = simulatedRotation * Quaternion.Inverse(animatedRotation);
            Matrix4x4 delta = Matrix4x4.TRS(simulatedPosition, rotationDelta, Vector3.one)
                * Matrix4x4.TRS(-animatedPosition, Quaternion.identity, Vector3.one);
            return delta * animated;
        }

        public static bool TrySetWorldMatrix(Transform target, Matrix4x4 world, float tolerance, out float error)
        {
            if (target == null)
            {
                error = float.MaxValue;
                return false;
            }
            Matrix4x4 parentWorldToLocal = target.parent != null ? target.parent.worldToLocalMatrix : Matrix4x4.identity;
            return TrySetWorldMatrix(target, world, parentWorldToLocal, tolerance, out error);
        }

        public static bool TrySetWorldMatrix(Transform target, Matrix4x4 world,
            Matrix4x4 parentWorldToLocal, float tolerance, out float error)
        {
            error = float.MaxValue;
            if (target == null)
                return false;
            Matrix4x4 local = parentWorldToLocal * world;
            Vector3 position = Position(local);
            Quaternion rotation = Rotation(local);
            Vector3 scale = Scale(local);
            if (!Finite(position) || !Finite(scale) || !Finite(rotation))
                return false;
            target.localPosition = position;
            target.localRotation = rotation;
            target.localScale = scale;
            error = MatrixError(target.localToWorldMatrix, world);
            return error <= tolerance;
        }

        public static float MatrixError(Matrix4x4 a, Matrix4x4 b)
        {
            float maximum = 0f;
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    maximum = Mathf.Max(maximum, Mathf.Abs(a[row, column] - b[row, column]));
            return maximum;
        }

        public static Vector3 TransformNormal(Matrix4x4 delta, Vector3 normal)
        {
            return TransformNormalWithInverseTranspose(delta.inverse.transpose, normal);
        }

        public static Vector3 TransformNormalWithInverseTranspose(Matrix4x4 inverseTranspose, Vector3 normal)
        {
            Vector3 transformed = inverseTranspose.MultiplyVector(normal);
            return transformed.sqrMagnitude > Epsilon ? transformed.normalized : normal.normalized;
        }

        public static Vector3 TransformDirection(Matrix4x4 delta, Vector3 direction)
        {
            Vector3 transformed = delta.MultiplyVector(direction);
            return transformed.sqrMagnitude > Epsilon ? transformed.normalized : direction.normalized;
        }

        public static float ScaleRatio(Matrix4x4 previous, Matrix4x4 current)
        {
            Vector3 a = Scale(previous);
            Vector3 b = Scale(current);
            float result = 1f;
            result = Mathf.Max(result, Ratio(a.x, b.x));
            result = Mathf.Max(result, Ratio(a.y, b.y));
            result = Mathf.Max(result, Ratio(a.z, b.z));
            return result;
        }

        private static float Ratio(float a, float b)
        {
            a = Mathf.Abs(a);
            b = Mathf.Abs(b);
            if (a <= Epsilon || b <= Epsilon)
                return float.MaxValue;
            return Mathf.Max(a / b, b / a);
        }

        private static Vector3 Column(Matrix4x4 matrix, int column)
        {
            Vector4 value = matrix.GetColumn(column);
            return new Vector3(value.x, value.y, value.z);
        }

        private static bool Finite(Vector3 value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z);
        }

        private static bool Finite(Quaternion value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z) && Finite(value.w);
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
