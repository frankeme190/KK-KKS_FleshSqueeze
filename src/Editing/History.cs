using System;
using System.Collections.Generic;

namespace FleshSqueeze.Editing
{
    public sealed class History
    {
        sealed class Entry
        {
            public string Label;
            public Action Undo, Redo, Release;
            public long Bytes;
        }

        readonly List<Entry> entries = new List<Entry>();
        int index;
        public long MaxBytes = 256L * 1024 * 1024;
        public long Bytes { get; private set; }

        public string Notice;
        public string Status
        {
            get
            {
                return index + " / " + entries.Count;
            }
        }

        public void Add(string label, Action undo, Action redo, long bytes = 1024, Action release = null)
        {
            if (bytes > MaxBytes)
                throw new InvalidOperationException("操作超过历史内存预算");
            if (index < entries.Count)
            {
                for (int i = index; i < entries.Count; i++)
                {
                    Bytes -= entries[i].Bytes;
                    entries[i].Release?.Invoke();
                }

                entries.RemoveRange(index, entries.Count - index);
            }

            entries.Add(new Entry { Label = label, Undo = undo, Redo = redo, Bytes = bytes, Release = release });
            Bytes += bytes;
            index++;
            while (entries.Count > 64 || Bytes > MaxBytes && entries.Count > 1)
            {
                Bytes -= entries[0].Bytes;
                entries[0].Release?.Invoke();
                entries.RemoveAt(0);
                index--;
                Notice = "历史容量已满，最旧操作已释放；恢复备份仍保留";
            }
        }

        public void Undo()
        {
            if (index > 0)
            {
                entries[index - 1].Undo();
                index--;
            }
        }

        public void Redo()
        {
            if (index < entries.Count)
            {
                entries[index].Redo();
                index++;
            }
        }

        public void Clear()
        {
            foreach (var entry in entries)
                entry.Release?.Invoke();
            entries.Clear();
            index = 0;
            Bytes = 0;
            Notice = null;
        }
    }
}
