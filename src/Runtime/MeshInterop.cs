using System;
using System.Collections.Generic;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    // Optional providers use Unity/BCL types so their assemblies need no FleshSqueeze reference.
    public static class MeshInterop
    {
        public const int Protocol = 1;
        public sealed class Pose
        {
            public Renderer Renderer;
            public object Owner;
            public string Name;
            public int Epoch;
            public Func<Transform[]> Bones;
            public Func<Mesh, BoneWeight[]> Weights;
            public Func<Mesh, Matrix4x4[][]> PostSkin;
            public Func<int> Revision;
            public Func<Vector3[][]> Presented;
            public Func<Vector3[]> PresentedPositions;
            public Func<bool> Active, CpuOnly, Visible;
            public Action Changed;
        }

        static readonly Dictionary<int, Pose> poses = new Dictionary<int, Pose>();
        static readonly Dictionary<Transform, int> pauses = new Dictionary<Transform, int>();
        static int epoch;
        public static Action PreparePhysics, EvaluateFrame, PresentationComplete;
        public static string LastError { get; private set; }

        public static void Register(Renderer renderer, object owner, string name,
            Func<Transform[]> bones, Func<Mesh, BoneWeight[]> weights,
            Func<Mesh, Matrix4x4[][]> postSkin, Func<int> revision,
            Func<bool> active, Func<bool> cpuOnly, Func<bool> visible, Action changed,
            Func<Vector3[][]> presented)
        {
            if (renderer == null || owner == null || active == null)
                throw new ArgumentException("Invalid mesh pose provider");
            Pose prior;
            int id = renderer.GetInstanceID();
            if (poses.TryGetValue(id, out prior) && prior.Renderer != null && !ReferenceEquals(prior.Owner, owner))
                throw new InvalidOperationException("Multiple pose providers for " + renderer.name);
            poses[id] = new Pose { Renderer = renderer, Owner = owner, Name = name, Epoch = ++epoch,
                Bones = bones, Weights = weights, PostSkin = postSkin, Revision = revision,
                Active = active, CpuOnly = cpuOnly, Visible = visible, Changed = changed, Presented = presented };
        }

        public static void Unregister(Renderer renderer, object owner)
        {
            if (ReferenceEquals(renderer, null))
                return;
            Pose pose;
            int id = renderer.GetInstanceID();
            if (poses.TryGetValue(id, out pose) && ReferenceEquals(pose.Owner, owner))
                poses.Remove(id);
        }

        // Optional v1 extension. Older publishers/consumers retain the full-pose path.
        public static void RegisterPreview(Renderer renderer, object owner, Func<Vector3[]> positions)
        {
            Pose pose;
            if (renderer == null || !poses.TryGetValue(renderer.GetInstanceID(), out pose) || !ReferenceEquals(pose.Owner, owner))
                throw new InvalidOperationException("Preview publisher must own the registered pose");
            pose.PresentedPositions = positions;
        }

        public static Pose Resolve(Renderer renderer)
        {
            Pose pose;
            return renderer != null && poses.TryGetValue(renderer.GetInstanceID(), out pose)
                && pose.Renderer == renderer && pose.Active() ? pose : null;
        }

        public static bool RequiresCpu(Renderer renderer)
        {
            var pose = Resolve(renderer);
            return pose != null && pose.CpuOnly != null && pose.CpuOnly();
        }

        public static bool IsVisible(Renderer renderer)
        {
            var pose = Resolve(renderer);
            return renderer != null && renderer.gameObject.activeInHierarchy
                && (pose != null && pose.Visible != null ? pose.Visible() : renderer.enabled);
        }

        public static void NotifyChanged(Renderer renderer)
        {
            Pose pose;
            if (renderer == null || !poses.TryGetValue(renderer.GetInstanceID(), out pose) || pose.Changed == null)
                return;
            try { pose.Changed(); }
            catch (Exception ex) { LastError = pose.Name + ": " + ex.Message; }
        }

        public static void Pause(Transform root, bool paused)
        {
            if (ReferenceEquals(root, null) || paused && root == null)
                return;
            int count;
            pauses.TryGetValue(root, out count);
            if (paused)
                pauses[root] = count + 1;
            else if (count > 1)
                pauses[root] = count - 1;
            else
                pauses.Remove(root);
        }

        public static bool IsPaused(GameObject root)
        {
            if (root == null)
                return false;
            for (var node = root.transform; node != null; node = node.parent)
                if (pauses.ContainsKey(node))
                    return true;
            return false;
        }

        public static bool IsOwnedHelper(Transform node)
        {
            return node != null && node.GetComponentInParent<OwnedHelper>() != null;
        }

        public static string Diagnostic()
        {
            int active = 0, cpu = 0;
            foreach (var pose in poses.Values)
                if (pose.Renderer != null && pose.Active())
                {
                    active++;
                    if (pose.CpuOnly != null && pose.CpuOnly()) cpu++;
                }
            return "网格协作接口 v1：" + active + " 个物理输入，" + cpu
                + " 个使用精确 CPU 姿态适配" + (LastError == null ? "" : "\n" + LastError);
        }
    }
}
