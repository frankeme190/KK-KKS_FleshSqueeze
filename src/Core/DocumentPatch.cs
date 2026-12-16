using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace FleshSqueeze.Core
{
    // Record snapshots are internal editing data, never a new card/preset format.
    public sealed class DocumentSnapshot
    {
        internal sealed class Entry
        {
            public byte[] Bytes;
            public object Record;
            public long MemoryBytes;
            public int Index;
        }

        internal readonly Dictionary<string, Entry> Records = new Dictionary<string, Entry>();
        readonly string mesh;
        readonly bool settingsOnly;
        string[] meshKeys;
        public long Bytes
        {
            get
            {
                return Records.Values.Sum(v => v.MemoryBytes);
            }
        }

        public static DocumentSnapshot Capture(DocumentState state, string mesh = null, bool settingsOnly = false, DocumentSnapshot include = null)
        {
            var result = new DocumentSnapshot(mesh, settingsOnly);
            var targets = new HashSet<string>(state.Targets.Where(t => mesh == null || t.Mesh.Key == mesh).Select(t => t.Id));
            var bindings = state.Bindings.Where(b => mesh == null || targets.Contains(b.TargetId) || b.Source.Key == mesh || b.Variants.Any(v => v.Mesh.Key == mesh)).ToArray();
            var fields = new HashSet<string>(bindings.SelectMany(b => b.FieldIds()));
            result.Take("t", state.Targets, t => t.Id, t => !settingsOnly && targets.Contains(t.Id), include);
            result.Take("b", state.Bindings, b => b.Id, b => !settingsOnly && bindings.Contains(b), include);
            result.Take("f", state.Fields, f => f.Id, f => !settingsOnly && (mesh == null || fields.Contains(f.Id)), include);
            result.Take("m", state.MeshSettings, s => s.Key, s => mesh == null || s.Mesh.Key == mesh, include);
            result.Take("o", state.Owners, o => o.Owner, o => mesh == null && !settingsOnly, include);
            result.Take("r", state.Recoveries, r => r.Id, r => mesh == null && !settingsOnly, include);
            result.Take("s", state.SourceBakes, s => s.Id, s => !settingsOnly && (mesh == null || s.Mesh.Key == mesh || targets.Contains(s.TargetId)), include);
            return result;
        }

        public static DocumentSnapshot CaptureMeshes(DocumentState state, IEnumerable<string> meshes, DocumentSnapshot include = null)
        {
            var result = new DocumentSnapshot(null, false)
            {
                meshKeys = meshes.Distinct().ToArray()
            };
            foreach (string key in result.meshKeys)
            {
                var selected = Capture(state, key, false, include);
                foreach (var pair in selected.Records)
                    if (!result.Records.ContainsKey(pair.Key))
                        result.Records.Add(pair.Key, pair.Value);
            }

            return result;
        }

        DocumentSnapshot(string mesh, bool settingsOnly)
        {
            this.mesh = mesh;
            this.settingsOnly = settingsOnly;
        }

        void Take<T>(string prefix, List<T> items, Func<T, string> id, Func<T, bool> selected, DocumentSnapshot include)
        {
            for (int i = 0; i < items.Count; i++)
            {
                string key = prefix + ":" + id(items[i]);
                if (selected(items[i]) || include != null && include.Records.ContainsKey(key))
                {
                    var copy = DocumentCopy.Record(items[i]);
                    long size;
                    Records[key] = new Entry
                    {
                        Record = copy,
                        Bytes = DocumentCopy.Digest(copy, out size),
                        MemoryBytes = size,
                        Index = i
                    };
                }
            }
        }

        public DocumentSnapshot Recapture(DocumentState state)
        {
            return meshKeys == null ? Capture(state, mesh, settingsOnly, this) : CaptureMeshes(state, meshKeys, this);
        }

        public bool Matches(DocumentState state)
        {
            var current = Recapture(state);
            return Records.Count == current.Records.Count && Records.All(p => current.Records.ContainsKey(p.Key) && p.Value.Bytes.SequenceEqual(current.Records[p.Key].Bytes));
        }

        public string Fingerprint()
        {
            using (var hash = SHA256.Create())
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                foreach (var pair in Records.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.Write(pair.Key);
                    writer.Write(hash.ComputeHash(pair.Value.Bytes));
                }

                writer.Flush();
                return BitConverter.ToString(hash.ComputeHash(stream.ToArray())).Replace("-", "");
            }
        }

        public DocumentState EditableCopy(DocumentState source)
        {
            var copy = ShallowCopy(source);
            foreach (var pair in Records)
                Put(copy, pair.Key, pair.Value);
            return copy;
        }

        internal static DocumentState ShallowCopy(DocumentState state)
        {
            return new DocumentState
            {
                Schema = state.Schema,
                Id = state.Id,
                Product = state.Product,
                CoordinateSpace = state.CoordinateSpace,
                Targets = new List<TargetRecord>(state.Targets),
                Bindings = new List<BindingRecord>(state.Bindings),
                Fields = new List<WeightField>(state.Fields),
                MeshSettings = new List<MeshEditSettings>(state.MeshSettings),
                Owners = new List<OwnerSettings>(state.Owners),
                Recoveries = new List<RecoveryRecord>(state.Recoveries),
                SourceBakes = new List<FollowBake>(state.SourceBakes)
            };
        }

        internal static void Put(DocumentState state, string key, Entry entry)
        {
            string id = key.Substring(2);
            switch (key[0])
            {
                case 's':
                    Put(state.SourceBakes, id, s => s.Id, entry);
                    break;
                case 't':
                    Put(state.Targets, id, t => t.Id, entry);
                    break;
                case 'b':
                    Put(state.Bindings, id, b => b.Id, entry);
                    break;
                case 'f':
                    Put(state.Fields, id, f => f.Id, entry);
                    break;
                case 'm':
                    Put(state.MeshSettings, id, m => m.Key, entry);
                    break;
                case 'o':
                    Put(state.Owners, id, o => o.Owner, entry);
                    break;
                case 'r':
                    Put(state.Recoveries, id, r => r.Id, entry);
                    break;
            }
        }

        static void Put<T>(List<T> items, string id, Func<T, string> key, Entry entry)
        {
            int index = items.FindIndex(i => key(i) == id);
            if (entry == null)
            {
                if (index >= 0)
                    items.RemoveAt(index);
            }
            else if (index >= 0)
                items[index] = DocumentCopy.Record((T)entry.Record);
            else
                items.Insert(Math.Min(entry.Index, items.Count), DocumentCopy.Record((T)entry.Record));
        }
    }

    public sealed class DocumentPatch
    {
        readonly Dictionary<string, DocumentSnapshot.Entry> before = new Dictionary<string, DocumentSnapshot.Entry>();
        readonly Dictionary<string, DocumentSnapshot.Entry> after = new Dictionary<string, DocumentSnapshot.Entry>();
        public IEnumerable<string> TargetIds
        {
            get
            {
                return before.Keys.Where(k => k[0] == 't').Select(k => k.Substring(2));
            }
        }

        public IEnumerable<string> BindingIds
        {
            get
            {
                return before.Keys.Where(k => k[0] == 'b').Select(k => k.Substring(2));
            }
        }

        public long Bytes { get; private set; }

        public bool Empty
        {
            get
            {
                return before.Count == 0;
            }
        }

        public bool AddsPayload
        {
            get
            {
                return before.Any(p => (p.Key[0] == 'f' || p.Key[0] == 'r' || p.Key[0] == 's') && p.Value == null && after[p.Key] != null);
            }
        }

        public DocumentPatch(DocumentSnapshot old, DocumentSnapshot next)
        {
            foreach (string key in old.Records.Keys.Union(next.Records.Keys))
            {
                DocumentSnapshot.Entry a, b;
                old.Records.TryGetValue(key, out a);
                next.Records.TryGetValue(key, out b);
                if (a != null && b != null && a.Bytes.SequenceEqual(b.Bytes))
                    continue;
                before[key] = a;
                after[key] = b;
                Bytes += (a == null ? 0 : a.MemoryBytes) + (b == null ? 0 : b.MemoryBytes) + 256;
            }
        }

        public DocumentState Apply(DocumentState current, bool forward, bool validate = true)
        {
            var result = DocumentSnapshot.ShallowCopy(current);
            foreach (var pair in forward ? after : before)
                DocumentSnapshot.Put(result, pair.Key, pair.Value);
            var changed = new HashSet<string>(before.Keys.Where(k => k[0] == 'f').Select(k => k.Substring(2)));
            if (validate)
                result.Validate(changed);
            ReferenceGeometry.Share(result, changed);
            return result;
        }
    }
}
