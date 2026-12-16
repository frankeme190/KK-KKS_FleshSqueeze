using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace FleshSqueeze.Core
{
    public enum PaintField
    {
        Pressure,
        Protection,
        Follow,
        Rigidity,
        Fixed
    }

    [DataContract]
    public sealed class RigidRegion
    {
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public string Name = "刚性组";
        [DataMember(Order = 2)]
        public string MaskId;
    }

    [DataContract]
    public sealed class FollowBake
    {
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public string BodyOperationId;
        [DataMember(Order = 2)]
        public string Signature;
        [DataMember(Order = 3)]
        public V3[] Delta;
        [DataMember(Order = 4)]
        public MeshLocator Mesh;
        [DataMember(Order = 5)]
        public string TargetId;
        [DataMember(Order = 6, EmitDefaultValue = false)]
        public int[] DeltaNegativeZeros;
    }

    [DataContract]
    public sealed class FollowSettings
    {
        [DataMember(Order = 0)]
        public bool Enabled;
        [DataMember(Order = 1)]
        public float Strength = 1;
        [DataMember(Order = 2)]
        public float Range = .05f;
        [DataMember(Order = 3)]
        public bool SetGap;
        [DataMember(Order = 4)]
        public float Gap = .001f;
        [DataMember(Order = 5)]
        public float Preserve = .35f;
        [DataMember(Order = 6)]
        public float Thickness = 1;
        [DataMember(Order = 7)]
        public float ThicknessRange = .02f;
        [DataMember(Order = 8)]
        public float Volume;
        [DataMember(Order = 9)]
        public float MaxMove = .05f;
        [DataMember(Order = 10)]
        public int Nodes = 256;
        [DataMember(Order = 11)]
        public int Iterations = 6;
        [DataMember(Order = 12)]
        public string FollowId, RigidityId, FixedId;
        [DataMember(Order = 13)]
        public List<RigidRegion> Groups = new List<RigidRegion>();
        [DataMember(Order = 14)]
        public float Correction = .35f;
        [DataMember(Order = 15, EmitDefaultValue = false)]
        public bool StableContact;
        [DataMember(Order = 16, EmitDefaultValue = false)]
        public bool BalancedConstraints;
        [DataMember(Order = 17, EmitDefaultValue = false)]
        public FollowAlgorithm Algorithm;
        [DataMember(Order = 18, EmitDefaultValue = false)]
        public ShellSettings Shell = new ShellSettings();
        [DataMember(Order = 19, EmitDefaultValue = false)]
        public bool SharedMaterial;
        [DataMember(Order = 20, EmitDefaultValue = false)]
        public FollowSettings MaterialBeforeSharing;
        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            Correction = .35f;
            Shell = new ShellSettings();
        }

        // Group coefficients are shared; field IDs and rigid regions always belong to one mesh.
        public void CopyParametersFrom(FollowSettings value)
        {
            Enabled = value.Enabled;
            Strength = value.Strength;
            Range = value.Range;
            SetGap = value.SetGap;
            Gap = value.Gap;
            Preserve = value.Preserve;
            Thickness = value.Thickness;
            ThicknessRange = value.ThicknessRange;
            Volume = value.Volume;
            MaxMove = value.MaxMove;
            Nodes = value.Nodes;
            Iterations = value.Iterations;
            Correction = value.Correction;
            StableContact = value.StableContact;
            BalancedConstraints = value.BalancedConstraints;
            Algorithm = value.Algorithm;
            Shell = (value.Shell ?? new ShellSettings()).Copy();
        }

        public IEnumerable<string> FieldIds()
        {
            return new[]
            {
                FollowId,
                RigidityId,
                FixedId
            }.Concat(Groups.Select(g => g.MaskId)).Where(id => id != null);
        }

        public FollowSettings Copy()
        {
            var copy = (FollowSettings)MemberwiseClone();
            copy.Shell = (Shell ?? new ShellSettings()).Copy();
            copy.MaterialBeforeSharing = MaterialBeforeSharing == null ? null : MaterialBeforeSharing.Copy();
            copy.Groups = Groups.Select(g => new RigidRegion { Id = g.Id, Name = g.Name, MaskId = g.MaskId }).ToList();
            return copy;
        }

        public string FieldId(PaintField kind)
        {
            return kind == PaintField.Follow ? FollowId : kind == PaintField.Rigidity ? RigidityId : FixedId;
        }

        public void SetField(PaintField kind, string id)
        {
            if (kind == PaintField.Follow)
                FollowId = id;
            else if (kind == PaintField.Rigidity)
                RigidityId = id;
            else if (kind == PaintField.Fixed)
                FixedId = id;
            else
                throw new ArgumentOutOfRangeException("kind");
        }

        public void RemapFields(Func<string, string> map)
        {
            if (FollowId != null)
                FollowId = map(FollowId);
            if (RigidityId != null)
                RigidityId = map(RigidityId);
            if (FixedId != null)
                FixedId = map(FixedId);
            foreach (var group in Groups)
                group.MaskId = map(group.MaskId);
        }

        public void Validate()
        {
            if (Algorithm != FollowAlgorithm.GlobalShell && Algorithm != FollowAlgorithm.LegacyGraph)
                throw new InvalidOperationException("Unknown source follow algorithm");
            if (Shell == null) Shell = new ShellSettings();
            Shell.Validate();
            foreach (float value in new[]
            {
                Strength,
                Preserve,
                Thickness,
                Volume,
                Correction
            }

            )
                if (!Numbers.Finite(value) || value < 0 || value > 1)
                    throw new InvalidOperationException("Invalid follow coefficient");
            if (!Numbers.Finite(Range) || Range <= 0 || !Numbers.Finite(Gap) || Gap < 0 || !Numbers.Finite(ThicknessRange) || ThicknessRange <= 0 || !Numbers.Finite(MaxMove) || MaxMove < 0 || Nodes < 16 || Nodes > 2048 || Iterations < 1 || Iterations > 24)
                throw new InvalidOperationException("Invalid follow settings");
            if (Groups == null)
                Groups = new List<RigidRegion>();
            var ids = new HashSet<string>();
            foreach (var group in Groups)
                if (group == null || string.IsNullOrEmpty(group.Id) || !ids.Add(group.Id) || string.IsNullOrEmpty(group.MaskId))
                    throw new InvalidOperationException("Invalid rigid region");
        }
    }

    public static class BindingFields
    {
        public static void SynchronizeGroupParameters(this BindingRecord binding)
        {
            if (!binding.SourceGroup)
                return;
            var shared = binding.FollowAt(0);
            for (int part = 1; part <= binding.Variants.Count; part++)
                binding.FollowAt(part).CopyParametersFrom(shared);
        }

        public static MeshLocator SourceAt(this BindingRecord binding, int variant)
        {
            return variant == 0 ? binding.Source : binding.Variants[variant - 1].Mesh;
        }

        public static FollowSettings FollowAt(this BindingRecord binding, int variant)
        {
            if (variant == 0)
                return binding.Follow ?? (binding.Follow = new FollowSettings());
            var v = binding.Variants[variant - 1];
            return v.Follow ?? (v.Follow = new FollowSettings());
        }

        public static string FieldId(this BindingRecord binding, PaintField kind, int variant = 0)
        {
            if (kind == PaintField.Protection)
                return binding.ProtectionId;
            if (kind == PaintField.Pressure)
                return variant == 0 ? binding.PressureId : binding.Variants[variant - 1].PressureId;
            return binding.FollowAt(variant).FieldId(kind);
        }

        public static void SetField(this BindingRecord binding, PaintField kind, int variant, string id)
        {
            if (kind == PaintField.Protection)
                binding.ProtectionId = id;
            else if (kind == PaintField.Pressure)
            {
                if (variant == 0)
                    binding.PressureId = id;
                else
                    binding.Variants[variant - 1].PressureId = id;
            }
            else
                binding.FollowAt(variant).SetField(kind, id);
        }

        public static IEnumerable<string> FieldIds(this BindingRecord binding)
        {
            return new[]
            {
                binding.PressureId,
                binding.ProtectionId
            }.Concat(binding.FollowAt(0).FieldIds()).Concat(binding.Variants.SelectMany(v => new[] { v.PressureId }.Concat((v.Follow ?? (v.Follow = new FollowSettings())).FieldIds()))).Where(id => id != null);
        }

        public static IEnumerable<string> SourceFieldIds(this BindingRecord binding, int variant)
        {
            return new[]
            {
                binding.FieldId(PaintField.Pressure, variant)
            }.Concat(binding.FollowAt(variant).FieldIds()).Where(id => id != null);
        }

        public static void RemapFields(this BindingRecord binding, Func<string, string> map)
        {
            if (binding.PressureId != null)
                binding.PressureId = map(binding.PressureId);
            if (binding.ProtectionId != null)
                binding.ProtectionId = map(binding.ProtectionId);
            binding.FollowAt(0).RemapFields(map);
            for (int i = 1; i <= binding.Variants.Count; i++)
            {
                binding.Variants[i - 1].PressureId = map(binding.Variants[i - 1].PressureId);
                binding.FollowAt(i).RemapFields(map);
            }
        }

        public static void RemapSourceFields(this BindingRecord binding, int variant, Func<string, string> map)
        {
            string pressure = binding.FieldId(PaintField.Pressure, variant);
            if (pressure != null)
                binding.SetField(PaintField.Pressure, variant, map(pressure));
            binding.FollowAt(variant).RemapFields(map);
        }
    }
}
