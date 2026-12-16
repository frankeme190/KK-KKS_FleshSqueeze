using System;
using System.Runtime.Serialization;

namespace FleshSqueeze.Core
{
    // Zero intentionally selects the new solver for cards written before this field existed.
    [DataContract]
    public enum FollowAlgorithm { [EnumMember] GlobalShell = 0, [EnumMember] LegacyGraph = 1 }
    [DataContract]
    public enum ShellIntegration { [EnumMember] Area = 0, [EnumMember] OriginalVertices = 1 }

    [DataContract]
    public sealed class ShellSettings
    {
        [DataMember(Order = 0)] public float SoftMin = .90f;
        [DataMember(Order = 1)] public float SoftMax = 1.10f;
        [DataMember(Order = 2)] public float HardMin = .98f;
        [DataMember(Order = 3)] public float HardMax = 1.02f;
        [DataMember(Order = 4)] public float Attachment = 16;
        [DataMember(Order = 5)] public float Strain = 32;
        [DataMember(Order = 6)] public float Bending = 32;
        [DataMember(Order = 7)] public float Rigid = 1024;
        [DataMember(Order = 8)] public float Thickness = 32;
        [DataMember(Order = 9)] public float Volume = 32;
        [DataMember(Order = 10)] public float AreaFloor = .02f;
        [DataMember(Order = 11)] public int LinearIterations = 32;
        [DataMember(Order = 12)] public float Tolerance = .0001f;
        [DataMember(Order = 13, EmitDefaultValue = false)] public ShellIntegration Integration;

        public ShellSettings Copy() => (ShellSettings)MemberwiseClone();
        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            SoftMin = .9f; SoftMax = 1.1f; HardMin = .98f; HardMax = 1.02f;
            Attachment = 16; Strain = 32; Bending = 32; Rigid = 1024; Thickness = Volume = 32;
            AreaFloor = .02f; LinearIterations = 32; Tolerance = .0001f;
            Integration = ShellIntegration.Area;
        }
        public void Validate()
        {
            if (Integration != ShellIntegration.Area && Integration != ShellIntegration.OriginalVertices)
                throw new InvalidOperationException("Invalid shell material integration");
            if (!Numbers.Finite(SoftMin) || !Numbers.Finite(SoftMax) || !Numbers.Finite(HardMin) || !Numbers.Finite(HardMax) || SoftMin <= 0 || HardMin <= 0 || SoftMin > 1 || HardMin > 1 || SoftMax < 1 || HardMax < 1 || SoftMax > 4 || HardMax > 4)
                throw new InvalidOperationException("Invalid shell strain range");
            if (!Numbers.Finite(AreaFloor) || AreaFloor < .0001f || AreaFloor > .25f || LinearIterations < 4 || LinearIterations > 128 || !Numbers.Finite(Tolerance) || Tolerance < .000001f || Tolerance > .01f)
                throw new InvalidOperationException("Invalid shell numerical settings");
            CheckWeight(Attachment); CheckWeight(Strain); CheckWeight(Bending);
            CheckWeight(Rigid); CheckWeight(Thickness); CheckWeight(Volume);
        }
        static void CheckWeight(float value)
        {
            if (!Numbers.Finite(value) || value < 0 || value > 4096)
                throw new InvalidOperationException("Invalid shell stiffness");
        }
    }
}
