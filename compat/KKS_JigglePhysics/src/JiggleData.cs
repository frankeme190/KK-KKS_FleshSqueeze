using System;
using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal enum JiggleRenderMode
    {
        Auto = 0,
        FastRig = 1,
        PostSkinProxy = 2
    }

    internal enum JiggleFrameRate
    {
        Hz60 = 60,
        Hz30 = 30,
        Hz20 = 20
    }

    internal enum JiggleBoneMode
    {
        None = 0,
        Root = 1,
        Normal = 2,
        Tip = 3,
        Merge = 4,
        Solo = 5
    }

    internal enum JiggleParticleType
    {
        BackProject = 0,
        Normal = 1,
        ForwardProject = 2
    }

    internal enum JiggleAutoBool
    {
        Auto = 0,
        ForceOn = 1,
        ForceOff = 2
    }

    internal enum JiggleTailMode
    {
        Auto = 0,
        Child = 1,
        ParentDirection = 2,
        Custom = 3
    }

    internal enum JigglePerformancePreset
    {
        Balanced = 0,
        Quality = 1,
        LowCpu = 2,
        Custom = 3
    }

    internal enum JiggleWeightSmoothingMode
    {
        InterpolateOnly = 0,
        JiggleBones = 1,
        FullWeights = 2
    }

    internal enum JiggleSeamMode
    {
        Safe = 0,
        Strict = 1,
        Off = 2
    }

    [Serializable]
    internal sealed class JiggleBoneSettings
    {
        public bool Enabled;
        public JiggleBoneMode Mode = JiggleBoneMode.None;
        public float RootElasticity = 0.8f;
        public float AngleElasticity = 0.6f;
        public float LengthElasticity = 0.8f;
        public float ElasticitySoften;
        public float Gravity = 1f;
        public float Blend = 1f;
        public float AirDrag;
        public float Friction = 0.1f;
        public float CollisionRadius = 0.1f;
        public JiggleAutoBool Connected = JiggleAutoBool.Auto;
        public JiggleAutoBool InheritRotation = JiggleAutoBool.Auto;
        public JiggleTailMode TailMode = JiggleTailMode.Auto;
        public float TailDirectionX;
        public float TailDirectionY = 1f;
        public float TailDirectionZ;
        public float TailLength;

        public JiggleBoneSettings Clone()
        {
            return (JiggleBoneSettings)MemberwiseClone();
        }

        public void Clamp()
        {
            RootElasticity = Mathf.Clamp01(RootElasticity);
            AngleElasticity = Mathf.Clamp01(AngleElasticity);
            LengthElasticity = Mathf.Clamp01(LengthElasticity);
            ElasticitySoften = Mathf.Clamp01(ElasticitySoften);
            if (float.IsNaN(Gravity) || float.IsInfinity(Gravity))
                Gravity = 1f;
            Blend = Mathf.Clamp01(Blend);
            AirDrag = Mathf.Clamp01(AirDrag);
            Friction = Mathf.Clamp01(Friction);
            CollisionRadius = Mathf.Max(0f, CollisionRadius);
            TailLength = Mathf.Max(0f, TailLength);
        }

        public bool TryValidate(out string error)
        {
            if (!IsFinite(RootElasticity) || RootElasticity < 0f || RootElasticity > 1f
                || !IsFinite(AngleElasticity) || AngleElasticity < 0f || AngleElasticity > 1f
                || !IsFinite(LengthElasticity) || LengthElasticity < 0f || LengthElasticity > 1f
                || !IsFinite(ElasticitySoften) || ElasticitySoften < 0f || ElasticitySoften > 1f
                || !IsFinite(Blend) || Blend < 0f || Blend > 1f
                || !IsFinite(AirDrag) || AirDrag < 0f || AirDrag > 1f
                || !IsFinite(Friction) || Friction < 0f || Friction > 1f)
            {
                error = "Elasticity, blend, drag, and friction values must be finite values from 0 to 1.";
                return false;
            }
            if (!IsFinite(Gravity) || !IsFinite(CollisionRadius) || CollisionRadius < 0f
                || !IsFinite(TailDirectionX) || !IsFinite(TailDirectionY) || !IsFinite(TailDirectionZ)
                || !IsFinite(TailLength) || TailLength < 0f)
            {
                error = "Gravity, collision radius, and tail values must be finite; lengths cannot be negative.";
                return false;
            }
            if (!Enum.IsDefined(typeof(JiggleAutoBool), Connected)
                || !Enum.IsDefined(typeof(JiggleAutoBool), InheritRotation)
                || !Enum.IsDefined(typeof(JiggleTailMode), TailMode))
            {
                error = "The bone configuration contains an invalid connection or tail mode.";
                return false;
            }
            if (TailMode == JiggleTailMode.Custom)
            {
                float directionLengthSquared = TailDirectionX * TailDirectionX
                    + TailDirectionY * TailDirectionY + TailDirectionZ * TailDirectionZ;
                if (directionLengthSquared <= 0.0000001f || TailLength <= 0f)
                {
                    error = "A custom tail requires a non-zero local direction and a positive length.";
                    return false;
                }
            }
            error = null;
            return true;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    [Serializable]
    internal sealed class JiggleBoneParameterData
    {
        public bool Enabled;
        public float RootElasticity = 0.8f;
        public float AngleElasticity = 0.6f;
        public float LengthElasticity = 0.8f;
        public float ElasticitySoften;
        public float Gravity = 1f;
        public float Blend = 1f;
        public float AirDrag;
        public float Friction = 0.1f;
        public float CollisionRadius = 0.1f;
        public JiggleAutoBool Connected = JiggleAutoBool.Auto;
        public JiggleAutoBool InheritRotation = JiggleAutoBool.Auto;
        public JiggleTailMode TailMode = JiggleTailMode.Auto;
        public float TailDirectionX;
        public float TailDirectionY = 1f;
        public float TailDirectionZ;
        public float TailLength;

        public static JiggleBoneParameterData FromSettings(JiggleBoneSettings settings)
        {
            settings = settings ?? new JiggleBoneSettings();
            return new JiggleBoneParameterData
            {
                Enabled = settings.Enabled,
                RootElasticity = settings.RootElasticity,
                AngleElasticity = settings.AngleElasticity,
                LengthElasticity = settings.LengthElasticity,
                ElasticitySoften = settings.ElasticitySoften,
                Gravity = settings.Gravity,
                Blend = settings.Blend,
                AirDrag = settings.AirDrag,
                Friction = settings.Friction,
                CollisionRadius = settings.CollisionRadius,
                Connected = settings.Connected,
                InheritRotation = settings.InheritRotation,
                TailMode = settings.TailMode,
                TailDirectionX = settings.TailDirectionX,
                TailDirectionY = settings.TailDirectionY,
                TailDirectionZ = settings.TailDirectionZ,
                TailLength = settings.TailLength
            };
        }

        public JiggleBoneSettings ToSettings()
        {
            return new JiggleBoneSettings
            {
                Enabled = Enabled,
                Mode = JiggleBoneMode.None,
                RootElasticity = RootElasticity,
                AngleElasticity = AngleElasticity,
                LengthElasticity = LengthElasticity,
                ElasticitySoften = ElasticitySoften,
                Gravity = Gravity,
                Blend = Blend,
                AirDrag = AirDrag,
                Friction = Friction,
                CollisionRadius = CollisionRadius,
                Connected = Connected,
                InheritRotation = InheritRotation,
                TailMode = TailMode,
                TailDirectionX = TailDirectionX,
                TailDirectionY = TailDirectionY,
                TailDirectionZ = TailDirectionZ,
                TailLength = TailLength
            };
        }
    }

    [Serializable]
    internal sealed class JiggleRendererSettings
    {
        public bool Enabled = true;
        public JiggleRenderMode RenderMode = JiggleRenderMode.Auto;
        public bool RecalculateNormals;
        public int SubdivisionLevel;
        public JiggleWeightSmoothingMode WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly;
        public int SmoothingIterations = 2;
        public float SmoothingStrength = 0.25f;
        public JiggleSeamMode SeamMode = JiggleSeamMode.Safe;
        public bool PreserveDominantBone = true;
        public int MaxProcessedVertices = 150000;

        public void Normalize()
        {
            SubdivisionLevel = Mathf.Clamp(SubdivisionLevel, 0, 2);
            SmoothingIterations = Mathf.Clamp(SmoothingIterations, 1, 4);
            SmoothingStrength = Mathf.Clamp01(SmoothingStrength);
            MaxProcessedVertices = Mathf.Clamp(MaxProcessedVertices, 1000, 1000000);
        }

        public JiggleRendererSettings Clone()
        {
            return (JiggleRendererSettings)MemberwiseClone();
        }

        public bool TryValidate(out string error)
        {
            if (!Enum.IsDefined(typeof(JiggleRenderMode), RenderMode)
                || !Enum.IsDefined(typeof(JiggleWeightSmoothingMode), WeightSmoothing)
                || !Enum.IsDefined(typeof(JiggleSeamMode), SeamMode))
            {
                error = "Renderer settings contain an invalid mode.";
                return false;
            }
            if (SubdivisionLevel < 0 || SubdivisionLevel > 2
                || SmoothingIterations < 1 || SmoothingIterations > 4
                || float.IsNaN(SmoothingStrength) || float.IsInfinity(SmoothingStrength)
                || SmoothingStrength < 0f || SmoothingStrength > 1f
                || MaxProcessedVertices < 1000 || MaxProcessedVertices > 1000000)
            {
                error = "Renderer settings contain an invalid budget, subdivision, or smoothing value.";
                return false;
            }
            error = null;
            return true;
        }
    }

    [Serializable]
    internal sealed class JiggleBoneRecord
    {
        public string BonePath;
        public JiggleBoneParameterData Parameters = new JiggleBoneParameterData();
    }

    [Serializable]
    internal sealed class JiggleRendererRecord
    {
        public string RendererPath;
        public int RendererKind;
        public JiggleRendererSettings Settings = new JiggleRendererSettings();
    }

    [Serializable]
    internal sealed class JiggleCharacterRecord
    {
        public int StudioObjectId = -1;
        public bool Enabled = true;
        public string DisplayName;
        public bool OnlyMarkedColliders = true;
        public int CollisionLayerMask = -1;
        public JiggleFrameRate BlenderSimulationRate = JiggleFrameRate.Hz60;
        public JiggleFrameRate RendererOutputRate = JiggleFrameRate.Hz60;
        public float GravityX;
        public float GravityY = -9.81f;
        public float GravityZ;
        public float WindX = 1f;
        public float WindY;
        public float WindZ;
        public bool WindEnabled;
        public float WindSpeed = 0.5f;
        public float WindTurbulence = 2f;
        public float WindEvolution = 0.1f;
        public float TeleportDistance = 5f;
        public float TeleportAngle = 150f;
        public float TeleportScaleRatio = 2f;
        public JiggleBoneRecord[] Bones = new JiggleBoneRecord[0];
        public JiggleRendererRecord[] Renderers = new JiggleRendererRecord[0];

        public JiggleCharacterRecord WithObjectId(int objectId)
        {
            JiggleCharacterRecord copy = (JiggleCharacterRecord)MemberwiseClone();
            copy.StudioObjectId = objectId;
            return copy;
        }
    }

    [Serializable]
    internal sealed class JiggleSceneState
    {
        public const int CurrentVersion = 6;
        public int Version = CurrentVersion;
        public bool Enabled = true;
        public JiggleCharacterRecord[] Characters = new JiggleCharacterRecord[0];
    }

    [Serializable]
    internal sealed class JiggleBoneParameterPreset
    {
        public const int CurrentVersion = 1;
        public int Version = CurrentVersion;
        public string Name = string.Empty;
        public string Description = string.Empty;
        public JiggleBoneParameterData Parameters = new JiggleBoneParameterData();
    }

    internal sealed class JiggleBonePresetInfo
    {
        public string FileName = string.Empty;
        public string Name = string.Empty;
        public string Description = string.Empty;
        public bool IsValid;
        public string Error = string.Empty;
    }

    internal sealed class JigglePerformanceStats
    {
        public float SimulationMilliseconds;
        public float InputMilliseconds;
        public float FleshSqueezeMilliseconds;
        public float SnapshotMilliseconds;
        public float SurfaceMilliseconds;
        public float FusedSurfaceMilliseconds;
        public float RendererMilliseconds;
        public float TotalMilliseconds;
        public float BakeMilliseconds;
        public float VertexMilliseconds;
        public float UploadMilliseconds;
        public int ActiveCharacters;
        public int ActiveRenderers;
        public int ActiveBones;
        public int AffectedVertices;
        public int InputVertices;
        public int DisplayVertices;
        public int PostSkinRenderers;
        public int FastRigRenderers;
        public int BakeCalls;
        public int MeshUploads;
        public int BoneTransformBuilds;
        public int PostSkinInputVertices;
        public int SurfaceRemapVertices;
        public int FusedSurfaceVertices;
        public int ParallelPasses;
        public int SkippedUpdates;
        public int LogicalSteps;
        public long LogicalFrameIndex;
        public int SkippedLogicalFrames;
        public bool OutputUpdated;
        public bool PhysicsComplete = true;
        public int DynamicPoseSignals;
        public bool CaptureActive;
        public int CaptureFrameRate;
        public string SamplingStage = "Waiting for PlayerLoop";
        public string LastError = string.Empty;

        public void ResetFrame()
        {
            SimulationMilliseconds = 0f;
            InputMilliseconds = 0f;
            FleshSqueezeMilliseconds = 0f;
            SnapshotMilliseconds = 0f;
            SurfaceMilliseconds = 0f;
            FusedSurfaceMilliseconds = 0f;
            RendererMilliseconds = 0f;
            TotalMilliseconds = 0f;
            BakeMilliseconds = 0f;
            VertexMilliseconds = 0f;
            UploadMilliseconds = 0f;
            ActiveCharacters = 0;
            ActiveRenderers = 0;
            ActiveBones = 0;
            AffectedVertices = 0;
            InputVertices = 0;
            DisplayVertices = 0;
            PostSkinRenderers = 0;
            FastRigRenderers = 0;
            BakeCalls = 0;
            MeshUploads = 0;
            BoneTransformBuilds = 0;
            PostSkinInputVertices = 0;
            SurfaceRemapVertices = 0;
            FusedSurfaceVertices = 0;
            ParallelPasses = 0;
            SkippedUpdates = 0;
            LogicalSteps = 0;
            LogicalFrameIndex = 0;
            SkippedLogicalFrames = 0;
            OutputUpdated = false;
            PhysicsComplete = true;
            LastError = string.Empty;
        }
    }
}
