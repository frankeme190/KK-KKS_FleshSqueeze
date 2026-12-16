using System;
using System.Collections.Generic;
using FleshSqueeze.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace FleshSqueeze.UI
{
    public sealed class NativeOverlay : IDisposable
    {
        GameObject helper;
        SkinnedMeshRenderer renderer, wireRenderer;
        Mesh mesh, wire, source;
        MeshHandle handle;
        CommandBuffer commands;
        readonly List<Vector3> vertices = new List<Vector3>();
        int basis = -1, geometry = -1, wireGeometry = -1, mode = -1;
        int[] lines;
        public int Builds { get; private set; }
        public int GeometryUploads { get; private set; }
        public int WireUploads { get; private set; }
        public int WireIndices => lines == null ? 0 : lines.Length;
        public SkinnedMeshRenderer Renderer => renderer;

        public bool Update(MeshHandle next, int nextMode, bool wireframe)
        {
            var smr = (SkinnedMeshRenderer)next.Renderer;
            var nextSource = smr.sharedMesh;
            bool topology = handle != next || source != nextSource || basis != next.BasisVersion;
            if (topology)
            {
                Clear();
                handle = next;
                source = nextSource;
                basis = next.BasisVersion;
                mesh = MeshData.Clone(source);
                mesh.name = "FleshSqueeze native preview";
                mesh.MarkDynamic();
                helper = new GameObject("FleshSqueeze native preview renderer");
                helper.hideFlags = HideFlags.HideAndDontSave;
                helper.AddComponent<OwnedHelper>();
                helper.transform.SetParent(smr.transform, false);
                renderer = helper.AddComponent<SkinnedMeshRenderer>();
                renderer.bones = smr.bones;
                renderer.rootBone = smr.rootBone;
                renderer.updateWhenOffscreen = true;
                renderer.enabled = false;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                commands = new CommandBuffer { name = "FleshSqueeze native weight preview" };
                Builds++;
                GeometryUploads++;
            }
            bool changed = topology || geometry != next.DisplayVersion;
            if (!topology && changed)
            {
                source.GetVertices(vertices);
                mesh.SetVertices(vertices);
                GeometryUploads++;
            }
            bool needLines = nextMode == 2 || wireframe;
            if (needLines && lines == null)
            {
                var seen = new HashSet<long>();
                var edges = new List<int>();
                var faces = next.Rest.Triangles;
                for (int f = 0; f < faces.Length; f += 3)
                    for (int j = 0; j < 3; j++)
                    {
                        int a = faces[f + j], b = faces[f + (j + 1) % 3];
                        if (seen.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b)))
                        {
                            edges.Add(a);
                            edges.Add(b);
                        }
                    }
                lines = edges.ToArray();
            }
            if (topology || mode != nextMode)
            {
                mesh.subMeshCount = 1;
                mesh.SetIndices(nextMode == 2 ? lines : next.Rest.Triangles, nextMode == 2 ? MeshTopology.Lines : MeshTopology.Triangles, 0);
            }
            renderer.sharedMesh = mesh;
            if (renderer.rootBone != smr.rootBone)
            {
                renderer.bones = smr.bones;
                renderer.rootBone = smr.rootBone;
                if (wireRenderer != null)
                {
                    wireRenderer.bones = renderer.bones;
                    wireRenderer.rootBone = renderer.rootBone;
                }
            }
            renderer.quality = smr.quality;
            renderer.localBounds = smr.localBounds;
            for (int i = 0; i < source.blendShapeCount; i++)
                renderer.SetBlendShapeWeight(i, smr.GetBlendShapeWeight(i));
            if (wireframe && nextMode != 2)
            {
                if (wire == null)
                {
                    wire = MeshData.Clone(source);
                    wire.name = "FleshSqueeze native preview wire";
                    wire.MarkDynamic();
                    wire.subMeshCount = 1;
                    wire.SetIndices(lines, MeshTopology.Lines, 0);
                    var colors = new Color[source.vertexCount];
                    for (int i = 0; i < colors.Length; i++) colors[i] = new Color(.9f, .95f, 1, .32f);
                    wire.colors = colors;
                    var wireObject = new GameObject("FleshSqueeze native preview wire renderer");
                    wireObject.hideFlags = HideFlags.HideAndDontSave;
                    wireObject.transform.SetParent(helper.transform, false);
                    wireRenderer = wireObject.AddComponent<SkinnedMeshRenderer>();
                    wireRenderer.bones = renderer.bones;
                    wireRenderer.rootBone = renderer.rootBone;
                    wireRenderer.updateWhenOffscreen = true;
                    wireRenderer.enabled = false;
                    wireRenderer.sharedMesh = wire;
                    WireUploads++;
                    wireGeometry = next.DisplayVersion;
                }
                else if (wireGeometry != next.DisplayVersion)
                {
                    source.GetVertices(vertices);
                    wire.SetVertices(vertices);
                    WireUploads++;
                    wireGeometry = next.DisplayVersion;
                }
                wireRenderer.localBounds = smr.localBounds;
                wireRenderer.quality = smr.quality;
                for (int i = 0; i < source.blendShapeCount; i++)
                    wireRenderer.SetBlendShapeWeight(i, smr.GetBlendShapeWeight(i));
            }
            geometry = next.DisplayVersion;
            mode = nextMode;
            return topology;
        }

        public void Colors(Color[] colors) { mesh.colors = colors; }

        public void Render(Material material, int pass, Material lineMaterial, int linePass, bool wireframe)
        {
            if (renderer == null || material == null) return;
            if (renderer.sharedMaterial != material) renderer.sharedMaterial = material;
            if (wireRenderer != null && wireRenderer.sharedMaterial != lineMaterial) wireRenderer.sharedMaterial = lineMaterial;
            commands.Clear();
            commands.DrawRenderer(renderer, material, 0, pass);
            if (wireframe && mode != 2 && wireRenderer != null && lineMaterial != null)
                commands.DrawRenderer(wireRenderer, lineMaterial, 0, linePass);
            Graphics.ExecuteCommandBuffer(commands);
        }

        void Clear()
        {
            if (commands != null) commands.Release();
            if (helper != null) MeshData.Destroy(helper);
            if (mesh != null) MeshData.Destroy(mesh);
            if (wire != null) MeshData.Destroy(wire);
            commands = null;
            helper = null;
            renderer = wireRenderer = null;
            mesh = wire = source = null;
            handle = null;
            lines = null;
            basis = geometry = wireGeometry = mode = -1;
        }
        public void Dispose() { Clear(); }
    }
}
