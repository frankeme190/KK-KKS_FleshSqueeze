using System;
using System.Collections.Generic;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;

namespace FleshSqueeze.Editing
{
    public sealed class SelectionSessions
    {
        public sealed class Entry
        {
            public string Signature;
            public SelectionMask Mask = new SelectionMask();
            public Entry Copy()
            {
                return new Entry
                {
                    Signature = Signature,
                    Mask = Mask.Copy()
                };
            }
        }

        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        public int Revision { get; private set; }

        public string Key(Engine engine, MeshLocator mesh)
        {
            return mesh.Key + "|coordinate:" + engine.Catalog.Coordinate(mesh.Owner);
        }

        public Entry Get(string key, string signature)
        {
            Entry entry;
            if (!entries.TryGetValue(key, out entry))
                entries[key] = entry = new Entry
                {
                    Signature = signature
                };
            return entry;
        }

        public bool TryGet(string key, out Entry entry)
        {
            return entries.TryGetValue(key, out entry);
        }

        public void Set(string key, string signature, SelectionMask mask)
        {
            entries[key] = new Entry
            {
                Signature = signature,
                Mask = mask.Copy()
            };
            Revision++;
        }

        public void Change(string key, string signature, SelectionMask mask, History history, string label)
        {
            var prior = Get(key, signature).Copy();
            var next = mask.Copy();
            long bytes = (prior.Mask.Indices.Count + next.Indices.Count) * 16L + 256;
            if (bytes > history.MaxBytes)
                throw new InvalidOperationException("选区操作超过历史内存预算，原选区保持");
            Set(key, signature, next);
            history.Add(label, () => Set(key, prior.Signature, prior.Mask), () => Set(key, signature, next), bytes);
        }

        public void ChangeMany(Dictionary<string, Entry> before, Dictionary<string, Entry> after, History history, string label)
        {
            long bytes = 256;
            bool changed = false;
            foreach (var pair in after)
            {
                Entry old;
                if (!before.TryGetValue(pair.Key, out old))
                    throw new InvalidOperationException("选区批次缺少原始状态");
                changed |= old.Signature != pair.Value.Signature || old.Mask.Faces != pair.Value.Mask.Faces || !old.Mask.Indices.SetEquals(pair.Value.Mask.Indices);
                bytes += (old.Mask.Indices.Count + pair.Value.Mask.Indices.Count) * 16L + 256;
            }

            if (!changed)
                return;
            if (bytes > history.MaxBytes)
            {
                RestorePartial(before);
                throw new InvalidOperationException("整组选区超过历史内存预算，已恢复全部选区");
            }

            var prior = CopyEntries(before);
            var next = CopyEntries(after);
            RestorePartial(next);
            history.Add(label, () => RestorePartial(prior), () => RestorePartial(next), bytes);
        }

        static Dictionary<string, Entry> CopyEntries(Dictionary<string, Entry> input)
        {
            var result = new Dictionary<string, Entry>();
            foreach (var pair in input)
                result.Add(pair.Key, pair.Value.Copy());
            return result;
        }

        public Dictionary<string, Entry> Snapshot(string key = null)
        {
            var copy = new Dictionary<string, Entry>();
            foreach (var pair in entries)
                if (key == null || key == pair.Key)
                    copy.Add(pair.Key, pair.Value.Copy());
            return copy;
        }

        public void RestorePartial(Dictionary<string, Entry> snapshot)
        {
            if (snapshot.Count == 0)
                return;
            foreach (var pair in snapshot)
                entries[pair.Key] = pair.Value.Copy();
            Revision++;
        }

        public void Restore(Dictionary<string, Entry> snapshot)
        {
            entries.Clear();
            foreach (var pair in snapshot)
                entries.Add(pair.Key, pair.Value.Copy());
            Revision++;
        }

        public void Clear(string owner = null)
        {
            if (owner == null)
                entries.Clear();
            else
                foreach (string key in new List<string>(entries.Keys))
                    if (key.StartsWith(owner + "|", StringComparison.Ordinal))
                        entries.Remove(key);
            Revision++;
        }
    }
}
