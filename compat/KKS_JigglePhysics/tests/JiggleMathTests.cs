using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using KksJigglePhysics;
using UnityEngine;

internal static class JiggleMathTests
{
    private static int _failures;
    private static readonly Dictionary<string, Vector3> ReferenceVectors = new Dictionary<string, Vector3>();
    private static readonly Dictionary<string, Quaternion> ReferenceQuaternions = new Dictionary<string, Quaternion>();
    private static readonly Dictionary<string, Vector3[]> ReferenceTraces = new Dictionary<string, Vector3[]>();

    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Expected Blender reference CSV path.");
            return 2;
        }
        LoadReference(args[0]);
        TestLengthConstraint();
        TestGravityIntegration();
        TestDragAndFriction();
        TestAngleConstraint();
        TestBackwardConstraint();
        TestWind();
        TestPosePropagation();
        TestTopology();
        TestVersionSixDefaults();
        TestVersionSixPersistence();
        TestBonePresetFiles();
        TestCanonicalPaths();
        TestBoundTailGeometry();
        TestPoseMatrices();
        TestPostSkinSurfaceDelta();
        TestSeamAwareWeightSmoothing();
        TestSubdivisionTopology();
        TestTrajectories();
        TestBlenderFrameClock();
        TestRigStability();
        TestCaptureCollisionGeometry();
        JiggleOptimizationTests.Run();
        if (_failures == 0)
        {
            Console.WriteLine("Jiggle Blender Exact math tests passed (20/30/60 Hz, 240 frames each).");
            return 0;
        }
        Console.Error.WriteLine(_failures + " jiggle parity test(s) failed.");
        return 1;
    }

    private static void TestRigStability()
    {
        JiggleRigStability stability = new JiggleRigStability();
        AssertTrue(!stability.Observe(0, 1), "Unready rig cannot be committed");
        AssertTrue(!stability.Observe(12, 1), "First rig observation cannot be committed");
        AssertTrue(!stability.Observe(12, 1), "A second probe in the same frame does not count");
        AssertTrue(!stability.Observe(13, 2), "Changed rig starts a new stability window");
        AssertTrue(stability.Observe(13, 3), "Stable rig is ready on a later frame");
        AssertTrue(!stability.Observe(0, 4) && !stability.Observe(13, 5),
            "Returning after an unloaded frame requires a new stability window");

        JiggleCharacterRecord original = new JiggleCharacterRecord { StudioObjectId = 1 };
        JiggleCharacterRecord copy = original.WithObjectId(2);
        AssertTrue(original.StudioObjectId == 1 && copy.StudioObjectId == 2,
            "Remapping a pending scene copy keeps the original binding identity");
    }

    private static void TestBoundTailGeometry()
    {
        Transform root = new Transform("Root");
        Transform parent = new Transform("Parent");
        parent.localPosition = Vector3.up;
        parent.SetParent(root, false);
        Transform leaf = new Transform("Leaf");
        leaf.localPosition = Vector3.up;
        leaf.SetParent(parent, false);

        JiggleAnimatedPoseSnapshot snapshot = new JiggleAnimatedPoseSnapshot();
        snapshot.Capture(root);
        JiggleBoneGeometry leafGeometry = new JiggleBoneGeometry(
            root, leaf, new JiggleBoneSettings(), snapshot);
        leafGeometry.ConfigureTailDescriptor(new Transform[0]);
        Vector3 headBefore = leafGeometry.HeadWorld;
        Vector3 tailBefore = leafGeometry.TailWorld;
        AssertVector((tailBefore - headBefore).normalized, Vector3.up, 0.0002f,
            "bound leaf tail initial direction");

        leaf.localRotation = Quaternion.FromToRotation(Vector3.up, Vector3.right);
        snapshot.Capture(root);
        Vector3 headAfter = leafGeometry.HeadWorld;
        Vector3 tailAfter = leafGeometry.TailWorld;
        AssertVector(headAfter, headBefore, 0.0002f, "leaf rotation keeps head fixed");
        AssertVector((tailAfter - headAfter).normalized, Vector3.right, 0.0002f,
            "bound leaf tail follows local animation rotation");

        Transform branch = new Transform("Branch");
        branch.localPosition = Vector3.up;
        branch.SetParent(root, false);
        Transform left = new Transform("Left");
        left.localPosition = new Vector3(-1f, 1f, 0f);
        left.SetParent(branch, false);
        Transform right = new Transform("Right");
        right.localPosition = new Vector3(1f, 1f, 0f);
        right.SetParent(branch, false);
        snapshot.Capture(root);
        JiggleBoneGeometry branchGeometry = new JiggleBoneGeometry(
            root, branch, new JiggleBoneSettings(), snapshot);
        branchGeometry.ConfigureTailDescriptor(new[] { left, right });
        Vector3 averageOffset = branchGeometry.TailWorld - branchGeometry.HeadWorld;
        AssertVector(averageOffset.normalized, Vector3.up, 0.0002f,
            "multi-branch tail uses stable average direction");

        JiggleBoneSettings childMode = new JiggleBoneSettings { TailMode = JiggleTailMode.Child };
        JiggleBoneGeometry lockedChildGeometry = new JiggleBoneGeometry(root, branch, childMode, snapshot);
        lockedChildGeometry.ConfigureTailDescriptor(new Transform[0]);
        Vector3 lockedTail = lockedChildGeometry.TailWorld;
        right.localPosition = new Vector3(0f, 0.1f, 0f);
        left.localPosition = new Vector3(-4f, 0f, 0f);
        snapshot.Capture(root);
        AssertVector(lockedChildGeometry.TailWorld, left.localToWorldMatrix.MultiplyPoint3x4(Vector3.zero), 0.0002f,
            "child tail remains locked after nearest child changes");
        AssertTrue((lockedTail - branchGeometry.HeadWorld).sqrMagnitude > 0f,
            "locked child tail is valid at bind time");
    }

    private static void TestLengthConstraint()
    {
        Vector3 result = JiggleMath.ConstrainLength(Vector3.zero, new Vector3(0f, 3f, 0f), 1f, 1f, Vector3.up);
        AssertClose(result.magnitude, 1f, 0.0001f, "length constraint");
    }

    private static void TestBlenderFrameClock()
    {
        JiggleBlenderFrameClock clock = new JiggleBlenderFrameClock();
        JiggleBlenderFrameAdvance advance = clock.Advance(1f / 30f, 60, false, 0);
        AssertEqual(advance.StepCount, 2, "30 FPS realtime executes two 60 Hz Blender frames");
        AssertEqual((int)advance.FirstLogicalFrame, 1, "first Blender logical frame");
        AssertEqual((int)clock.LogicalFrameIndex, 2, "logical frame index after realtime catch-up");

        clock.Reset();
        int[] expected = { 3, 4, 4, 4 };
        for (int i = 0; i < expected.Length; i++)
        {
            advance = clock.Advance(0f, 90, true, 24);
            AssertEqual(advance.StepCount, expected[i], "capture 90/24 exact sequence " + i);
        }
        AssertEqual((int)clock.LogicalFrameIndex, 15, "capture logical frame total");

        int[] frameRates = { 15, 24, 30, 60, 120 };
        for (int rateIndex = 0; rateIndex < frameRates.Length; rateIndex++)
        {
            clock.Reset();
            int outputRate = frameRates[rateIndex];
            int totalSteps = 0;
            for (int frame = 0; frame < outputRate * 10; frame++)
                totalSteps += clock.Advance(0f, 60, true, outputRate).StepCount;
            AssertEqual(totalSteps, 600, "capture long-term exact frames at " + outputRate + " FPS");
        }

        clock.Reset();
        advance = clock.Advance(0.2f, 60, false, 0);
        AssertEqual(advance.StepCount, 1, "large realtime jump executes Blender safety step");
        AssertEqual(advance.SkippedForLargeJump, 11, "large realtime jump diagnostic");

        JiggleRendererOutputClock outputClock = new JiggleRendererOutputClock();
        int outputUpdates = 0;
        for (int frame = 0; frame < 60; frame++)
            if (outputClock.Advance(0f, 30, true, 60))
                outputUpdates++;
        AssertEqual(outputUpdates, 30, "30 Hz renderer output gate at 60 FPS capture");
    }

    private static void AssertEqual(int actual, int expected, string label)
    {
        if (actual != expected)
        {
            _failures++;
            Console.Error.WriteLine(label + ": expected " + expected + ", got " + actual);
        }
    }

    private static void AssertTrue(bool value, string label)
    {
        if (value)
            return;
        _failures++;
        Console.Error.WriteLine(label);
    }

    private static void TestCaptureCollisionGeometry()
    {
        AssertTrue(!JiggleCollisionMath.IsEligible(true, false, true),
            "unmarked collider is ineligible when marked-only is enabled");
        AssertTrue(JiggleCollisionMath.IsEligible(true, true, true),
            "marked collider is eligible when marked-only is enabled");
        AssertTrue(JiggleCollisionMath.IsEligible(true, false, false),
            "unmarked collider is eligible when marked-only is disabled");
        AssertTrue(!JiggleCollisionMath.IsEligible(false, true, false),
            "disabled collider is ineligible");
        AssertVector(JiggleCollisionMath.ClosestPointSphere(new Vector3(2f, 0f, 0f), Vector3.zero, 1f),
            Vector3.right, 0.0001f, "capture sphere closest point");
        AssertVector(JiggleCollisionMath.ClosestPointCapsule(new Vector3(2f, 0.5f, 0f), Vector3.zero, Vector3.up, 0.5f),
            new Vector3(0.5f, 0.5f, 0f), 0.0001f, "capture capsule closest point");
        Matrix4x4 boxMatrix = Matrix4x4.TRS(new Vector3(2f, 0f, 0f), Quaternion.identity, Vector3.one);
        AssertVector(JiggleCollisionMath.ClosestPointBox(new Vector3(4f, 0f, 0f), boxMatrix, Vector3.zero, new Vector3(2f, 2f, 2f)),
            new Vector3(3f, 0f, 0f), 0.0001f, "capture box closest point");
        Vector3 projected;
        AssertTrue(JiggleCollisionMath.ProjectOutsideSphere(
            Vector3.zero, Vector3.zero, 1f, 0.1f, Vector3.up, out projected),
            "sphere penetration is detected");
        AssertVector(projected, new Vector3(0f, 1.1f, 0f), 0.0001f, "sphere penetration projection");
        AssertTrue(JiggleCollisionMath.ProjectOutsideCapsule(
            new Vector3(0f, 0.5f, 0f), Vector3.zero, Vector3.up, 0.25f, 0.1f, Vector3.right, out projected),
            "capsule penetration is detected");
        AssertClose((projected - new Vector3(0f, 0.5f, 0f)).magnitude, 0.35f, 0.0001f,
            "capsule penetration projection distance");
        AssertTrue(JiggleCollisionMath.ProjectOutsideBox(
            Vector3.zero, Matrix4x4.identity, Vector3.zero, new Vector3(2f, 2f, 2f), 0.1f, out projected),
            "box penetration is detected");
        AssertClose(projected.magnitude, 1.1f, 0.0001f, "box penetration projection distance");
    }

    private static void TestGravityIntegration()
    {
        Vector3 result = JiggleMath.Integrate(Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero,
            0f, 0f, new Vector3(0f, -10f, 0f), 1f, Vector3.zero, 0.01f);
        AssertClose(result.y, -0.1f, 0.0001f, "gravity integration");
    }

    private static void TestDragAndFriction()
    {
        Vector3 result = JiggleMath.Integrate(new Vector3(1f, 0f, 0f), Vector3.zero,
            new Vector3(0.5f, 0f, 0f), Vector3.zero, 0.5f, 0.5f,
            Vector3.zero, 0f, Vector3.zero, 1f);
        AssertClose(result.x, 1.5f, 0.0001f, "drag and friction integration");
    }

    private static void TestAngleConstraint()
    {
        Vector3 target;
        Vector3 actual = JiggleMath.ConstrainAngle(
            new Vector3(0.4f, 1.2f, -0.2f), new Vector3(0.1f, 0.2f, 0f),
            Vector3.up, new Vector3(0.25f, 0.95f, 0f), new Vector3(0.1f, 1f, 0.2f),
            1.1f, 0.6f, 0.3f, out target);
        AssertVector(actual, ReferenceVectors["ANGLE"], 0.0002f, "angle constraint");
    }

    private static void TestBackwardConstraint()
    {
        Vector3 actual = JiggleMath.ConstrainBackward(
            new Vector3(0.3f, 1.1f, 0.1f), new Vector3(0f, 0.2f, 0f),
            new Vector3(0.1f, 1f, 0f), Vector3.zero,
            new Vector3(0.2f, 2f, 0.1f), new Vector3(0.25f, 2.1f, 0f),
            1f, 1f, 0.6f, 0.3f, 0.64f);
        AssertVector(actual, ReferenceVectors["BACKWARD"], 0.0002f, "backward constraint");
    }

    private static void TestWind()
    {
        Vector3 position = new Vector3(0.2f, 1.1f, -0.4f);
        Vector3 direction = new Vector3(1f, 0.2f, 0.1f);
        AssertVector(JiggleWind.GetForce(position, direction, 0.5f, 2f, 0f), ReferenceVectors["WIND0"], 0.0003f, "3D wind");
        AssertVector(JiggleWind.GetForce(position, direction, 0.5f, 2f, 1.7f), ReferenceVectors["WIND4"], 0.0003f, "4D wind");
    }

    private static void TestPosePropagation()
    {
        Quaternion parentRolling = Quaternion.FromToRotation(Vector3.up, new Vector3(0f, 0.5f, 0.8660254f));
        Quaternion parentRotation;
        Quaternion rolling;
        Quaternion actual = JiggleMath.ComputePoseRotation(
            Quaternion.identity, Vector3.up, new Vector3(0.5f, 0.8660254f, 0f),
            parentRolling, 0.65f, true, out parentRotation, out rolling);
        AssertQuaternion(actual, ReferenceQuaternions["POSE"], 0.0003f, "pose rotation");
        AssertQuaternion(rolling, ReferenceQuaternions["ROLL"], 0.0003f, "rolling error");
    }

    private static void TestTopology()
    {
        JiggleTopologyNode[] solo =
        {
            Node(true, Vector3.zero)
        };
        AssertMode(JiggleTopology.Classify(solo, new[] { 0 })[0], JiggleBoneMode.Solo, "solo topology");

        JiggleTopologyNode[] staticChain =
        {
            Node(false, Vector3.zero, 1),
            Node(true, Vector3.zero, 2),
            Node(false, new Vector3(0f, 0.5f, 0f), 3),
            Node(true, new Vector3(0f, 1f, 0f))
        };
        JiggleBoneMode[] staticModes = JiggleTopology.Classify(staticChain, new[] { 0 });
        AssertMode(staticModes[1], JiggleBoneMode.Root, "static chain root");
        AssertMode(staticModes[2], JiggleBoneMode.Normal, "static intermediate");
        AssertMode(staticModes[3], JiggleBoneMode.Tip, "static chain tip");

        staticChain[2].Head = new Vector3(0f, 0.995f, 0f);
        JiggleBoneMode[] mergeModes = JiggleTopology.Classify(staticChain, new[] { 0 });
        AssertMode(mergeModes[2], JiggleBoneMode.Merge, "merge promotion");

        JiggleTopologyNode[] branch =
        {
            Node(false, Vector3.zero, 1),
            Node(true, Vector3.zero, 2, 3),
            Node(true, new Vector3(-0.2f, 1f, 0f)),
            Node(true, new Vector3(0.2f, 1f, 0f))
        };
        JiggleBoneMode[] branchModes = JiggleTopology.Classify(branch, new[] { 0 });
        AssertMode(branchModes[1], JiggleBoneMode.Root, "branch root");
        AssertMode(branchModes[2], JiggleBoneMode.Tip, "branch left tip");
        AssertMode(branchModes[3], JiggleBoneMode.Tip, "branch right tip");

        JiggleTopologyNode[] isolatedBranch =
        {
            Node(false, Vector3.zero, 1),
            Node(true, Vector3.zero, 2, 3),
            Node(true, new Vector3(0f, 1f, 0f)),
            Node(false, new Vector3(1f, 0f, 0f), 4),
            Node(false, new Vector3(1f, 1f, 0f))
        };
        JiggleBoneMode[] isolatedModes = JiggleTopology.Classify(isolatedBranch, new[] { 0 });
        AssertMode(isolatedModes[3], JiggleBoneMode.None, "off-branch parent isolation");
        AssertMode(isolatedModes[4], JiggleBoneMode.None, "off-branch child isolation");
    }

    private static void TestVersionSixDefaults()
    {
        JiggleBoneSettings settings = new JiggleBoneSettings();
        AssertClose(settings.RootElasticity, 0.8f, 0.0001f, "default root elasticity");
        AssertClose(settings.AngleElasticity, 0.6f, 0.0001f, "default angle elasticity");
        AssertClose(settings.LengthElasticity, 0.8f, 0.0001f, "default length elasticity");
        AssertClose(settings.AirDrag, 0f, 0.0001f, "default air drag");
        AssertClose(settings.Friction, 0.1f, 0.0001f, "default friction");
        AssertClose(settings.CollisionRadius, 0.1f, 0.0001f, "default collision radius");
        AssertMode(settings.Mode, JiggleBoneMode.None, "default bone mode");
        if (settings.Connected != JiggleAutoBool.Auto || settings.InheritRotation != JiggleAutoBool.Auto)
        {
            _failures++;
            Console.Error.WriteLine("auto bone semantics default failed.");
        }
        if (new JiggleSceneState().Version != 6)
        {
            _failures++;
            Console.Error.WriteLine("scene data version is not 6.");
        }
    }

    private static void TestVersionSixPersistence()
    {
        JiggleBoneSettings source = new JiggleBoneSettings
        {
            Enabled = true,
            Mode = JiggleBoneMode.Solo,
            Connected = JiggleAutoBool.ForceOn,
            InheritRotation = JiggleAutoBool.ForceOff,
            TailMode = JiggleTailMode.Custom,
            TailDirectionX = 0.25f,
            TailDirectionY = 0.5f,
            TailDirectionZ = -0.75f,
            TailLength = 0.42f,
            Gravity = 1.25f
        };
        JiggleSceneState state = new JiggleSceneState
        {
            Characters = new[]
            {
                new JiggleCharacterRecord
                {
                    StudioObjectId = 41,
                    BlenderSimulationRate = JiggleFrameRate.Hz30,
                    RendererOutputRate = JiggleFrameRate.Hz20,
                    Bones = new[]
                    {
                        new JiggleBoneRecord
                        {
                            BonePath = "Root[0]/Bone[1]",
                            Parameters = JiggleBoneParameterData.FromSettings(source)
                        }
                    }
                }
            }
        };
        string json = JigglePersistenceJson.Serialize(state);
        AssertTrue(json.IndexOf("\"Mode\":", StringComparison.Ordinal) < 0, "V6 JSON excludes derived bone mode");
        JiggleSceneState restored = JigglePersistenceJson.Deserialize<JiggleSceneState>(json);
        JiggleBoneSettings result = restored.Characters[0].Bones[0].Parameters.ToSettings();
        AssertEqual(restored.Version, 6, "V6 JSON version");
        AssertEqual((int)restored.Characters[0].BlenderSimulationRate, 30, "V6 Blender rate round trip");
        AssertEqual((int)restored.Characters[0].RendererOutputRate, 20, "V6 renderer rate round trip");
        JiggleSceneState legacyTiming = JigglePersistenceJson.Deserialize<JiggleSceneState>(
            "{\"Version\":6,\"Characters\":[{}]}");
        AssertEqual((int)legacyTiming.Characters[0].BlenderSimulationRate, 60, "missing Blender rate defaults to 60 Hz");
        AssertEqual((int)legacyTiming.Characters[0].RendererOutputRate, 60, "missing renderer rate defaults to 60 Hz");
        AssertTrue(result.Mode == JiggleBoneMode.None, "V6 restored mode is derived");
        AssertTrue(result.Connected == JiggleAutoBool.ForceOn, "V6 connected round trip");
        AssertTrue(result.InheritRotation == JiggleAutoBool.ForceOff, "V6 inherit rotation round trip");
        AssertTrue(result.TailMode == JiggleTailMode.Custom, "V6 tail mode round trip");
        AssertClose(result.TailDirectionX, 0.25f, 0.0001f, "V6 tail direction X");
        AssertClose(result.TailDirectionY, 0.5f, 0.0001f, "V6 tail direction Y");
        AssertClose(result.TailDirectionZ, -0.75f, 0.0001f, "V6 tail direction Z");
        AssertClose(result.TailLength, 0.42f, 0.0001f, "V6 tail length");
        JiggleTailMode[] tailModes =
        {
            JiggleTailMode.Auto,
            JiggleTailMode.Child,
            JiggleTailMode.ParentDirection,
            JiggleTailMode.Custom
        };
        for (int i = 0; i < tailModes.Length; i++)
        {
            result.TailMode = tailModes[i];
            JiggleBoneSettings modeResult = JigglePersistenceJson.Deserialize<JiggleBoneParameterPreset>(
                JigglePersistenceJson.Serialize(new JiggleBoneParameterPreset
                {
                    Parameters = JiggleBoneParameterData.FromSettings(result)
                })).Parameters.ToSettings();
            AssertTrue(modeResult.TailMode == tailModes[i], "tail mode round trip " + tailModes[i]);
        }

        JiggleBoneParameterData copied = JiggleBoneParameterData.FromSettings(source);
        source.TailLength = 0.9f;
        AssertClose(copied.TailLength, 0.42f, 0.0001f, "parameter snapshot deep copy");
        bool malformedRejected = false;
        try { JigglePersistenceJson.Deserialize<JiggleSceneState>("{broken"); }
        catch (FormatException) { malformedRejected = true; }
        AssertTrue(malformedRejected, "malformed V6 JSON rejected");
        bool fractionalEnumRejected = false;
        try
        {
            JigglePersistenceJson.Deserialize<JiggleSceneState>(
                json.Replace("\"Connected\":1", "\"Connected\":1.5"));
        }
        catch (FormatException) { fractionalEnumRejected = true; }
        AssertTrue(fractionalEnumRejected, "fractional enum value rejected");
    }

    private static void TestBonePresetFiles()
    {
        string directory = Path.Combine(Path.GetTempPath(), "KKS-Jiggle-Preset-Test-" + Guid.NewGuid().ToString("N"));
        try
        {
            JiggleBonePresetManager.Initialize(directory);
            JiggleBoneSettings source = new JiggleBoneSettings
            {
                Enabled = true,
                Connected = JiggleAutoBool.ForceOff,
                InheritRotation = JiggleAutoBool.ForceOn,
                TailMode = JiggleTailMode.Custom,
                TailDirectionX = 1f,
                TailDirectionY = 0f,
                TailDirectionZ = 0f,
                TailLength = 0.125f
            };
            string error;
            AssertTrue(JiggleBonePresetManager.Save("TailPreset", "Tail Preset", "test", source, false, out error), "preset save: " + error);
            JiggleBoneParameterPreset preset;
            JiggleBoneSettings loaded;
            AssertTrue(JiggleBonePresetManager.Load("TailPreset.json", out preset, out loaded, out error), "preset load: " + error);
            AssertTrue(loaded.Connected == JiggleAutoBool.ForceOff, "preset connected round trip");
            AssertTrue(loaded.InheritRotation == JiggleAutoBool.ForceOn, "preset inherit rotation round trip");
            AssertTrue(loaded.TailMode == JiggleTailMode.Custom, "preset tail mode round trip");
            AssertClose(loaded.TailLength, 0.125f, 0.0001f, "preset tail length round trip");
            AssertTrue(!JiggleBonePresetManager.Save("..\\outside", "bad", string.Empty, source, false, out error), "unsafe preset path rejected");

            source.TailDirectionX = 0f;
            source.TailLength = 0f;
            AssertTrue(!JiggleBonePresetManager.Save("InvalidTail", "bad", string.Empty, source, false, out error), "invalid custom tail rejected");
            source.TailMode = (JiggleTailMode)99;
            AssertTrue(!JiggleBonePresetManager.Save("InvalidEnum", "bad", string.Empty, source, false, out error), "invalid preset enum rejected");
            AssertTrue(JiggleBonePresetManager.Delete("TailPreset", out error), "preset delete: " + error);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void TestCanonicalPaths()
    {
        Transform root = new Transform("Root");
        Transform first = new Transform("Bone");
        Transform second = new Transform("Bone");
        Transform tip = new Transform("Tip");
        first.SetParent(root, false);
        second.SetParent(root, false);
        tip.SetParent(second, false);
        string firstPath = JiggleTransformPath.Get(root, first);
        string secondPath = JiggleTransformPath.Get(root, second);
        string tipPath = JiggleTransformPath.Get(root, tip);
        if (firstPath != "Bone[0]" || secondPath != "Bone[1]" || tipPath != "Bone[1]/Tip[0]")
        {
            _failures++;
            Console.Error.WriteLine("canonical duplicate-name paths failed: " + firstPath + " | " + secondPath + " | " + tipPath);
        }
        if (JiggleTransformPath.Find(root, tipPath) != tip || JiggleTransformPath.ShortName(tipPath, null) != "Tip")
        {
            _failures++;
            Console.Error.WriteLine("canonical path lookup or short name failed.");
        }
    }

    private static void TestPoseMatrices()
    {
        Quaternion animatedRotation = Quaternion.FromToRotation(Vector3.up, Vector3.forward);
        Quaternion simulatedRotation = Quaternion.FromToRotation(Vector3.up, Vector3.right);
        Vector3 animatedPosition = new Vector3(1f, 2f, 3f);
        Vector3 simulatedPosition = new Vector3(-2f, 0.5f, 4f);
        Matrix4x4 animated = Matrix4x4.TRS(animatedPosition, animatedRotation, new Vector3(2f, 3f, 4f));
        Matrix4x4 unchanged = JiggleMatrixUtil.ApplyRigidPose(
            animated, animatedPosition, animatedRotation, animatedPosition, animatedRotation);
        AssertClose(JiggleMatrixUtil.MatrixError(animated, unchanged), 0f, 0.0001f, "identity pose delta");

        Matrix4x4 simulated = JiggleMatrixUtil.ApplyRigidPose(
            animated, animatedPosition, animatedRotation, simulatedPosition, simulatedRotation);
        AssertVector(JiggleMatrixUtil.Position(simulated), simulatedPosition, 0.0002f, "simulated matrix position");
        AssertVector(JiggleMatrixUtil.Scale(simulated), new Vector3(2f, 3f, 4f), 0.0002f, "simulated matrix preserves scale");
        AssertQuaternion(JiggleMatrixUtil.Rotation(simulated), simulatedRotation, 0.0003f, "simulated matrix rotation");

        Matrix4x4 rotationDelta = Matrix4x4.TRS(Vector3.zero, simulatedRotation, Vector3.one);
        AssertVector(JiggleMatrixUtil.TransformNormal(rotationDelta, Vector3.up), Vector3.right, 0.0002f, "post-skin normal delta");
        AssertClose(JiggleMatrixUtil.ScaleRatio(animated, Matrix4x4.TRS(animatedPosition, animatedRotation, new Vector3(4f, 3f, 4f))),
            2f, 0.0002f, "teleport scale ratio");
    }

    private static void TestPostSkinSurfaceDelta()
    {
        Vector3 basePosition = new Vector3(0f, 1f, 0f);
        Vector3 baseNormal = Vector3.up;
        Vector3 baseTangent = Vector3.forward;
        Vector3 position = Vector3.zero;
        Vector3 normal = Vector3.zero;
        Vector3 tangent = Vector3.zero;
        float total = 0f;
        JigglePostSkinMath.Accumulate(
            ref position, ref normal, ref tangent, ref total,
            basePosition, baseNormal, baseTangent, Matrix4x4.identity, 1f);
        AssertVector(position / total, basePosition, 0.0001f, "post-skin identity position");
        AssertVector(normal / total, baseNormal, 0.0001f, "post-skin identity normal");
        AssertVector(tangent / total, baseTangent, 0.0001f, "post-skin identity tangent");

        Quaternion rotateUpToRight = Quaternion.FromToRotation(Vector3.up, Vector3.right);
        Matrix4x4 delta = Matrix4x4.TRS(new Vector3(1f, 0f, 0f), rotateUpToRight, Vector3.one);
        position = normal = tangent = Vector3.zero;
        total = 0f;
        JigglePostSkinMath.Accumulate(
            ref position, ref normal, ref tangent, ref total,
            basePosition, baseNormal, baseTangent, Matrix4x4.identity, 0.5f);
        JigglePostSkinMath.Accumulate(
            ref position, ref normal, ref tangent, ref total,
            basePosition, baseNormal, baseTangent, delta, 0.5f);
        Vector3 cachedPosition = Vector3.zero;
        Vector3 cachedNormal = Vector3.zero;
        Vector3 cachedTangent = Vector3.zero;
        float cachedTotal = 0f;
        JigglePostSkinMath.Accumulate(
            ref cachedPosition, ref cachedNormal, ref cachedTangent, ref cachedTotal,
            basePosition, baseNormal, baseTangent, delta, delta.inverse.transpose, 0.5f);
        Vector3 directPosition = Vector3.zero;
        Vector3 directNormal = Vector3.zero;
        Vector3 directTangent = Vector3.zero;
        float directTotal = 0f;
        JigglePostSkinMath.Accumulate(
            ref directPosition, ref directNormal, ref directTangent, ref directTotal,
            basePosition, baseNormal, baseTangent, delta, 0.5f);
        AssertVector(cachedPosition, directPosition, 0.000001f, "cached post-skin position");
        AssertVector(cachedNormal, directNormal, 0.000001f, "cached post-skin normal");
        AssertVector(cachedTangent, directTangent, 0.000001f, "cached post-skin tangent");
        AssertVector(position / total, new Vector3(1f, 0.5f, 0f), 0.0002f, "post-skin weighted position delta");
        AssertVector((normal / total).normalized, new Vector3(0.7071068f, 0.7071068f, 0f), 0.0003f, "post-skin weighted normal delta");
        AssertClose(Vector3.Dot(JigglePostSkinMath.OrthogonalizeTangent(Vector3.up, Vector3.up), Vector3.up),
            0f, 0.0002f, "post-skin tangent orthogonalization");
    }

    private static void TestSeamAwareWeightSmoothing()
    {
        Vector3[] coincident = { Vector3.zero, Vector3.zero };
        BoneWeight[] compatible =
        {
            Weight(0, 0.8f, 1, 0.2f),
            Weight(0, 0.6f, 1, 0.4f)
        };
        JiggleRendererSettings safe = new JiggleRendererSettings
        {
            SeamMode = JiggleSeamMode.Safe,
            WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly
        };
        JiggleWeightSmoothingStats safeStats = JiggleWeightSmoothing.Process(
            coincident, compatible, new int[0][], new[] { false, true }, safe, 0.00001f);
        AssertClose(GetBoneWeight(compatible[0], 0), 0.7f, 0.0001f, "safe seam average A");
        AssertClose(GetBoneWeight(compatible[1], 0), 0.7f, 0.0001f, "safe seam average B");
        if (safeStats.SeamGroups != 1 || safeStats.SeamVertices != 2)
        {
            _failures++;
            Console.Error.WriteLine("safe seam grouping stats failed.");
        }

        BoneWeight[] incompatible = { Weight(0, 1f, 0, 0f), Weight(2, 1f, 0, 0f) };
        JiggleWeightSmoothing.Process(coincident, incompatible, new int[0][], new[] { false, true, false }, safe, 0.00001f);
        AssertClose(GetBoneWeight(incompatible[0], 0), 1f, 0.0001f, "safe overlap isolation A");
        AssertClose(GetBoneWeight(incompatible[1], 2), 1f, 0.0001f, "safe overlap isolation B");

        JiggleRendererSettings strict = new JiggleRendererSettings
        {
            SeamMode = JiggleSeamMode.Strict,
            WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly
        };
        JiggleWeightSmoothing.Process(coincident, incompatible, new int[0][], new[] { false, true, false }, strict, 0.00001f);
        AssertClose(GetBoneWeight(incompatible[0], 0), 0.5f, 0.0001f, "strict seam bone 0");
        AssertClose(GetBoneWeight(incompatible[1], 2), 0.5f, 0.0001f, "strict seam bone 2");

        Vector3[] chain = { Vector3.zero, new Vector3(1f, 0f, 0f), new Vector3(2f, 0f, 0f) };
        BoneWeight[] chainWeights = { Weight(0, 1f, 0, 0f), Weight(0, 0.5f, 1, 0.5f), Weight(1, 1f, 0, 0f) };
        JiggleRendererSettings smoothing = new JiggleRendererSettings
        {
            SeamMode = JiggleSeamMode.Off,
            WeightSmoothing = JiggleWeightSmoothingMode.JiggleBones,
            SmoothingIterations = 2,
            SmoothingStrength = 0.25f,
            PreserveDominantBone = true
        };
        JiggleWeightSmoothing.Process(chain, chainWeights, new[] { new[] { 0, 1, 2 } }, new[] { false, true }, smoothing, 0.00001f);
        for (int i = 0; i < chainWeights.Length; i++)
            AssertClose(chainWeights[i].weight0 + chainWeights[i].weight1 + chainWeights[i].weight2 + chainWeights[i].weight3,
                1f, 0.0001f, "smoothed normalization " + i);
    }

    private static void TestSubdivisionTopology()
    {
        int nextVertex = 4;
        int[][] result = JiggleSubdivision.SubdivideOneLevel(
            new[] { new[] { 0, 1, 2, 2, 1, 3 } },
            delegate(int a, int b) { return nextVertex++; });
        if (result.Length != 1 || result[0].Length != 24 || nextVertex != 9)
        {
            _failures++;
            Console.Error.WriteLine("subdivision topology count or shared-edge cache failed.");
        }
    }

    private static BoneWeight Weight(int bone0, float weight0, int bone1, float weight1)
    {
        return new BoneWeight { boneIndex0 = bone0, weight0 = weight0, boneIndex1 = bone1, weight1 = weight1 };
    }

    private static float GetBoneWeight(BoneWeight weight, int bone)
    {
        float value = 0f;
        if (weight.boneIndex0 == bone) value += weight.weight0;
        if (weight.boneIndex1 == bone) value += weight.weight1;
        if (weight.boneIndex2 == bone) value += weight.weight2;
        if (weight.boneIndex3 == bone) value += weight.weight3;
        return value;
    }

    private static JiggleTopologyNode Node(bool enabled, Vector3 head, params int[] children)
    {
        return new JiggleTopologyNode { Enabled = enabled, Head = head, Children = children };
    }

    private static void TestTrajectories()
    {
        RunTrace(20);
        RunTrace(30);
        RunTrace(60);
    }

    private static void RunTrace(int rate)
    {
        float dt = 1f / rate;
        Vector3[] positions =
        {
            new Vector3(0f, -1f, 0f), Vector3.zero, new Vector3(0f, 1f, 0f), new Vector3(0f, 2f, 0f)
        };
        Vector3[] previous = (Vector3[])positions.Clone();
        Vector3[] desired = (Vector3[])positions.Clone();
        Vector3[] working = new Vector3[4];
        for (int frame = 0; frame < 240; frame++)
        {
            float rootX = 0.15f * (float)Math.Sin(frame * 0.07);
            Vector3 root = new Vector3(rootX, 0f, 0f);
            Vector3 child = new Vector3(rootX + 0.04f * (float)Math.Sin(frame * 0.09), 1f, 0f);
            Vector3 tail = child + (child - root);
            Vector3 back = root + (root - child);
            Vector3 backParent = root + (root - child) * 2f;
            Vector3[] poses = { back, root, child, tail };
            Vector3[] parentPoses = { backParent, back, root, child };
            float[] lengths = new float[4];
            for (int i = 0; i < 4; i++)
                lengths[i] = Mathf.Max((poses[i] - parentPoses[i]).magnitude, 0.01f);
            working[0] = back;
            for (int i = 1; i < 4; i++)
            {
                working[i] = JiggleMath.Integrate(positions[i], previous[i], positions[i - 1], previous[i - 1],
                    0f, 0.1f, new Vector3(0f, -9.81f, 0f), 1f, Vector3.zero, dt * dt);
            }
            desired[1] = working[1] = Vector3.Lerp(working[1], poses[1], 0.8f * 0.8f);
            desired[0] = desired[1] + (root - child);
            for (int i = 2; i <= 3; i++)
            {
                int parent = i - 1;
                int grandparent = parent - 1;
                Vector3 target;
                desired[i] = JiggleMath.ConstrainAngle(
                    working[i], desired[parent], parentPoses[i] - parentPoses[parent],
                    desired[parent] - desired[grandparent], poses[i] - parentPoses[i],
                    lengths[i], 0.6f, 0.3f, out target);
                desired[i] = JiggleMath.ConstrainLength(desired[parent], desired[i], lengths[i], 0.8f * 0.8f, poses[i] - parentPoses[i]);
                working[i] = desired[i];
            }
            previous = (Vector3[])positions.Clone();
            positions = (Vector3[])working.Clone();
            Vector3[] expected = ReferenceTraces[rate + ":" + frame];
            for (int i = 0; i < 4; i++)
                AssertVector(positions[i], expected[i], 0.002f, "trace " + rate + " Hz frame " + frame + " particle " + i);
        }
    }

    private static void LoadReference(string path)
    {
        foreach (string line in File.ReadAllLines(path))
        {
            string[] values = line.Split(',');
            if (values[0] == "TRACE")
            {
                Vector3[] points = new Vector3[4];
                for (int i = 0; i < 4; i++)
                    points[i] = ReadVector(values, 3 + i * 3);
                ReferenceTraces[values[1] + ":" + values[2]] = points;
            }
            else if (values.Length == 5)
            {
                ReferenceQuaternions[values[0]] = new Quaternion(Parse(values[1]), Parse(values[2]), Parse(values[3]), Parse(values[4]));
            }
            else
            {
                ReferenceVectors[values[0]] = ReadVector(values, 1);
            }
        }
    }

    private static Vector3 ReadVector(string[] values, int offset)
    {
        return new Vector3(Parse(values[offset]), Parse(values[offset + 1]), Parse(values[offset + 2]));
    }

    private static float Parse(string value)
    {
        return float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static void AssertVector(Vector3 actual, Vector3 expected, float tolerance, string label)
    {
        float error = (actual - expected).magnitude;
        if (error <= tolerance)
            return;
        _failures++;
        if (_failures <= 20)
            Console.Error.WriteLine(label + ": error " + error + ", expected " + expected + ", got " + actual);
    }

    private static void AssertQuaternion(Quaternion actual, Quaternion expected, float tolerance, string label)
    {
        float direct = QuaternionDistance(actual, expected);
        Quaternion negative = new Quaternion(-expected.x, -expected.y, -expected.z, -expected.w);
        float error = Math.Min(direct, QuaternionDistance(actual, negative));
        if (error <= tolerance)
            return;
        _failures++;
        Console.Error.WriteLine(label + ": quaternion component error " + error);
    }

    private static void AssertMode(JiggleBoneMode actual, JiggleBoneMode expected, string label)
    {
        if (actual == expected)
            return;
        _failures++;
        Console.Error.WriteLine(label + ": expected " + expected + ", got " + actual);
    }

    private static float QuaternionDistance(Quaternion a, Quaternion b)
    {
        float x = a.x-b.x; float y = a.y-b.y; float z = a.z-b.z; float w = a.w-b.w;
        return (float)Math.Sqrt(x*x+y*y+z*z+w*w);
    }

    private static void AssertClose(float actual, float expected, float tolerance, string label)
    {
        if (Math.Abs(actual - expected) <= tolerance)
            return;
        _failures++;
        Console.Error.WriteLine(label + ": expected " + expected + ", got " + actual);
    }
}
