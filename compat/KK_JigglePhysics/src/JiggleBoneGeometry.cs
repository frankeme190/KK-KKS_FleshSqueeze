using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleBoneGeometry
    {
        private const float MinimumLength = 0.01f;
        private readonly Transform _characterRoot;
        private readonly JiggleAnimatedPoseSnapshot _snapshot;
        private int _boneSnapshotIndex = -1;
        private int _parentSnapshotIndex = -1;
        private int[] _childSnapshotIndices = new int[0];
        private Transform[] _childTransforms = new Transform[0];
        private int[] _tailChildSnapshotIndices = new int[0];
        private Transform[] _tailChildTransforms = new Transform[0];
        private Vector3 _boundLocalTailOffset = Vector3.up * MinimumLength * 2f;
        private bool _averageTailChildren;
        private string _descriptorWarning = string.Empty;

        public readonly Transform Bone;
        public readonly JiggleBoneSettings Settings;
        public string Warning { get; private set; }

        public JiggleBoneGeometry(
            Transform characterRoot,
            Transform bone,
            JiggleBoneSettings settings,
            JiggleAnimatedPoseSnapshot snapshot)
        {
            _characterRoot = characterRoot;
            Bone = bone;
            Settings = settings;
            _snapshot = snapshot;
            BindSnapshotIndices();
            BindLocalTailFallback();
        }

        public void BindSnapshotIndices()
        {
            _boneSnapshotIndex = _snapshot.GetIndex(Bone);
            _parentSnapshotIndex = Bone != null ? _snapshot.GetIndex(Bone.parent) : -1;
            if (Bone == null || Bone.childCount == 0)
            {
                _childSnapshotIndices = new int[0];
                _childTransforms = new Transform[0];
                return;
            }
            int usableCount = 0;
            for (int i = 0; i < Bone.childCount; i++)
                if (Bone.GetChild(i).GetComponent<JiggleProxyMarker>() == null)
                    usableCount++;
            _childSnapshotIndices = new int[usableCount];
            _childTransforms = new Transform[usableCount];
            int target = 0;
            for (int i = 0; i < Bone.childCount; i++)
            {
                Transform child = Bone.GetChild(i);
                if (child.GetComponent<JiggleProxyMarker>() == null)
                {
                    _childTransforms[target] = child;
                    _childSnapshotIndices[target++] = _snapshot.GetIndex(child);
                }
            }
            BindTailChildSnapshotIndices();
        }

        public void ConfigureTailDescriptor(IList<Transform> simulationChildren)
        {
            BindLocalTailFallback();
            _tailChildTransforms = new Transform[0];
            _tailChildSnapshotIndices = new int[0];
            _averageTailChildren = false;
            _descriptorWarning = string.Empty;

            JiggleTailMode mode = Settings != null ? Settings.TailMode : JiggleTailMode.Auto;
            if (mode == JiggleTailMode.Custom)
                return;
            if (mode == JiggleTailMode.ParentDirection)
            {
                _descriptorWarning = "Tail direction was inferred in bone-local space at bind time.";
                return;
            }

            if (mode == JiggleTailMode.Auto && simulationChildren != null && simulationChildren.Count > 1)
            {
                BindTailChildren(simulationChildren, true);
                _descriptorWarning = "Multiple simulated child branches; a stable average tail is used.";
                return;
            }
            if (mode == JiggleTailMode.Auto && simulationChildren != null && simulationChildren.Count == 1)
            {
                BindTailChildren(simulationChildren, false);
                return;
            }

            int selected = FindNearestUsableChild();
            if (selected >= 0)
            {
                BindTailChildren(new[] { _childTransforms[selected] }, false);
                if (_childTransforms.Length > 1)
                    _descriptorWarning = "Multiple child bones; the bind-time nearest child is locked as the tail.";
                return;
            }

            _descriptorWarning = mode == JiggleTailMode.Child
                ? "No usable child bone; a bind-time local tail direction is used."
                : "Leaf tail uses a bind-time bone-local direction.";
        }

        public void AppendSnapshotTransforms(System.Collections.Generic.ICollection<Transform> transforms)
        {
            if (transforms == null || Bone == null)
                return;
            transforms.Add(Bone);
            if (Bone.parent != null)
                transforms.Add(Bone.parent);
            for (int i = 0; i < Bone.childCount; i++)
            {
                Transform child = Bone.GetChild(i);
                if (child.GetComponent<JiggleProxyMarker>() == null)
                    transforms.Add(child);
            }
        }

        public Vector3 HeadWorld
        {
            get { return Bone != null ? GetBonePosition() : Vector3.zero; }
        }

        public Vector3 TailWorld
        {
            get
            {
                Warning = string.Empty;
                if (Bone == null)
                    return Vector3.zero;

                Vector3 direction;
                float length;
                JiggleTailMode mode = Settings != null ? Settings.TailMode : JiggleTailMode.Auto;
                if (mode == JiggleTailMode.Custom)
                {
                    Matrix4x4 boneMatrix = GetBoneWorldMatrix();
                    direction = boneMatrix.MultiplyVector(new Vector3(
                        Settings.TailDirectionX,
                        Settings.TailDirectionY,
                        Settings.TailDirectionZ));
                    length = Settings.TailLength;
                    if (direction.sqrMagnitude < 0.0000001f || length <= 0f)
                    {
                        Warning = "Invalid custom tail; using automatic inference.";
                        return ResolveBoundLocalTail();
                    }
                    return HeadWorld + direction.normalized * length;
                }
                Warning = _descriptorWarning;
                return _tailChildTransforms.Length > 0
                    ? ResolveBoundChildTail()
                    : ResolveBoundLocalTail();
            }
        }

        public bool ResolveConnected(JiggleBoneGeometry parentGeometry)
        {
            if (Settings != null && Settings.Connected == JiggleAutoBool.ForceOn)
                return true;
            if (Settings != null && Settings.Connected == JiggleAutoBool.ForceOff)
                return false;
            if (parentGeometry == null || _characterRoot == null)
                return false;
            Vector3 childHead = _snapshot.WorldToRootPoint(HeadWorld);
            Vector3 parentTail = _snapshot.WorldToRootPoint(parentGeometry.TailWorld);
            return (childHead - parentTail).sqrMagnitude <= 0.000001f;
        }

        public bool ResolveInheritRotation()
        {
            if (Settings != null && Settings.InheritRotation == JiggleAutoBool.ForceOff)
                return false;
            return true;
        }

        private void BindTailChildren(IList<Transform> children, bool average)
        {
            int count = 0;
            for (int i = 0; i < children.Count; i++)
                if (children[i] != null)
                    count++;
            _tailChildTransforms = new Transform[count];
            int target = 0;
            for (int i = 0; i < children.Count; i++)
            {
                Transform child = children[i];
                if (child != null)
                    _tailChildTransforms[target++] = child;
            }
            _averageTailChildren = average && count > 1;
            BindTailChildSnapshotIndices();
        }

        private void BindTailChildSnapshotIndices()
        {
            _tailChildSnapshotIndices = new int[_tailChildTransforms.Length];
            for (int i = 0; i < _tailChildTransforms.Length; i++)
                _tailChildSnapshotIndices[i] = _snapshot.GetIndex(_tailChildTransforms[i]);
        }

        private void BindLocalTailFallback()
        {
            if (Bone == null)
                return;
            Matrix4x4 boneWorld = GetBoneWorldMatrix();
            Vector3 head = JiggleMatrixUtil.Position(boneWorld);
            Vector3 worldOffset = _parentSnapshotIndex >= 0
                ? head - _snapshot.GetPosition(_parentSnapshotIndex)
                : boneWorld.MultiplyVector(Vector3.up);
            if (worldOffset.sqrMagnitude < MinimumLength * MinimumLength)
            {
                worldOffset = boneWorld.MultiplyVector(Vector3.up);
                if (worldOffset.sqrMagnitude < 0.0000001f)
                    worldOffset = Vector3.up;
                worldOffset = worldOffset.normalized
                    * Mathf.Max(MinimumLength * 2f, Settings != null ? Settings.TailLength : 0f);
            }
            Vector3 localOffset = boneWorld.inverse.MultiplyVector(worldOffset);
            _boundLocalTailOffset = localOffset.sqrMagnitude > 0.0000001f
                ? localOffset
                : Vector3.up * MinimumLength * 2f;
        }

        private int FindNearestUsableChild()
        {
            int selected = -1;
            float nearestDistance = float.MaxValue;
            Vector3 head = HeadWorld;
            for (int i = 0; i < _childTransforms.Length; i++)
            {
                Vector3 offset = GetChildPosition(i) - head;
                float distance = offset.sqrMagnitude;
                if (distance > 0.0000001f && distance < nearestDistance)
                {
                    selected = i;
                    nearestDistance = distance;
                }
            }
            return selected;
        }

        private Vector3 ResolveBoundLocalTail()
        {
            Matrix4x4 boneWorld = GetBoneWorldMatrix();
            Vector3 offset = boneWorld.MultiplyVector(_boundLocalTailOffset);
            if (offset.sqrMagnitude < 0.0000001f)
                offset = boneWorld.MultiplyVector(Vector3.up);
            if (offset.sqrMagnitude < 0.0000001f)
                offset = Vector3.up * MinimumLength * 2f;
            return HeadWorld + offset;
        }

        private Vector3 ResolveBoundChildTail()
        {
            Vector3 head = HeadWorld;
            if (!_averageTailChildren)
            {
                Vector3 position = GetTailChildPosition(0);
                return (position - head).sqrMagnitude > 0.0000001f
                    ? position
                    : ResolveBoundLocalTail();
            }

            Vector3 directionSum = Vector3.zero;
            float lengthSum = 0f;
            int count = 0;
            for (int i = 0; i < _tailChildTransforms.Length; i++)
            {
                Vector3 offset = GetTailChildPosition(i) - head;
                float length = offset.magnitude;
                if (length <= 0.0001f)
                    continue;
                directionSum += offset / length;
                lengthSum += length;
                count++;
            }
            if (count == 0 || directionSum.sqrMagnitude < 0.0000001f)
                return ResolveBoundLocalTail();
            return head + directionSum.normalized * (lengthSum / count);
        }

        private Matrix4x4 GetBoneWorldMatrix()
        {
            return _boneSnapshotIndex >= 0
                ? _snapshot.GetWorldMatrix(_boneSnapshotIndex)
                : _snapshot.GetWorldMatrix(Bone);
        }

        private Vector3 GetBonePosition()
        {
            return JiggleMatrixUtil.Position(GetBoneWorldMatrix());
        }

        private Vector3 GetChildPosition(int index)
        {
            if (index < 0 || index >= _childSnapshotIndices.Length)
                return Vector3.zero;
            int snapshotIndex = _childSnapshotIndices[index];
            return snapshotIndex >= 0
                ? _snapshot.GetPosition(snapshotIndex)
                : _snapshot.GetPosition(_childTransforms[index]);
        }

        private Vector3 GetTailChildPosition(int index)
        {
            if (index < 0 || index >= _tailChildTransforms.Length)
                return Vector3.zero;
            int snapshotIndex = _tailChildSnapshotIndices[index];
            return snapshotIndex >= 0
                ? _snapshot.GetPosition(snapshotIndex)
                : _snapshot.GetPosition(_tailChildTransforms[index]);
        }
    }
}
