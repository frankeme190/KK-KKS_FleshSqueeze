using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleMath
    {
        public static Vector3 Integrate(
            Vector3 current,
            Vector3 previous,
            Vector3 parentCurrent,
            Vector3 parentPrevious,
            float airDrag,
            float friction,
            Vector3 gravity,
            float gravityScale,
            Vector3 wind,
            float dt2)
        {
            Vector3 velocity = current - previous;
            Vector3 parentVelocity = parentCurrent - parentPrevious;
            Vector3 localVelocity = velocity - parentVelocity;
            Vector3 inheritedVelocity = velocity - localVelocity;
            return current
                + inheritedVelocity * (1f - Mathf.Clamp01(airDrag))
                + localVelocity * (1f - Mathf.Clamp01(friction))
                + gravity * gravityScale * dt2
                + wind * dt2;
        }

        public static Vector3 ConstrainLength(Vector3 parent, Vector3 point, float restLength, float strength, Vector3 fallbackDirection)
        {
            Vector3 delta = point - parent;
            if (delta.sqrMagnitude < 0.0000001f)
                delta = fallbackDirection.sqrMagnitude > 0.0000001f ? fallbackDirection.normalized : Vector3.up;
            Vector3 target = parent + delta.normalized * Mathf.Max(0.0001f, restLength);
            return Vector3.Lerp(point, target, Mathf.Clamp01(strength));
        }

        public static Vector3 ConstrainAngle(
            Vector3 working,
            Vector3 parentDesired,
            Vector3 parentAimPose,
            Vector3 parentAim,
            Vector3 currentPoseDirection,
            float desiredLength,
            float angleElasticity,
            float elasticitySoften,
            out Vector3 target)
        {
            parentAimPose = SafeDirection(parentAimPose, currentPoseDirection);
            parentAim = SafeDirection(parentAim, parentAimPose);
            currentPoseDirection = SafeDirection(currentPoseDirection, parentAimPose);
            float currentLength = (working - parentDesired).magnitude;
            Quaternion rotation = Quaternion.FromToRotation(parentAimPose, parentAim);
            target = parentDesired + rotation * (currentPoseDirection * currentLength);
            float error = ElasticityError(working, target, desiredLength, elasticitySoften);
            return Vector3.Lerp(working, target, angleElasticity * angleElasticity * error);
        }

        public static Vector3 ConstrainBackward(
            Vector3 working,
            Vector3 parentWorking,
            Vector3 pose,
            Vector3 parentPose,
            Vector3 childPose,
            Vector3 childWorking,
            float desiredLength,
            float childDesiredLength,
            float angleElasticity,
            float elasticitySoften,
            float childLengthElasticity)
        {
            Vector3 aimPose = SafeDirection(childPose - parentPose, pose - parentPose);
            Vector3 aim = SafeDirection(childWorking - parentWorking, aimPose);
            Quaternion rotation = Quaternion.FromToRotation(aimPose, aim);
            Vector3 parentToSelf = SafeDirection(pose - parentPose, aimPose);
            float realLength = (working - parentWorking).magnitude;
            Vector3 target = rotation * (parentToSelf * realLength) + parentWorking;
            float error = ElasticityError(working, target, desiredLength, elasticitySoften);
            Vector3 backward = Vector3.Lerp(working, target, angleElasticity * angleElasticity * error);
            Vector3 childDirection = SafeDirection(backward - childWorking, pose - childPose);
            return Vector3.Lerp(
                backward,
                childWorking + childDirection * childDesiredLength,
                childLengthElasticity * 0.5f);
        }

        public static float ElasticityError(Vector3 value, Vector3 target, float desiredLength, float soften)
        {
            float error = Mathf.Min((value - target).magnitude / Mathf.Max(0.0001f, desiredLength), 1f);
            return Mathf.Pow(error, soften * soften);
        }

        public static Quaternion ComputePoseRotation(
            Quaternion animatedLocalRotation,
            Vector3 animatedDirection,
            Vector3 simulatedDirection,
            Quaternion parentRollingError,
            float blend,
            bool inheritRotation,
            out Quaternion parentRotation,
            out Quaternion rollingError)
        {
            Quaternion animationToPhysics = Quaternion.FromToRotation(
                SafeDirection(animatedDirection, Vector3.up),
                SafeDirection(simulatedDirection, animatedDirection));
            animationToPhysics = JiggleLegacyMath.Normalize(Quaternion.Slerp(animationToPhysics, Quaternion.identity, 1f - blend));
            parentRotation = inheritRotation
                ? Quaternion.Slerp(Quaternion.Inverse(parentRollingError), Quaternion.identity, 1f - blend)
                : Quaternion.identity;
            rollingError = Quaternion.Slerp(parentRollingError, Quaternion.identity, blend) * animationToPhysics;
            return parentRotation * animationToPhysics * animatedLocalRotation;
        }

        public static Vector3 SafeDirection(Vector3 value, Vector3 fallback)
        {
            if (value.sqrMagnitude > 0.0000001f)
                return value.normalized;
            if (fallback.sqrMagnitude > 0.0000001f)
                return fallback.normalized;
            return Vector3.up;
        }
    }
}
