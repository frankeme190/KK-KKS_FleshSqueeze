using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.Serialization.Json;
using System.Text;

#if KK
using InvalidDataException = System.IO.IOException;
#endif
namespace FleshSqueeze.Core
{
    public static class DocumentCodec
    {
        const int MaxBytes = 256 * 1024 * 1024;
        public static byte[] Encode(DocumentState state)
        {
            state.Validate();
            var serializable = SignedZeroVectors.Prepare(state);
            using (var stream = new MemoryStream())
            {
                stream.Write(Encoding.ASCII.GetBytes("FSQ1"), 0, 4);
                using (var zip = new GZipStream(stream, CompressionMode.Compress, true))
                using (var limited = new LimitedWriter(zip))
                    new DataContractJsonSerializer(typeof(DocumentState)).WriteObject(limited, serializable);
                return stream.ToArray();
            }
        }

        public static DocumentState Decode(byte[] data)
        {
            int decodedBytes;
            return DecodeLimited(data, MaxBytes, out decodedBytes);
        }

        public static DocumentState DecodeLimited(byte[] data, long maxDecodedBytes, out int decodedBytes, bool migrate = true)
        {
            decodedBytes = 0;
            if (maxDecodedBytes <= 0)
                throw new InvalidDataException("Payload exceeds remaining decode budget");
            if (data == null || data.Length < 4 || data.Length > MaxBytes || Encoding.ASCII.GetString(data, 0, 4) != "FSQ1")
                throw new InvalidDataException("Invalid FleshSqueeze payload");
            using (var input = new MemoryStream(data, 4, data.Length - 4))
            using (var zip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + read > Math.Min(MaxBytes, maxDecodedBytes))
                        throw new InvalidDataException("Payload exceeds limit");
                    output.Write(buffer, 0, read);
                }

                output.Position = 0;
                decodedBytes = (int)output.Length;
                DocumentState state;
#if KK
                using (var reader = System.Runtime.Serialization.Json.JsonReaderWriterFactory.CreateJsonReader(output.GetBuffer(), 0, (int)output.Length, Encoding.UTF8, System.Xml.XmlDictionaryReaderQuotas.Max, null))
                using (var filtered = new JsonNullReader(reader))
                {
                    state = (DocumentState)new DataContractJsonSerializer(typeof(DocumentState)).ReadObject(filtered);
                    filtered.RestoreArrayNulls(state);
                }
#else
                state = (DocumentState)new DataContractJsonSerializer(typeof(DocumentState)).ReadObject(output);
#endif
                SignedZeroVectors.Restore(state);
                state.Validate();
                ReferenceGeometry.Share(state);
                if (migrate && state.Schema < 3)
                {
                    int oldSchema = state.Schema;
                    state.Schema = 3;
                    state.Recoveries.Add(new RecoveryRecord { Reason = "schema " + oldSchema + " 迁移前原始数据", Snapshot = (byte[])data.Clone() });
                }

                return state;
            }
        }

        public static DocumentState Clone(DocumentState state)
        {
            return state.Schema == 3 ? DocumentCopy.Clone(state) : Decode(Encode(state));
        }

        sealed class LimitedWriter : Stream
        {
            readonly Stream output;
            long count;
            public LimitedWriter(Stream stream)
            {
                output = stream;
            }

            public override void Write(byte[] buffer, int offset, int length)
            {
                if (count + length > MaxBytes)
                    throw new InvalidDataException("Payload exceeds limit");
                output.Write(buffer, offset, length);
                count += length;
            }

            public override void Flush()
            {
                output.Flush();
            }

            public override bool CanRead
            {
                get
                {
                    return false;
                }
            }

            public override bool CanWrite
            {
                get
                {
                    return true;
                }
            }

            public override bool CanSeek
            {
                get
                {
                    return false;
                }
            }

            public override long Length
            {
                get
                {
                    return count;
                }
            }

            public override long Position
            {
                get
                {
                    return count;
                }

                set
                {
                    throw new NotSupportedException();
                }
            }

            public override int Read(byte[] buffer, int offset, int length)
            {
                throw new NotSupportedException();
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }
        }
    }
}
