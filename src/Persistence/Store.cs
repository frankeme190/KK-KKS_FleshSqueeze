using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExtensibleSaveFormat;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;

namespace FleshSqueeze.Persistence
{
    public sealed partial class Store
    {
        readonly Engine engine;
        readonly HashSet<string> sceneOwners = new HashSet<string>();
        readonly Queue<string> events = new Queue<string>();
        int sequence;
        public void Trace(string message)
        {
            if (events.Count >= 96)
                events.Dequeue();
            events.Enqueue(++sequence + " g" + engine.Generation + " " + message);
        }
        public string Diagnostics => string.Join("\n", events.ToArray());
        public bool HasSceneData(string owner) => sceneOwners.Contains(owner);
        public string CardSummary(string owner)
        {
            var rows = engine.State.Bindings.Where(b => b.Owner == owner).Select(b =>
                (Portable(b, owner) ? "随人物卡 " : "仅场景 · 外部依赖或场景绑定 ") + b.Name);
            return string.Join("\n", rows.ToArray());
        }
        static bool Portable(BindingRecord b, string owner)
        {
            return b.Owner == owner && b.Scope != "scene" && b.Source.Owner == owner && b.Variants.All(v => v.Mesh.Owner == owner);
        }
        sealed class Receipt
        {
            public string Hash, Time;
        }

        readonly Dictionary<string, Receipt> receipts = new Dictionary<string, Receipt>();
        static string Fingerprint(DocumentState document)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(DocumentCodec.Encode(document)));
        }

        string ReceiptKey(string kind, string owner)
        {
            return kind + ":" + owner + (kind == "coordinate" ? ":" + engine.Catalog.Coordinate(owner) : "");
        }

        public void RecordSave(string kind, string owner, DocumentState document)
        {
            Trace("save " + ReceiptKey(kind, owner) + " targets=" + document.Targets.Count + " bindings=" + document.Bindings.Count + " fields=" + document.Fields.Count);
            receipts[ReceiptKey(kind, owner)] = new Receipt
            {
                Hash = Fingerprint(document),
                Time = DateTime.Now.ToString("HH:mm:ss")
            };
            engine.SaveNotice = "最近一次向宿主提交：" + kind + " / " + DateTime.Now.ToString("HH:mm:ss") + "。预设导出与卡／场景保存分别记录。";
        }

        public string DescribeSave(string kind, string owner, DocumentState document)
        {
            Receipt receipt;
            if (!receipts.TryGetValue(ReceiptKey(kind, owner), out receipt))
                return kind + "：本次会话尚未保存，请通过宿主保存。";
            return kind + "：" + (receipt.Hash == Fingerprint(document) ? "与 " + receipt.Time + " 提交给宿主的内容一致" : "有尚未提交给宿主的修改（上次 " + receipt.Time + "）");
        }

        public string DescribeReceipt(string kind, string owner)
        {
            Receipt receipt;
            return receipts.TryGetValue(ReceiptKey(kind, owner), out receipt) ? kind + "：最近向宿主提交 " + receipt.Time + "；内容一致性需完整核对。" : kind + "：本次会话尚未向宿主提交，请通过宿主保存。";
        }

        public Store(Engine value)
        {
            engine = value;
        }

        public PluginData Pack(DocumentState document)
        {
            return new PluginData
            {
                version = 3,
                data = new Dictionary<string, object>
                {
                    {
                        "document",
                        DocumentCodec.Encode(document)
                    }
                }
            };
        }

        public DocumentState Unpack(PluginData data)
        {
            if (data == null || data.data == null || !data.data.ContainsKey("document"))
                return new DocumentState();
            return DocumentCodec.Decode((byte[])data.data["document"]);
        }

        static void Filter(DocumentState copy, Func<TargetRecord, bool> targets, Func<BindingRecord, bool> bindings, Func<MeshOperation, bool> operations)
        {
            copy.Bindings.RemoveAll(b => !bindings(b));
            var used = new HashSet<string>(copy.Bindings.Select(b => b.TargetId));
            copy.Targets.RemoveAll(t => !targets(t) && !used.Contains(t.Id));
            var ids = new HashSet<string>(copy.Targets.Select(t => t.Id));
            copy.Bindings.RemoveAll(b => !ids.Contains(b.TargetId));
            foreach (var t in copy.Targets)
                t.Operations.RemoveAll(o => !operations(o));
            copy.SourceBakes.RemoveAll(s => !copy.Targets.Exists(t => t.Id == s.TargetId && t.Operations.Exists(o => o.Id == s.BodyOperationId)));
            var fieldIds = new HashSet<string>(copy.Bindings.SelectMany(b => b.FieldIds()));
            copy.Fields.RemoveAll(f => !fieldIds.Contains(f.Id));
            copy.Owners.RemoveAll(o => !copy.Targets.Exists(t => t.Mesh.Owner == o.Owner));
            var meshes = new HashSet<string>(copy.Targets.Select(t => t.Mesh.Key).Concat(copy.Bindings.Select(b => b.Source.Key)).Concat(copy.Bindings.SelectMany(b => b.Variants.Select(v => v.Mesh.Key))).Concat(copy.SourceBakes.Select(s => s.Mesh.Key)));
            copy.MeshSettings.RemoveAll(s => !meshes.Contains(s.Mesh.Key));
        }

        public DocumentState Select(Func<TargetRecord, bool> targets, Func<BindingRecord, bool> bindings, Func<MeshOperation, bool> operations)
        {
            var copy = DocumentCodec.Clone(engine.State);
            var budget = new RecoveryBudget();
            foreach (var recovery in copy.Recoveries.ToArray())
            {
                bool keep;
                var bytes = ProcessRecovery(recovery, budget, snapshot => Filter(snapshot, targets, bindings, operations), true, out keep);
                if (!keep)
                    copy.Recoveries.Remove(recovery);
                else
                    recovery.Snapshot = bytes;
            }

            Filter(copy, targets, bindings, operations);
            return copy;
        }

        public DocumentState SceneSnapshot(Dictionary<string,string> map)
        {
            var snapshot = DocumentCodec.Clone(engine.State);
            // An empty actor can mean the last card binding was explicitly removed.
            foreach (string owner in map.Keys)
                if (owner.StartsWith("char:") && !snapshot.Owners.Exists(x => x.Owner == owner))
                    snapshot.Owners.Add(new OwnerSettings { Owner = owner, Enabled = true });
            RemapOwners(snapshot, map);
            return snapshot;
        }

        public DocumentState Character(string owner, bool coordinateOnly = false)
        {
            int coordinate = engine.Catalog.Coordinate(owner);
            var d = Select(t => t.Mesh.Owner == owner, b => Portable(b, owner) && (!coordinateOnly || b.Scope == "coordinate" && b.Coordinate == coordinate), o => o.Scope != "scene" && (!coordinateOnly || o.Scope == "coordinate" && o.Coordinate == coordinate || o.Scope == "character" && o.Kind == "subdivide"));
            d.SourceBakes.RemoveAll(s => s.Mesh.Owner != owner);
            if (coordinateOnly)
            {
                d.Owners.Clear();
                var needed = new HashSet<string>(d.Bindings.Select(b => b.Source.Key).Concat(d.Bindings.SelectMany(b => b.Variants.Select(v => v.Mesh.Key))).Concat(d.SourceBakes.Select(s => s.Mesh.Key)));
                d.Targets.RemoveAll(t => !needed.Contains(t.Mesh.Key) && !d.Bindings.Exists(b => b.TargetId == t.Id) && !t.Operations.Exists(o => o.Scope == "coordinate"));
            }
            if (coordinateOnly)
                d.Targets.RemoveAll(t => !d.Bindings.Exists(b => b.TargetId == t.Id) && t.Operations.Count == 0);
            d.MeshSettings.RemoveAll(s => s.Mesh.Owner != owner || s.Scope == "scene" || coordinateOnly && (s.Scope != "coordinate" || s.Coordinate != coordinate));
            RemapOwners(d, new Dictionary<string, string> { { owner, "self" } });
            return d;
        }

        static void MapDocument(DocumentState d, Dictionary<string, string> map)
        {
            foreach (var bake in d.SourceBakes)
                bake.Mesh.Owner = Map(bake.Mesh.Owner, map);
            foreach (var s in d.MeshSettings)
                s.Mesh.Owner = Map(s.Mesh.Owner, map);
            foreach (var t in d.Targets)
                t.Mesh.Owner = Map(t.Mesh.Owner, map);
            foreach (var b in d.Bindings)
            {
                b.Owner = Map(b.Owner, map);
                b.Source.Owner = Map(b.Source.Owner, map);
                foreach (var v in b.Variants)
                    v.Mesh.Owner = Map(v.Mesh.Owner, map);
            }

            foreach (var owner in d.Owners)
                owner.Owner = Map(owner.Owner, map);
        }

        public static void RemapOwners(DocumentState d, Dictionary<string, string> map)
        {
            MapDocument(d, map);
            var budget = new RecoveryBudget();
            foreach (var recovery in d.Recoveries)
            {
                bool keep;
                recovery.Snapshot = ProcessRecovery(recovery, budget, snapshot => MapDocument(snapshot, map), false, out keep);
            }
        }

        sealed class RecoveryBudget
        {
            public int Nodes;
            public long Remaining = 256L * 1024 * 1024;
        }

        static byte[] ProcessRecovery(RecoveryRecord recovery, RecoveryBudget budget, Action<DocumentState> edit, bool filter, out bool keep, Action<DocumentState> inspect = null)
        {
            keep = true;
            if (recovery.Paused)
                return recovery.Snapshot;
            try
            {
                return ProcessRecoveryTree(recovery.Snapshot, 1, budget, edit, filter, out keep, inspect);
            }
#if KK
            catch (Exception error) when (error.GetType().FullName == "System.IO.InvalidDataException")
            {
                PauseRecovery(recovery, error.Message);
            }
#else
            catch (InvalidDataException error)
            {
                PauseRecovery(recovery, error.Message);
            }
#endif
            catch (IOException error)
            {
                PauseRecovery(recovery, error.Message);
            }
            catch (System.Runtime.Serialization.SerializationException error)
            {
                PauseRecovery(recovery, error.Message);
            }
            catch (InvalidOperationException error)
            {
                PauseRecovery(recovery, error.Message);
            }

            keep = true;
            return recovery.Snapshot;
        }

        static byte[] ProcessRecoveryTree(byte[] payload, int depth, RecoveryBudget budget, Action<DocumentState> edit, bool filter, out bool keep, Action<DocumentState> inspect = null)
        {
            keep = true;
            if (depth > 8 || ++budget.Nodes > 256)
                throw new InvalidOperationException("备份嵌套超过 8 级或 256 个节点");
            int decodedBytes;
            // Traversal must not manufacture another migration backup at every old-schema node.
            var document = DocumentCodec.DecodeLimited(payload, budget.Remaining, out decodedBytes, false);
            budget.Remaining -= decodedBytes;
            if (inspect != null)
                inspect(document);
            foreach (var child in document.Recoveries.ToArray())
            {
                // An opaque paused child prevents a partial rewrite of its ancestor.
                if (child.Paused)
                    throw new InvalidOperationException("子备份尚未解析或超过安全限额");
                bool retain;
                var bytes = ProcessRecoveryTree(child.Snapshot, depth + 1, budget, edit, filter, out retain, inspect);
                if (retain)
                    child.Snapshot = bytes;
                else
                    document.Recoveries.Remove(child);
            }

            if (edit == null)
                return payload;
            edit(document);
            keep = !filter || document.Targets.Count > 0 || document.Recoveries.Count > 0;
            return keep ? DocumentCodec.Encode(document) : null;
        }

        static void PauseRecovery(RecoveryRecord recovery, string reason)
        {
            recovery.Paused = true;
            if (recovery.Reason == null || !recovery.Reason.Contains("原始备份字节已保留"))
                recovery.Reason += "；备份处理暂停：" + reason + "。原始备份字节已保留，可导出完整预设。";
        }

        static bool RecoveryTargetsMatch(RecoveryRecord recovery, Func<TargetRecord, bool> match)
        {
            bool seen = false, matches = true, keep;
            ProcessRecovery(recovery, new RecoveryBudget(), null, false, out keep, document =>
            {
                foreach (var target in document.Targets)
                {
                    seen = true;
                    matches &= match(target);
                }
            });
            return !recovery.Paused && seen && matches;
        }

        static bool RecoveryOwners(RecoveryRecord recovery, out HashSet<string> owners)
        {
            var found = new HashSet<string>();
            bool keep;
            ProcessRecovery(recovery, new RecoveryBudget(), null, false, out keep, document =>
            {
                foreach (var target in document.Targets)
                    found.Add(target.Mesh.Owner);
            });
            owners = found;
            return !recovery.Paused;
        }

        static string Map(string owner, Dictionary<string, string> map)
        {
            string value;
            return owner != null && map.TryGetValue(owner, out value) ? value : owner;
        }

        public void LoadCharacter(string owner, DocumentState incoming, bool coordinateOnly, int? loadedCoordinate = null)
        {
            // A standalone coordinate card carries the actual outfit being loaded;
            // its old slot is reassigned below rather than guessed by outfit meaning.
            var portable = incoming;
            incoming = coordinateOnly ? DocumentCodec.Clone(incoming) : CoordinateRemap.ForHost(incoming, DataIdentity.Platform);
            incoming.CoordinateSpace = DataIdentity.Platform;
            RemapOwners(incoming, new Dictionary<string, string> { { "self", owner } });
            int coordinate = loadedCoordinate ?? engine.Catalog.Coordinate(owner);
            if (coordinateOnly)
            {
                incoming.Owners.Clear();
                foreach (var t in incoming.Targets)
                {
                    var existing = engine.State.Targets.Find(x => x.Mesh.Key == t.Mesh.Key);
                    if (existing == null)
                        continue;
                    t.Limit = existing.Limit;
                    t.Static = existing.Static;
                    t.Enabled = existing.Enabled;
                    t.CorrectiveSmoothing = existing.CorrectiveSmoothing;
                    var shared = existing.Operations.Where(o => !o.Paused && o.Scope != "coordinate").ToArray();
                    int matched = 0;
                    while (matched < shared.Length && matched < t.Operations.Count &&
                        shared[matched].InputSignature == t.Operations[matched].InputSignature &&
                        shared[matched].OutputSignature == t.Operations[matched].OutputSignature &&
                        shared[matched].Kind == "subdivide" && t.Operations[matched].Kind == "subdivide")
                        matched++;
                    t.Operations.RemoveRange(0, matched);
                    if (shared.Length > 0 && t.Operations.Count > 0 && t.Operations[0].InputSignature != shared.Last().OutputSignature)
                    {
                        var keep = DocumentCodec.Clone(engine.State);
                        keep.Recoveries.Add(new RecoveryRecord { Reason = "衣装基础操作不匹配，保留原槽位和导入备份 " + coordinate, Snapshot = DocumentCodec.Encode(portable) });
                        ApplyLoaded(keep);
                        engine.LastError = "衣装细分前置操作不匹配，已保留原槽位和导入备份";
                        return;
                    }
                }
                foreach (var s in incoming.MeshSettings)
                {
                    s.Scope = "coordinate";
                    s.Coordinate = coordinate;
                }

                foreach (var b in incoming.Bindings)
                {
                    b.Scope = "coordinate";
                    b.Coordinate = coordinate;
                }

                foreach (var t in incoming.Targets)
                    foreach (var o in t.Operations)
                    {
                        if (engine.State.Targets.Any(x => x.Mesh.Key == t.Mesh.Key && x.Operations.Exists(old => old.Id == o.Id && (old.Scope != "coordinate" || old.Coordinate != coordinate))))
                        {
                            string previousId = o.Id;
                            o.Id = Identity.New();
                            foreach (var bake in incoming.SourceBakes.Where(s => s.TargetId == t.Id && s.BodyOperationId == previousId))
                                bake.BodyOperationId = o.Id;
                        }
                        o.Scope = "coordinate";
                        o.Coordinate = coordinate;
                    }
            }

            var next = DocumentCodec.Clone(engine.State);
            next.MeshSettings.RemoveAll(s => s.Mesh.Owner == owner && s.Scope != "scene" && (!coordinateOnly || s.Scope == "coordinate" && s.Coordinate == coordinate));
            next.Bindings.RemoveAll(b => b.Owner == owner && b.Scope != "scene" && (!coordinateOnly || b.Scope == "coordinate" && b.Coordinate == coordinate));
            foreach (var t in next.Targets.Where(t => t.Mesh.Owner == owner))
                t.Operations.RemoveAll(o => o.Scope != "scene" && (!coordinateOnly || o.Scope == "coordinate" && o.Coordinate == coordinate));
            if (!coordinateOnly)
                next.Recoveries.RemoveAll(r => RecoveryTargetsMatch(r, t => t.Mesh.Owner == owner));
            Clean(next);
            MergeInto(next, incoming);
            Clean(next);
            next.Validate();
            ApplyLoaded(next);
        }

        public void Merge(DocumentState incoming)
        {
            var prior = engine.State;
            var snapshot = DocumentSnapshot.Capture(prior);
            var next = snapshot.EditableCopy(prior);
            MergeInto(next, DocumentCodec.Clone(incoming));
            next.Validate();
            var patch = new DocumentPatch(snapshot, snapshot.Recapture(next));
            engine.State = patch.Apply(prior, true);
            engine.Reconcile(prior, engine.State, patch);
        }

        public void LoadScene(DocumentState incoming, bool replace, IEnumerable<string> loadedOwners)
        {
            incoming = CoordinateRemap.ForHost(incoming, DataIdentity.Platform);
            var owners = new HashSet<string>(loadedOwners);
            var retainedTargets = new HashSet<string>(engine.State.Targets.Where(t => owners.Contains(t.Mesh.Owner)).Select(t => t.Id));
            var next = replace ? Select(t => retainedTargets.Contains(t.Id), b => retainedTargets.Contains(b.TargetId) && b.Scope != "scene", o => o.Scope != "scene") : DocumentCodec.Clone(engine.State);
            // Character card callbacks may already have populated the same imported
            // targets. Scene intent is authoritative for each incoming target key.
            var authoritative = new HashSet<string>(incoming.Targets.Select(t => t.Mesh.Owner).Concat(incoming.Owners.Select(x => x.Owner)).Where(owners.Contains));
            var keys = new HashSet<string>(incoming.Targets.Select(t => t.Mesh.Key));
            var ids = new HashSet<string>(next.Targets.Where(t => authoritative.Contains(t.Mesh.Owner) || keys.Contains(t.Mesh.Key)).Select(t => t.Id));
            next.Bindings.RemoveAll(b => ids.Contains(b.TargetId));
            next.Targets.RemoveAll(t => ids.Contains(t.Id));
            next.Recoveries.RemoveAll(r => RecoveryTargetsMatch(r, t => authoritative.Contains(t.Mesh.Owner) || keys.Contains(t.Mesh.Key)));
            next.MeshSettings.RemoveAll(s => authoritative.Contains(s.Mesh.Owner) || keys.Contains(s.Mesh.Key));
            next.Owners.RemoveAll(o => authoritative.Contains(o.Owner));
            Clean(next);
            MergeInto(next, incoming);
            next.Validate();
            ApplyLoaded(next);
            if (replace)
                sceneOwners.Clear();
            sceneOwners.UnionWith(authoritative);
        }

        void ApplyLoaded(DocumentState next)
        {
            var prior = engine.State;
            var before = DocumentSnapshot.Capture(prior);
            var patch = new DocumentPatch(before, before.Recapture(next));
            engine.State = next;
            engine.Reconcile(prior, next, patch);
            engine.Catalog.Refresh();
        }

        static void MergeInto(DocumentState state, DocumentState incoming)
        {
            incoming.Validate();
            foreach (var s in incoming.MeshSettings)
            {
                state.MeshSettings.RemoveAll(x => x.Key == s.Key);
                state.MeshSettings.Add(s);
            }

            foreach (var owner in incoming.Owners)
            {
                var existing = state.Owners.Find(x => x.Owner == owner.Owner);
                if (existing == null)
                    state.Owners.Add(owner);
                else
                    existing.Enabled = owner.Enabled;
            }

            var fieldMap = new Dictionary<string, string>();
            foreach (var f in incoming.Fields)
            {
                string old = f.Id;
                if (state.Fields.Exists(x => x.Id == old))
                    f.Id = Identity.New();
                fieldMap[old] = f.Id;
                state.Fields.Add(f);
            }

            var targetMap = new Dictionary<string, string>();
            foreach (var t in incoming.Targets)
            {
                var existing = state.Targets.Find(x => x.Mesh.Key == t.Mesh.Key);
                string old = t.Id;
                if (existing == null)
                {
                    if (state.Targets.Exists(x => x.Id == old))
                        t.Id = Identity.New();
                    state.Targets.Add(t);
                    existing = t;
                }
                else
                {
                    existing.Limit = t.Limit;
                    existing.CorrectiveSmoothing = t.CorrectiveSmoothing;
                    existing.Enabled = t.Enabled;
                    existing.Static = t.Static;
                    existing.SourceOnly = existing.SourceOnly && t.SourceOnly;
                    foreach (var o in t.Operations)
                        if (!existing.Operations.Exists(x => x.Id == o.Id))
                            existing.Operations.Add(o);
                }

                targetMap[old] = existing.Id;
            }

            foreach (var bake in incoming.SourceBakes)
            {
                bake.TargetId = targetMap[bake.TargetId];
                var existing = state.SourceBakes.Find(s => s.TargetId == bake.TargetId && s.BodyOperationId == bake.BodyOperationId && s.Mesh.Key == bake.Mesh.Key);
                if (existing != null)
                    state.SourceBakes.Remove(existing);
                if (state.SourceBakes.Exists(s => s.Id == bake.Id))
                    bake.Id = Identity.New();
                state.SourceBakes.Add(bake);
            }

            var bindingMap = new Dictionary<string, string>();
            foreach (var b in incoming.Bindings)
            {
                string old = b.Id;
                if (state.Bindings.Exists(x => x.Id == old))
                    b.Id = Identity.New();
                bindingMap[old] = b.Id;
                b.TargetId = targetMap[b.TargetId];
                b.RemapFields(id => fieldMap[id]);
                state.Bindings.Add(b);
            }

            foreach (var t in incoming.Targets)
                foreach (var o in t.Operations)
                {
                    if (o.Bindings != null)
                        for (int i = 0; i < o.Bindings.Length; i++)
                        {
                            string id;
                            if (bindingMap.TryGetValue(o.Bindings[i], out id))
                                o.Bindings[i] = id;
                        }

                    if (o.Bake != null)
                        for (int i = 0; i < o.Bake.SourceIds.Length; i++)
                        {
                            string id;
                            if (bindingMap.TryGetValue(o.Bake.SourceIds[i], out id))
                                o.Bake.SourceIds[i] = id;
                        }
                }

            foreach (var recovery in incoming.Recoveries)
            {
                var existing = state.Recoveries.Find(x => x.Id == recovery.Id);
                if (existing != null)
                {
                    HashSet<string> oldOwners, newOwners;
                    bool sameBytes = existing.Snapshot.SequenceEqual(recovery.Snapshot);
                    bool replace = sameBytes;
                    if (!sameBytes)
                    {
                        bool oldReadable = RecoveryOwners(existing, out oldOwners);
                        bool newReadable = RecoveryOwners(recovery, out newOwners);
                        replace = oldReadable && newReadable && oldOwners.SetEquals(newOwners);
                    }

                    if (replace)
                    {
                        existing.Snapshot = recovery.Snapshot;
                        existing.Paused |= recovery.Paused;
                        if (recovery.Paused || existing.Reason == null)
                            existing.Reason = recovery.Reason;
                        continue;
                    }

                    recovery.Id = Identity.New();
                }

                state.Recoveries.Add(recovery);
            }
        }

        public static RecoveryRecord Snapshot(DocumentState state, string targetId, string reason)
        {
            var copy = DocumentCodec.Clone(state);
            copy.Recoveries.Clear();
            var retained = new HashSet<string>
            {
                targetId
            };
            bool expanded;
            do
            {
                expanded = false;
                var meshes = new HashSet<string>(copy.Targets.Where(t => retained.Contains(t.Id)).Select(t => t.Mesh.Key));
                foreach (var b in copy.Bindings)
                    if (retained.Contains(b.TargetId) || meshes.Contains(b.Source.Key) || b.Variants.Any(v => meshes.Contains(v.Mesh.Key)))
                    {
                        expanded |= retained.Add(b.TargetId);
                        foreach (var t in copy.Targets.Where(t => t.Mesh.Key == b.Source.Key || b.Variants.Any(v => v.Mesh.Key == t.Mesh.Key)))
                            expanded |= retained.Add(t.Id);
                    }

                foreach (var bake in copy.SourceBakes)
                    if (retained.Contains(bake.TargetId) || meshes.Contains(bake.Mesh.Key))
                    {
                        expanded |= retained.Add(bake.TargetId);
                        foreach (var t in copy.Targets.Where(t => t.Mesh.Key == bake.Mesh.Key))
                            expanded |= retained.Add(t.Id);
                    }
            }
            while (expanded);
            Filter(copy, t => retained.Contains(t.Id), b => retained.Contains(b.TargetId), o => true);
            return new RecoveryRecord
            {
                Reason = reason,
                Snapshot = DocumentCodec.Encode(copy)
            };
        }

        public void RestoreRecovery(RecoveryRecord recovery)
        {
            bool keep;
            ProcessRecovery(recovery, new RecoveryBudget(), null, false, out keep);
            if (recovery.Paused)
                throw new InvalidOperationException(recovery.Reason ?? "备份超过安全限额，原始数据已保留");
            var snapshot = DocumentCodec.Decode(recovery.Snapshot);
            snapshot = CoordinateRemap.ForHost(snapshot, DataIdentity.Platform);
            snapshot.Recoveries.Clear();
            var keys = new HashSet<string>(snapshot.Targets.Select(t => t.Mesh.Key));
            var prior = engine.State;
            var before = DocumentSnapshot.Capture(prior);
            var next = before.EditableCopy(prior);
            var ids = new HashSet<string>(next.Targets.Where(t => keys.Contains(t.Mesh.Key)).Select(t => t.Id));
            next.Bindings.RemoveAll(b => ids.Contains(b.TargetId));
            next.Targets.RemoveAll(t => ids.Contains(t.Id));
            Clean(next);
            MergeInto(next, snapshot);
            next.Validate();
            var patch = new DocumentPatch(before, before.Recapture(next));
            engine.State = patch.Apply(prior, true);
            engine.Reconcile(prior, engine.State, patch);
        }

        static void Clean(DocumentState state)
        {
            var used = new HashSet<string>(state.Bindings.SelectMany(b => b.FieldIds()));
            state.Fields.RemoveAll(f => !used.Contains(f.Id));
            state.Targets.RemoveAll(t => t.Operations.Count == 0 && !state.Bindings.Exists(b => b.TargetId == t.Id));
            state.SourceBakes.RemoveAll(s => !state.Targets.Exists(t => t.Id == s.TargetId && t.Operations.Exists(o => o.Id == s.BodyOperationId)));
        }

        public void Clean()
        {
            Clean(engine.State);
        }

        public void RemoveOwner(string owner)
        {
            sceneOwners.Remove(owner);
            blocked.RemoveWhere(key => key == "character:" + owner || key.StartsWith("character:" + owner + ":"));
            var next = DocumentCodec.Clone(engine.State);
            var ids = new HashSet<string>(next.Targets.Where(t => t.Mesh.Owner == owner).Select(t => t.Id));
            next.Bindings.RemoveAll(b => ids.Contains(b.TargetId));
            next.Targets.RemoveAll(t => ids.Contains(t.Id));
            next.Owners.RemoveAll(o => o.Owner == owner);
            next.MeshSettings.RemoveAll(s => s.Mesh.Owner == owner);
            next.Recoveries.RemoveAll(r => RecoveryTargetsMatch(r, t => t.Mesh.Owner == owner));
            Clean(next);
            next.Validate();
            ApplyLoaded(next);
        }

        public void Export(string path)
        {
            AtomicWrite(path, DocumentCodec.Encode(engine.State));
        }

        public static void ExportParameters(string path, Parameters parameters)
        {
            var preset = new ParameterPreset
            {
                Parameters = parameters.Copy()
            };
            preset.Parameters.Validate();
            using (var stream = new MemoryStream())
            {
                new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(ParameterPreset)).WriteObject(stream, preset);
                AtomicWrite(path, stream.ToArray());
            }
        }

        public static Parameters ReadParameters(string path)
        {
            if (new FileInfo(path).Length > 65536)
                throw new InvalidOperationException("参数预设超过 64 KiB");
            using (var stream = File.OpenRead(path))
            {
                var preset = (ParameterPreset)new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(ParameterPreset)).ReadObject(stream);
                if (preset == null || preset.Schema != 1 || preset.Parameters == null)
                    throw new InvalidOperationException("不支持的参数预设");
                preset.Parameters.Validate();
                return preset.Parameters;
            }
        }

        public void Import(string path, Dictionary<string, string> map)
        {
            var d = DocumentCodec.Decode(File.ReadAllBytes(path));
            if (map != null)
                RemapOwners(d, map);
            LoadPreset(d);
        }

        public string LoadPreset(DocumentState incoming)
        {
            string sourceSpace = incoming.CoordinateSpace;
            var converted = CoordinateRemap.ForHost(incoming, DataIdentity.Platform);
            int retained = converted.Bindings.Count(b => b.Scope == "coordinate");
            int lost = incoming.Bindings.Count(b => b.Scope == "coordinate") - retained;
            Merge(converted);
            return sourceSpace == DataIdentity.Platform ? "完整预设已载入；衣装索引空间 " + sourceSpace : "已将 " + sourceSpace + " 衣装语义转换为 " + DataIdentity.Platform + "；仅常服／泳装／睡衣自动匹配。" + (lost > 0 ? lost + " 条未映射绑定保留在完整备份中暂停。" : "转换前完整数据已保留备份。");
        }

        public static void AtomicWrite(string path, byte[] data)
        {
            string absolute = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            string temp = absolute + ".writing-" + Identity.New();
            try
            {
                File.WriteAllBytes(temp, data);
                if (File.Exists(absolute))
                    File.Replace(temp, absolute, absolute + ".previous", true);
                else
                    File.Move(temp, absolute);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
    }
}
