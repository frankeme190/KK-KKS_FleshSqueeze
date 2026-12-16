using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleFastRig
    {
        private const float MatrixTolerance = 0.0001f;
        private readonly JiggleCharacterBinding _character;
        private readonly Dictionary<Transform, Transform> _cloneMap = new Dictionary<Transform, Transform>();
        private readonly Dictionary<Transform, int> _sourceIndices = new Dictionary<Transform, int>();
        private readonly List<Transform> _sourceOrder = new List<Transform>();
        private readonly List<Transform> _cloneOrder = new List<Transform>();
        private readonly List<int> _snapshotIndices = new List<int>();
        private readonly List<JiggleParticle> _sourceParticles = new List<JiggleParticle>();
        private readonly List<float> _matrixErrors = new List<float>();
        private readonly List<int> _parentIndices = new List<int>();
        private readonly List<bool> _needsWorldPose = new List<bool>();
        private readonly List<Matrix4x4> _parentInverses = new List<Matrix4x4>();
        private readonly List<bool> _inverseReady = new List<bool>();
        private GameObject _container;

        public float MaximumMatrixError { get; private set; }
        public string LastError { get; private set; }

        public JiggleFastRig(JiggleCharacterBinding character)
        {
            _character = character;
        }

        public Transform GetOrCreate(Transform source)
        {
            if (source == null)
                return null;
            EnsureContainer();
            Transform clone;
            if (_cloneMap.TryGetValue(source, out clone))
                return clone;

            Transform cloneParent = _container.transform;
            if (_character.Root != null && source != _character.Root.transform && source.parent != null)
                cloneParent = GetOrCreate(source.parent);
            GameObject cloneObject = new GameObject(source.name);
            cloneObject.hideFlags = HideFlags.HideAndDontSave;
            clone = cloneObject.transform;
            clone.SetParent(cloneParent, false);
            clone.localPosition = source.localPosition;
            clone.localRotation = source.localRotation;
            clone.localScale = source.localScale;
            _cloneMap[source] = clone;
            _sourceIndices[source] = _sourceOrder.Count;
            _sourceOrder.Add(source);
            _cloneOrder.Add(clone);
            _snapshotIndices.Add(_character.GetSnapshotIndex(source));
            JiggleParticle particle;
            _sourceParticles.Add(_character.TryGetParticle(source, out particle) ? particle : null);
            int parentIndex;
            if ((_character.Root != null && source == _character.Root.transform) || source.parent == null
                || !_sourceIndices.TryGetValue(source.parent, out parentIndex))
                parentIndex = -1;
            _parentIndices.Add(parentIndex);
            _needsWorldPose.Add(particle != null || (parentIndex >= 0 && _needsWorldPose[parentIndex]));
            _parentInverses.Add(Matrix4x4.identity);
            _inverseReady.Add(false);
            _matrixErrors.Add(0f);
            return clone;
        }

        public int GetSourceIndex(Transform source)
        {
            if (source == null)
                return -1;
            int index;
            return _sourceIndices.TryGetValue(source, out index) ? index : -1;
        }

        public Transform[] MapBones(Transform[] sourceBones)
        {
            if (sourceBones == null)
                return new Transform[0];
            Transform[] result = new Transform[sourceBones.Length];
            for (int i = 0; i < sourceBones.Length; i++)
                result[i] = GetOrCreate(sourceBones[i]);
            return result;
        }

        public bool ApplyPose()
        {
            MaximumMatrixError = 0f;
            LastError = string.Empty;
            for (int i = 0; i < _inverseReady.Count; i++)
                _inverseReady[i] = false;
            for (int i = 0; i < _sourceOrder.Count; i++)
            {
                Transform source = _sourceOrder[i];
                Transform clone = _cloneOrder[i];
                if (source == null || clone == null)
                    continue;
                float error;
                Matrix4x4 world = _character.GetOutputWorldMatrix(_snapshotIndices[i], _sourceParticles[i], source);
                bool exact = false;
                error = float.MaxValue;
                JiggleAnimatedPoseSnapshot.LocalPose local;
                if (!_needsWorldPose[i] && _character.TryGetAnimatedLocalPose(_snapshotIndices[i], out local))
                {
                    clone.localPosition = local.Position;
                    clone.localRotation = local.Rotation;
                    clone.localScale = local.Scale;
                    error = JiggleMatrixUtil.MatrixError(clone.localToWorldMatrix, world);
                    exact = error <= MatrixTolerance;
                }
                if (!exact)
                {
                    int parent = _parentIndices[i];
                    Matrix4x4 inverse;
                    if (parent >= 0)
                    {
                        if (!_inverseReady[parent])
                        {
                            // Cache the actual clone parent, never the requested simulated matrix.
                            _parentInverses[parent] = _cloneOrder[parent].worldToLocalMatrix;
                            _inverseReady[parent] = true;
                        }
                        inverse = _parentInverses[parent];
                    }
                    else
                        inverse = clone.parent != null ? clone.parent.worldToLocalMatrix : Matrix4x4.identity;
                    exact = JiggleMatrixUtil.TrySetWorldMatrix(clone, world, inverse, MatrixTolerance, out error);
                }
                MaximumMatrixError = Mathf.Max(MaximumMatrixError, error);
                _matrixErrors[i] = error;
                if (!exact && string.IsNullOrEmpty(LastError))
                    LastError = "FastRig cannot represent bone matrix "
                        + JiggleStudioAdapter.CanonicalPath(_character.Root.transform, source)
                        + " (error " + error.ToString("0.000000") + ").";
            }
            return string.IsNullOrEmpty(LastError);
        }

        public bool Validate(int[] sourceIndices, out float maximumError, out string error)
        {
            maximumError = 0f;
            error = string.Empty;
            if (sourceIndices == null)
                return true;
            for (int i = 0; i < sourceIndices.Length; i++)
            {
                int sourceIndex = sourceIndices[i];
                if (sourceIndex < 0 || sourceIndex >= _matrixErrors.Count)
                    continue;
                float value = _matrixErrors[sourceIndex];
                maximumError = Mathf.Max(maximumError, value);
                if (value > MatrixTolerance && string.IsNullOrEmpty(error))
                {
                    Transform bone = _sourceOrder[sourceIndex];
                    error = "FastRig cannot represent bone matrix "
                        + JiggleStudioAdapter.CanonicalPath(_character.Root.transform, bone)
                        + " (error " + value.ToString("0.000000") + ").";
                }
            }
            return string.IsNullOrEmpty(error);
        }

        public void Destroy()
        {
            if (_container != null)
                Object.Destroy(_container);
            _container = null;
            _cloneMap.Clear();
            _sourceIndices.Clear();
            _parentIndices.Clear();
            _needsWorldPose.Clear();
            _parentInverses.Clear();
            _inverseReady.Clear();
            _matrixErrors.Clear();
            _sourceOrder.Clear();
            _cloneOrder.Clear();
            _snapshotIndices.Clear();
            _sourceParticles.Clear();
            MaximumMatrixError = 0f;
            LastError = string.Empty;
        }

        private void EnsureContainer()
        {
            if (_container != null)
                return;
            _container = new GameObject("KKS Jiggle Shared FastRig " + _character.DisplayName);
            _container.hideFlags = HideFlags.HideAndDontSave;
            Transform root = _character.Root != null ? _character.Root.transform : null;
            _container.transform.SetParent(root != null ? root.parent : null, false);
            _container.transform.localPosition = Vector3.zero;
            _container.transform.localRotation = Quaternion.identity;
            _container.transform.localScale = Vector3.one;
        }
    }
}
