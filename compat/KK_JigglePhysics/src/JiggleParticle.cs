using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleParticle
    {
        private readonly Transform _characterRoot;
        private readonly JiggleAnimatedPoseSnapshot _snapshot;
        private int _boneSnapshotIndex = -1;

        public readonly Transform Bone;
        public readonly JiggleBoneGeometry Geometry;
        public readonly JiggleBoneSettings Settings;
        public readonly JiggleBoneSettings SourceSettings;
        public readonly JiggleParticleType ParticleType;
        public readonly bool Static;
        public JiggleParticle Parent;
        public readonly List<JiggleParticle> Children = new List<JiggleParticle>();
        public JiggleBoneMode Mode;
        public Vector3 Position;
        public Vector3 Previous;
        public Vector3 Working;
        public Vector3 Pose;
        public Vector3 ParentPose;
        public Vector3 RestPosePosition;
        public Vector3 DesiredConstrain;
        public Quaternion RollingError = Quaternion.identity;
        public float DesiredLengthToParent = 1f;
        public bool HadCollision;
        public Vector3 AnimatedPosition;
        public Quaternion AnimatedRotation;
        public Vector3 SimulatedPosition;
        public Quaternion SimulatedRotation;
        public Matrix4x4 AnimatedWorldMatrix = Matrix4x4.identity;
        public Matrix4x4 SimulatedWorldMatrix = Matrix4x4.identity;
        public int OutputCacheIndex = -1;

        public JiggleParticle(
            Transform characterRoot,
            Transform bone,
            JiggleBoneGeometry geometry,
            JiggleBoneSettings sourceSettings,
            JiggleBoneSettings effectiveSettings,
            JiggleParticleType particleType,
            JiggleBoneMode mode,
            bool isStatic,
            JiggleAnimatedPoseSnapshot snapshot)
        {
            _characterRoot = characterRoot;
            Bone = bone;
            Geometry = geometry;
            SourceSettings = sourceSettings;
            Settings = effectiveSettings;
            ParticleType = particleType;
            Mode = mode;
            Static = isStatic;
            _snapshot = snapshot;
            BindSnapshotIndex();
            ReadAnimated(true);
        }

        public void BindSnapshotIndex()
        {
            _boneSnapshotIndex = _snapshot.GetIndex(Bone);
        }

        public void SetParent(JiggleParticle parent)
        {
            Parent = parent;
            if (parent != null)
                parent.Children.Add(this);
        }

        public void ReadAnimated(bool reset)
        {
            if (Bone == null || Geometry == null)
                return;
            Vector3 head = Geometry.HeadWorld;
            Vector3 tail = Geometry.TailWorld;
            if (ParticleType == JiggleParticleType.BackProject)
            {
                Vector3 difference = SafeTailDifference(head - tail);
                Pose = head + difference;
                ParentPose = head + difference * 2f;
            }
            else if (ParticleType == JiggleParticleType.ForwardProject)
            {
                Pose = tail;
            }
            else
            {
                Pose = head;
            }
            if (Parent != null)
                ParentPose = Parent.Pose;
            DesiredLengthToParent = Mathf.Max(WorldMergeThreshold(), (Pose - ParentPose).magnitude);
            AnimatedWorldMatrix = _snapshot.GetWorldMatrix(_boneSnapshotIndex);
            AnimatedPosition = JiggleMatrixUtil.Position(AnimatedWorldMatrix);
            AnimatedRotation = JiggleMatrixUtil.Rotation(AnimatedWorldMatrix);
            Working = reset || ParticleType == JiggleParticleType.BackProject ? Pose : Position;
            if (reset)
            {
                Position = Pose;
                Previous = Pose;
                Working = Pose;
                RestPosePosition = Pose;
                DesiredConstrain = Pose;
                RollingError = Quaternion.identity;
                SimulatedPosition = AnimatedPosition;
                SimulatedRotation = AnimatedRotation;
                SimulatedWorldMatrix = AnimatedWorldMatrix;
            }
        }

        public void Integrate(float dt2, Vector3 gravity, Vector3 windForce)
        {
            if (Parent == null)
                return;
            JiggleBoneSettings settings = Parent.Parent != null ? Parent.Settings : Settings;
            Working = JiggleMath.Integrate(
                Position,
                Previous,
                Parent.Position,
                Parent.Previous,
                settings.AirDrag,
                settings.Friction,
                gravity,
                settings.Gravity,
                windForce,
                dt2);
        }

        public void Constrain(
            JiggleCollisionSample[] colliders,
            int colliderCount,
            float collisionRatio)
        {
            HadCollision = false;
            if (Parent == null)
                return;

            if (Parent.Parent == null)
            {
                DesiredConstrain = Working = Vector3.Lerp(
                    Working,
                    Pose,
                    Settings.RootElasticity * Settings.RootElasticity);
                Vector3 headToBack = Geometry.HeadWorld - Geometry.TailWorld;
                Parent.DesiredConstrain = DesiredConstrain + headToBack;
                return;
            }

            Vector3 forwardConstraint = ConstrainAngle();
            bool needsCollision = colliderCount > 0 && Parent.Settings.CollisionRadius > 0f;
            if (needsCollision)
                DesiredConstrain = SolveCollisions(DesiredConstrain, colliders, colliderCount, collisionRatio);

            float lengthElasticity = Parent.Settings.LengthElasticity * Parent.Settings.LengthElasticity;
            if (Geometry.ResolveConnected(Parent.Geometry))
                lengthElasticity = 1f;
            Vector3 difference = DesiredConstrain - Parent.DesiredConstrain;
            Vector3 direction = SafeDirection(difference, Pose - ParentPose);
            forwardConstraint = Vector3.Lerp(
                DesiredConstrain,
                Parent.DesiredConstrain + direction * DesiredLengthToParent,
                lengthElasticity);
            DesiredConstrain = forwardConstraint;

            if (!needsCollision
                || Parent.Settings.AngleElasticity == 1f && Parent.Settings.LengthElasticity == 1f)
            {
                Working = forwardConstraint;
                return;
            }

            if (Children.Count == 0)
            {
                Working = forwardConstraint;
                return;
            }

            JiggleParticle child = Children[0];
            float childLengthElasticity = Settings.LengthElasticity * Settings.LengthElasticity;
            if (child.Geometry.ResolveConnected(Geometry))
                childLengthElasticity = 1f;
            Vector3 backwardConstraint = JiggleMath.ConstrainBackward(
                Working,
                Parent.Working,
                Pose,
                ParentPose,
                child.Pose,
                child.Working,
                DesiredLengthToParent,
                child.DesiredLengthToParent,
                Parent.Settings.AngleElasticity,
                Parent.Settings.ElasticitySoften,
                childLengthElasticity);
            Working = Vector3.Lerp(forwardConstraint, backwardConstraint, 0.5f);
        }

        public void FinishStep()
        {
            Previous = Position;
            Position = Working;
        }

        public void ApplyPose()
        {
            RestPosePosition = Pose;
            if (Children.Count == 0)
                return;
            if (Parent == null)
            {
                RollingError = Quaternion.identity;
                return;
            }

            Vector3 localPose = _snapshot.WorldToRootPoint(Pose);
            Vector3 localWorking = _snapshot.WorldToRootPoint(Working);
            Vector3 animatedDirection = Vector3.zero;
            Vector3 simulatedDirection = Vector3.zero;
            for (int i = 0; i < Children.Count; i++)
            {
                JiggleParticle child = Children[i];
                Vector3 localChildPose = _snapshot.WorldToRootPoint(child.Pose);
                Vector3 localChildWorking = _snapshot.WorldToRootPoint(child.Working);
                animatedDirection += SafeDirection(localChildPose - localPose, Vector3.up);
                simulatedDirection += SafeDirection(localChildWorking - localWorking, Vector3.up);
            }
            animatedDirection = SafeDirection(animatedDirection / Children.Count, Vector3.up);
            simulatedDirection = SafeDirection(simulatedDirection / Children.Count, animatedDirection);
            Quaternion parentRotation;
            Quaternion rollingError;
            Quaternion animatedLocalRotation = Quaternion.Inverse(_snapshot.RootRotation) * AnimatedRotation;
            Quaternion simulatedLocalRotation = JiggleMath.ComputePoseRotation(
                animatedLocalRotation,
                animatedDirection,
                simulatedDirection,
                Parent.RollingError,
                Settings.Blend,
                Geometry.ResolveInheritRotation(),
                out parentRotation,
                out rollingError);
            Vector3 localParentPose = _snapshot.WorldToRootPoint(ParentPose);
            Vector3 localParentWorking = _snapshot.WorldToRootPoint(Parent.Working);
            Vector3 parentPoseAim = localPose - localParentPose;
            Vector3 adjustedPose = localParentWorking + Parent.RollingError * parentPoseAim;
            Vector3 translationDifference = localWorking - adjustedPose;
            Vector3 animatedLocalPosition = _snapshot.WorldToRootPoint(AnimatedPosition);
            Vector3 simulatedLocalPosition = animatedLocalPosition
                + parentRotation * translationDifference * Settings.Blend;
            SimulatedPosition = _snapshot.RootToWorldPoint(simulatedLocalPosition);
            SimulatedRotation = _snapshot.RootRotation * simulatedLocalRotation;
            SimulatedWorldMatrix = JiggleMatrixUtil.ApplyRigidPose(
                AnimatedWorldMatrix,
                AnimatedPosition,
                AnimatedRotation,
                SimulatedPosition,
                SimulatedRotation);
            RollingError = rollingError;
        }

        private Vector3 ConstrainAngle()
        {
            Vector3 parentAimPose = ParentPose - Parent.ParentPose;
            Vector3 parentAim = Parent.Parent == null
                ? Parent.DesiredConstrain - Parent.ParentPose
                : Parent.DesiredConstrain - Parent.Parent.DesiredConstrain;
            Vector3 target;
            DesiredConstrain = JiggleMath.ConstrainAngle(
                Working,
                Parent.DesiredConstrain,
                parentAimPose,
                parentAim,
                Pose - ParentPose,
                DesiredLengthToParent,
                Parent.Settings.AngleElasticity,
                Parent.Settings.ElasticitySoften,
                out target);
            return target;
        }

        private Vector3 SolveCollisions(Vector3 value, JiggleCollisionSample[] colliders, int colliderCount, float collisionRatio)
        {
            Vector3 boneScale = _snapshot.GetScale(_boneSnapshotIndex);
            float scale = (Mathf.Abs(boneScale.x) + Mathf.Abs(boneScale.y) + Mathf.Abs(boneScale.z)) / 3f;
            float radius = Parent.Settings.CollisionRadius * scale;
            for (int i = 0; i < colliderCount; i++)
            {
                JiggleCollisionSample collider = colliders[i];
                if (collider == null || !collider.IsEnabled)
                    continue;
                Vector3 projected;
                if (collider.TryProjectOutside(value, radius, collisionRatio, out projected))
                {
                    value = projected;
                    HadCollision = true;
                }
            }
            return value;
        }

        private Vector3 SafeTailDifference(Vector3 difference)
        {
            if (difference.sqrMagnitude >= WorldMergeThreshold() * WorldMergeThreshold())
                return difference;
            Vector3 fallback = Bone != null
                ? -_snapshot.GetWorldMatrix(_boneSnapshotIndex).MultiplyVector(Vector3.up)
                : Vector3.down;
            return SafeDirection(difference, fallback) * WorldMergeThreshold() * 2f;
        }

        private float WorldMergeThreshold()
        {
            if (_characterRoot == null)
                return 0.01f;
            Vector3 rootScale = JiggleMatrixUtil.Scale(_snapshot.RootWorldMatrix);
            float scale = (rootScale.x + rootScale.y + rootScale.z) / 3f;
            return Mathf.Max(0.0001f, Mathf.Abs(scale) * 0.01f);
        }

        private static Vector3 SafeDirection(Vector3 value, Vector3 fallback)
        {
            if (value.sqrMagnitude > 0.0000001f)
                return value.normalized;
            if (fallback.sqrMagnitude > 0.0000001f)
                return fallback.normalized;
            return Vector3.up;
        }

    }
}
