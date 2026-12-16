using UnityEngine;

namespace KksJigglePhysics
{
    internal enum JiggleColliderShape { Unknown, Sphere, Capsule, Box }

    // Prepared once per sampled collider/ratio; particle queries reuse the same geometry.
    internal struct JiggleCollisionGeometry
    {
        private JiggleColliderShape _shape;
        private Matrix4x4 _matrix, _inverse;
        private Vector3 _center, _size, _a, _b, _fallback;
        private float _radius;

        public void Prepare(JiggleColliderShape shape, Matrix4x4 matrix, Vector3 localCenter,
            Vector3 size, float radius, float height, int direction)
        {
            _shape = shape;
            _matrix = matrix;
            _center = shape == JiggleColliderShape.Box ? localCenter : matrix.MultiplyPoint3x4(localCenter);
            _size = size;
            _fallback = matrix.MultiplyVector(Vector3.up);
            if (shape == JiggleColliderShape.Box)
                _inverse = matrix.inverse;
            if (shape == JiggleColliderShape.Sphere || shape == JiggleColliderShape.Capsule)
            {
                Vector3 scale = JiggleMatrixUtil.Scale(matrix);
                _radius = radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            }
            if (shape == JiggleColliderShape.Capsule)
            {
                Vector3 axis = direction == 0 ? Vector3.right : direction == 2 ? Vector3.forward : Vector3.up;
                float halfLine = Mathf.Max(0f, height * 0.5f - radius);
                _a = matrix.MultiplyPoint3x4(localCenter - axis * halfLine);
                _b = matrix.MultiplyPoint3x4(localCenter + axis * halfLine);
            }
        }

        public Vector3 ClosestPoint(Vector3 point)
        {
            switch (_shape)
            {
                case JiggleColliderShape.Sphere: return JiggleCollisionMath.ClosestPointSphere(point, _center, _radius);
                case JiggleColliderShape.Capsule: return JiggleCollisionMath.ClosestPointCapsule(point, _a, _b, _radius);
                case JiggleColliderShape.Box: return JiggleCollisionMath.ClosestPointBox(point, _matrix, _inverse, _center, _size);
                default: return point;
            }
        }

        public bool TryProjectOutside(Vector3 point, float particleRadius, out Vector3 projected)
        {
            switch (_shape)
            {
                case JiggleColliderShape.Sphere:
                    return JiggleCollisionMath.ProjectOutsideSphere(point, _center, _radius, particleRadius, _fallback, out projected);
                case JiggleColliderShape.Capsule:
                    return JiggleCollisionMath.ProjectOutsideCapsule(point, _a, _b, _radius, particleRadius, _fallback, out projected);
                case JiggleColliderShape.Box:
                    return JiggleCollisionMath.ProjectOutsideBox(point, _matrix, _inverse, _center, _size, particleRadius, out projected);
                default: projected = point; return false;
            }
        }
    }
}
