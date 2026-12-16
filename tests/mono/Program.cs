using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using FleshSqueeze.Core;

[DataContract]
class NullValues
{
    [DataMember] public string Text;
    [DataMember] public string[] Names;
    [DataMember] public List<NullValues> Objects;
    [DataMember] public int? Maybe;
    [DataMember] public float Number;
}

class MonoJsonTests
{
    static T Read<T>(byte[] json)
    {
        using (var input = JsonReaderWriterFactory.CreateJsonReader(json, 0, json.Length, Encoding.UTF8, XmlDictionaryReaderQuotas.Max, null))
        using (var filtered = new JsonNullReader(input))
        {
            var result = (T)new DataContractJsonSerializer(typeof(T)).ReadObject(filtered);
            filtered.RestoreArrayNulls(result);
            return result;
        }
    }

    static void Check(bool result)
    {
        if (!result)
            throw new Exception("Mono JSON null semantics mismatch");
    }

    static int Bits(float value)
    {
        return BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    }

    static int Main()
    {
        string fixture = Environment.GetEnvironmentVariable("FLESHSQUEEZE_MONO_FIXTURE");
        if (!string.IsNullOrEmpty(fixture))
        {
            var payload = File.ReadAllBytes(fixture);
            var first = Work.Start(() => DocumentCodec.Decode(payload)).GetResult();
            Check(first.Targets.Count > 0 && first.Targets[0].Operations.Count > 0);
            Console.WriteLine("PASS first-use worker: actual persisted subdivision/bake payload decoded before codec warmup");
        }
        var dto = Read<NullValues>(Encoding.UTF8.GetBytes("{\"Text\":null,\"Names\":[null,\"\",\"bone\"],\"Objects\":[null,{\"Text\":\"\",\"Names\":[],\"Objects\":[]}],\"Maybe\":null}"));
        Check(dto.Text == null && dto.Names[0] == null && dto.Names[1] == "" && dto.Names[2] == "bone" && dto.Objects[0] == null && dto.Objects[1].Text == "" && !dto.Maybe.HasValue);
        bool rejected = false;
        try { Read<NullValues>(Encoding.UTF8.GetBytes("{\"Number\":null}")); }
        catch (IOException) { rejected = true; }
        Check(rejected);
        rejected = false;
        try { DocumentCodec.Decode(new byte[0]); }
        catch (IOException) { rejected = true; }
        Check(rejected);
        var document = new DocumentState();
        var target = new TargetRecord { Mesh = new MeshLocator { Owner = "self", Path = "", Model = "" } };
        document.Targets.Add(target);
        document.Fields.Add(new WeightField { Id = "field-one", Values = new[] { 1f, 0f, .5f }, Reference = new[] { V3.Zero, V3.Zero, V3.Zero }, Triangles = new int[0], Regions = new[] { null, "", "bone" } });
        document.Bindings.Add(new BindingRecord { TargetId = target.Id, Owner = "self", Source = new MeshLocator { Owner = "self", Path = "belt" }, PressureId = "field-one" });
        float negativeZero = BitConverter.ToSingle(BitConverter.GetBytes(int.MinValue), 0);
        var operation = new MeshOperation { Kind = "basis", InputSignature = "before", OutputSignature = "after", Delta = new[] { new V3(negativeZero, 0, .01f) }, DeltaNormals = new[] { new V3(0, negativeZero, 0) }, DeltaTangents = new[] { new V3(0, 0, negativeZero) } };
        target.Operations.Add(operation);
        document.SourceBakes.Add(new FollowBake { TargetId = target.Id, BodyOperationId = operation.Id, Mesh = document.Bindings[0].Source.Copy(), Signature = "source", Delta = new[] { new V3(negativeZero, 0, 0) } });
        using (var json = new MemoryStream())
        {
            new DataContractJsonSerializer(typeof(DocumentState)).WriteObject(json, SignedZeroVectors.Prepare(document));
            var loaded = Read<DocumentState>(json.ToArray());
            SignedZeroVectors.Restore(loaded);
            loaded.Validate();
            Check(loaded.CoordinateSpace == "KK" && loaded.Bindings[0].ProtectionId == null && loaded.Bindings[0].Follow.FollowId == null && loaded.Fields[0].Normals == null && loaded.Fields[0].Regions[0] == null && loaded.Fields[0].Regions[1] == "" && loaded.Fields[0].Regions[2] == "bone" && loaded.Targets[0].Mesh.Path == "");
            var restored = loaded.Targets[0].Operations[0];
            Check(Bits(restored.Delta[0].X) == int.MinValue && Bits(restored.Delta[0].Y) == 0 && Bits(restored.Delta[0].Z) == Bits(.01f) && Bits(restored.DeltaNormals[0].Y) == int.MinValue && Bits(restored.DeltaTangents[0].Z) == int.MinValue && Bits(loaded.SourceBakes[0].Delta[0].X) == int.MinValue);
            Check(operation.DeltaNegativeZeros == null && document.SourceBakes[0].DeltaNegativeZeros == null);
        }

        var encoded = DocumentCodec.Encode(document);
        var compressed = DocumentCodec.Decode(encoded);
        Check(compressed.Bindings[0].ProtectionId == null && Bits(compressed.Targets[0].Operations[0].Delta[0].X) == int.MinValue);
        Console.WriteLine("PASS player document: production FSQ gzip encode/decode, optional nulls and strict signed-zero bits");

        Console.WriteLine("PASS Mono 5.6 JSON: optional null strings/arrays, null and empty string-array entries, nullable object-list entries, nullable value, required null value rejection, real document strict validation");
        Console.WriteLine("PASS Mono 5.6 signed-zero JSON: body displacement/normal/tangent and paired source displacement preserve exact float bits; source records remain unchanged");
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            Console.WriteLine("ASSEMBLY|" + assembly.GetName().Name + "|" + assembly.Location);
        return 0;
    }
}
