using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace FleshSqueeze.Core
{
    [DataContract]
    public sealed class ParameterPreset
    {
        [DataMember]
        public int Schema = 1;
        [DataMember]
        public Parameters Parameters;
    }

    public static class Identity
    {
        public static string New()
        {
            return Guid.NewGuid().ToString("N");
        }
    }

    [DataContract]
    public sealed class MeshLocator
    {
        [DataMember(Order = 0)]
        public string Owner;
        [DataMember(Order = 1)]
        public string Path;
        [DataMember(Order = 2)]
        public bool Skinned;
        [DataMember(Order = 3)]
        public int Ordinal;
        [DataMember(Order = 4)]
        public string Signature;
        [DataMember(Order = 5)]
        public string Model;
        public string Key
        {
            get
            {
                return Owner + "|" + Path + "|" + Skinned + "|" + Ordinal;
            }
        }

        public MeshLocator Copy()
        {
            return (MeshLocator)MemberwiseClone();
        }
    }

    [DataContract]
    public sealed class WeightField
    {
        // Editing revision is local to the session; cards contain the values themselves.
        public int Revision;
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public string Signature;
        [DataMember(Order = 2)]
        public float[] Values;
        [DataMember(Order = 3)]
        public V3[] Reference;
        [DataMember(Order = 4)]
        public int[] Triangles;
        [DataMember(Order = 5)]
        public V3[] Normals;
        [DataMember(Order = 6)]
        public bool Paused;
        [DataMember(Order = 7)]
        public string Reason;
        [DataMember(Order = 8)]
        public List<WeightBackup> Backups = new List<WeightBackup>();
        [DataMember(Order = 9)]
        public string[] Regions;
    }

    [DataContract]
    public sealed class WeightBackup
    {
        [DataMember(Order = 0)]
        public float[] Values;
        [DataMember(Order = 1)]
        public V3[] Reference;
        [DataMember(Order = 2)]
        public int[] Triangles;
        [DataMember(Order = 3)]
        public string Signature, Reason;
        [DataMember(Order = 4)]
        public V3[] Normals;
        [DataMember(Order = 5)]
        public string[] Regions;
    }

    [DataContract]
    public sealed class BindingRecord
    {
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public string TargetId;
        [DataMember(Order = 2)]
        public MeshLocator Source;
        [DataMember(Order = 3)]
        public Parameters Parameters = new Parameters();
        [DataMember(Order = 4)]
        public bool Enabled = true;
        [DataMember(Order = 5)]
        public bool IgnoreVisibility;
        [DataMember(Order = 6)]
        public string PressureId, ProtectionId;
        [DataMember(Order = 7)]
        public string Scope = "character";
        [DataMember(Order = 8)]
        public int Coordinate;
        [DataMember(Order = 9)]
        public string Owner;
        [DataMember(Order = 10)]
        public string Name = "来源";
        [DataMember(Order = 11)]
        public List<SourceVariant> Variants = new List<SourceVariant>();
        [DataMember(Order = 12)]
        public FollowSettings Follow = new FollowSettings();
        [DataMember(Order = 13, EmitDefaultValue = false)]
        public bool SourceGroup;
        [DataMember(Order = 14, EmitDefaultValue = false)]
        public bool AutomaticScope;
    }

    [DataContract]
    public sealed class SourceVariant
    {
        [DataMember(Order = 0)]
        public MeshLocator Mesh;
        [DataMember(Order = 1)]
        public string PressureId;
        [DataMember(Order = 2)]
        public string Name;
        [DataMember(Order = 3)]
        public FollowSettings Follow = new FollowSettings();
    }

    [DataContract]
    public sealed class MeshOperation
    {
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public string Kind;
        [DataMember(Order = 2)]
        public string InputSignature;
        [DataMember(Order = 3)]
        public string OutputSignature;
        [DataMember(Order = 4)]
        public int[] Faces;
        [DataMember(Order = 5)]
        public V3[] Delta;
        [DataMember(Order = 6)]
        public string Name;
        [DataMember(Order = 7)]
        public string[] Bindings;
        [DataMember(Order = 8)]
        public string Scope = "character";
        [DataMember(Order = 9)]
        public int Coordinate;
        [DataMember(Order = 10)]
        public V3[] DeltaNormals;
        [DataMember(Order = 11)]
        public V3[] DeltaTangents;
        [DataMember(Order = 12)]
        public float Weight = 100;
        [DataMember(Order = 13)]
        public bool Paused;
        [DataMember(Order = 14)]
        public string Reason;
        [DataMember(Order = 15)]
        public int Algorithm;
        [DataMember(Order = 16)]
        public int[] WeldGroups;
        [DataMember(Order = 17, EmitDefaultValue = false)]
        public BakeEvidence Bake;
        [DataMember(Order = 18, EmitDefaultValue = false)]
        public int[] DeltaNegativeZeros;
        [DataMember(Order = 19, EmitDefaultValue = false)]
        public int[] NormalNegativeZeros;
        [DataMember(Order = 20, EmitDefaultValue = false)]
        public int[] TangentNegativeZeros;
        [DataMember(Order = 21, EmitDefaultValue = false)]
        public int Cuts;
        [DataMember(Order = 22, EmitDefaultValue = false)]
        public string InputParts;
        [DataMember(Order = 23, EmitDefaultValue = false)]
        public string OutputParts;
        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            Weight = 100;
        }
    }

    [DataContract]
    public sealed class BakeEvidence
    {
        [DataMember(Order = 0)]
        public string ReferenceSignature;
        [DataMember(Order = 1)]
        public string InputFingerprint;
        [DataMember(Order = 2)]
        public float Limit;
        [DataMember(Order = 3)]
        public float Error;
        [DataMember(Order = 4)]
        public float Tolerance;
        [DataMember(Order = 5)]
        public int Iterations;
        [DataMember(Order = 6)]
        public string[] SourceIds;
        [DataMember(Order = 7)]
        public Parameters[] Parameters;
        [DataMember(Order = 8, EmitDefaultValue = false)]
        public float CorrectiveSmoothing;
    }

    [DataContract]
    public sealed class TargetRecord
    {
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public MeshLocator Mesh;
        [DataMember(Order = 2)]
        public float Limit;
        [DataMember(Order = 3)]
        public bool Enabled = true;
        [DataMember(Order = 4)]
        public List<MeshOperation> Operations = new List<MeshOperation>();
        [DataMember(Order = 5)]
        public string Name = "目标";
        [DataMember(Order = 6)]
        public bool Static = true;
        [DataMember(Order = 7, EmitDefaultValue = false)]
        public bool SourceOnly;
        [DataMember(Order = 8, EmitDefaultValue = false)]
        public float CorrectiveSmoothing;
    }

    [DataContract]
    public sealed class RecoveryRecord
    {
        [DataMember(Order = 0)]
        public string Id = Identity.New();
        [DataMember(Order = 1)]
        public string Reason;
        [DataMember(Order = 2)]
        public byte[] Snapshot;
        [DataMember(Order = 3)]
        public string Time = DateTime.UtcNow.ToString("o");
        [DataMember(Order = 4, EmitDefaultValue = false)]
        public bool Paused;
    }

    [DataContract]
    public sealed class DocumentState
    {
        [DataMember(Order = 0)]
        public int Schema = 3;
        [DataMember(Order = 1)]
        public string Id = Identity.New();
        [DataMember(Order = 2)]
        public string Product = "FleshSqueeze 0.1.0-preview";
        [DataMember(Order = 3)]
        public List<TargetRecord> Targets = new List<TargetRecord>();
        [DataMember(Order = 4)]
        public List<BindingRecord> Bindings = new List<BindingRecord>();
        [DataMember(Order = 5)]
        public List<WeightField> Fields = new List<WeightField>();
        [DataMember(Order = 6)]
        public List<RecoveryRecord> Recoveries = new List<RecoveryRecord>();
        [DataMember(Order = 7)]
        public List<OwnerSettings> Owners = new List<OwnerSettings>();
        [DataMember(Order = 8)]
        public List<MeshEditSettings> MeshSettings = new List<MeshEditSettings>();
        [DataMember(Order = 9)]
        public List<FollowBake> SourceBakes = new List<FollowBake>();
        [DataMember(Order = 10, EmitDefaultValue = false)]
        public string CoordinateSpace = DataIdentity.Platform;
        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            // All documents written before the first KK release used KKS outfit indices.
            CoordinateSpace = "KKS";
        }

        public WeightField Field(string id)
        {
            return Fields.Find(f => f.Id == id);
        }

        public void Validate(ICollection<string> changedFields = null)
        {
            if (CoordinateSpace == null)
                CoordinateSpace = "KKS";
            if (CoordinateSpace != "KK" && CoordinateSpace != "KKS")
                throw new InvalidOperationException("Unsupported coordinate space: " + CoordinateSpace);
            if (Schema != 1 && Schema != 2 && Schema != 3)
                throw new InvalidOperationException("Unsupported FleshSqueeze schema: " + Schema);
            if (Targets == null || Bindings == null || Fields == null || Recoveries == null)
                throw new InvalidOperationException("Incomplete document");
            if (Owners == null)
                Owners = new List<OwnerSettings>();
            if (MeshSettings == null)
                MeshSettings = new List<MeshEditSettings>();
            if (SourceBakes == null)
                SourceBakes = new List<FollowBake>();
            var settingKeys = new HashSet<string>();
            foreach (var s in MeshSettings)
            {
                CheckLocator(s.Mesh);
                CheckScope(s.Scope, s.Coordinate);
                if (!settingKeys.Add(s.Key))
                    throw new InvalidOperationException("Duplicate mesh settings");
                if (s.Excluded == null)
                    s.Excluded = new int[0];
                foreach (int i in s.Excluded)
                    if (i < 0)
                        throw new InvalidOperationException("Invalid excluded seam");
            }

            var ownerIds = new HashSet<string>();
            foreach (var owner in Owners)
                if (owner == null || string.IsNullOrEmpty(owner.Owner) || !ownerIds.Add(owner.Owner))
                    throw new InvalidOperationException("Invalid owner settings");
            var ids = new HashSet<string>();
            foreach (var target in Targets)
            {
                CheckId(ids, target.Id);
                CheckLocator(target.Mesh);
                if (!Numbers.Finite(target.Limit) || target.Limit < 0 || !Numbers.Finite(target.CorrectiveSmoothing) || target.CorrectiveSmoothing < 0 || target.CorrectiveSmoothing > 1 || target.Operations == null)
                    throw new InvalidOperationException("Invalid target");
                var operationIds = new HashSet<string>();
                foreach (var op in target.Operations)
                {
                    CheckId(operationIds, op.Id);
                    CheckScope(op.Scope, op.Coordinate);
                    if (string.IsNullOrEmpty(op.InputSignature) || string.IsNullOrEmpty(op.OutputSignature))
                        throw new InvalidOperationException("Missing operation signature");
                    if (op.Bake != null)
                    {
                        var evidence = op.Bake;
                        if (!Numbers.Finite(evidence.CorrectiveSmoothing) || evidence.CorrectiveSmoothing < 0 || evidence.CorrectiveSmoothing > 1)
                            throw new InvalidOperationException("Invalid bake corrective smoothing");
                        if (string.IsNullOrEmpty(evidence.ReferenceSignature) || string.IsNullOrEmpty(evidence.InputFingerprint) || !Numbers.Finite(evidence.Limit) || evidence.Limit < 0 || !Numbers.Finite(evidence.Error) || evidence.Error < 0 || !Numbers.Finite(evidence.Tolerance) || evidence.Tolerance <= 0 || evidence.Error > evidence.Tolerance || evidence.Iterations < 1 || evidence.Iterations > 32 || evidence.SourceIds == null || evidence.Parameters == null || evidence.SourceIds.Length != evidence.Parameters.Length)
                            throw new InvalidOperationException("Invalid reference bake evidence");
                        foreach (var parameters in evidence.Parameters)
                            parameters.Validate();
                    }

                    if (op.Kind == "subdivide")
                    {
                        if (op.Algorithm < 0 || op.Algorithm > 4)
                            throw new InvalidOperationException("Unsupported subdivision algorithm");
                        if (op.Algorithm >= 2 && op.WeldGroups == null)
                            throw new InvalidOperationException("Missing subdivision weld identity");
                        if (op.Algorithm == 4 && (op.Cuts < 1 || op.Cuts > 3) || op.Algorithm != 4 && op.Cuts != 0)
                            throw new InvalidOperationException("Invalid subdivision cut count");
                        if (op.Faces == null)
                            throw new InvalidOperationException("Missing subdivision selection");
                        foreach (int f in op.Faces)
                            if (f < 0)
                                throw new InvalidOperationException("Invalid subdivision face");
                    }
                    else if (op.Kind == "basis" || op.Kind == "blendshape")
                    {
                        if (op.Delta == null)
                            throw new InvalidOperationException("Missing bake delta");
                        CheckVectors(op.Delta, op.Delta.Length);
                        CheckVectors(op.DeltaNormals, op.Delta.Length);
                        CheckVectors(op.DeltaTangents, op.Delta.Length);
                        if (op.Kind == "blendshape" && (string.IsNullOrEmpty(op.Name) || !Numbers.Finite(op.Weight) || op.Weight < 0 || op.Weight > 100))
                            throw new InvalidOperationException("Invalid baked shape");
                    }
                    else
                        throw new InvalidOperationException("Unknown mesh operation");
                }
            }

            foreach (var bake in SourceBakes)
            {
                if (bake == null)
                    throw new InvalidOperationException("Missing source bake");
                CheckId(ids, bake.Id);
                CheckLocator(bake.Mesh);
                if (string.IsNullOrEmpty(bake.Signature) || bake.Delta == null || !Targets.Exists(t => t.Id == bake.TargetId && t.Operations.Exists(o => o.Id == bake.BodyOperationId && o.Kind != "subdivide")))
                    throw new InvalidOperationException("Invalid source bake reference");
                CheckVectors(bake.Delta, bake.Delta.Length);
            }

            foreach (var field in Fields)
            {
                CheckId(ids, field.Id);
                if (changedFields != null && !changedFields.Contains(field.Id))
                    continue;
                CheckField(field.Values, field.Reference, field.Triangles, field.Normals, field.Regions);
                if (field.Backups == null)
                    field.Backups = new List<WeightBackup>();
                foreach (var backup in field.Backups)
                    CheckField(backup.Values, backup.Reference, backup.Triangles, backup.Normals, backup.Regions);
            }

            foreach (var binding in Bindings)
            {
                CheckId(ids, binding.Id);
                CheckLocator(binding.Source);
                CheckScope(binding.Scope, binding.Coordinate);
                if (binding.Parameters == null || !Targets.Exists(t => t.Id == binding.TargetId))
                    throw new InvalidOperationException("Broken binding reference");
                binding.Parameters.Validate();
                if (binding.Variants == null)
                    binding.Variants = new List<SourceVariant>();
                if (binding.PressureId != null && Field(binding.PressureId) == null || binding.ProtectionId != null && Field(binding.ProtectionId) == null)
                    throw new InvalidOperationException("Broken field reference: binding=" + binding.Id + "; pressure=" + (binding.PressureId ?? "<null>") + "; protection=" + (binding.ProtectionId ?? "<null>") + "; fields=" + string.Join(",", Fields.GetRange(0, Math.Min(20, Fields.Count)).ConvertAll(f => f.Id).ToArray()));
                foreach (var v in binding.Variants)
                {
                    CheckLocator(v.Mesh);
                    if (v.PressureId == null || Field(v.PressureId) == null)
                        throw new InvalidOperationException("Broken source variant");
                }

                for (int part = 0; part <= binding.Variants.Count; part++)
                    binding.FollowAt(part).Validate();
                binding.SynchronizeGroupParameters();
                foreach (string id in binding.FieldIds())
                    if (Field(id) == null)
                        throw new InvalidOperationException("Broken follow field reference");
            }

            var recoveryIds = new HashSet<string>();
            foreach (var recovery in Recoveries)
            {
                CheckId(recoveryIds, recovery.Id);
                if (recovery.Snapshot == null || recovery.Snapshot.Length < 4)
                    throw new InvalidOperationException("Missing recovery snapshot");
            }
        }

        static void CheckLocator(MeshLocator locator)
        {
            if (locator == null || string.IsNullOrEmpty(locator.Owner) || locator.Path == null || locator.Ordinal < 0)
                throw new InvalidOperationException("Invalid mesh locator");
        }

        static void CheckScope(string scope, int coordinate)
        {
            if (scope != "character" && scope != "coordinate" && scope != "scene" || coordinate < 0)
                throw new InvalidOperationException("Invalid data scope");
        }

        static void CheckVectors(V3[] values, int count)
        {
            if (values == null)
                return;
            if (values.Length != count)
                throw new InvalidOperationException("Bake attribute count mismatch");
            foreach (var value in values)
                if (!value.IsFinite)
                    throw new InvalidOperationException("Non-finite bake attribute");
        }

        static void CheckField(float[] values, V3[] reference, int[] triangles, V3[] normals, string[] regions)
        {
            if (values == null || reference == null || triangles == null || values.Length != reference.Length || regions != null && regions.Length != values.Length)
                throw new InvalidOperationException("Incomplete weight field");
            foreach (float value in values)
                if (!Numbers.Finite(value) || value < 0 || value > 1)
                    throw new InvalidOperationException("Invalid weight");
            if (triangles.Length % 3 != 0 || normals != null && normals.Length != reference.Length)
                throw new InvalidOperationException("Invalid reference geometry");
            CheckVectors(reference, values.Length);
            CheckVectors(normals, values.Length);
            foreach (int i in triangles)
                if (i < 0 || i >= reference.Length)
                    throw new InvalidOperationException("Reference triangle outside field");
        }

        static void CheckId(HashSet<string> ids, string id)
        {
            if (string.IsNullOrEmpty(id) || !ids.Add(id))
                throw new InvalidOperationException("Duplicate or missing ID");
        }
    }

    [DataContract]
    public sealed class MeshEditSettings
    {
        [DataMember(Order = 0)]
        public MeshLocator Mesh;
        [DataMember(Order = 1)]
        public bool Weld = true;
        [DataMember(Order = 2)]
        public string Signature;
        [DataMember(Order = 3)]
        public int[] Excluded = new int[0];
        [DataMember(Order = 4)]
        public string Scope = "character";
        [DataMember(Order = 5)]
        public int Coordinate;
        public string Key
        {
            get
            {
                return Mesh.Key + "|" + Scope + "|" + Coordinate;
            }
        }

        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            Weld = true;
            Excluded = new int[0];
            Scope = "character";
        }
    }

    [DataContract]
    public sealed class OwnerSettings
    {
        [DataMember(Order = 0)]
        public string Owner;
        [DataMember(Order = 1)]
        public bool Enabled = true;
    }
}
