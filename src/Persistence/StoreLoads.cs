using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using ExtensibleSaveFormat;
using FleshSqueeze.Core;

#if KK
using InvalidDataException = System.IO.IOException;
#endif
namespace FleshSqueeze.Persistence
{
    public sealed partial class Store
    {
        sealed class LoadRequest
        {
            public string Key, Label;
            public byte[] Payload;
            public int Version;
            public WorkItem<DocumentState> Decode;
            public Action<DocumentState> Apply;
            public Func<bool> Valid;
        }

        readonly Queue<LoadRequest> loads = new Queue<LoadRequest>();
        readonly Dictionary<string, int> loadVersions = new Dictionary<string, int>();
        public string RecoveryDirectory;
        readonly HashSet<string> blocked = new HashSet<string>();
        public void RequireReadable(string owner)
        {
            string key = owner == null ? "scene" : "character:" + owner;
            if (blocked.Contains(key) || owner != null && blocked.Contains(key + ":coordinate:" + engine.Catalog.Coordinate(owner)))
                throw new InvalidOperationException("FS 读取失败，跳过本次插件数据覆盖。请查看诊断记录并重新载入有效文件 " + key);
        }

        int loadVersion;
        public bool Loading
        {
            get
            {
                return loads.Count != 0;
            }
        }

        public string LoadStatus
        {
            get
            {
                return Loading ? loads.Peek().Label + "，原数据保持" : null;
            }
        }

        WorkItem<DocumentState> DecodeLater(PluginData data, out byte[] snapshot, Dictionary<string, string> map = null)
        {
            object payload = null;
            bool present = data != null && data.data != null && data.data.TryGetValue("document", out payload);
            var bytes = present ? payload as byte[] : null;
            var copy = bytes != null ? (byte[])bytes.Clone() : null;
            snapshot = copy;
            var task = Work.Start(() =>
            {
                if (present && copy == null)
                    throw new InvalidDataException("Invalid FleshSqueeze payload type");
                var document = copy == null ? new DocumentState() : DocumentCodec.Decode(copy);
                if (map != null)
                    RemapOwners(document, map);
                return document;
            });
            return task;
        }

        void EnqueueLoad(string key, string label, WorkItem<DocumentState> decode, Action<DocumentState> apply, Func<bool> valid = null, byte[] payload = null)
        {
            int version = ++loadVersion;
            loadVersions[key] = version;
            loads.Enqueue(new LoadRequest { Key = key, Label = label, Payload = payload, Decode = decode, Apply = apply, Valid = valid, Version = version });
        }

        public void QueueCharacter(string owner, PluginData data, bool coordinateOnly, bool initialStudio = false)
        {
            int coordinate = engine.Catalog.Coordinate(owner);
            string key = "character:" + owner + (coordinateOnly ? ":coordinate:" + coordinate : "");
            byte[] bytes;
            var decode = DecodeLater(data, out bytes);
            EnqueueLoad(key, "读取角色 / 衣装数据", decode, d => LoadCharacter(owner, d, coordinateOnly, coordinate), () => !(initialStudio && HasSceneData(owner)) && engine.Catalog.Owners.ContainsKey(owner) && engine.Catalog.Owners[owner] != null && (!coordinateOnly || engine.Catalog.Coordinate(owner) == coordinate), bytes);
        }

        public void QueueScene(PluginData data, Dictionary<string, string> map, bool replace)
        {
            var actors = new Dictionary<string, string>(map);
            byte[] bytes;
            var decode = DecodeLater(data, out bytes, actors);
            EnqueueLoad(replace ? "scene" : "import:" + (++loadVersion), "读取场景形变数据", decode, d => LoadScene(d, replace, actors.Values), null, bytes);
        }

        public void AfterLoads(Action action)
        {
            EnqueueLoad("action:" + (++loadVersion), "恢复对象数据", Work.FromResult<DocumentState>(null), _ => action());
        }

        public void TickLoads()
        {
            TickLoads(false);
        }

        public void FlushLoads()
        {
            while (Loading)
                TickLoads(true);
        }

        void TickLoads(bool wait)
        {
            while (loads.Count != 0)
            {
                var request = loads.Peek();
                int version;
                if (!loadVersions.TryGetValue(request.Key, out version) || version != request.Version || request.Valid != null && !request.Valid())
                {
                    Trace("cancel #" + request.Version + " " + request.Key + " stale/scene priority");
                    loads.Dequeue();
                    if (version == request.Version)
                        loadVersions.Remove(request.Key);
                    continue;
                }

                if (!wait && !request.Decode.IsCompleted)
                    return;
                loads.Dequeue();
                loadVersions.Remove(request.Key);
                try
                {
                    request.Apply(request.Decode.GetResult());
                    blocked.Remove(request.Key);
                    Trace("load #" + version + " " + request.Key + " targets=" + engine.State.Targets.Count + " bindings=" + engine.State.Bindings.Count);
                }
                catch (Exception ex)
                {
                    Trace("load #" + version + " " + request.Key + " failed " + ex.Message);
                    if (request.Key == "scene" || request.Key.StartsWith("character:"))
                        blocked.Add(request.Key);
                    if (RecoveryDirectory != null && request.Payload != null)
                    {
                        var path = Path.Combine(RecoveryDirectory, "failed-" + Identity.New() + ".fsq");
                        try { AtomicWrite(path, request.Payload); Trace("backup " + path); }
                        catch (Exception error) { Trace("backup failed " + error.Message); }
                    }
                    throw;
                }
                return; // at most one native state commit per host frame
            }
        }

        public void CancelLoads()
        {
            blocked.Clear();
            sceneOwners.Clear();
            loads.Clear();
            loadVersions.Clear();
        }
    }
}
