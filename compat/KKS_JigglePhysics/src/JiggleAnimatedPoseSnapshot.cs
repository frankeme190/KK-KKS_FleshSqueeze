using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
        // Keeps the final animated pose immutable while a Blender logical frame is solved.
        // The layout is compiled at bind time so the simulation hot path only walks contiguous arrays.
    internal sealed class JiggleAnimatedPoseSnapshot
    {
        internal struct LocalPose
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
            public Matrix4x4 ExactWorld;
        }

        private readonly Dictionary<Transform, int> _indices = new Dictionary<Transform, int>();
        private Transform[] _transforms = new Transform[0];
        private int[] _parentIndices = new int[0];
        private LocalPose[] _current = new LocalPose[0];
        private Matrix4x4[] _working = new Matrix4x4[0];
        private Transform _root;
        private int _rootIndex = -1;

        public Matrix4x4 RootWorldMatrix { get; private set; }
        public Matrix4x4 RootWorldToLocalMatrix { get; private set; }
        public Quaternion RootRotation { get; private set; }
        public bool LayoutChanged { get; private set; }

        public void Capture(Transform root)
        {
            LayoutChanged = false;
            if (root == null)
            {
                _root = null;
                _indices.Clear();
                _transforms = new Transform[0];
                _parentIndices = new int[0];
                _current = new LocalPose[0];
                _working = new Matrix4x4[0];
                _rootIndex = -1;
                SetRoot(Matrix4x4.identity);
                return;
            }

            if (_root != root || _rootIndex < 0 || !IsLayoutValid())
            {
                BuildFullLayout(root);
                LayoutChanged = true;
            }
            _root = root;

            for (int i = 0; i < _transforms.Length; i++)
            {
                Transform transform = _transforms[i];
                LocalPose current = new LocalPose
                {
                    Position = transform.localPosition,
                    Rotation = transform.localRotation,
                    Scale = transform.localScale,
                    ExactWorld = transform.localToWorldMatrix
                };
                _current[i] = current;
                _working[i] = current.ExactWorld;
            }
            SetRoot(_rootIndex >= 0 ? _working[_rootIndex] : Matrix4x4.identity);
        }

        // Call after topology construction. Required transforms are expanded to their root ancestors.
        public void ConfigureRequiredTransforms(Transform root, ICollection<Transform> requiredTransforms)
        {
            if (root == null)
            {
                Capture(null);
                return;
            }

            HashSet<Transform> required = new HashSet<Transform>();
            required.Add(root);
            if (requiredTransforms != null)
            {
                foreach (Transform transform in requiredTransforms)
                {
                    Transform current = transform;
                    while (current != null)
                    {
                        required.Add(current);
                        if (current == root)
                            break;
                        current = current.parent;
                    }
                }
            }

            List<Transform> ordered = new List<Transform>(required.Count);
            List<int> parents = new List<int>(required.Count);
            BuildRequiredLayout(root, -1, required, ordered, parents);
            ApplyLayout(root, ordered, parents);
        }

        public void UseCurrentPose()
        {
            for (int i = 0; i < _current.Length; i++)
                _working[i] = _current[i].ExactWorld;
        }

        public bool TryGetLocalPose(int index, out LocalPose pose)
        {
            pose = index >= 0 && index < _current.Length ? _current[index] : new LocalPose();
            return index >= 0 && index < _current.Length;
        }

        public int GetIndex(Transform transform)
        {
            int index;
            return transform != null && _indices.TryGetValue(transform, out index) ? index : -1;
        }

        public Matrix4x4 GetWorldMatrix(int index)
        {
            return index >= 0 && index < _working.Length ? _working[index] : Matrix4x4.identity;
        }

        public Matrix4x4 GetWorldMatrix(Transform transform)
        {
            int index = GetIndex(transform);
            return index >= 0 ? _working[index] : (transform != null ? transform.localToWorldMatrix : Matrix4x4.identity);
        }

        public Vector3 GetPosition(int index) { return JiggleMatrixUtil.Position(GetWorldMatrix(index)); }
        public Vector3 GetPosition(Transform transform) { return JiggleMatrixUtil.Position(GetWorldMatrix(transform)); }
        public Quaternion GetRotation(int index) { return JiggleMatrixUtil.Rotation(GetWorldMatrix(index)); }
        public Vector3 GetScale(int index) { return JiggleMatrixUtil.Scale(GetWorldMatrix(index)); }
        public Vector3 GetScale(Transform transform) { return JiggleMatrixUtil.Scale(GetWorldMatrix(transform)); }
        public Vector3 WorldToRootPoint(Vector3 world) { return RootWorldToLocalMatrix.MultiplyPoint3x4(world); }
        public Vector3 RootToWorldPoint(Vector3 local) { return RootWorldMatrix.MultiplyPoint3x4(local); }

        private bool IsLayoutValid()
        {
            if (_transforms.Length == 0 || _rootIndex < 0 || _transforms[_rootIndex] != _root)
                return false;
            for (int i = 0; i < _transforms.Length; i++)
            {
                Transform transform = _transforms[i];
                if (transform == null)
                    return false;
                int parentIndex = _parentIndices[i];
                if (parentIndex >= 0 && transform.parent != _transforms[parentIndex])
                    return false;
            }
            return true;
        }

        private void BuildFullLayout(Transform root)
        {
            List<Transform> ordered = new List<Transform>();
            List<int> parents = new List<int>();
            BuildFullLayoutRecursive(root, -1, ordered, parents);
            ApplyLayout(root, ordered, parents);
        }

        private void BuildFullLayoutRecursive(Transform transform, int parentIndex, List<Transform> ordered, List<int> parents)
        {
            int index = ordered.Count;
            ordered.Add(transform);
            parents.Add(parentIndex);
            for (int i = 0; i < transform.childCount; i++)
                BuildFullLayoutRecursive(transform.GetChild(i), index, ordered, parents);
        }

        private void BuildRequiredLayout(
            Transform transform,
            int parentIndex,
            HashSet<Transform> required,
            List<Transform> ordered,
            List<int> parents)
        {
            if (!required.Contains(transform))
                return;
            int index = ordered.Count;
            ordered.Add(transform);
            parents.Add(parentIndex);
            for (int i = 0; i < transform.childCount; i++)
                BuildRequiredLayout(transform.GetChild(i), index, required, ordered, parents);
        }

        private void ApplyLayout(Transform root, List<Transform> ordered, List<int> parents)
        {
            _root = root;
            _indices.Clear();
            _transforms = ordered.ToArray();
            _parentIndices = parents.ToArray();
            _current = new LocalPose[_transforms.Length];
            _working = new Matrix4x4[_transforms.Length];
            _rootIndex = -1;
            for (int i = 0; i < _transforms.Length; i++)
            {
                _indices[_transforms[i]] = i;
                if (_transforms[i] == root)
                    _rootIndex = i;
            }
        }

        private void SetRoot(Matrix4x4 rootWorld)
        {
            RootWorldMatrix = rootWorld;
            RootWorldToLocalMatrix = rootWorld.inverse;
            RootRotation = JiggleMatrixUtil.Rotation(rootWorld);
        }
    }
}
