using System;
using KksJigglePhysics;
using UnityEngine;

internal static class JiggleOptimizationTests
{
    public static void Run()
    {
        TestFastRigAnimation();
        TestFastRigCompensation();
        TestFastRigInvalidMatrix();
        TestCollisionCache();
        TestVisibilityAccessors();
        TestCachedSurfaceNormals();
        Console.WriteLine("Optimization regressions passed: FastRig, side branches, collision cache, visibility.");
    }

    private static Transform Child(Transform parent, string name, Vector3 position)
    {
        Transform bone = new GameObject(name).transform;
        bone.SetParent(parent, false);
        bone.localPosition = position;
        return bone;
    }

    private static void MatrixNear(Matrix4x4 actual, Matrix4x4 expected, string message)
    {
        if (JiggleMatrixUtil.MatrixError(actual, expected) > 0.0001f)
            throw new Exception(message);
    }

    private static void VectorNear(Vector3 actual, Vector3 expected, string message)
    {
        if ((actual - expected).magnitude > 0.0001f)
            throw new Exception(message);
    }

    private static void TestFastRigAnimation()
    {
        JiggleCharacterBinding character = new JiggleCharacterBinding();
        Transform stage = new GameObject("Stage").transform;
        stage.localPosition = new Vector3(4f, 2f, -3f);
        stage.localScale = new Vector3(1.1f, 0.9f, 1.2f);
        character.Root.transform.SetParent(stage, false);
        Transform a = Child(character.Root.transform, "Bone", Vector3.up);
        Transform b = Child(a, "Bone", Vector3.up);
        Transform c = Child(character.Root.transform, "Bone", Vector3.right);
        a.localScale = new Vector3(1f, 1.5f, 0.8f);
        b.localScale = new Vector3(-0.8f, 1.1f, 1.3f);
        character.Snapshot.Capture(character.Root.transform);
        JiggleFastRig rig = new JiggleFastRig(character);
        Transform[] bones = { a, b, c };
        Transform[] clones = rig.MapBones(bones);
        for (int frame = 0; frame < 240; frame++)
        {
            character.Root.transform.localPosition = new Vector3(frame * 0.003f, 1f, 0.2f);
            a.localRotation = Quaternion.FromToRotation(Vector3.up, new Vector3(0.2f, 1f, frame * 0.002f));
            b.localRotation = Quaternion.FromToRotation(Vector3.forward, new Vector3(0.3f, frame * 0.001f, 1f));
            character.Snapshot.Capture(character.Root.transform);
            int inverseCalls = Matrix4x4.InverseCalls;
            if (!rig.ApplyPose()) throw new Exception("FastRig rejected exact animated local transforms");
            if (Matrix4x4.InverseCalls != inverseCalls)
                throw new Exception("Unchanged animation path still decomposes world matrices");
            for (int i = 0; i < bones.Length; i++)
                MatrixNear(clones[i].localToWorldMatrix, character.Snapshot.GetWorldMatrix(bones[i]), "FastRig animated matrix mismatch");
        }
        Transform[] shared = rig.MapBones(new[] { b, a });
        if (shared[0] != clones[1] || shared[1] != clones[0]) throw new Exception("Shared SMR bone map changed");
        rig.Destroy();
        rig.MapBones(bones);
        if (!rig.ApplyPose()) throw new Exception("Repeated rig rebuild failed");
    }

    private static void TestFastRigCompensation()
    {
        JiggleCharacterBinding character = new JiggleCharacterBinding();
        Transform jiggle = Child(character.Root.transform, "Jiggle", Vector3.up);
        Transform side = Child(jiggle, "DynamicSide", Vector3.right);
        Transform tip = Child(jiggle, "Tip", Vector3.up);
        Transform other = Child(character.Root.transform, "OtherForest", Vector3.left);
        JiggleParticle first = new JiggleParticle(), second = new JiggleParticle();
        character.Particles.Add(jiggle, first);
        character.Particles.Add(other, second);
        character.Snapshot.Capture(character.Root.transform);
        JiggleFastRig rig = new JiggleFastRig(character);
        Transform[] clones = rig.MapBones(new[] { jiggle, side, tip, other });
        for (int frame = 0; frame < 240; frame++)
        {
            side.localRotation = Quaternion.FromToRotation(Vector3.up, new Vector3(0.2f, 1f, frame * 0.001f));
            character.Root.transform.localPosition = Vector3.forward * (frame * 0.003f);
            character.Snapshot.Capture(character.Root.transform);
            Matrix4x4 delta = Matrix4x4.TRS(new Vector3(0.1f, 0f, 0f),
                Quaternion.FromToRotation(Vector3.up, new Vector3(0.1f, 1f, 0.2f)), Vector3.one);
            first.SimulatedWorldMatrix = delta * character.Snapshot.GetWorldMatrix(jiggle);
            second.SimulatedWorldMatrix = Matrix4x4.TRS(new Vector3(0f, 0.2f, 0f), Quaternion.identity, Vector3.one)
                * character.Snapshot.GetWorldMatrix(other);
            if (!rig.ApplyPose()) throw new Exception("Rigid simulated forest unexpectedly invalid");
            MatrixNear(clones[0].localToWorldMatrix, first.SimulatedWorldMatrix, "Jiggle matrix changed");
            MatrixNear(clones[1].localToWorldMatrix, character.Snapshot.GetWorldMatrix(side), "Side branch inherited jiggle delta");
            MatrixNear(clones[2].localToWorldMatrix, character.Snapshot.GetWorldMatrix(tip), "Static descendant lost compensation");
            MatrixNear(clones[3].localToWorldMatrix, second.SimulatedWorldMatrix, "Second forest changed");
            float error;
            string message;
            if (!rig.Validate(new[] { rig.GetSourceIndex(jiggle), rig.GetSourceIndex(other) }, out error, out message))
                throw new Exception("Valid renderer rejected after compensation");
        }
    }

    private static void TestFastRigInvalidMatrix()
    {
        JiggleCharacterBinding character = new JiggleCharacterBinding();
        Transform bone = Child(character.Root.transform, "Shear", Vector3.up);
        JiggleParticle particle = new JiggleParticle();
        character.Particles.Add(bone, particle);
        character.Snapshot.Capture(character.Root.transform);
        particle.SimulatedWorldMatrix = bone.localToWorldMatrix;
        particle.SimulatedWorldMatrix[0, 1] += 0.75f;
        JiggleFastRig rig = new JiggleFastRig(character);
        rig.MapBones(new[] { bone });
        if (rig.ApplyPose()) throw new Exception("Sheared matrix passed FastRig validation");
        float error;
        string message;
        if (rig.Validate(new[] { rig.GetSourceIndex(bone) }, out error, out message) || error <= 0.0001f)
            throw new Exception("Renderer validation lost Auto fallback signal");
    }

    private static void TestCollisionCache()
    {
        Collider[] colliders = { new SphereCollider(), new CapsuleCollider { direction = 2 }, new BoxCollider() };
        foreach (Collider collider in colliders)
        {
            JiggleCollisionSample sample = new JiggleCollisionSample();
            collider.transform.localPosition = new Vector3(1f, 2f, 3f);
            collider.transform.localScale = new Vector3(1.2f, 0.8f, 1.5f);
            sample.Capture(collider, true);
            for (int frame = 0; frame < 40; frame++)
            {
                Vector3 previousPosition = collider.transform.position;
                Quaternion previousRotation = collider.transform.rotation;
                Vector3 previousScale = collider.transform.lossyScale;
                collider.transform.localPosition += new Vector3(0.02f, -0.01f, 0.005f);
                collider.transform.localRotation = Quaternion.FromToRotation(Vector3.up, new Vector3(0.01f * frame, 1f, 0.3f));
                sample.Capture(collider, false);
                float[] ratios = { 0f, 0.5f, 1f, 1f };
                foreach (float ratio in ratios)
                {
                    Matrix4x4 matrix = Matrix4x4.TRS(Vector3.Lerp(previousPosition, collider.transform.position, ratio),
                        Quaternion.Slerp(previousRotation, collider.transform.rotation, ratio),
                        Vector3.Lerp(previousScale, collider.transform.lossyScale, ratio));
                    Vector3 scale = JiggleMatrixUtil.Scale(matrix);
                    float maximum = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    for (int i = 0; i < 20; i++)
                    {
                        Vector3 point = matrix.MultiplyPoint3x4(new Vector3((i % 4 - 2) * 0.4f, (i % 5 - 2) * 0.35f, 0.2f));
                        Vector3 expected, actual;
                        bool hit;
                        SphereCollider sphere = collider as SphereCollider;
                        CapsuleCollider capsule = collider as CapsuleCollider;
                        BoxCollider box = collider as BoxCollider;
                        Vector3 closest;
                        if (sphere != null)
                        {
                            Vector3 center = matrix.MultiplyPoint3x4(sphere.center);
                            hit = JiggleCollisionMath.ProjectOutsideSphere(point, center, sphere.radius * maximum, 0.1f,
                                matrix.MultiplyVector(Vector3.up), out expected);
                            closest = JiggleCollisionMath.ClosestPointSphere(point, center, sphere.radius * maximum);
                        }
                        else if (capsule != null)
                        {
                            float half = Mathf.Max(0f, capsule.height * 0.5f - capsule.radius);
                            Vector3 a = matrix.MultiplyPoint3x4(capsule.center - Vector3.forward * half);
                            Vector3 b = matrix.MultiplyPoint3x4(capsule.center + Vector3.forward * half);
                            hit = JiggleCollisionMath.ProjectOutsideCapsule(point, a, b, capsule.radius * maximum, 0.1f,
                                matrix.MultiplyVector(Vector3.up), out expected);
                            closest = JiggleCollisionMath.ClosestPointCapsule(point, a, b, capsule.radius * maximum);
                        }
                        else
                        {
                            hit = JiggleCollisionMath.ProjectOutsideBox(point, matrix, box.center, box.size, 0.1f, out expected);
                            closest = JiggleCollisionMath.ClosestPointBox(point, matrix, box.center, box.size);
                        }
                        if (sample.TryProjectOutside(point, 0.1f, ratio, out actual) != hit)
                            throw new Exception("Cached collision hit changed");
                        VectorNear(actual, expected, "Cached collision projection changed");
                        VectorNear(sample.ClosestPoint(point, ratio), closest, "Cached closest point changed");
                    }
                }
            }
            Vector3 cachedOutput;
            sample.TryProjectOutside(collider.transform.position, 0.1f, 1f, out cachedOutput);
            int inverses = Matrix4x4.InverseCalls;
            for (int query = 0; query < 100; query++)
                sample.TryProjectOutside(collider.transform.position + Vector3.right * (query * 0.01f), 0.1f, 1f, out cachedOutput);
            if (Matrix4x4.InverseCalls != inverses)
                throw new Exception("Repeated collision queries recomputed inverse matrices");
            collider.enabled = false;
            sample.Capture(collider, false);
            Vector3 disabledOutput;
            if (sample.TryProjectOutside(Vector3.zero, 0.1f, 1f, out disabledOutput))
                throw new Exception("Disabled collider remained active");
        }
    }

    private static void TestVisibilityAccessors()
    {
        Renderer renderer = new Renderer();
        bool value;
        for (int i = 0; i < 10; i++)
        {
            if (!JiggleRendererVisibility.TrySet(renderer, true) || !JiggleRendererVisibility.TryGet(renderer, out value) || !value)
                throw new Exception("Visibility delegate failed to hide source");
            if (!JiggleRendererVisibility.TrySet(renderer, false) || !JiggleRendererVisibility.TryGet(renderer, out value) || value)
                throw new Exception("Visibility delegate failed to restore source");
        }
        renderer.ThrowOnAccess = true;
        if (JiggleRendererVisibility.TryGet(renderer, out value) || JiggleRendererVisibility.TrySet(renderer, true))
            throw new Exception("Visibility accessor exception escaped fallback");
    }

    private static void TestCachedSurfaceNormals()
    {
        Matrix4x4[] matrices =
        {
            Matrix4x4.identity,
            Matrix4x4.TRS(Vector3.up, Quaternion.FromToRotation(Vector3.up, Vector3.forward), new Vector3(0.8f, 1.2f, 2f)),
            Matrix4x4.TRS(Vector3.right, Quaternion.FromToRotation(Vector3.forward, Vector3.right), new Vector3(-1f, 0.7f, 1.3f))
        };
        Vector3[] normals = { Vector3.zero, Vector3.up, new Vector3(0.1f, 0.5f, 0.3f), Vector3.right };
        foreach (Matrix4x4 skin in matrices)
        {
            Matrix4x4 inverseTranspose = skin.inverse.transpose;
            foreach (Vector3 normal in normals)
            {
                Vector3 transformed = skin.inverse.transpose.MultiplyVector(normal);
                Vector3 expected = transformed.sqrMagnitude > 0.0000001f ? transformed.normalized : normal.normalized;
                VectorNear(JiggleMatrixUtil.TransformNormalWithInverseTranspose(inverseTranspose, normal), expected,
                    "Cached fallback normal changed normalization");
            }
        }
    }
}
