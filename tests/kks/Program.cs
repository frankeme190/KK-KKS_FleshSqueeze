using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using FleshSqueeze.Persistence;

class KksPersistenceTests
{
    static int assertions;
    static void Assert(bool ok, string name)
    {
        assertions++;
        if (!ok)
            throw new Exception(name);
    }

    static int Main(string[] args)
    {
        string game = args[0];
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string name = new AssemblyName(e.Name).Name;
            foreach (string folder in new[]
            {
                "CharaStudio_Data/Managed",
                "BepInEx/core",
                "BepInEx/plugins",
#if KK
                "BepInEx/plugins/KK_BepisPlugins"
#else
                "BepInEx/plugins/KKS_BepisPlugins"
#endif
            }

            )
            {
                foreach (string file in Directory.GetFiles(Path.Combine(game, folder), "*.dll", SearchOption.TopDirectoryOnly))
                    try
                    {
                        if (AssemblyName.GetAssemblyName(file).Name == name)
                            return Assembly.LoadFrom(file);
                    }
                    catch
                    {
                    }
            }

            return null;
        };
        try
        {
            Run();
            BakeContextRoundtrip();
            FollowRoundtrip();
            SourceGroupRoundtrip();
            FollowCorrectionCompatibility();
            ShellCompatibility();
            StaticCompatibility();
            ProjectionCompatibility();
            ParameterDefaultsCompatibility();
            CoordinateImportCompatibility();
            CoordinateSpaceCompatibility();
            NestedRecoveryCompatibility();
            OpaqueRecoveryLoadCompatibility();
            NegativeZeroCompatibility();
            JsonNullCompatibility();
            CrossHostExchange(args);
            Console.WriteLine("PASS " + DataIdentity.Platform + " persistence " + assertions + " assertions (no Unity native calls)");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    static void JsonNullCompatibility()
    {
        var source = Sample();
        foreach (var binding in source.Bindings)
        {
            binding.PressureId = null;
            binding.ProtectionId = null;
            binding.Variants.Clear();
        }

        source.Targets[0].Mesh.Path = "";
        source.Targets[0].Mesh.Model = "";
        source.Fields[0].Normals = null;
        source.Fields[0].Regions = null;
        source.Fields[0].Triangles = new int[0];
        var loaded = DocumentCodec.Decode(DocumentCodec.Encode(source));
        Assert(loaded.Bindings.All(b => b.PressureId == null && b.ProtectionId == null && b.Follow.FollowId == null && b.Follow.RigidityId == null && b.Follow.FixedId == null), "JSON null optional field references remain null under Unity 5.6 Mono rather than becoming empty IDs");
        Assert(loaded.Fields[0].Normals == null && loaded.Fields[0].Regions == null && loaded.Fields[0].Backups.Count == 0, "JSON null reference arrays and valid empty backup lists retain distinct meanings");
        Assert(loaded.Targets[0].Mesh.Path == "" && loaded.Targets[0].Mesh.Model == "" && loaded.Fields[0].Triangles.Length == 0, "valid empty root paths strings and index arrays are not normalized to null");
        source.Fields[0].Regions = new[]
        {
            null,
            "",
            "valid"
        };
        loaded = DocumentCodec.Decode(DocumentCodec.Encode(source));
        Assert(loaded.Fields[0].Regions[0] == null && loaded.Fields[0].Regions[1] == "" && loaded.Fields[0].Regions[2] == "valid", "nullable region array items remain distinct from valid empty names");
        source.Bindings[0].PressureId = "";
        bool invalid = false;
        try
        {
            source.Validate();
        }
        catch (InvalidOperationException)
        {
            invalid = true;
        }

        Assert(invalid, "explicit empty reference ID still fails strict validation");
    }

    static void OpaqueRecoveryLoadCompatibility()
    {
        byte[] opaque = new byte[]
        {
            70,
            83,
            81,
            49,
            0,
            0,
            0,
            0
        };
        using (var engine = new Engine())
        {
            var store = new Store(engine);
            store.LoadCharacter("actorA", Sample(), false);
            var recovery = new RecoveryRecord
            {
                Reason = "opaque history",
                Snapshot = opaque,
                Paused = true
            };
            engine.State.Recoveries.Add(recovery);
            store.LoadCharacter("actorA", Sample(), false);
            Assert(engine.State.Recoveries.Exists(r => r.Id == recovery.Id && r.Paused && r.Snapshot.SequenceEqual(opaque)), "reloading character preserves opaque paused history without decoding or deleting it");
            var scene = Sample();
            Store.RemapOwners(scene, new System.Collections.Generic.Dictionary<string, string> { { "self", "actorA" } });
            store.LoadScene(scene, false, new[] { "actorA" });
            Assert(engine.State.Recoveries.Exists(r => r.Id == recovery.Id && r.Snapshot.SequenceEqual(opaque)), "scene load preserves opaque paused history while replacing active target records");
            engine.State.Recoveries[0].Paused = false;
            store.LoadScene(scene, false, new[] { "actorA" });
            Assert(engine.State.Recoveries[0].Paused && engine.State.Recoveries[0].Snapshot.SequenceEqual(opaque), "scene load marks previously unmarked malformed history paused and preserves its bytes");
            var duplicate = new DocumentState();
            duplicate.Recoveries.Add(new RecoveryRecord { Id = recovery.Id, Reason = "same opaque history", Snapshot = (byte[])opaque.Clone(), Paused = true });
            store.Merge(duplicate);
            Assert(engine.State.Recoveries.Count(r => r.Id == recovery.Id) == 1 && engine.State.Recoveries.Find(r => r.Id == recovery.Id).Paused, "identical opaque backup IDs deduplicate by bytes without serializer access");
            duplicate.Recoveries[0].Snapshot = new byte[]
            {
                70,
                83,
                81,
                49,
                1,
                0,
                0,
                0
            };
            duplicate.Recoveries[0].Paused = false;
            store.Merge(duplicate);
            Assert(engine.State.Recoveries.Count == 2 && engine.State.Recoveries.All(r => r.Paused), "different opaque bytes with the same ID are both preserved under distinct IDs");
            store.RemoveOwner("actorA");
            Assert(engine.State.Recoveries.Count == 2 && engine.State.Recoveries.All(r => r.Paused), "owner deletion cannot claim ownership of opaque paused histories");
        }

        using (var engine = new Engine())
        {
            var store = new Store(engine);
            store.LoadCharacter("actorA", Sample(), false);
            var container = new DocumentState();
            container.Recoveries.Add(new RecoveryRecord { Snapshot = DocumentCodec.Encode(RecoveryLayer("actorB", 1.5f)) });
            var recovery = new RecoveryRecord
            {
                Snapshot = DocumentCodec.Encode(container)
            };
            engine.State.Recoveries.Add(recovery);
            store.LoadCharacter("actorA", Sample(), false);
            Assert(engine.State.Recoveries.Exists(r => r.Id == recovery.Id), "character reload does not discard empty parent containers carrying another owner's nested history");
            var old = Sample();
            old.Recoveries.Add(new RecoveryRecord { Snapshot = opaque });
            old.CoordinateSpace = DataIdentity.Platform == "KK" ? "KKS" : "KK";
            var converted = CoordinateRemap.ForHost(old, DataIdentity.Platform);
            Assert(converted.Recoveries[0].Paused && converted.Recoveries[0].Snapshot.SequenceEqual(opaque), "cross-host import pauses malformed historical bytes without blocking active valid records");
            var repeated = CoordinateRemap.ForHost(converted, DataIdentity.Platform);
            Assert(repeated.Recoveries.Count == converted.Recoveries.Count, "host-marked converted records do not remap or append another migration backup");
            engine.State.Recoveries.Clear();
            var restorable = RecoveryLayer("actorA", 2.5f, RecoveryLayer("actorA", 1.5f));
            restorable.CoordinateSpace = DataIdentity.Platform;
            recovery = new RecoveryRecord
            {
                Snapshot = DocumentCodec.Encode(restorable)
            };
            engine.State.Recoveries.Add(recovery);
            store.RestoreRecovery(recovery);
            store.RestoreRecovery(recovery);
            Assert(engine.State.Recoveries.Count == 1 && engine.State.Recoveries[0].Id == recovery.Id, "repeated recovery restores retain original history without manufacturing duplicate backups");
        }
    }

    static DocumentState RecoveryLayer(string owner, float strength, DocumentState child = null)
    {
        var layer = Sample();
        layer.CoordinateSpace = strength < 2 ? "KK" : "KKS";
        layer.Bindings[0].Parameters.Strength = strength;
        Store.RemapOwners(layer, new System.Collections.Generic.Dictionary<string, string> { { "self", owner } });
        if (child != null)
            layer.Recoveries.Add(new RecoveryRecord { Reason = "nested " + strength, Snapshot = DocumentCodec.Encode(child) });
        return layer;
    }

    static void NestedRecoveryCompatibility()
    {
        using (var engine = new Engine())
        {
            var store = new Store(engine);
            store.LoadCharacter("actorA", Sample(), false);
            var leaf = RecoveryLayer("actorA", 1.5f);
            var parent = RecoveryLayer("actorA", 2.5f, leaf);
            engine.State.Recoveries.Add(new RecoveryRecord { Reason = "full migration backup", Snapshot = DocumentCodec.Encode(parent) });
            var card = store.Unpack(store.Pack(store.Character("actorA")));
            var savedParent = DocumentCodec.Decode(card.Recoveries[0].Snapshot);
            var savedLeaf = DocumentCodec.Decode(savedParent.Recoveries[0].Snapshot);
            Assert(!card.Recoveries[0].Paused && savedParent.Recoveries.Count == 1 && savedLeaf.Bindings[0].Parameters.Strength == 1.5f && savedParent.Bindings[0].Parameters.Strength == 2.5f, "card filtering and host pack retain complete earlier nested editing history");
            Assert(savedParent.Targets[0].Mesh.Owner == "self" && savedLeaf.Targets[0].Mesh.Owner == "self" && savedLeaf.Bindings.All(b => b.Owner == "self" && b.Source.Owner == "self"), "card owner remap reaches nested targets bindings and sources");
            Assert(savedParent.CoordinateSpace == "KKS" && savedLeaf.CoordinateSpace == "KK", "owner remap preserves each historical snapshot's own coordinate space");
            Store.RemapOwners(card, new System.Collections.Generic.Dictionary<string, string> { { "self", "oci:12" } });
            var scene = store.Unpack(store.Pack(card));
            Store.RemapOwners(scene, new System.Collections.Generic.Dictionary<string, string> { { "oci:12", "copy" } });
            var sceneLeaf = DocumentCodec.Decode(DocumentCodec.Decode(scene.Recoveries[0].Snapshot).Recoveries[0].Snapshot);
            Assert(sceneLeaf.Targets[0].Mesh.Owner == "copy" && sceneLeaf.MeshSettings.All(s => s.Mesh.Owner == "copy") && sceneLeaf.Bindings[0].Variants[0].Mesh.Owner == "copy", "scene save/load and copied ownership preserve nested source variants and seam settings");
            var emptyParent = new DocumentState();
            emptyParent.Recoveries.Add(new RecoveryRecord { Reason = "older history", Snapshot = DocumentCodec.Encode(leaf) });
            engine.State.Recoveries.Clear();
            engine.State.Recoveries.Add(new RecoveryRecord { Reason = "empty parent with history", Snapshot = DocumentCodec.Encode(emptyParent) });
            var emptyCard = store.Character("actorA");
            var retained = DocumentCodec.Decode(emptyCard.Recoveries[0].Snapshot);
            Assert(retained.Targets.Count == 0 && retained.Recoveries.Count == 1, "filter retains empty parent containers that still carry matching character history");
            var foreignParent = RecoveryLayer("actorA", 2.5f, RecoveryLayer("actorB", 1.5f));
            engine.State.Recoveries.Clear();
            engine.State.Recoveries.Add(new RecoveryRecord { Reason = "mixed owners", Snapshot = DocumentCodec.Encode(foreignParent) });
            var own = store.Character("actorA");
            Assert(DocumentCodec.Decode(own.Recoveries[0].Snapshot).Recoveries.Count == 0, "card filtering removes unrelated nested character history");
            var old = RecoveryLayer("actorA", 1.5f);
            old.Schema = 1;
            engine.State.Recoveries.Clear();
            engine.State.Recoveries.Add(new RecoveryRecord { Reason = "old schema", Snapshot = DocumentCodec.Encode(old) });
            var oldCard = store.Character("actorA");
            Assert(!oldCard.Recoveries[0].Paused && DocumentCodec.Decode(oldCard.Recoveries[0].Snapshot).Targets[0].Mesh.Owner == "self", "old-schema backup traversal does not recursively manufacture migration backups");
            var deep = leaf;
            for (int i = 0; i < 9; i++)
                deep = RecoveryLayer("actorA", 2.5f, deep);
            byte[] original = DocumentCodec.Encode(deep);
            engine.State.Recoveries.Clear();
            engine.State.Recoveries.Add(new RecoveryRecord { Reason = "deep original", Snapshot = original });
            var deepCard = store.Unpack(store.Pack(store.Character("actorA")));
            Assert(deepCard.Recoveries[0].Paused && deepCard.Recoveries[0].Snapshot.SequenceEqual(original) && deepCard.Recoveries[0].Reason.Contains("原始备份字节已保留"), "over-depth backup remains byte-identical and paused through card filtering/remap/packing");
            bool rejected = false;
            try
            {
                store.RestoreRecovery(deepCard.Recoveries[0]);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Assert(rejected && engine.State.Targets.Count == 1, "paused opaque backup cannot apply unremapped indices or modify active graph");
            var wide = new DocumentState();
            byte[] leafBytes = DocumentCodec.Encode(leaf);
            for (int i = 0; i < 256; i++)
                wide.Recoveries.Add(new RecoveryRecord { Snapshot = leafBytes });
            byte[] wideBytes = DocumentCodec.Encode(wide);
            engine.State.Recoveries.Clear();
            engine.State.Recoveries.Add(new RecoveryRecord { Snapshot = wideBytes });
            var wideCard = store.Character("actorA");
            Assert(wideCard.Recoveries[0].Paused && wideCard.Recoveries[0].Snapshot.SequenceEqual(wideBytes), "node budget preserves an entire wide original snapshot rather than partially filtering it");
            int decoded;
            bool bounded = false;
            try
            {
                DocumentCodec.DecodeLimited(leafBytes, 16, out decoded);
            }
#if KK
            catch (IOException)
#else
            catch (InvalidDataException)
#endif
            {
                bounded = true;
            }

            Assert(bounded, "decompression budget rejects before materializing oversized backup JSON");
        }
    }

    static DocumentState PortableSample()
    {
        var source = Sample();
        source.CoordinateSpace = "KKS";
        source.Id = "portable-document";
        source.Targets[0].Static = false;
        source.Targets[0].Limit = .023f;
        source.Targets[0].CorrectiveSmoothing = .65f;
        source.Bindings[0].AutomaticScope = true;
        source.Bindings[0].SourceGroup = true;
        source.Bindings[0].Parameters.Exponent = 24;
        source.Bindings[0].Parameters.OuterFeather = .017f;
        source.Bindings[0].Parameters.PressureProjection = true;
        source.Bindings[0].Follow.Enabled = true;
        source.Bindings[0].Follow.StableContact = true;
        source.Bindings[0].Follow.BalancedConstraints = true;
        source.Bindings[0].Follow.Algorithm = FollowAlgorithm.LegacyGraph;
        source.Bindings[0].Follow.Shell.SoftMin = .83f;
        source.Bindings[0].Follow.Shell.SoftMax = 1.17f;
        source.Bindings[0].Follow.Shell.HardMin = .97f;
        source.Bindings[0].Follow.Shell.HardMax = 1.03f;
        source.Bindings[0].Follow.Shell.Bending = 37;
        source.Bindings[0].Follow.Shell.Rigid = 2048;
        source.Bindings[0].Follow.Shell.AreaFloor = .04f;
        source.Bindings[0].Follow.Shell.LinearIterations = 48;
        source.Bindings[0].Follow.Shell.Integration = ShellIntegration.OriginalVertices;
        source.Bindings[0].Follow.SharedMaterial = true;
        source.Bindings[0].Follow.MaterialBeforeSharing = new FollowSettings { Preserve = .71f, Correction = .52f, Shell = new ShellSettings { Integration = ShellIntegration.Area, Bending = 43 } };
        source.Bindings[0].Follow.FollowId = source.Fields[0].Id;
        source.Bindings[0].Follow.RigidityId = source.Fields[0].Id;
        source.Bindings[0].Follow.FixedId = source.Fields[0].Id;
        source.Bindings[0].Follow.Groups.Add(new RigidRegion { Name = "portable-rigid", MaskId = source.Fields[0].Id });
        var independent = DocumentCopy.Record(source.Fields[0]);
        independent.Id = "portable-independent-member";
        independent.Values = new[] { .2f, .6f, 1f };
        source.Fields.Add(independent);
        var member = source.Bindings[0].Variants[0];
        member.PressureId = independent.Id;
        member.Follow.FollowId = member.Follow.RigidityId = member.Follow.FixedId = independent.Id;
        source.Bindings[0].SynchronizeGroupParameters();
        var target = source.Targets[0];
        for (int i = 0; i < 3; i++)
        {
            var operation = new MeshOperation
            {
                Kind = i == 1 ? "blendshape" : "basis",
                Name = "portable-" + i,
                Scope = i == 2 ? "character" : "coordinate",
                Coordinate = i,
                InputSignature = "body",
                OutputSignature = "baked-" + i,
                Delta = new[]
                {
                    new V3(.001f, NegativeZero(), 0),
                    new V3(NegativeZero(), 0, 0),
                    new V3(0, -.002f, NegativeZero())
                },
                DeltaNormals = new[]
                {
                    new V3(0, NegativeZero(), 0),
                    V3.Zero,
                    V3.Zero
                },
                DeltaTangents = new[]
                {
                    new V3(0, 0, NegativeZero()),
                    V3.Zero,
                    V3.Zero
                },
                Bindings = new[]
                {
                    source.Bindings[0].Id
                }
            };
            target.Operations.Add(operation);
            source.SourceBakes.Add(new FollowBake { TargetId = target.Id, BodyOperationId = operation.Id, Mesh = source.Bindings[0].Source.Copy(), Signature = "source", Delta = new[] { new V3(NegativeZero(), 0, 0), V3.Zero, V3.Zero } });
        }
        for (int cuts = 1; cuts <= 3; cuts++)
            target.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 4, Cuts = cuts, InputSignature = "portable-input", OutputSignature = "portable-cut-" + cuts, Faces = new[] { 0 }, WeldGroups = new[] { 0, 1, 2 } });

        source.Validate();
        return source;
    }

    static float NegativeZero()
    {
        return BitConverter.ToSingle(BitConverter.GetBytes(int.MinValue), 0);
    }

    static int Bits(float value)
    {
        return BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    }

    static bool VectorBitsEqual(V3[] a, V3[] b)
    {
        return a.Length == b.Length && a.Select((v, i) => Bits(v.X) == Bits(b[i].X) && Bits(v.Y) == Bits(b[i].Y) && Bits(v.Z) == Bits(b[i].Z)).All(equal => equal);
    }

    static byte[] RawPayload(DocumentState document)
    {
        using (var stream = new MemoryStream())
        {
            stream.Write(new byte[] { 70, 83, 81, 49 }, 0, 4);
            using (var zip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Compress, true))
                new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(DocumentState)).WriteObject(zip, document);
            return stream.ToArray();
        }
    }

    static void ShellCompatibility()
    {
        var document = PortableSample();
        var restored = DocumentCodec.Decode(DocumentCodec.Encode(document));
        var a = document.Bindings[0].Follow; var b = restored.Bindings[0].Follow;
        Assert(b.Algorithm == FollowAlgorithm.LegacyGraph && b.Shell.SoftMin == .83f && b.Shell.Bending == 37 && b.Shell.Rigid == 2048 && b.Shell.LinearIterations == 48 && b.Shell.AreaFloor == .04f, "shell parameters and explicit Legacy choice roundtrip exactly");
        Assert(restored.Bindings[0].Variants[0].Follow.Shell.SoftMin == .83f && restored.Bindings[0].Variants[0].Follow.FollowId != b.FollowId, "group shares shell parameters while members keep independent fields");
        var old = Sample();
        old.Bindings[0].Follow.Shell = null;
        old.Bindings[0].Follow.Algorithm = FollowAlgorithm.GlobalShell;
        var migrated = DocumentCodec.Decode(RawPayload(old));
        Assert(migrated.Bindings[0].Follow.Algorithm == FollowAlgorithm.GlobalShell && migrated.Bindings[0].Follow.Shell.SoftMin == .9f && migrated.Bindings[0].Follow.Shell.Rigid == 1024, "missing optional fields migrate all old bindings to Global Shell defaults");
        Assert(old.Bindings[0].Follow.Shell == null, "reading migration does not modify original source document");
        var copy = DocumentCopy.Record(a); copy.Shell.Bending = 2;
        Assert(a.Shell.Bending == 37 && copy.Algorithm == FollowAlgorithm.LegacyGraph, "parameter history owns shell data and enum digest");
        long bytes; Assert(!DocumentCopy.Digest(a, out bytes).SequenceEqual(DocumentCopy.Digest(copy, out bytes)), "shell edits participate in undo change detection");
    }

    static void NegativeZeroCompatibility()
    {
        var document = PortableSample();
        var operation = document.Targets[0].Operations[0];
        var loaded = DocumentCodec.Decode(DocumentCodec.Encode(document));
        var restored = loaded.Targets[0].Operations[0];
        Assert(VectorBitsEqual(operation.Delta, restored.Delta) && VectorBitsEqual(operation.DeltaNormals, restored.DeltaNormals) && VectorBitsEqual(operation.DeltaTangents, restored.DeltaTangents), "JSON roundtrip retains every displacement normal and tangent float bit including signed zero");
        Assert(VectorBitsEqual(document.SourceBakes[0].Delta, loaded.SourceBakes[0].Delta), "paired source bake displacement also retains negative-zero bits");
        Assert(restored.DeltaNegativeZeros.SequenceEqual(new[] { 1, 3, 8 }) && restored.NormalNegativeZeros.SequenceEqual(new[] { 1 }) && restored.TangentNegativeZeros.SequenceEqual(new[] { 2 }), "sparse signed-zero metadata records sorted XYZ component indices");
        Assert(operation.DeltaNegativeZeros == null && operation.NormalNegativeZeros == null && operation.TangentNegativeZeros == null && document.SourceBakes[0].DeltaNegativeZeros == null, "encoding sparse metadata does not mutate active source records or arrays");
        var clone = DocumentCodec.Clone(loaded);
        Assert(!ReferenceEquals(clone.Targets[0].Operations[0].DeltaNegativeZeros, restored.DeltaNegativeZeros) && clone.Targets[0].Operations[0].DeltaNegativeZeros.SequenceEqual(restored.DeltaNegativeZeros) && VectorBitsEqual(clone.Targets[0].Operations[0].Delta, operation.Delta), "editable clones independently preserve sparse metadata and exact vector bits");
        using (var engine = new Engine())
        {
            var store = new Store(engine);
            var packed = store.Unpack(store.Pack(document));
            Assert(VectorBitsEqual(packed.Targets[0].Operations[1].Delta, document.Targets[0].Operations[1].Delta) && VectorBitsEqual(packed.SourceBakes[1].Delta, document.SourceBakes[1].Delta), "host Pack/Unpack preserves signed-zero body and source blendshape layers");
        }

        var legacySource = DocumentCodec.Clone(document);
        foreach (var item in legacySource.Targets[0].Operations.Where(o => o.Kind != "subdivide"))
            foreach (var values in new[]
            {
                item.Delta,
                item.DeltaNormals,
                item.DeltaTangents
            }

            )
                for (int i = 0; i < values.Length; i++)
                {
                    var v = values[i];
                    values[i] = new V3(v.X == 0 ? 0f : v.X, v.Y == 0 ? 0f : v.Y, v.Z == 0 ? 0f : v.Z);
                }

        var legacy = DocumentCodec.Decode(RawPayload(legacySource));
        Assert(legacy.Targets[0].Operations[0].DeltaNegativeZeros == null && Bits(legacy.Targets[0].Operations[0].Delta[0].Y) == 0, "old payload with no signed-zero metadata retains historical positive-zero semantics without claiming recovered information");
        foreach (var invalid in new[]
        {
            new[]
            {
                -1
            },
            new[]
            {
                9
            },
            new[]
            {
                1,
                1
            },
            new[]
            {
                0
            }
        }

        )
        {
            var malformed = DocumentCodec.Clone(document);
            malformed.Targets[0].Operations[0].DeltaNegativeZeros = invalid;
            bool rejected = false;
            try
            {
                DocumentCodec.Decode(RawPayload(malformed));
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Assert(rejected, "invalid negative-zero metadata cannot overwrite a nonzero or invalid component: " + string.Join(",", invalid.Select(i => i.ToString()).ToArray()));
        }

        var missing = DocumentCodec.Clone(document);
        missing.Targets[0].Operations[0].DeltaNormals = null;
        missing.Targets[0].Operations[0].NormalNegativeZeros = new[]
        {
            0
        };
        bool missingRejected = false;
        try
        {
            DocumentCodec.Decode(RawPayload(missing));
        }
        catch (InvalidOperationException)
        {
            missingRejected = true;
        }

        Assert(missingRejected, "negative-zero metadata requires its actual vector array");
    }

    static void CoordinateImportCompatibility()
    {
        Assert(DataIdentity.ExtendedDataId == "fleshsqueeze.kks", "both platforms use the historical KKS save key");
        Assert(FleshSqueeze.Integration.KKS.Plugin.Guid == (DataIdentity.Platform == "KK" ? "fleshsqueeze.kk" : "fleshsqueeze.kks"), "platform plugin GUID is independent of shared data identity");
        var source = PortableSample();
        source.CoordinateSpace = "KK";
        source.Recoveries.Add(new RecoveryRecord { Reason = "existing", Snapshot = DocumentCodec.Encode(source) });
        byte[] original = DocumentCodec.Encode(source);
        var mapping = new System.Collections.Generic.Dictionary<int, int?>
        {
            {
                0,
                null
            },
            {
                1,
                3
            }
        };
        var remapped = CoordinateRemap.Apply(source, mapping, original);
        Assert(source.Bindings.Count == 3 && source.Bindings[1].Coordinate == 0 && source.Targets[0].Operations.Count == 6, "coordinate import does not mutate its original document");
        Assert(remapped.Bindings.Count == 2 && remapped.Bindings.Any(b => b.Scope == "coordinate" && b.Coordinate == 3), "coordinate import remaps bindings and excludes discarded outfits");
        Assert(remapped.MeshSettings.Count == 2 && remapped.MeshSettings.Any(s => s.Scope == "coordinate" && s.Coordinate == 3), "coordinate import remaps mesh settings");
        Assert(remapped.Targets[0].Operations.Count == 5 && remapped.Targets[0].Operations.Any(o => o.Scope == "coordinate" && o.Coordinate == 3) && remapped.Targets[0].Operations.Any(o => o.Scope == "character" && o.Coordinate == 2), "coordinate import remaps topology/bake operations and leaves character scope unchanged");
        Assert(remapped.Targets[0].Operations.Where(o => o.Algorithm == 4).Select(o => o.Cuts).SequenceEqual(new[] { 1, 2, 3 }), "coordinate import retains all new cut metadata without rewriting character topology");
        Assert(remapped.SourceBakes.Count == 2 && remapped.SourceBakes.All(b => remapped.Targets[0].Operations.Any(o => o.Id == b.BodyOperationId)), "discarded source bakes are not left referencing removed body operations");
        var existing = DocumentCodec.Decode(remapped.Recoveries[0].Snapshot);
        Assert(existing.Bindings.Count == 2 && existing.Bindings.Any(b => b.Scope == "coordinate" && b.Coordinate == 3), "existing recovery snapshots follow the same coordinate map");
        Assert(remapped.Recoveries.Count == 2 && remapped.Recoveries[1].Snapshot.SequenceEqual(original) && remapped.Recoveries[1].Reason.Contains("0"), "coordinate migration retains exact complete original payload and names lost outfit");
        var restored = DocumentCodec.Decode(remapped.Recoveries[1].Snapshot);
        Assert(restored.Bindings.Count == 3 && restored.SourceBakes.Count == 3 && restored.Recoveries.Count == 1, "complete migration backup includes lost branches and earlier recovery data");
        Assert(remapped.CoordinateSpace == "KKS" && restored.CoordinateSpace == "KK", "native card migration changes active coordinate space but keeps backup origin");
        using (var engine = new Engine())
        {
            var store = new Store(engine);
            var loaded = store.Unpack(store.Pack(remapped));
            Assert(loaded.Recoveries[1].Snapshot.SequenceEqual(original) && loaded.Bindings.Count == 2, "host packing preserves migration backup without rewriting it");
            Store.RemapOwners(loaded, new System.Collections.Generic.Dictionary<string, string> { { "self", "copied" } });
            var ownerBackup = DocumentCodec.Decode(loaded.Recoveries[1].Snapshot);
            Assert(ownerBackup.Targets[0].Mesh.Owner == "copied" && ownerBackup.Bindings.Count == 3 && ownerBackup.Bindings.Any(b => b.Scope == "coordinate" && b.Coordinate == 0), "copying remaps backup ownership while retaining dropped original branches");
        }

        var identity = CoordinateRemap.Apply(source, new System.Collections.Generic.Dictionary<int, int?> { { 0, 0 }, { 1, 1 } }, null, "KK");
        Assert(identity.Recoveries.Count == source.Recoveries.Count && identity.Bindings.Count == source.Bindings.Count, "identity coordinate map adds no redundant migration backup");
        bool rejected = false;
        try
        {
            CoordinateRemap.Apply(source, new System.Collections.Generic.Dictionary<int, int?> { { 0, 2 }, { 1, 2 } });
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Assert(rejected && source.Bindings[1].Coordinate == 0, "ambiguous coordinate map fails without mutating original data");
    }

    static void CoordinateSpaceCompatibility()
    {
#if KK
        Assert((int)ChaFileDefine.CoordinateType.School01 == 0 && (int)ChaFileDefine.CoordinateType.School02 == 1 && (int)ChaFileDefine.CoordinateType.Gym == 2 && (int)ChaFileDefine.CoordinateType.Swim == 3 && (int)ChaFileDefine.CoordinateType.Club == 4 && (int)ChaFileDefine.CoordinateType.Plain == 5 && (int)ChaFileDefine.CoordinateType.Pajamas == 6, "installed KK coordinate enum matches the semantic map");
#else
        Assert((int)ChaFileDefine.CoordinateType.Plain == 0 && (int)ChaFileDefine.CoordinateType.Swim == 1 && (int)ChaFileDefine.CoordinateType.Pajamas == 2 && (int)ChaFileDefine.CoordinateType.Bathing == 3, "installed KKS coordinate enum matches the semantic map");
#endif
        var source = PortableSample();
        Assert(source.CoordinateSpace == "KKS" && new DocumentState().CoordinateSpace == DataIdentity.Platform, "new documents use host coordinate space while portable fixture declares its origin");
        var kk = CoordinateRemap.ForHost(source, "KK");
        Assert(kk.CoordinateSpace == "KK" && kk.Bindings[1].Coordinate == 5 && kk.Bindings[2].Coordinate == 3 && kk.MeshSettings[1].Coordinate == 5 && kk.Targets[0].Operations[0].Coordinate == 5, "KKS Plain/Swim map to verified KK Plain/Swim values across bindings settings and operations");
        var kks = CoordinateRemap.ForHost(kk, "KKS");
        Assert(kks.CoordinateSpace == "KKS" && kks.Bindings[1].Coordinate == 0 && kks.Bindings[2].Coordinate == 1 && kks.Targets[0].Operations[0].Coordinate == 0, "KK semantic mapping returns original KKS active coordinates");
        Assert(DocumentCodec.Clone(kk).CoordinateSpace == "KK" && DocumentSnapshot.Capture(kk).EditableCopy(kk).CoordinateSpace == "KK", "in-memory copy and edit snapshots preserve foreign coordinate metadata");
        var pajamas = DocumentCodec.Clone(source);
        pajamas.Bindings[1].Coordinate = 2;
        Assert(CoordinateRemap.ForHost(pajamas, "KK").Bindings[1].Coordinate == 6, "KKS Pajamas maps to verified KK Pajamas value");
        var unmapped = DocumentCodec.Clone(source);
        unmapped.Bindings[1].Coordinate = 3;
        unmapped.MeshSettings[1].Coordinate = 3;
        unmapped.Targets[0].Operations[0].Coordinate = 3;
        var safe = CoordinateRemap.ForHost(unmapped, "KK");
        Assert(!safe.Bindings.Any(b => b.Scope == "coordinate" && b.Coordinate != 3) && safe.Bindings.Count == 2 && safe.MeshSettings.Count == 2 && safe.Targets[0].Operations.Count == 5, "KKS Bathing is not guessed into a KK school slot; its active branch is paused");
        var preserved = DocumentCodec.Decode(safe.Recoveries.Last().Snapshot);
        Assert(preserved.CoordinateSpace == "KKS" && preserved.Bindings[1].Coordinate == 3 && preserved.Targets[0].Operations.Count == 6 && preserved.SourceBakes.Count == 3, "unmapped Bathing branch remains complete in original-space backup");
        var school = DocumentCodec.Clone(kk);
        school.Bindings[1].Coordinate = 0;
        var schoolSafe = CoordinateRemap.ForHost(school, "KKS");
        Assert(schoolSafe.Bindings.Count == 2 && DocumentCodec.Decode(schoolSafe.Recoveries.Last().Snapshot).Bindings[1].Coordinate == 0, "KK school branch is retained in backup instead of being assigned to KKS casual outfit");
        var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(DocumentState));
        using (var memory = new MemoryStream())
        {
            serializer.WriteObject(memory, source);
            string legacy = System.Text.RegularExpressions.Regex.Replace(System.Text.Encoding.UTF8.GetString(memory.ToArray()), ",?\"CoordinateSpace\":\"KKS\"", "");
            using (var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(legacy)))
                Assert(((DocumentState)serializer.ReadObject(input)).CoordinateSpace == "KKS", "old preview.13 data defaults to KKS coordinate meaning even on KK");
        }

        using (var engine = new Engine())
        {
            var store = new Store(engine);
            string notice = store.LoadPreset(source);
            Assert(engine.State.CoordinateSpace == DataIdentity.Platform && engine.State.Bindings.Count == 3 && engine.State.Bindings[1].Coordinate == (DataIdentity.Platform == "KK" ? 5 : 0), "complete preset entry point converts outfit meanings before graph merge");
            Assert(notice.Contains(DataIdentity.Platform), "preset import tells the user the active coordinate space");
        }

        using (var engine = new Engine())
        {
            var store = new Store(engine);
            var coordinate = DocumentCodec.Clone(unmapped);
            coordinate.CoordinateSpace = DataIdentity.Platform == "KK" ? "KKS" : "KK";
            store.LoadCharacter("outfit", coordinate, true, 2);
            Assert(engine.State.Bindings.Count == 3 && engine.State.Bindings.All(b => b.Coordinate == 2), "actual standalone outfit load reassigns current slot without dropping foreign ambiguous coordinate branches");
        }
    }

    static void CrossHostExchange(string[] args)
    {
        var document = PortableSample();
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException("Exchange option requires a path");
            if (args[i] == "--read")
            {
                document = DocumentCodec.Decode(File.ReadAllBytes(args[i + 1]));
                Assert(document.Schema == 3 && document.Id == "portable-document" && document.Targets.Count == 1 && document.Bindings.Count == 3, "cross-host fixture preserves schema, logical identity and graph");
                Assert(document.CoordinateSpace == "KKS", "cross-host codec preserves declared coordinate meaning without implicit slot conversion");
                Assert(!document.Targets[0].Static && document.Targets[0].Limit == .023f && document.Bindings[0].Parameters.Exponent == 24 && document.Bindings[0].Parameters.OuterFeather == .017f && document.Bindings[0].Parameters.PressureProjection, "cross-host fixture preserves saved parameters rather than platform defaults");
                Assert(document.Bindings[0].Follow.Enabled && document.Bindings[0].FieldIds().Distinct().Count() == 2 && document.Bindings[0].Follow.Groups[0].MaskId == document.Fields[0].Id, "cross-host fixture preserves shared fields and independent group member data");
                Assert(document.Targets[0].CorrectiveSmoothing == .65f && document.Bindings[0].AutomaticScope && document.Bindings[0].SourceGroup, "cross-host codec retains target correction and source group/ownership intent");
                Assert(document.Bindings[0].Follow.StableContact && document.Bindings[0].Follow.BalancedConstraints && document.Bindings[0].Variants[0].Follow.StableContact && document.Bindings[0].Variants[0].Follow.BalancedConstraints, "cross-host codec retains current source follow policies for every group member");
                var member = document.Bindings[0].Variants[0];
                Assert(member.PressureId == "portable-independent-member" && member.Follow.FollowId == member.PressureId && document.Field(member.PressureId).Values.SequenceEqual(new[] { .2f, .6f, 1f }), "cross-host codec does not merge independent member paint values");
                Assert(document.Targets[0].Operations.Count == 6 && document.SourceBakes.Count == 3 && document.Targets[0].Operations.Any(o => o.Kind == "blendshape") && document.SourceBakes.All(b => document.Targets[0].Operations.Any(o => o.Id == b.BodyOperationId)), "cross-host fixture preserves reference bake outputs and paired source layers");
                Assert(document.Targets[0].Operations.Where(o => o.Algorithm == 4).Select(o => o.Cuts).SequenceEqual(new[] { 1, 2, 3 }), "cross-host payload preserves every new subdivision cut count");
                Assert(document.Bindings[0].Variants.Count == 1 && document.MeshSettings.Count == 3 && !document.MeshSettings[0].Weld && document.MeshSettings[0].Excluded.SequenceEqual(new[] { 1 }), "cross-host fixture preserves source variants, inactive coordinates and seam settings");
                Assert(document.Targets[0].Operations.Where(o => o.Kind != "subdivide").All(o => Bits(o.Delta[0].Y) == int.MinValue && Bits(o.Delta[1].X) == int.MinValue && Bits(o.Delta[2].Z) == int.MinValue && Bits(o.DeltaNormals[0].Y) == int.MinValue && Bits(o.DeltaTangents[0].Z) == int.MinValue && Bits(o.Delta[0].Z) == 0), "cross-host codec preserves signed and positive zero in all three baked vector arrays");
                Assert(document.SourceBakes.All(b => Bits(b.Delta[0].X) == int.MinValue && b.DeltaNegativeZeros.SequenceEqual(new[] { 0 })), "cross-host paired source bakes preserve sparse signed-zero metadata");
                Assert(document.Bindings[0].Follow.Algorithm == FollowAlgorithm.LegacyGraph && document.Bindings[0].Follow.Shell.SoftMin == .83f && document.Bindings[0].Follow.Shell.Bending == 37 && document.Bindings[0].Follow.Shell.Rigid == 2048 && document.Bindings[0].Follow.Shell.AreaFloor == .04f && document.Bindings[0].Follow.Shell.LinearIterations == 48, "cross-host source-follow algorithm and all numerical/material settings retained");
                Assert(document.Bindings[0].Follow.Shell.Integration == ShellIntegration.OriginalVertices && document.Bindings[0].Variants[0].Follow.Shell.Integration == ShellIntegration.OriginalVertices && document.Bindings[0].Follow.SharedMaterial && document.Bindings[0].Follow.MaterialBeforeSharing.Preserve == .71f && document.Bindings[0].Follow.MaterialBeforeSharing.Shell.Integration == ShellIntegration.Area && document.Bindings[0].Follow.MaterialBeforeSharing.Shell.Bending == 43, "cross-host material integration A/B, unification state and old-material backup retained without dropping fields");
            }
            else if (args[i] == "--write")
                Store.AtomicWrite(args[i + 1], DocumentCodec.Encode(document));
            else
                throw new ArgumentException("Unknown exchange option " + args[i]);
        }
    }

    static void ParameterDefaultsCompatibility()
    {
        using (var engine = new Engine())
        {
            var store = new Store(engine);
            var document = Sample();
            var old = document.Bindings[0];
            old.Parameters.Polynomial = false;
            old.Parameters.Exponent = 4;
            old.Parameters.Smoothing = .2f;
            old.Parameters.Iterations = 2;
            old.Follow.Enabled = false;
            var updated = document.Bindings[1];
            updated.Parameters.Exponent = 24;
            updated.Follow.Enabled = true;
            store.Merge(document);
            foreach (var payload in new[]
            {
                store.Pack(store.Character("self")),
                store.Pack(store.Character("self", true)),
                store.Pack(engine.State)
            }

            )
            {
                var loaded = store.Unpack(payload);
                Assert(loaded.Bindings.Any(b => b.Id == updated.Id), "payload retains the exponent 24 coordinate binding");
                foreach (var binding in loaded.Bindings)
                    if (binding.Id == old.Id)
                        Assert(!binding.Parameters.Polynomial && binding.Parameters.Exponent == 4 && binding.Parameters.Smoothing == .2f && binding.Parameters.Iterations == 2 && !binding.Follow.Enabled, "saved original curve and disabled follow are retained rather than new defaults");
                    else if (binding.Id == updated.Id)
                        Assert(binding.Parameters.Polynomial && binding.Parameters.Exponent == 24 && binding.Parameters.Smoothing == .5f && binding.Parameters.Iterations == 6 && binding.Follow.Enabled, "exponent 24 and requested defaults survive card/coordinate/scene payload");
            }

            var preset = new ParameterPreset
            {
                Parameters = updated.Parameters.Copy()
            };
            var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(ParameterPreset));
            using (var memory = new MemoryStream())
            {
                serializer.WriteObject(memory, preset);
                memory.Position = 0;
                var loaded = (ParameterPreset)serializer.ReadObject(memory);
                loaded.Parameters.Validate();
                Assert(loaded.Parameters.Exponent == 24 && loaded.Parameters.Polynomial && loaded.Parameters.Iterations == 6, "parameter preset accepts exponent 24 without clipping");
            }
        }
    }

    static void FollowCorrectionCompatibility()
    {
        var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(FollowSettings));
        var settings = new FollowSettings
        {
            Enabled = true,
            Correction = 0
        };
        using (var buffer = new MemoryStream())
        {
            serializer.WriteObject(buffer, settings);
            buffer.Position = 0;
            var saved = (FollowSettings)serializer.ReadObject(buffer);
            Assert(saved.Correction == 0, "explicitly disabled local correction survives persistence");
            var json = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
            json = System.Text.RegularExpressions.Regex.Replace(json, ",?\"Correction\":0", "");
            using (var legacy = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                var loaded = (FollowSettings)serializer.ReadObject(legacy);
                Assert(loaded.Correction == .35f && loaded.Enabled, "preview.5 follow data gets correction default without losing enabled state");
            }
        }

        var document = Sample();
        document.Bindings[0].Follow.Correction = .6f;
        var loadedDocument = DocumentCodec.Clone(document);
        Assert(loadedDocument.Schema == 3 && loadedDocument.Bindings[0].Follow.Correction == .6f && loadedDocument.Bindings[0].Follow.Copy().Correction == .6f, "schema 3 and copied follow settings preserve correction strength");
    }

    static void StaticCompatibility()
    {
        var d = Sample();
        d.Targets[0].Static = true;
        d.Targets[0].CorrectiveSmoothing = .65f;
        d.Bindings[0].Parameters.OuterFeather = .012f;
        var e = new Engine();
        var store = new Store(e);
        store.Merge(d);
        var loaded = store.Unpack(store.Pack(store.Character("self")));
        Assert(loaded.Targets[0].Static && loaded.Schema == 3, "static intent survives card pack roundtrip without new schema");
        Assert(loaded.Targets[0].CorrectiveSmoothing == .65f, "character pack retains target corrective slider");
        Assert(store.Unpack(store.Pack(store.Character("self", true))).Targets.Single().CorrectiveSmoothing == .65f, "coordinate-filtered card retains the target corrective slider");
        var scene = store.Unpack(store.Pack(e.State));
        var restored = new Engine();
        new Store(restored).LoadScene(scene, true, new[] { "self" });
        Assert(restored.State.Targets.Single().CorrectiveSmoothing == .65f, "scene pack/load retains target corrective intent");
        Assert(loaded.Bindings[0].Parameters.OuterFeather == .012f && loaded.Bindings[0].Parameters.Copy().OuterFeather == .012f, "outer feather width survives card/preset copy and roundtrip");
        d.Targets[0].Static = false;
        d.Targets[0].CorrectiveSmoothing = .8f;
        store.Merge(d);
        Assert(!e.State.Targets[0].Static, "merge updates existing target evaluation settings");
        Assert(e.State.Targets[0].CorrectiveSmoothing == .8f, "merge replaces existing target corrective settings");
        d.Targets[0].Static = true;
        var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(TargetRecord));
        using (var memory = new MemoryStream())
        {
            serializer.WriteObject(memory, d.Targets[0]);
            var json = System.Text.Encoding.UTF8.GetString(memory.ToArray());
            json = System.Text.RegularExpressions.Regex.Replace(json, ",?\"Static\":true", "");
            json = System.Text.RegularExpressions.Regex.Replace(json, ",?\"CorrectiveSmoothing\":[0-9.]+", "");
            using (var legacy = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                var old = (TargetRecord)serializer.ReadObject(legacy);
                Assert(!old.Static && old.Id == d.Targets[0].Id, "preview.6 target defaults to live exact geometry");
                Assert(old.CorrectiveSmoothing == 0, "old saved targets default to correction disabled");
            }
        }

        d.Fields[0].Revision = 123;
        Assert(DocumentCodec.Clone(d).Fields[0].Revision == 0, "session dirty counters are excluded from persistence");
        var parameters = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Parameters));
        using (var memory = new MemoryStream())
        {
            parameters.WriteObject(memory, d.Bindings[0].Parameters);
            var json = System.Text.RegularExpressions.Regex.Replace(System.Text.Encoding.UTF8.GetString(memory.ToArray()), ",?\"OuterFeather\":[0-9.]+", "");
            using (var old = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                Assert(((Parameters)parameters.ReadObject(old)).OuterFeather == 0, "old parameters load with exact original outer edge");
        }

        e.Dispose();
    }

    static void ProjectionCompatibility()
    {
        var d = Sample();
        foreach (var binding in d.Bindings)
            binding.Parameters.PressureProjection = true;
        var clone = DocumentCodec.Clone(d);
        Assert(clone.Schema == 3 && clone.Bindings[0].Parameters.PressureProjection, "binary projection option survives editable copy without changing existing schema");
        var e = new Engine();
        var store = new Store(e);
        var decoded = store.Unpack(store.Pack(d));
        Assert(decoded.Bindings[0].Parameters.PressureProjection, "host payload roundtrip preserves pressure purpose");
        store.LoadScene(decoded, true, new[] { "self" });
        Assert(e.State.Bindings[0].Parameters.PressureProjection, "scene restore writes binary pressure purpose");
        var character = store.Unpack(store.Pack(store.Character("self")));
        Assert(character.Bindings.Count == 3 && character.Bindings.All(b => b.Parameters.PressureProjection), "character payload preserves pressure purpose in all clothing branches");
        var coordinate = store.Unpack(store.Pack(store.Character("self", true)));
        Assert(coordinate.Bindings.Count == 1 && coordinate.Bindings[0].Parameters.PressureProjection, "coordinate payload preserves projection option with its owning binding");
        string presetPath = Path.Combine(Path.GetTempPath(), "FleshSqueeze-projection-" + Identity.New() + ".fsq");
        try
        {
            store.Export(presetPath);
            using (var other = new Engine())
            {
                new Store(other).Import(presetPath, new System.Collections.Generic.Dictionary<string, string> { { "self", "preset" } });
                Assert(other.State.Bindings.Count == 3 && other.State.Bindings.All(b => b.Parameters.PressureProjection && b.Owner == "preset"), "complete preset import preserves projection option during owner remap");
            }
        }
        finally
        {
            File.Delete(presetPath);
        }

        var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Parameters));
        using (var memory = new MemoryStream())
        {
            serializer.WriteObject(memory, d.Bindings[0].Parameters);
            var json = System.Text.RegularExpressions.Regex.Replace(System.Text.Encoding.UTF8.GetString(memory.ToArray()), ",?\"PressureProjection\":true", "");
            using (var old = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                Assert(!((Parameters)serializer.ReadObject(old)).PressureProjection, "preview.10 payload without new option preserves original pressure semantics");
        }

        e.Dispose();
    }

    static void SourceGroupRoundtrip()
    {
        var d = Sample();
        var b = d.Bindings.First(x => x.Scope == "coordinate");
        b.SourceGroup = true;
        b.Follow.Strength = .64f;
        var independent = DocumentCopy.Record(d.Fields[0]);
        independent.Id = Identity.New();
        d.Fields.Add(independent);
        b.Variants.Add(new SourceVariant { Mesh = new MeshLocator { Owner = "self", Path = "source/group-part", Signature = "source" }, PressureId = independent.Id, Follow = new FollowSettings { FollowId = independent.Id } });
        foreach (var mesh in new[]
        {
            b.Source,
            b.Variants[0].Mesh
        }

        )
        {
            var source = new TargetRecord
            {
                Mesh = mesh.Copy(),
                SourceOnly = true
            };
            source.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 2, InputSignature = "source", OutputSignature = "source-divided", Faces = new[] { 0 }, WeldGroups = new[] { 0, 1, 2 }, Scope = "coordinate", Coordinate = b.Coordinate });
            d.Targets.Add(source);
        }

        using (var e = new Engine
        {
            State = DocumentCodec.Clone(d)
        }

        )
        using (var loaded = new Engine())
        {
            var store = new Store(e);
            var card = store.Unpack(store.Pack(store.Character("self")));
            var coordinate = store.Unpack(store.Pack(store.Character("self", true)));
            Assert(card.Targets.Count(t => t.SourceOnly) == 2 && card.Bindings.Single(x => x.SourceGroup).Variants.Count == 1, "character payload retains group topology owners and membership");
            Assert(coordinate.Targets.Count(t => t.SourceOnly) == 2 && coordinate.Bindings.Single().Follow.Strength == .64f && coordinate.Bindings[0].Variants[0].Follow.Strength == .64f, "coordinate payload retains all source operations and shared coefficients");
            Assert(coordinate.Bindings[0].PressureId != coordinate.Bindings[0].Variants[0].PressureId && coordinate.Field(coordinate.Bindings[0].Variants[0].PressureId) != null, "coordinate preserves independent source fields");
            var importer = new Store(loaded);
            importer.LoadCharacter("new", coordinate, true);
            importer.LoadCharacter("new", coordinate, true);
            Assert(loaded.State.Targets.Count(t => t.SourceOnly) == 2 && loaded.State.Bindings.Count == 1, "repeated group coordinate loads remain bounded");
            Assert(loaded.State.Targets.Where(t => t.SourceOnly).All(t => t.Mesh.Owner == "new" && t.Operations[0].Scope == "coordinate"), "group source records follow coordinate owner remapping");
            importer.LoadCharacter("new", card, false);
            Assert(loaded.State.Targets.Count(t => t.SourceOnly) == 2 && loaded.State.Bindings.Single(x => x.SourceGroup).Variants[0].Follow.Strength == .64f, "full card replacement keeps source-only role and shared parameters");
            var scene = DocumentCodec.Clone(d);
            Store.RemapOwners(scene, new System.Collections.Generic.Dictionary<string, string> { { "self", "copied" } });
            store.LoadScene(scene, false, new[] { "copied" });
            store.LoadScene(scene, false, new[] { "copied" });
            Assert(e.State.Targets.Count(t => t.SourceOnly && t.Mesh.Owner == "copied") == 2 && e.State.Bindings.Count(x => x.Owner == "copied" && x.SourceGroup) == 1, "scene group duplication preserves roles without repeated copy accumulation");
            Assert(e.State.Bindings.Where(x => x.SourceGroup).All(x => x.FieldIds().All(id => e.State.Field(id) != null)), "scene copy remaps every independent member field");
            var kkPayload = DocumentCodec.Clone(card);
            kkPayload.CoordinateSpace = "KK";
            kkPayload.Bindings.Single(x => x.SourceGroup).Coordinate = 5;
            foreach (var source in kkPayload.Targets.Where(t => t.SourceOnly))
                foreach (var operation in source.Operations)
                    operation.Coordinate = 5;
            var remapped = CoordinateRemap.ForHost(DocumentCodec.Decode(DocumentCodec.Encode(kkPayload)), "KKS");
            Assert(remapped.Targets.Count(t => t.SourceOnly) == 2 && remapped.Bindings.Single(x => x.SourceGroup).Variants.Count == 1, "shared payload coordinate conversion preserves new group flags and source operations");
        }
    }

    static void BakeContextRoundtrip()
    {
        var d = Sample();
        d.Targets[0].Operations.Add(new MeshOperation { Kind = "basis", InputSignature = "body", OutputSignature = "baked", Delta = new V3[3], Bindings = new[] { d.Bindings[0].Id }, Bake = new BakeEvidence { ReferenceSignature = "body", InputFingerprint = "historical-input", Tolerance = 2e-7f, Error = 1e-8f, Iterations = 4, SourceIds = d.Bindings.Select(b => b.Id).ToArray(), Parameters = d.Bindings.Select(b => b.Parameters.Copy()).ToArray() } });
        var loaded = DocumentCodec.Clone(d);
        Assert(loaded.Targets[0].Operations[0].Bake.Iterations == 4 && loaded.Targets[0].Operations[0].Bake.Error == 1e-8f, "reference bake evidence survives schema 2 roundtrip");
        var e = new Engine();
        var store = new Store(e);
        store.Merge(loaded);
        var copied = DocumentCodec.Clone(d);
        Store.RemapOwners(copied, new System.Collections.Generic.Dictionary<string, string> { { "self", "copy" } });
        store.Merge(copied);
        var op = e.State.Targets.Single(t => t.Mesh.Owner == "copy").Operations[0];
        Assert(op.Bake.SourceIds.All(id => e.State.Bindings.Any(b => b.Id == id && b.Owner == "copy")), "import forks bake context binding IDs with current records");
        Assert(op.Bake.InputFingerprint == "historical-input", "import retains historical input fingerprint");
        e.Dispose();
    }

    static void FollowRoundtrip()
    {
        var document = Sample();
        var target = document.Targets[0];
        foreach (var binding in document.Bindings)
        {
            for (int part = 0; part <= binding.Variants.Count; part++)
            {
                var settings = binding.FollowAt(part);
                settings.Enabled = true;
                foreach (var kind in new[]
                {
                    PaintField.Follow,
                    PaintField.Rigidity,
                    PaintField.Fixed
                }

                )
                {
                    var original = document.Fields[0];
                    var field = new WeightField
                    {
                        Values = (float[])original.Values.Clone(),
                        Reference = original.Reference,
                        Triangles = original.Triangles,
                        Signature = "source"
                    };
                    document.Fields.Add(field);
                    binding.SetField(kind, part, field.Id);
                }

                settings.Groups.Add(new RigidRegion { MaskId = settings.RigidityId, Name = "buckle" });
            }

            var op = new MeshOperation
            {
                Kind = "blendshape",
                Name = binding.Name,
                InputSignature = "body",
                OutputSignature = "baked",
                Delta = new V3[3],
                Scope = binding.Scope,
                Coordinate = binding.Coordinate
            };
            target.Operations.Add(op);
            document.SourceBakes.Add(new FollowBake { TargetId = target.Id, BodyOperationId = op.Id, Mesh = binding.Source.Copy(), Signature = "source", Delta = Enumerable.Repeat(new V3(0, 0, -.002f), 3).ToArray() });
        }

        var e = new Engine
        {
            State = DocumentCodec.Clone(document)
        };
        var store = new Store(e);
        var card = store.Unpack(store.Pack(store.Character("self")));
        Assert(card.Schema == 3 && card.SourceBakes.Count == 3 && card.Bindings.All(b => b.FollowAt(0).Enabled), "schema 3 character card contains source profiles and paired bakes");
        var coordinate = store.Character("self", true);
        Assert(coordinate.SourceBakes.Count == 1 && coordinate.Bindings.Count == 1 && coordinate.Bindings[0].Follow.FieldIds().All(id => coordinate.Field(id) != null), "coordinate owns matching source bake and full independent fields");
        var imported = new Engine();
        var importer = new Store(imported);
        importer.LoadCharacter("new", coordinate, true);
        importer.LoadCharacter("new", coordinate, true);
        Assert(imported.State.SourceBakes.Count == 1 && imported.State.SourceBakes[0].Mesh.Owner == "new", "repeated coordinate load remaps source bake owner without duplication");
        importer.LoadCharacter("new", card, false);
        Assert(imported.State.SourceBakes.Count == 3 && imported.State.Bindings.SelectMany(b => b.FieldIds()).All(id => imported.State.Field(id) != null), "character replacement restores all follow fields and source bakes");
        var copy = DocumentCodec.Clone(document);
        Store.RemapOwners(copy, new System.Collections.Generic.Dictionary<string, string> { { "self", "copied" } });
        store.LoadScene(copy, false, new[] { "copied" });
        Assert(e.State.SourceBakes.Count == 6 && e.State.SourceBakes.Select(b => b.Id).Distinct().Count() == 6, "scene copy forks source bake identities");
        Assert(e.State.SourceBakes.Where(b => b.Mesh.Owner == "copied").All(b => e.State.Targets.Any(t => t.Id == b.TargetId && t.Mesh.Owner == "copied" && t.Operations.Any(o => o.Id == b.BodyOperationId))), "scene copy source layers reference copied body operation");
        Assert(e.State.Bindings.Where(b => b.Owner == "copied").All(b => b.Follow.Groups.All(g => e.State.Field(g.MaskId) != null)), "scene copy remaps rigid region masks");
        store.LoadScene(copy, false, new[] { "copied" });
        Assert(e.State.SourceBakes.Count == 6, "repeated scene import does not duplicate paired layers");
        store.RemoveOwner("copied");
        Assert(e.State.SourceBakes.Count == 3 && e.State.SourceBakes.All(b => b.Mesh.Owner == "self"), "removing copied owner preserves original layers");
        var sourceTarget = new TargetRecord
        {
            Mesh = e.State.SourceBakes[0].Mesh.Copy()
        };
        e.State.Targets.Add(sourceTarget);
        var backup = DocumentCodec.Decode(Store.Snapshot(e.State, sourceTarget.Id, "source topology recovery").Snapshot);
        Assert(backup.SourceBakes.Count > 0 && backup.Targets.Any(t => t.Id == target.Id) && backup.Bindings.SelectMany(b => b.Follow.FieldIds()).All(id => backup.Field(id) != null), "source recovery backup includes driving body, masks and baked layers");
        imported.Dispose();
        e.Dispose();
    }

    static DocumentState Sample()
    {
        var d = new DocumentState();
        var target = new TargetRecord
        {
            Mesh = new MeshLocator
            {
                Owner = "self",
                Path = "body",
                Signature = "body"
            }
        };
        d.Targets.Add(target);
        var field = new WeightField
        {
            Values = new[]
            {
                0f,
                1f,
                0f
            },
            Reference = new[]
            {
                V3.Zero,
                new V3(1, 0, 0),
                new V3(0, 1, 0)
            },
            Triangles = new[]
            {
                0,
                1,
                2
            },
            Signature = "body"
        };
        d.Fields.Add(field);
        var common = new BindingRecord
        {
            TargetId = target.Id,
            Source = new MeshLocator
            {
                Owner = "self",
                Path = "belt"
            },
            PressureId = field.Id,
            ProtectionId = field.Id,
            Owner = "self",
            Scope = "character"
        };
        common.Variants.Add(new SourceVariant { Mesh = new MeshLocator { Owner = "self", Path = "half" }, PressureId = field.Id, Name = "half" });
        d.Bindings.Add(common);
        d.Bindings.Add(new BindingRecord { TargetId = target.Id, Source = new MeshLocator { Owner = "self", Path = "coat" }, Owner = "self", Scope = "coordinate", Coordinate = 0, PressureId = field.Id, ProtectionId = field.Id });
        d.Bindings.Add(new BindingRecord { TargetId = target.Id, Source = new MeshLocator { Owner = "self", Path = "coat1" }, Owner = "self", Scope = "coordinate", Coordinate = 1, PressureId = field.Id, ProtectionId = field.Id });
        d.MeshSettings.Add(new MeshEditSettings { Mesh = target.Mesh.Copy(), Scope = "character", Weld = false, Signature = "fixture", Excluded = new[] { 1 } });
        d.MeshSettings.Add(new MeshEditSettings { Mesh = d.Bindings[1].Source.Copy(), Scope = "coordinate", Coordinate = 0, Weld = false });
        d.MeshSettings.Add(new MeshEditSettings { Mesh = d.Bindings[2].Source.Copy(), Scope = "coordinate", Coordinate = 1 });
        return d;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckInstanceIsolation()
    {
        var e = new Engine();
        var store = new Store(e);
        var card = Sample();
        var payload = store.Pack(card);
        foreach (string actor in new[] { "first", "second", "third" })
            store.QueueScene(payload, new System.Collections.Generic.Dictionary<string, string> { { "self", actor } }, false);
        store.FlushLoads();
        Assert(e.State.Targets.Count == 3 && e.State.Bindings.Count == 9 && e.State.Fields.Count == 3, "three queued additive imports survive with independent field identities");
        var body = e.State.Targets.First(t => t.Mesh.Owner == "second");
        body.Static = false;
        body.Limit = .37f;
        body.Operations.Add(new MeshOperation { Kind = "subdivide", Algorithm = 2, InputSignature = "base", OutputSignature = "fine", Faces = new[] { 0 }, WeldGroups = new[] { 0,1,2 } });
        store.LoadCharacter("second", store.Character("second", true), true, 2);
        var outfit = store.Character("second", true);
        Assert(outfit.Targets.Single().Operations.Count == 1, "outfit keeps shared subdivision dependency exactly once");
        outfit.Targets.Single().Static = true;
        outfit.Targets.Single().Limit = .7f;
        store.LoadCharacter("second", outfit, true, 2);
        var after = e.State.Targets.Single(t => t.Mesh.Owner == "second");
        Assert(!after.Static && after.Limit == .37f && after.Operations.Count == 1, "outfit does not overwrite body or append shared subdivision twice");
        store.LoadCharacter("fresh", outfit, true, 3);
        Assert(e.State.Targets.Single(t => t.Mesh.Owner == "fresh").Operations.Single().Coordinate == 3, "standalone outfit carries isolated subdivision");
        store.LoadCharacter("fresh", outfit, true, 4);
        var slots = e.State.Targets.Single(t => t.Mesh.Owner == "fresh").Operations;
        Assert(slots.Count == 2 && slots[0].Id != slots[1].Id && slots[0].Coordinate == 3 && slots[1].Coordinate == 4, "same outfit imported into two slots retains both operation chains");
        var invalid = store.Pack(card);
        invalid.data["document"] = new byte[] { 1, 2, 3, 4 };
        store.QueueScene(invalid, new System.Collections.Generic.Dictionary<string,string>(), true);
        bool failed = false, locked = false;
        try { store.FlushLoads(); } catch (Exception) { failed = true; }
        try { store.RequireReadable(null); } catch (InvalidOperationException) { locked = true; }
        Assert(failed && locked && e.State.Targets.Count == 4, "invalid scene retains prior state and guards subsequent save");
        store.CancelLoads();
        store.RequireReadable(null);
        var emptyScene = new Store(new Engine()).SceneSnapshot(new System.Collections.Generic.Dictionary<string,string> { { "char:123", "first" } });
        var group = e.State.Bindings.First(b => b.Owner == "second" && b.Variants.Count > 0);
        group.Variants[0].Mesh.Owner = "first";
        Assert(!store.Character("second").Bindings.Any(b => b.Id == group.Id), "foreign group excluded from portable card");
        Assert(store.Character("first").Targets.Single().Limit != .37f, "same card separate target parameters");
        store.LoadScene(emptyScene, false, new[] { "first" });
        Assert(store.HasSceneData("first") && !e.State.Bindings.Any(b => b.Owner == "first") && e.State.Bindings.Any(b => b.Owner == "second"), "intentional empty actor overrides embedded card only for mapped actor");
    }

    static void Run()
    {
        CheckInstanceIsolation();
        var e = new Engine();
        var s = new Store(e);
        var source = Sample();
        string originalId = source.Bindings[0].Id;
        s.LoadCharacter("actorA", DocumentCodec.Clone(source), false);
        Assert(e.State.Targets.Count == 1 && e.State.Bindings.Count == 3, "card branch counts");
        Assert(e.State.Bindings[0].Id == originalId, "stable binding ID on first load");
        Assert(e.State.Bindings[0].Source.Owner == "actorA" && e.State.Bindings[0].Variants[0].Mesh.Owner == "actorA", "variant owner remap");
        Assert(e.State.Fields.Count == 1, "shared fields remain shared");
        Assert(e.State.MeshSettings.Count == 3 && e.State.MeshSettings.All(x => x.Mesh.Owner == "actorA"), "schema2 mesh settings owner remap");
        Assert(!e.State.MeshSettings[0].Weld && e.State.MeshSettings[0].Excluded.SequenceEqual(new[] { 1 }), "weld settings and excluded identity preserved");
        for (int i = 0; i < 10; i++)
            s.LoadCharacter("actorA", DocumentCodec.Clone(source), false);
        Assert(e.State.Targets.Count == 1 && e.State.Bindings.Count == 3 && e.State.Fields.Count == 1, "repeated card load bounded");
        Assert(e.State.Bindings[0].Id == originalId, "stable ID repeated load");
        var coordinate = s.Character("actorA", true);
        Assert(coordinate.Bindings.Count == 1 && coordinate.Bindings[0].Scope == "coordinate", "coordinate selection");
        Assert(coordinate.Targets[0].Mesh.Owner == "self", "portable card owner");
        Assert(coordinate.MeshSettings.Count == 1 && coordinate.MeshSettings[0].Scope == "coordinate" && coordinate.MeshSettings[0].Coordinate == 0, "coordinate saves only its mesh settings");
        for (int i = 0; i < 10; i++)
            s.LoadCharacter("actorA", DocumentCodec.Clone(coordinate), true);
        Assert(e.State.Bindings.Count == 3, "repeated coordinate load bounded");
        Assert(e.State.MeshSettings.Count == 3, "repeated coordinate settings bounded");
        Assert(e.State.Bindings.Any(b => b.Coordinate == 1), "inactive coordinate retained");
        s.LoadCharacter("actorB", DocumentCodec.Clone(source), false);
        Assert(e.State.Targets.Count == 2 && e.State.Bindings.Count == 6, "duplicate character independence");
        Assert(e.State.MeshSettings.Count == 6 && e.State.MeshSettings.Count(x => x.Mesh.Owner == "actorB") == 3, "duplicate character weld settings independent");
        e.State.Validate();
        var cardA = s.Character("actorA");
        s.RecordSave("character", "actorA", cardA);
        Assert(s.DescribeSave("character", "actorA", s.Character("actorA")).Contains("一致"), "scope receipt detects unchanged saved state");
        e.State.Targets.First(t => t.Mesh.Owner == "actorA").Limit = .01f;
        Assert(s.DescribeSave("character", "actorA", s.Character("actorA")).Contains("尚未提交"), "scope receipt detects unsaved changes");
        Assert(s.DescribeSave("coordinate", "actorA", s.Character("actorA", true)).Contains("尚未保存"), "card receipt does not falsely mark coordinate saved");
        e.State.Targets.First(t => t.Mesh.Owner == "actorA").Limit = 0;
        Assert(cardA.Targets.Count == 1 && cardA.Bindings.Count == 3, "card scope exclusion");
        Assert(cardA.Bindings[0].Variants[0].Mesh.Owner == "self", "variant round trip owner");
        var scene = DocumentCodec.Clone(e.State);
        Store.RemapOwners(scene, new System.Collections.Generic.Dictionary<string, string> { { "actorA", "oci:1" }, { "actorB", "oci:2" } });
        Assert(scene.Targets.Any(t => t.Mesh.Owner == "oci:1"), "scene owner encoding");
        Store.RemapOwners(scene, new System.Collections.Generic.Dictionary<string, string> { { "oci:1", "importedA" }, { "oci:2", "importedB" } });
        s.Merge(scene);
        Assert(e.State.Targets.Count == 4, "scene import remap");
        e.State.Validate();
        Assert(e.State.Bindings.Select(b => b.Id).Distinct().Count() == 12, "import IDs independent");
        var recovery = Store.Snapshot(e.State, e.State.Targets.First(t => t.Mesh.Owner == "actorA").Id, "test scoped recovery");
        e.State.Recoveries.Add(recovery);
        var snapshot = DocumentCodec.Decode(recovery.Snapshot);
        Assert(snapshot.Targets.Count == 1 && snapshot.Recoveries.Count == 0, "recovery is target scoped and nonrecursive");
        var savedCard = s.Character("actorA");
        Assert(savedCard.Recoveries.Count == 1, "own recovery selected for card");
        Assert(DocumentCodec.Decode(savedCard.Recoveries[0].Snapshot).Targets[0].Mesh.Owner == "self", "recovery owner portable");
        Assert(s.Character("actorB").Recoveries.Count == 0, "foreign recovery excluded");
        var targetA = e.State.Targets.First(t => t.Mesh.Owner == "actorA");
        var targetB = e.State.Targets.First(t => t.Mesh.Owner == "actorB");
        targetA.Limit = .3f;
        targetB.Limit = .7f;
        s.RestoreRecovery(recovery);
        Assert(e.State.Targets.First(t => t.Mesh.Owner == "actorA").Limit == 0, "scoped recovery restores target");
        Assert(e.State.Targets.First(t => t.Mesh.Owner == "actorB").Limit == .7f, "scoped recovery preserves unrelated target");
        Assert(e.State.Bindings.Count == 12, "recovery preserves binding counts");
        var copied = DocumentCodec.Clone(savedCard);
        Store.RemapOwners(copied, new System.Collections.Generic.Dictionary<string, string> { { "self", "newActor" } });
        Assert(DocumentCodec.Decode(copied.Recoveries[0].Snapshot).Targets[0].Mesh.Owner == "newActor", "import maps recovery owners");
        s.Merge(copied);
        Assert(e.State.Recoveries.Count == 2, "copied recovery ID forked for new owner");
        var invalid = DocumentCodec.Clone(e.State);
        invalid.Bindings[0].TargetId = "missing";
        int beforeCount = e.State.Bindings.Count;
        bool rejected = false;
        try
        {
            s.Merge(invalid);
        }
        catch
        {
            rejected = true;
        }

        Assert(rejected && e.State.Bindings.Count == beforeCount, "invalid import leaves document untouched");
        string folder = Path.Combine(Path.GetTempPath(), "FleshSqueeze-save-test-" + Identity.New());
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "test.fsq");
        try
        {
            Store.AtomicWrite(path, new byte[] { 1 });
            Store.AtomicWrite(path, new byte[] { 2 });
            Assert(File.ReadAllBytes(path)[0] == 2 && File.ReadAllBytes(path + ".previous")[0] == 1, "atomic overwrite retains prior file");
            string parameterPath = Path.Combine(folder, "parameters.json");
            Store.ExportParameters(parameterPath, new Parameters { Strength = 2.5f, Polynomial = true, Exponent = 1.1f, PressureProjection = true });
            var loadedParameters = Store.ReadParameters(parameterPath);
            Assert(loadedParameters.Strength == 2.5f && loadedParameters.Polynomial && loadedParameters.Exponent == 1.1f && loadedParameters.PressureProjection, "versioned parameter preset preserves values and pressure projection option");
            File.WriteAllText(parameterPath, "{\"Schema\":99,\"Parameters\":{}}");
            bool badPreset = false;
            try
            {
                Store.ReadParameters(parameterPath);
            }
            catch
            {
                badPreset = true;
            }

            Assert(badPreset, "unknown parameter schema rejected");
            File.Delete(parameterPath);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".previous");
            Directory.Delete(folder);
        }

        e.Dispose();
        var sceneEngine = new Engine();
        var sceneStore = new Store(sceneEngine);
        sceneStore.LoadCharacter("existing", Sample(), false);
        sceneStore.LoadCharacter("imported", Sample(), false);
        var sceneIntent = sceneStore.Character("imported");
        Store.RemapOwners(sceneIntent, new System.Collections.Generic.Dictionary<string, string> { { "self", "imported" } });
        sceneStore.LoadScene(sceneIntent, false, new[] { "imported" });
        Assert(sceneEngine.State.Targets.Count == 2 && sceneEngine.State.Bindings.Count == 6, "scene import replaces card-populated targets rather than doubling bindings");
        sceneStore.LoadScene(sceneIntent, false, new[] { "imported" });
        Assert(sceneEngine.State.Bindings.Count == 6, "scene callback repeated remains bounded");
        Assert(sceneEngine.State.MeshSettings.Count == 6, "scene callback settings bounded");
        sceneStore.LoadScene(new DocumentState(), true, new[] { "imported" });
        Assert(sceneEngine.State.Targets.Count == 1 && sceneEngine.State.Targets[0].Mesh.Owner == "imported" && sceneEngine.State.Bindings.Count == 3, "scene without plugin payload preserves loaded card intent and discards old scene");
        sceneStore.LoadCharacter("other", Sample(), false);
        sceneEngine.State.Bindings.First(b => b.Owner == "other").Source.Owner = "imported";
        sceneStore.RemoveOwner("imported");
        Assert(sceneEngine.State.Targets.Count == 1 && sceneEngine.State.Targets[0].Mesh.Owner == "other" && sceneEngine.State.Fields.Count == 1, "owner destruction releases only owned targets and unused fields");
        Assert(sceneEngine.State.Bindings.Any(b => b.Source.Owner == "imported"), "foreign binding referencing a destroyed source is preserved unresolved");
        sceneEngine.Dispose();
    }
}
