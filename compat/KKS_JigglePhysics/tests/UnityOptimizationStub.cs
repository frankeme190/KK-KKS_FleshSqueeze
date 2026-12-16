using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityEngine
{
    internal enum HideFlags { HideAndDontSave }
    internal class Object
    {
        public static void Destroy(Object value) { }
    }
    internal class GameObject : Object
    {
        public string name;
        public Transform transform;
        public bool activeInHierarchy = true;
        public HideFlags hideFlags;
        public GameObject(string name)
        {
            this.name = name;
            transform = new Transform(name);
            transform.gameObject = this;
        }
    }
    internal class Renderer : Object
    {
        private bool _forceOff;
        public bool ThrowOnAccess;
        public bool forceRenderingOff
        {
            get { if (ThrowOnAccess) throw new InvalidOperationException(); return _forceOff; }
            set { if (ThrowOnAccess) throw new InvalidOperationException(); _forceOff = value; }
        }
    }
    internal class Collider : Object
    {
        public readonly GameObject gameObject = new GameObject("Jiggle Collider");
        public Transform transform { get { return gameObject.transform; } }
        public bool enabled = true;
        public virtual Vector3 ClosestPoint(Vector3 point) { return point; }
    }
    internal sealed class SphereCollider : Collider { public Vector3 center; public float radius = 0.5f; }
    internal sealed class CapsuleCollider : Collider { public Vector3 center; public float radius = 0.5f, height = 2f; public int direction = 1; }
    internal sealed class BoxCollider : Collider { public Vector3 center, size = Vector3.one; }
    internal sealed class MeshCollider : Collider { }
}

namespace KksJigglePhysics
{
    // Engine-independent adapter: the production FastRig implementation is compiled into these tests.
    internal sealed class JiggleParticle { public Matrix4x4 SimulatedWorldMatrix; }
    internal sealed class JiggleCharacterBinding
    {
        public readonly GameObject Root = new GameObject("Character");
        public string DisplayName = "Character";
        public readonly JiggleAnimatedPoseSnapshot Snapshot = new JiggleAnimatedPoseSnapshot();
        public readonly Dictionary<Transform, JiggleParticle> Particles = new Dictionary<Transform, JiggleParticle>();
        public int GetSnapshotIndex(Transform bone) { return Snapshot.GetIndex(bone); }
        public bool TryGetParticle(Transform bone, out JiggleParticle particle) { return Particles.TryGetValue(bone, out particle); }
        public bool TryGetAnimatedLocalPose(int index, out JiggleAnimatedPoseSnapshot.LocalPose pose) { return Snapshot.TryGetLocalPose(index, out pose); }
        public Matrix4x4 GetOutputWorldMatrix(int index, JiggleParticle particle, Transform fallback)
        {
            return particle != null ? particle.SimulatedWorldMatrix
                : index >= 0 ? Snapshot.GetWorldMatrix(index) : fallback.localToWorldMatrix;
        }
    }
    internal static class JiggleStudioAdapter
    {
        public static string CanonicalPath(Transform root, Transform source) { return JiggleTransformPath.Get(root, source); }
    }
}
