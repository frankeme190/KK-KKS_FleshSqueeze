using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;

public static class UnityLegacySignature
{
    public static string Signature(Mesh mesh)
    {
        using (var bytes = new MemoryStream())
        using (var writer = new BinaryWriter(bytes))
        {
            writer.Write(mesh.vertexCount);
            writer.Write(mesh.subMeshCount);
            foreach (var p in mesh.vertices)
            {
                writer.Write(p.x);
                writer.Write(p.y);
                writer.Write(p.z);
            }

            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                writer.Write((int)mesh.GetTopology(i));
                var indices = mesh.GetIndices(i);
                writer.Write(indices.Length);
                foreach (int index in indices)
                    writer.Write(index);
            }

            for (int c = 0; c < 8; c++)
            {
                var uv = new List<Vector4>();
#if KK
                FleshSqueeze.Runtime.UnityMeshApi.GetUVs(mesh, c, uv);
#else
                mesh.GetUVs(c, uv);
#endif
                writer.Write(uv.Count);
                foreach (var v in uv)
                {
                    writer.Write(v.x);
                    writer.Write(v.y);
                    writer.Write(v.z);
                    writer.Write(v.w);
                }
            }

#if KK
            byte[] counts;
            FleshSqueeze.Runtime.BoneInfluence[] bones;
            FleshSqueeze.Runtime.UnityMeshApi.ReadBones(mesh, out counts, out bones);
#else
            var bones = mesh.GetAllBoneWeights();
            var counts = mesh.GetBonesPerVertex();
#endif
            {
                writer.Write(bones.Length);
                for (int i = 0; i < counts.Length; i++)
                    writer.Write(counts[i]);
                for (int i = 0; i < bones.Length; i++)
                {
                    writer.Write(bones[i].boneIndex);
                    writer.Write(bones[i].weight);
                }
            }

            foreach (var b in mesh.bindposes)
                for (int i = 0; i < 16; i++)
                    writer.Write(b[i]);
            WriteVectors(writer, mesh.normals);
            var tangents = mesh.tangents;
            writer.Write(tangents.Length);
            foreach (var t in tangents)
            {
                writer.Write(t.x);
                writer.Write(t.y);
                writer.Write(t.z);
                writer.Write(t.w);
            }

            var colors = mesh.colors;
            writer.Write(colors.Length);
            foreach (var c in colors)
            {
                writer.Write(c.r);
                writer.Write(c.g);
                writer.Write(c.b);
                writer.Write(c.a);
            }

            writer.Write(mesh.blendShapeCount);
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
            {
                writer.Write(mesh.GetBlendShapeName(shape));
                writer.Write(mesh.GetBlendShapeFrameCount(shape));
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                {
                    writer.Write(mesh.GetBlendShapeFrameWeight(shape, frame));
                    var p = new Vector3[mesh.vertexCount];
                    var n = new Vector3[p.Length];
                    var t = new Vector3[p.Length];
                    mesh.GetBlendShapeFrameVertices(shape, frame, p, n, t);
                    WriteVectors(writer, p);
                    WriteVectors(writer, n);
                    WriteVectors(writer, t);
                }
            }

            writer.Flush();
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes.ToArray())).Replace("-", "");
        }
    }

    static void WriteVectors(BinaryWriter writer, Vector3[] values)
    {
        writer.Write(values.Length);
        foreach (var v in values)
        {
            writer.Write(v.x);
            writer.Write(v.y);
            writer.Write(v.z);
        }
    }
}
