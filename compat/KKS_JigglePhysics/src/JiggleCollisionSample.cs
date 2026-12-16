using UnityEngine;

namespace KksJigglePhysics
{
    // Immutable-at-step collider geometry. Real colliders are never moved by Jiggle.
    internal sealed class JiggleCollisionSample
    {
        private Collider _source;
        private Collider _previousSource;
        private Vector3 _previousPosition;
        private Quaternion _previousRotation;
        private Vector3 _previousScale;
        private Vector3 _currentPosition;
        private Quaternion _currentRotation;
        private Vector3 _currentScale;
        private Vector3 _localCenter;
        private Vector3 _localSize;
        private Vector3 _previousLocalCenter;
        private Vector3 _previousLocalSize;
        private int _capsuleDirection;
        private float _radius;
        private float _height;
        private float _previousRadius;
        private float _previousHeight;
        private JiggleColliderShape _shape;
        private JiggleCollisionGeometry _geometry;
        private float _geometryRatio = float.NaN;

        public Collider Source { get { return _source; } }
        public bool IsMarked { get; private set; }
        public bool IsMeshFallback { get; private set; }
        public bool IsEnabled { get; private set; }
        public bool HasNonUniformScale { get; private set; }

        public void Capture(Collider collider, bool resetHistory)
        {
            bool sameCollider = !resetHistory && collider == _previousSource;
            _source = collider;
            _previousSource = collider;
            _geometryRatio = float.NaN;
            _shape = JiggleColliderShape.Unknown;
            IsMarked = IsMarkedCollider(collider);
            IsMeshFallback = collider is MeshCollider;
            IsEnabled = collider != null && collider.enabled && collider.gameObject.activeInHierarchy;
            if (collider == null)
                return;

            Transform transform = collider.transform;
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            Vector3 scale = transform.lossyScale;
            if (sameCollider)
            {
                _previousPosition = _currentPosition;
                _previousRotation = _currentRotation;
                _previousScale = _currentScale;
            }
            else
            {
                _previousPosition = position;
                _previousRotation = rotation;
                _previousScale = scale;
            }
            _currentPosition = position;
            _currentRotation = rotation;
            _currentScale = scale;
            HasNonUniformScale = !Mathf.Approximately(Mathf.Abs(scale.x), Mathf.Abs(scale.y))
                || !Mathf.Approximately(Mathf.Abs(scale.y), Mathf.Abs(scale.z));

            SphereCollider sphere = collider as SphereCollider;
            if (sphere != null)
            {
                _shape = JiggleColliderShape.Sphere;
                _previousLocalCenter = sameCollider ? _localCenter : sphere.center;
                _previousRadius = sameCollider ? _radius : sphere.radius;
                _localCenter = sphere.center;
                _radius = sphere.radius;
                return;
            }
            CapsuleCollider capsule = collider as CapsuleCollider;
            if (capsule != null)
            {
                _shape = JiggleColliderShape.Capsule;
                _previousLocalCenter = sameCollider ? _localCenter : capsule.center;
                _previousRadius = sameCollider ? _radius : capsule.radius;
                _previousHeight = sameCollider ? _height : capsule.height;
                _localCenter = capsule.center;
                _radius = capsule.radius;
                _height = capsule.height;
                _capsuleDirection = capsule.direction;
                return;
            }
            BoxCollider box = collider as BoxCollider;
            if (box != null)
            {
                _shape = JiggleColliderShape.Box;
                _previousLocalCenter = sameCollider ? _localCenter : box.center;
                _previousLocalSize = sameCollider ? _localSize : box.size;
                _localCenter = box.center;
                _localSize = box.size;
            }
        }

        public Vector3 ClosestPoint(Vector3 point, float ratio)
        {
            if (!IsEnabled || _source == null)
                return point;
            if (_shape == JiggleColliderShape.Unknown)
                return _source.ClosestPoint(point);
            PrepareGeometry(ratio);
            return _geometry.ClosestPoint(point);
        }

        public bool TryProjectOutside(Vector3 point, float particleRadius, float ratio, out Vector3 projected)
        {
            projected = point;
            if (!IsEnabled || _source == null || particleRadius <= 0f)
                return false;
            if (_shape == JiggleColliderShape.Unknown)
            {
                Vector3 closest = _source.ClosestPoint(point);
                Vector3 offset = point - closest;
                float distance = offset.magnitude;
                if (distance <= 0.000001f || distance >= particleRadius)
                    return false;
                projected = closest + offset / distance * particleRadius;
                return true;
            }

            PrepareGeometry(ratio);
            return _geometry.TryProjectOutside(point, particleRadius, out projected);
        }

        private Matrix4x4 MatrixAt(float ratio)
        {
            ratio = Mathf.Clamp01(ratio);
            return Matrix4x4.TRS(
                Vector3.Lerp(_previousPosition, _currentPosition, ratio),
                Quaternion.Slerp(_previousRotation, _currentRotation, ratio),
                Vector3.Lerp(_previousScale, _currentScale, ratio));
        }

        private void PrepareGeometry(float ratio)
        {
            ratio = Mathf.Clamp01(ratio);
            if (_geometryRatio == ratio)
                return;
            _geometry.Prepare(_shape, MatrixAt(ratio),
                Vector3.Lerp(_previousLocalCenter, _localCenter, ratio),
                Vector3.Lerp(_previousLocalSize, _localSize, ratio),
                Mathf.Lerp(_previousRadius, _radius, ratio),
                Mathf.Lerp(_previousHeight, _height, ratio), _capsuleDirection);
            _geometryRatio = ratio;
        }

        private static bool IsMarkedCollider(Collider collider)
        {
            string name = collider != null && collider.gameObject != null ? collider.gameObject.name : string.Empty;
            return name.IndexOf("Softbody Collider", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Jiggle Collider", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Navigation ", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
