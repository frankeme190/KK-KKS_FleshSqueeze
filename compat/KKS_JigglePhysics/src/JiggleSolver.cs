using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleSolver
    {
        private readonly List<JiggleParticle> _particles = new List<JiggleParticle>();
        private readonly Collider[] _colliders = new Collider[256];
        private readonly JiggleCollisionSample[] _collisionSamples = new JiggleCollisionSample[256];
        private readonly JiggleCollisionSample[] _eligibleCollisionSamples = new JiggleCollisionSample[256];
        private Vector3 _gravity = new Vector3(0f, -9.81f, 0f);
        private bool _onlyMarkedColliders = true;
        private int _layerMask = -1;
        private bool _windEnabled;
        private Vector3 _windDirection = Vector3.right;
        private float _windSpeed = 0.5f;
        private float _windTurbulence = 2f;
        private float _windEvolutionSpeed = 0.1f;
        private bool _initialized;
        private int _nextColliderRefreshFrame;
        private int _colliderCount;
        private int _eligibleColliderCount;
        private float _collisionRatio = 1f;
        private int _meshColliderFallbackCount;
        private int _nonUniformColliderCount;
        private Quaternion[] _rollingErrorScratch = new Quaternion[0];

        public IList<JiggleParticle> Particles { get { return _particles; } }
        public int Count { get { return _particles.Count; } }
        public int ColliderCount { get { return _eligibleColliderCount; } }
        public int MeshColliderFallbackCount { get { return _meshColliderFallbackCount; } }
        public int NonUniformColliderCount { get { return _nonUniformColliderCount; } }

        public void SetParticles(List<JiggleParticle> particles)
        {
            _particles.Clear();
            if (particles != null)
                _particles.AddRange(particles);
            if (_rollingErrorScratch.Length < _particles.Count)
                _rollingErrorScratch = new Quaternion[_particles.Count];
            _initialized = false;
        }

        public void Configure(
            Vector3 gravity,
            bool onlyMarkedColliders,
            int layerMask,
            bool windEnabled,
            Vector3 windDirection,
            float windSpeed,
            float windTurbulence,
            float windEvolutionSpeed)
        {
            _gravity = gravity;
            _onlyMarkedColliders = onlyMarkedColliders;
            _layerMask = layerMask;
            _windEnabled = windEnabled;
            _windDirection = windDirection;
            _windSpeed = Mathf.Max(0f, windSpeed);
            _windTurbulence = Mathf.Max(0f, windTurbulence);
            _windEvolutionSpeed = Mathf.Max(0f, windEvolutionSpeed);
        }

        public void Reset()
        {
            for (int i = 0; i < _particles.Count; i++)
                _particles[i].ReadAnimated(true);
            for (int i = 0; i < _particles.Count; i++)
                _particles[i].ApplyPose();
            _initialized = true;
        }

        public void PrepareFrame()
        {
            if (!_initialized)
                Reset();
            ReadAnimatedPose(false);
        }

        public void ReadAnimatedPose(bool reset)
        {
            if (!_initialized && !reset)
                Reset();
            for (int i = 0; i < _particles.Count; i++)
                _particles[i].ReadAnimated(reset);
        }

        public void RefreshOutputPose(bool preserveRollingState)
        {
            if (preserveRollingState)
                for (int i = 0; i < _particles.Count; i++)
                    _rollingErrorScratch[i] = _particles[i].RollingError;
            for (int i = 0; i < _particles.Count; i++)
                _particles[i].ApplyPose();
            if (preserveRollingState)
                for (int i = 0; i < _particles.Count; i++)
                    _particles[i].RollingError = _rollingErrorScratch[i];
        }

        public void Step(float dt, long logicalFrameIndex)
        {
            if (_particles.Count == 0)
                return;
            if (!_initialized)
                Reset();

            float dt2 = dt * dt;
            float evolution = _windEvolutionSpeed > 0f ? logicalFrameIndex * _windEvolutionSpeed : 0f;
            for (int i = 0; i < _particles.Count; i++)
            {
                JiggleParticle particle = _particles[i];
                Vector3 wind = _windEnabled && _windSpeed > 0f
                    ? JiggleWind.GetForce(particle.Position, _windDirection, _windSpeed, _windTurbulence, evolution)
                    : Vector3.zero;
                particle.Integrate(dt2, _gravity, wind);
            }
            for (int i = 0; i < _particles.Count; i++)
                _particles[i].Constrain(
                    _eligibleCollisionSamples,
                    _eligibleColliderCount,
                    _collisionRatio);
            for (int i = 0; i < _particles.Count; i++)
                _particles[i].FinishStep();
        }

        public bool PrepareColliders(bool forceRefresh, bool resetHistory)
        {
            if (!forceRefresh && Time.frameCount < _nextColliderRefreshFrame)
                return false;
            _nextColliderRefreshFrame = forceRefresh ? Time.frameCount : Time.frameCount + 30;
            Vector3 center = Vector3.zero;
            for (int i = 0; i < _particles.Count; i++)
                center += _particles[i].Position;
            if (_particles.Count > 0)
                center /= _particles.Count;
            float radius = 1f;
            for (int i = 0; i < _particles.Count; i++)
                radius = Mathf.Max(radius, Vector3.Distance(center, _particles[i].Position) + _particles[i].Settings.CollisionRadius);
            _colliderCount = Physics.OverlapSphereNonAlloc(
                center,
                radius + 1f,
                _colliders,
                _layerMask,
                QueryTriggerInteraction.Collide);
            SortColliders(_colliderCount);
            _meshColliderFallbackCount = 0;
            _nonUniformColliderCount = 0;
            for (int i = 0; i < _colliderCount; i++)
            {
                if (_collisionSamples[i] == null)
                    _collisionSamples[i] = new JiggleCollisionSample();
                _collisionSamples[i].Capture(_colliders[i], resetHistory);
            }
            for (int i = _colliderCount; i < _colliders.Length; i++)
                _colliders[i] = null;
            RebuildEligibleColliders();
            return true;
        }

        public void SetCollisionInterpolation(float ratio) { _collisionRatio = Mathf.Clamp01(ratio); }

        public void RefreshCurrentColliderTransforms()
        {
            for (int i = 0; i < _colliderCount; i++)
                if (_collisionSamples[i] != null && _colliders[i] != null)
                    _collisionSamples[i].Capture(_colliders[i], false);
            RebuildEligibleColliders();
        }

        private void RebuildEligibleColliders()
        {
            _eligibleColliderCount = 0;
            _meshColliderFallbackCount = 0;
            _nonUniformColliderCount = 0;
            for (int i = 0; i < _colliderCount; i++)
            {
                JiggleCollisionSample sample = _collisionSamples[i];
                if (sample == null || !JiggleCollisionMath.IsEligible(
                    sample.IsEnabled, sample.IsMarked, _onlyMarkedColliders))
                    continue;
                _eligibleCollisionSamples[_eligibleColliderCount++] = sample;
                if (sample.IsMeshFallback)
                    _meshColliderFallbackCount++;
                if (sample.HasNonUniformScale)
                    _nonUniformColliderCount++;
            }
            for (int i = _eligibleColliderCount; i < _eligibleCollisionSamples.Length; i++)
                _eligibleCollisionSamples[i] = null;
        }

        private void SortColliders(int count)
        {
            for (int i = 1; i < count; i++)
            {
                Collider value = _colliders[i];
                int id = value != null ? value.GetInstanceID() : int.MaxValue;
                int j = i - 1;
                while (j >= 0)
                {
                    Collider previous = _colliders[j];
                    int previousId = previous != null ? previous.GetInstanceID() : int.MaxValue;
                    if (previousId <= id)
                        break;
                    _colliders[j + 1] = previous;
                    j--;
                }
                _colliders[j + 1] = value;
            }
        }
    }
}
