using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Editing;

namespace FleshSqueeze.UI
{
    public sealed partial class EditorWindow
    {
        sealed class FaceCache
        {
            public string Signature;
            public int Revision;
            public int[] Faces;
        }

        readonly Dictionary<string, FaceCache> subdivisionFaces = new Dictionary<string, FaceCache>();
        MeshLocator[] SubdivisionMeshes()
        {
            var target = Target;
            if (target == null)
                return new MeshLocator[0];
            var meshes = new List<MeshLocator>();
            if (subdivisionMode != 1)
                meshes.Add(target.Mesh);
            if (subdivisionMode != 0 && Binding != null)
                for (int part = 0; part <= Binding.Variants.Count; part++)
                    meshes.Add(Binding.SourceAt(part));
            return meshes.GroupBy(m => m.Key).Select(g => g.First()).ToArray();
        }

        string SubdivisionContext()
        {
            return targetId + ":" + (subdivisionMode == 0 ? "" : bindingId) + ":mode:" + subdivisionMode + ":cuts:" + subdivisionCuts;
        }

        string SubdivisionGrowth()
        {
            long before = 0;
            foreach (var locator in SubdivisionMeshes())
            {
                var entry = engine.Catalog.Resolve(locator);
                if (entry != null) before += entry.Faces;
            }
            int selected = SubdivisionSelectionCount(), multiplier = (subdivisionCuts + 1) * (subdivisionCuts + 1);
            return "单次切割：每条边分为 " + (subdivisionCuts + 1) + " 段，选中三角面 ×" + multiplier
                + "。预计合计至少 " + (before + (long)selected * (multiplier - 1)).ToString("N0")
                + " 三角面（另加边界修补）；不会移动原顶点，可继续叠加。";
        }

        void BeginSubdivisionSelection()
        {
            var meshes = SubdivisionMeshes();
            if (meshes.Length == 0 || subdivisionMode != 0 && Binding == null)
                throw new InvalidOperationException("请先选择目标与来源组");
            Paint.BeginSelection(meshes, live);
            Paint.SetFaces(true);
        }

        MeshEditor.SubdivisionRequest[] SubdivisionRequests()
        {
            var requests = new List<MeshEditor.SubdivisionRequest>();
            foreach (var locator in SubdivisionMeshes())
            {
                var entry = engine.Catalog.Resolve(locator);
                if (entry == null || entry.Unavailable != null)
                    throw new InvalidOperationException("编辑组网格未解析：" + locator.Path + "；整批未提交");
                var h = engine.Source(entry);
                var selection = selections.Get(selections.Key(engine, locator), h.Signature);
                if (selection.Signature != h.Signature)
                    throw new InvalidOperationException("编辑组包含失配选区，请重新选择：" + entry.Label);
                FaceCache cache;
                if (!subdivisionFaces.TryGetValue(locator.Key, out cache) || cache.Signature != h.Signature || cache.Revision != selections.Revision)
                    subdivisionFaces[locator.Key] = cache = new FaceCache
                    {
                        Signature = h.Signature,
                        Revision = selections.Revision,
                        Faces = selection.Mask.FaceIndices(h.Rest.Triangles)
                    };
                requests.Add(new MeshEditor.SubdivisionRequest { Mesh = locator, Faces = cache.Faces });
            }

            return requests.ToArray();
        }

        int SubdivisionSelectionCount()
        {
            // The status label must not initialize/replay native meshes while merely refreshing the UI.
            int count = 0;
            foreach (var locator in SubdivisionMeshes())
            {
                var record = engine.State.Targets.Find(t => t.Mesh.Key == locator.Key);
                if (record != null && !engine.Ready(record))
                    continue;
                var entry = engine.Catalog.Resolve(locator);
                if (entry == null)
                    continue;
                var key = selections.Key(engine, locator);
                SelectionSessions.Entry selection;
                if (!selections.TryGet(key, out selection))
                    continue;
                if (selection.Mask.Faces)
                    count += selection.Mask.Indices.Count;
                else
                {
                    FaceCache cached;
                    if (!subdivisionFaces.TryGetValue(locator.Key, out cached) || cached.Revision != selections.Revision || cached.Signature != selection.Signature)
                    {
                        var member = Paint.Members.FirstOrDefault(p => p.Locator.Key == locator.Key);
                        if (member == null || member.Handle.Signature != selection.Signature)
                            continue;
                        subdivisionFaces[locator.Key] = cached = new FaceCache
                        {
                            Signature = selection.Signature,
                            Revision = selections.Revision,
                            Faces = selection.Mask.FaceIndices(member.Handle.Rest.Triangles)
                        };
                    }

                    count += cached.Faces.Length;
                }
            }

            return count;
        }
    }
}
