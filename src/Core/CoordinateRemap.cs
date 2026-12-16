using System;
using System.Collections.Generic;
using System.Linq;

namespace FleshSqueeze.Core
{
    public static class CoordinateRemap
    {
        public static DocumentState ForHost(DocumentState source, string destinationSpace)
        {
            if (source == null)
                throw new ArgumentNullException("source");
            source.Validate();
            if (destinationSpace != "KK" && destinationSpace != "KKS")
                throw new InvalidOperationException("Unsupported coordinate space: " + destinationSpace);
            if (source.CoordinateSpace == destinationSpace)
                return DocumentCodec.Clone(source);
            // Verified against both installed ChaFileDefine.CoordinateType enums.
            // Only the shared Plain, Swim and Pajamas meanings are unambiguous.
            var mapping = source.CoordinateSpace == "KK" ? new Dictionary<int, int?>
            {
                {
                    5,
                    0
                },
                {
                    3,
                    1
                },
                {
                    6,
                    2
                }
            }

            : new Dictionary<int, int?>
            {
                {
                    0,
                    5
                },
                {
                    1,
                    3
                },
                {
                    2,
                    6
                }
            };
            return Apply(source, mapping, null, destinationSpace);
        }

        public static DocumentState Apply(DocumentState source, IDictionary<int, int?> mapping, byte[] originalPayload = null, string destinationSpace = "KKS")
        {
            if (source == null || mapping == null)
                throw new ArgumentNullException(source == null ? "source" : "mapping");
            if (destinationSpace != "KK" && destinationSpace != "KKS")
                throw new InvalidOperationException("Unsupported coordinate space: " + destinationSpace);
            var destinations = new HashSet<int>();
            foreach (var pair in mapping)
                if (pair.Key < 0 || pair.Value.HasValue && (pair.Value.Value < 0 || !destinations.Add(pair.Value.Value)))
                    throw new InvalidOperationException("Invalid or ambiguous coordinate mapping");
            var result = DocumentCodec.Clone(source);
            var lost = new HashSet<int>();
            bool changed = Map(result, mapping, lost);
            changed |= source.CoordinateSpace != destinationSpace;
            long remaining = 256L * 1024 * 1024;
            foreach (var recovery in result.Recoveries)
            {
                if (recovery.Paused)
                    continue;
                try
                {
                    int decodedBytes;
                    var snapshot = DocumentCodec.DecodeLimited(recovery.Snapshot, remaining, out decodedBytes, false);
                    remaining -= decodedBytes;
                    if (snapshot.CoordinateSpace == source.CoordinateSpace)
                    {
                        changed |= Map(snapshot, mapping, lost);
                        snapshot.CoordinateSpace = destinationSpace;
                        recovery.Snapshot = DocumentCodec.Encode(snapshot);
                    }
                }
#if KK
                catch (Exception error) when (error.GetType().FullName == "System.IO.InvalidDataException") { Pause(recovery, error.Message); }
#else
                catch (System.IO.InvalidDataException error)
                {
                    Pause(recovery, error.Message);
                }
#endif
                catch (System.IO.IOException error)
                {
                    Pause(recovery, error.Message);
                }
                catch (System.Runtime.Serialization.SerializationException error)
                {
                    Pause(recovery, error.Message);
                }
                catch (InvalidOperationException error)
                {
                    Pause(recovery, error.Message);
                }
            }

            if (changed)
                result.Recoveries.Add(new RecoveryRecord { Reason = source.CoordinateSpace + " → " + destinationSpace + " 衣装索引转换前完整数据" + (lost.Count == 0 ? "" : "；未映射衣装 " + string.Join(", ", lost.OrderBy(i => i).Select(i => i.ToString()).ToArray()) + " 已在完整备份中暂停"), Snapshot = originalPayload != null ? (byte[])originalPayload.Clone() : DocumentCodec.Encode(source) });
            result.CoordinateSpace = destinationSpace;
            result.Validate();
            return result;
        }

        static void Pause(RecoveryRecord recovery, string reason)
        {
            recovery.Paused = true;
            recovery.Reason += "；衣装转换跳过此备份：" + reason + "。原始备份字节已保留，可导出完整预设。";
        }

        static bool Map(DocumentState state, IDictionary<int, int?> mapping, ICollection<int> lost)
        {
            bool changed = false;
            state.Bindings.RemoveAll(binding => !Map(binding.Scope, binding.Coordinate, mapping, lost, ref changed, value => binding.Coordinate = value));
            state.MeshSettings.RemoveAll(setting => !Map(setting.Scope, setting.Coordinate, mapping, lost, ref changed, value => setting.Coordinate = value));
            foreach (var target in state.Targets)
                target.Operations.RemoveAll(operation => !Map(operation.Scope, operation.Coordinate, mapping, lost, ref changed, value => operation.Coordinate = value));
            state.SourceBakes.RemoveAll(bake => !state.Targets.Exists(target => target.Id == bake.TargetId && target.Operations.Exists(operation => operation.Id == bake.BodyOperationId)));
            state.Targets.RemoveAll(target => target.Operations.Count == 0 && !state.Bindings.Exists(binding => binding.TargetId == target.Id));
            if (changed)
            {
                var fields = new HashSet<string>(state.Bindings.SelectMany(binding => binding.FieldIds()));
                state.Fields.RemoveAll(field => !fields.Contains(field.Id));
            }

            return changed;
        }

        static bool Map(string scope, int coordinate, IDictionary<int, int?> mapping, ICollection<int> lost, ref bool changed, Action<int> assign)
        {
            if (scope != "coordinate")
                return true;
            int? mapped;
            if (!mapping.TryGetValue(coordinate, out mapped) || !mapped.HasValue)
            {
                lost.Add(coordinate);
                changed = true;
                return false;
            }

            changed |= mapped.Value != coordinate;
            assign(mapped.Value);
            return true;
        }
    }
}
