using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.IO;
using System.Security.Cryptography;

namespace FleshSqueeze.Core
{
    // In-memory copies do not need the save codec's JSON/compression/migration.
    // Preserve shared references inside the copy, but never share mutable arrays
    // or records with the original. Only the closed DataContract model is allowed.
    public static class DocumentCopy
    {
        sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b)
            {
                return ReferenceEquals(a, b);
            }

            public int GetHashCode(object value)
            {
                return RuntimeHelpers.GetHashCode(value);
            }
        }

        static readonly Dictionary<Type, FieldInfo[]> fields = new Dictionary<Type, FieldInfo[]>();
        static FieldInfo[] Members(Type type)
        {
            lock (fields)
            {
                FieldInfo[] result;
                if (fields.TryGetValue(type, out result))
                    return result;
                if (!Attribute.IsDefined(type, typeof(DataContractAttribute)))
                    throw new InvalidOperationException("Unsupported document copy type: " + type);
                result = Array.FindAll(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), f => Attribute.IsDefined(f, typeof(DataMemberAttribute)));
                fields.Add(type, result);
                return result;
            }
        }

        public static DocumentState Clone(DocumentState state)
        {
            state.Validate();
            var result = (DocumentState)Copy(state, new Dictionary<object, object>(new ReferenceComparer()));
            ReferenceGeometry.Share(result);
            return result;
        }

        public static T Record<T>(T value)
        {
            return (T)Copy(value, new Dictionary<object, object>(new ReferenceComparer()));
        }

        internal static T RecordHeader<T>(T value)
        {
            var type = value.GetType();
            var copy = Activator.CreateInstance(type);
            foreach (var member in Members(type))
                member.SetValue(copy, member.GetValue(value));
            return (T)copy;
        }

        public static byte[] Digest(object value, out long bytes)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                Write(writer, value);
                writer.Flush();
                bytes = stream.Length + 128;
                using (var hash = SHA256.Create())
                    return hash.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length);
            }
        }

        static void Write(BinaryWriter writer, object value)
        {
            writer.Write(value != null);
            if (value == null)
                return;
            if (value is string)
            {
                writer.Write((string)value);
                return;
            }

            if (value is float)
            {
                writer.Write((float)value);
                return;
            }

            if (value is int)
            {
                writer.Write((int)value);
                return;
            }

            if (value is FollowAlgorithm)
            {
                writer.Write((int)(FollowAlgorithm)value);
                return;
            }
            if (value is ShellIntegration)
            {
                writer.Write((int)(ShellIntegration)value);
                return;
            }

            if (value is bool)
            {
                writer.Write((bool)value);
                return;
            }

            if (value is V3)
            {
                var p = (V3)value;
                writer.Write(p.X);
                writer.Write(p.Y);
                writer.Write(p.Z);
                return;
            }

            var vertices = value as V3[];
            if (vertices != null)
            {
                writer.Write(vertices.Length);
                foreach (var p in vertices)
                {
                    writer.Write(p.X);
                    writer.Write(p.Y);
                    writer.Write(p.Z);
                }

                return;
            }

            var array = value as Array;
            if (array != null && array.GetType().GetElementType().IsPrimitive)
            {
                writer.Write(array.Length);
                var buffer = new byte[Math.Min(65536, Buffer.ByteLength(array))];
                for (int i = 0; i < Buffer.ByteLength(array); i += buffer.Length)
                {
                    int count = Math.Min(buffer.Length, Buffer.ByteLength(array) - i);
                    Buffer.BlockCopy(array, i, buffer, 0, count);
                    writer.Write(buffer, 0, count);
                }

                return;
            }

            var list = value as IList;
            if (list != null)
            {
                writer.Write(list.Count);
                foreach (var item in list)
                    Write(writer, item);
                return;
            }

            foreach (var field in Members(value.GetType()))
                Write(writer, field.GetValue(value));
        }

        static object Copy(object value, Dictionary<object, object> seen)
        {
            if (value == null || value is string || value.GetType().IsValueType)
                return value;
            object known;
            if (seen.TryGetValue(value, out known))
                return known;
            var array = value as Array;
            if (array != null)
            {
                var result = (Array)array.Clone();
                seen.Add(value, result);
                if (!array.GetType().GetElementType().IsValueType)
                    for (int i = 0; i < array.Length; i++)
                        result.SetValue(Copy(array.GetValue(i), seen), i);
                return result;
            }

            var list = value as IList;
            if (list != null)
            {
                var result = (IList)Activator.CreateInstance(value.GetType(), new object[] { list.Count });
                seen.Add(value, result);
                foreach (var item in list)
                    result.Add(Copy(item, seen));
                return result;
            }

            var members = Members(value.GetType());
            var copy = Activator.CreateInstance(value.GetType());
            seen.Add(value, copy);
            foreach (var field in members)
                field.SetValue(copy, Copy(field.GetValue(value), seen));
            return copy;
        }
    }
}
