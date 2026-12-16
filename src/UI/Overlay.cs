using System;
using System.Collections.Generic;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using FleshSqueeze.Editing;
using UnityEngine;
using UnityEngine.Rendering;

namespace FleshSqueeze.UI
{
    public sealed class Overlay : IDisposable
    {
        Mesh mesh;
        Material material;
        Material weightMaterial;
        Texture2D ramp;
        public Shader WeightShader;
        public string ResourceIssue { get; private set; }

        public Texture2D Ramp
        {
            get
            {
                return ramp ?? (ramp = WeightPalette.CreateTexture());
            }
        }

        public MeshHandle Handle;
        public float[] Values;
        public int Mode;
        public float Alpha = .55f;
        public PaintSession Paint;
        public bool Enabled = true;
        public bool Wireframe;
        public bool EffectivePressure;
        public bool DrawAuthorCursor = true;
        public bool AuthorThrough = true;
        public bool CursorThrough = true;
        public bool ThroughActive => AuthorThrough && Paint != null && Paint.Handle != null;
        public bool HasAuthorDepth => authorDepth != null;
        public int AuthorDepthPasses { get; private set; }
        public int AuthorDepthAllocations { get; private set; }
        Mesh depthMesh;
        MeshHandle depthHandle;
        int depthBasis = -1, depthDisplay = -1;
        int[] depthTriangles;
        RenderTexture authorDepth;
        CommandBuffer depthCommands;
        readonly List<Overlay> drawingLayers = new List<Overlay>();
        struct DepthEntry
        {
            public Overlay Layer;
            public MeshHandle Handle;
            public int Basis, Display;
            public Matrix4x4 Transform;
        }
        readonly List<DepthEntry> depthEntries = new List<DepthEntry>();
        Matrix4x4 depthView, depthClip;
        readonly Dictionary<PaintSession, Overlay> groupLayers = new Dictionary<PaintSession, Overlay>();
        int groupSelectionRevision = -1;
        bool authorActive, savedEnabled, savedWireframe;
        int savedMode;
        float savedAlpha;
        Mesh wireMesh;
        NativeOverlay nativePreview;
        public bool NativeActive { get; private set; }
        public SkinnedMeshRenderer NativeRenderer => nativePreview == null ? null : nativePreview.Renderer;
        public int NativeBuilds => nativePreview == null ? 0 : nativePreview.Builds;
        public int NativeGeometryUploads => nativePreview == null ? 0 : nativePreview.GeometryUploads;
        public int WireUploads { get; private set; }
        int wireDisplay = -1;
        Vector3[] positions;
        Color[] colors;
        int[] triangles, lines;
        int topologyMode = -1;
        Mesh selectionMesh, selectionOutline;
        MeshHandle lastHandle;
        int displayVersion = -1, fieldVersion = -1, selectionVersion = -1;
        int brushVersion = -1;
        float lastAlpha = -1;
        int basisVersion = -1, valueVersion = -1;
        float[] lastValues;
        Geometry.WeldMap lastWeld;
        Color[] wireColors, selectionColors, outlineColors;
        bool selectionFaces;
        int selectionCount, outlineCount;
        public int ValuesVersion;
        public int GeometryUploads { get; private set; }
        public int ColorUploads { get; private set; }
        public int SelectionRebuilds { get; private set; }
        public int GroupLayerCount => groupLayers.Count;

        public int WireIndices
        {
            get
            {
                return NativeActive ? nativePreview.WireIndices : lines == null ? 0 : lines.Length;
            }
        }

        public void SyncAuthor()
        {
            bool active = Paint != null && Paint.Handle != null;
            if (active && !authorActive)
            {
                savedMode = Mode;
                savedEnabled = Enabled;
                savedWireframe = Wireframe;
                savedAlpha = Alpha;
            }

            if (active)
            {
                Enabled = true;
                Mode = Paint.Field == null || Paint.Gesture != 3 ? 2 : EffectivePressure && Paint.ProjectionPressure ? 5 : 0;
                Wireframe = true;
                Alpha = Math.Max(savedAlpha, .35f);
            }
            else if (authorActive)
            {
                Mode = savedMode;
                Enabled = savedEnabled;
                Wireframe = savedWireframe;
                Alpha = savedAlpha;
            }

            authorActive = active;
            if (!active || !AuthorThrough)
                ReleaseAuthorDepth();
            if (!active && groupLayers.Count > 0)
                CaptureGroup();
        }

        public void CaptureGroup()
        {
            var active = Paint == null ? new HashSet<PaintSession>() : new HashSet<PaintSession>(Paint.Members);
            foreach (var member in new List<PaintSession>(groupLayers.Keys))
                if (!active.Contains(member))
                {
                    groupLayers[member].Dispose();
                    groupLayers.Remove(member);
                }

            if (Paint == null || Paint.MeshCount < 2)
                return;
            foreach (var member in active)
            {
                if (member == Paint)
                    continue;
                if (member.Handle.LastCapturedFrame != Time.frameCount)
                    member.Handle.Capture();
                Overlay layer;
                if (!groupLayers.TryGetValue(member, out layer))
                    groupLayers[member] = layer = new Overlay
                    {
                        DrawAuthorCursor = false,
                        Paint = member
                    };
                layer.Handle = member.Handle;
                layer.WeightShader = WeightShader;
                layer.AuthorThrough = AuthorThrough;
                if (layer.Values == null || layer.Values.Length != member.Handle.Rest.Positions.Length)
                {
                    layer.Values = new float[member.Handle.Rest.Positions.Length];
                    groupSelectionRevision = -1;
                }

                if (groupSelectionRevision != Paint.Sessions.Revision)
                {
                    Array.Clear(layer.Values, 0, layer.Values.Length);
                    foreach (int vertex in member.Selection)
                        layer.Values[vertex] = 1;
                }

                layer.ValuesVersion = Paint.Sessions.Revision;
            }

            groupSelectionRevision = Paint.Sessions.Revision;
        }

        static Mesh Layer(string name)
        {
            var result = new Mesh
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave
            };
            UnityMeshApi.IndexCapacity(result, 0);
            result.MarkDynamic();
            return result;
        }

        static int[] UniqueEdges(int[] faces)
        {
            var seen = new HashSet<long>();
            var result = new List<int>(faces.Length);
            for (int f = 0; f < faces.Length; f += 3)
                for (int j = 0; j < 3; j++)
                {
                    int a = faces[f + j], b = faces[f + (j + 1) % 3];
                    long key = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
                    if (seen.Add(key))
                    {
                        result.Add(a);
                        result.Add(b);
                    }
                }

            return result.ToArray();
        }

        static Color[] Tint(int count, Color value)
        {
            var result = new Color[count];
            for (int i = 0; i < count; i++)
                result[i] = value;
            return result;
        }

        public void UpdateMeshes()
        {
            foreach (var layer in groupLayers.Values)
                layer.UpdateMeshes();
            if (Handle == null || Values == null || Values.Length != Handle.Rest.Positions.Length)
                return;
            UnityMeshApi.EnsureCapacity(Values.Length);
            bool author = Paint != null && Paint.Handle == Handle;
            if (!author && !Handle.PickNeeded && !Handle.RuntimeDisplayNeeded && Handle.NativePreview)
            {
                if (nativePreview == null) nativePreview = new NativeOverlay();
                bool rebuilt = nativePreview.Update(Handle, Mode, Wireframe);
                bool recolor = rebuilt || !NativeActive || topologyMode != Mode || lastAlpha != Alpha
                    || lastValues != Values || lastWeld != Handle.EditWeld || valueVersion != ValuesVersion;
                NativeActive = true;
                if (colors == null || colors.Length != Values.Length) colors = new Color[Values.Length];
                if (recolor)
                {
                    FillColors(false);
                    nativePreview.Colors(colors);
                    ColorUploads++;
                }
                topologyMode = Mode;
                lastAlpha = Alpha;
                lastValues = Values;
                lastWeld = Handle.EditWeld;
                valueVersion = ValuesVersion;
                return;
            }
            if (NativeActive)
            {
                nativePreview.Dispose();
                nativePreview = null;
                NativeActive = false;
                lastHandle = null;
            }
            bool topology = lastHandle != Handle || basisVersion != Handle.BasisVersion || triangles != Handle.Input.Triangles;
            bool geometry = topology || displayVersion != Handle.DisplayVersion;
            bool mode = topology || topologyMode != Mode;
            bool color = mode || lastAlpha != Alpha || lastValues != Values || lastWeld != Handle.EditWeld || valueVersion != ValuesVersion || (author && fieldVersion != Paint.FieldRevision) || (author && Mode == 3 && brushVersion != Paint.PreviewRevision);
            bool selection = topology || author && selectionVersion != Paint.Sessions.Revision;
            if (mesh == null)
                mesh = Layer("FleshSqueeze debug");
            if (topology)
            {
                positions = new Vector3[Values.Length];
                colors = new Color[Values.Length];
                lines = null;
                wireDisplay = -1;
                if (wireMesh != null) wireMesh.Clear();
            }

            if ((Mode == 2 || Wireframe) && lines == null) lines = UniqueEdges(Handle.Input.Triangles);

            if (mode)
                mesh.Clear();
            var published = !author ? Handle.PreviewPositions : null;
            if (geometry && published == null)
            {
                for (int i = 0; i < positions.Length; i++)
                    positions[i] = MeshData.V(Handle.DisplayPositions[i] + Handle.Pick.Normals[i] * .00002f);
                GeometryUploads++;
            }

            if (geometry || mode)
            {
                mesh.vertices = published ?? positions;
                if (geometry && published != null) GeometryUploads++;
            }

            if (author && AuthorThrough)
            {
                bool newDepth = depthMesh == null;
                if (newDepth)
                    depthMesh = Layer("FleshSqueeze author surface depth");
                bool depthTopology = newDepth || depthHandle != Handle || depthBasis != Handle.BasisVersion || depthTriangles != Handle.Input.Triangles;
                bool depthGeometry = depthTopology || depthDisplay != Handle.DisplayVersion;
                if (depthTopology)
                    depthMesh.Clear();
                if (depthGeometry)
                    depthMesh.vertices = positions;
                if (depthTopology)
                    depthMesh.triangles = Handle.Input.Triangles;
                if (depthGeometry)
                    depthMesh.RecalculateBounds();
                depthHandle = Handle;
                depthBasis = Handle.BasisVersion;
                depthDisplay = Handle.DisplayVersion;
                depthTriangles = Handle.Input.Triangles;
            }

            if (Wireframe && Mode != 2)
            {
                bool newWire = wireMesh == null || wireMesh.vertexCount != Values.Length;
                if (wireMesh == null) wireMesh = Layer("FleshSqueeze weight wireframe");
                if (newWire || wireDisplay != Handle.DisplayVersion)
                {
                    wireMesh.vertices = published ?? positions;
                    WireUploads++;
                    wireDisplay = Handle.DisplayVersion;
                }
                if (topology || newWire)
                {
                    wireColors = Tint(Values.Length, new Color(.9f, .95f, 1, .32f));
                    wireMesh.colors = wireColors;
                    wireMesh.SetIndices(lines, MeshTopology.Lines, 0);
                }
            }

            if (mode)
                mesh.SetIndices(Mode == 2 ? lines : Handle.Input.Triangles, Mode == 2 ? MeshTopology.Lines : MeshTopology.Triangles, 0);
            if (geometry)
            {
                mesh.RecalculateBounds();
                if (Wireframe && wireMesh != null) wireMesh.bounds = mesh.bounds;
            }

            if (color)
            {
                FillColors(author);

                mesh.colors = colors;
                ColorUploads++;
            }

            if (author && !Paint.SelectionStale)
            {
                if (selectionMesh == null)
                {
                    selectionMesh = Layer("FleshSqueeze selection");
                    selectionOutline = Layer("FleshSqueeze selection outline");
                    selection = true;
                }

                var selected = Paint.State.Mask;
                if (selection)
                {
                    var indices = new List<int>();
                    if (selected.Faces)
                        foreach (int face in selected.Indices)
                            for (int j = 0; j < 3; j++)
                                indices.Add(Handle.Rest.Triangles[face * 3 + j]);
                    else
                        indices.AddRange(selected.Indices);
                    selectionMesh.Clear();
                    selectionOutline.Clear();
                    selectionMesh.vertices = positions;
                    selectionOutline.vertices = positions;
                    var chosen = indices.ToArray();
                    var edges = selected.Faces ? UniqueEdges(chosen) : new int[0];
                    selectionMesh.SetIndices(chosen, selected.Faces ? MeshTopology.Triangles : MeshTopology.Points, 0);
                    selectionOutline.SetIndices(edges, MeshTopology.Lines, 0);
                    if (selectionColors == null || selectionColors.Length != positions.Length || selected.Faces != selectionFaces)
                    {
                        selectionColors = Tint(positions.Length, new Color(1, .78f, .2f, selected.Faces ? .32f : 1));
                        outlineColors = Tint(positions.Length, new Color(1, .78f, .2f, .9f));
                    }

                    selectionMesh.colors = selectionColors;
                    selectionOutline.colors = outlineColors;
                    selectionFaces = selected.Faces;
                    selectionCount = chosen.Length;
                    outlineCount = edges.Length;
                    SelectionRebuilds++;
                }
                else if (geometry)
                {
                    selectionMesh.vertices = positions;
                    selectionOutline.vertices = positions;
                }

                if (geometry || selection)
                {
                    selectionMesh.bounds = mesh.bounds;
                    selectionOutline.bounds = mesh.bounds;
                }
            }

            lastHandle = Handle;
            basisVersion = Handle.BasisVersion;
            displayVersion = Handle.DisplayVersion;
            lastValues = Values;
            valueVersion = ValuesVersion;
            lastWeld = Handle.EditWeld;
            topologyMode = Mode;
            triangles = Handle.Input.Triangles;
            lastAlpha = Alpha;
            fieldVersion = author ? Paint.FieldRevision : -1;
            brushVersion = author ? Paint.PreviewRevision : -1;
            selectionVersion = author ? Paint.Sessions.Revision : -1;
        }

        void FillColors(bool author)
        {
            for (int i = 0; i < colors.Length; i++)
            {
                float value = Numbers.Unit(Values[i]);
                if (Mode == 5) value = value > 0 ? 1 : 0;
                if (author && Mode == 3) Paint.Preview.TryGetValue(i, out value);
                colors[i] = Mode == 2 ? WeightPalette.Evaluate(value) : new Color(value, 0, 0, 1);
                colors[i].a = Mode == 1 ? 1 : Mode == 3 ? value * Alpha : Alpha;
                if (Mode == 4)
                {
                    int group = Handle.Weld.Groups[i];
                    colors[i] = Handle.Weld.Members[group].Length > 1 ? Handle.EditWeld.Members[Handle.EditWeld.Groups[i]].Length > 1 ? new Color(.1f, 1, .7f, Alpha) : new Color(1, .35f, .1f, Alpha) : new Color(.2f, .25f, .3f, Alpha * .15f);
                    if (Handle.Weld.Rejected.ContainsKey(i)) colors[i] = new Color(1, .15f, .5f, Alpha);
                }
            }
        }

        public void Render(Camera camera)
        {
            SyncAuthor();
            if (camera == null || camera != Camera.main)
                return;
            drawingLayers.Clear();
            foreach (var layer in groupLayers.Values)
            {
                layer.SyncAuthor();
                if (layer.CanRender())
                    drawingLayers.Add(layer);
            }
            if (CanRender())
                drawingLayers.Add(this);
            if (drawingLayers.Count == 0)
            {
                ReleaseAuthorDepth();
                return;
            }
            UpdateMeshes();
            foreach (var layer in drawingLayers)
                layer.EnsureMaterials();
            bool through = ThroughActive && PrepareAuthorDepth(camera);
            if (!through)
                ReleaseAuthorDepth();
            foreach (var layer in drawingLayers)
                layer.Draw(camera, through ? authorDepth : null);
        }

        bool CanRender()
        {
            return Enabled && Handle != null && Handle.Renderer != null && Values != null && Values.Length == Handle.Input.Positions.Length;
        }

        void EnsureMaterials()
        {
            if (material == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null)
                    return;
                material = new Material(shader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_Cull", (int)CullMode.Off);
                material.SetInt("_ZWrite", 0);
                material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }

            var shaderWeights = WeightShader != null ? WeightShader : Shader.Find(WeightPalette.ShaderName);
            if (shaderWeights != null && (weightMaterial == null || weightMaterial.shader != shaderWeights))
            {
                if (weightMaterial != null)
                    UnityEngine.Object.Destroy(weightMaterial);
                weightMaterial = new Material(shaderWeights) { hideFlags = HideFlags.HideAndDontSave };
                weightMaterial.mainTexture = Ramp;
            }
            ResourceIssue = weightMaterial == null ? "权重显示资源缺失，请安装与 DLL 配套的 FleshSqueeze.assets" : null;
        }

        bool PrepareAuthorDepth(Camera camera)
        {
            if (weightMaterial == null || !weightMaterial.HasProperty("_AuthorThrough") || weightMaterial.passCount < 3)
            {
                ResourceIssue = "编辑透显需要新版 FleshSqueeze.assets；笔刷仍可置顶显示";
                return false;
            }
            int width = Math.Max(1, camera.pixelWidth), height = Math.Max(1, camera.pixelHeight);
            if (authorDepth == null || authorDepth.width != width || authorDepth.height != height || !authorDepth.IsCreated())
            {
                ReleaseAuthorDepth();
                var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ? RenderTextureFormat.RFloat : RenderTextureFormat.ARGBFloat;
                if (!SystemInfo.SupportsRenderTextureFormat(format))
                {
                    ResourceIssue = "当前设备不支持编辑透显深度缓冲；笔刷仍可置顶显示";
                    return false;
                }
                authorDepth = new RenderTexture(width, height, 24, format, RenderTextureReadWrite.Linear)
                {
                    name = "FleshSqueeze author-only depth",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = 1
                };
                if (!authorDepth.Create())
                {
                    ReleaseAuthorDepth();
                    ResourceIssue = "无法创建编辑透显深度缓冲";
                    return false;
                }
                AuthorDepthAllocations++;
            }
            var clip = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix;
            bool dirty = depthEntries.Count != drawingLayers.Count || depthClip != clip || depthView != camera.worldToCameraMatrix;
            if (!dirty)
                for (int i = 0; i < drawingLayers.Count; i++)
                {
                    var layer = drawingLayers[i];
                    var entry = depthEntries[i];
                    if (entry.Layer != layer || entry.Handle != layer.Handle || entry.Basis != layer.Handle.BasisVersion || entry.Display != layer.Handle.DisplayVersion || entry.Transform != layer.Handle.Renderer.transform.localToWorldMatrix)
                    {
                        dirty = true;
                        break;
                    }
                }
            if (!dirty)
                return true;
            if (depthCommands == null)
                depthCommands = new CommandBuffer { name = "FleshSqueeze author-only occlusion" };
            depthCommands.Clear();
            depthCommands.SetRenderTarget(authorDepth);
            depthCommands.SetViewport(new Rect(0, 0, width, height));
            depthCommands.ClearRenderTarget(true, true, new Color(1e20f, 1e20f, 1e20f, 1));
            foreach (var layer in drawingLayers)
            {
                if (layer.depthMesh == null || layer.weightMaterial == null)
                    continue;
                layer.weightMaterial.SetMatrix("_AuthorWorldToClip", clip);
                layer.weightMaterial.SetMatrix("_AuthorWorldToView", camera.worldToCameraMatrix);
                depthCommands.DrawMesh(layer.depthMesh, layer.Handle.Renderer.transform.localToWorldMatrix, layer.weightMaterial, 0, 1);
            }
            // Camera.Render can leave RenderTexture.active pointing at a caller's
            // unrelated texture. Restore the actual camera target inside its callback.
            depthCommands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            depthCommands.SetViewport(camera.pixelRect);
            Graphics.ExecuteCommandBuffer(depthCommands);
            depthEntries.Clear();
            foreach (var layer in drawingLayers)
                depthEntries.Add(new DepthEntry { Layer = layer, Handle = layer.Handle, Basis = layer.Handle.BasisVersion, Display = layer.Handle.DisplayVersion, Transform = layer.Handle.Renderer.transform.localToWorldMatrix });
            depthView = camera.worldToCameraMatrix;
            depthClip = clip;
            AuthorDepthPasses++;
            return true;
        }

        void ReleaseAuthorDepth()
        {
            depthEntries.Clear();
            if (authorDepth == null)
                return;
            authorDepth.Release();
            UnityEngine.Object.Destroy(authorDepth);
            authorDepth = null;
        }

        void Draw(Camera camera, RenderTexture depth)
        {
            if (material == null)
                return;
            bool through = depth != null && weightMaterial != null;
            if (weightMaterial != null && weightMaterial.HasProperty("_AuthorThrough"))
            {
                weightMaterial.SetMatrix("_AuthorWorldToClip", GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix);
                weightMaterial.SetMatrix("_AuthorWorldToView", camera.worldToCameraMatrix);
                weightMaterial.SetFloat("_AuthorThrough", through ? 1 : 0);
                weightMaterial.SetFloat("_AuthorHidden", 0);
                weightMaterial.SetTexture("_AuthorDepth", depth);
                weightMaterial.SetInt("_ZTest", (int)(through ? CompareFunction.Always : CompareFunction.LessEqual));
                weightMaterial.SetColor("_Color", Color.white);
                weightMaterial.SetFloat("_Solid", 0);
            }
            bool weights = Mode == 0 || Mode == 1 || Mode == 3 || Mode == 5;
            if (NativeActive)
            {
                if (weightMaterial != null)
                {
                    weightMaterial.SetFloat("_BinaryMask", Mode == 5 ? 1 : 0);
                    nativePreview.Render(weightMaterial, weights ? 0 : 2, weightMaterial, 2, Wireframe);
                }
                else
                    nativePreview.Render(material, 0, material, 0, Wireframe);
                return;
            }
            if (weights)
            {
                if (weightMaterial != null)
                {
                    weightMaterial.SetFloat("_BinaryMask", Mode == 5 ? 1 : 0);
                    weightMaterial.SetPass(0);
                    Graphics.DrawMeshNow(mesh, Handle.Renderer.transform.localToWorldMatrix);
                }
            }
            else
            {
                if (through && Mode == 2)
                {
                    weightMaterial.SetFloat("_Solid", 1);
                    weightMaterial.SetColor("_Color", new Color(.12f, .28f, .4f, .22f));
                    weightMaterial.SetPass(2);
                    Graphics.DrawMeshNow(depthMesh, Handle.Renderer.transform.localToWorldMatrix);
                    weightMaterial.SetFloat("_Solid", 0);
                    weightMaterial.SetColor("_Color", Color.white);
                }
                if (through) weightMaterial.SetPass(2); else material.SetPass(0);
                Graphics.DrawMeshNow(mesh, Handle.Renderer.transform.localToWorldMatrix);
            }

            if (through) weightMaterial.SetPass(2); else material.SetPass(0);
            if (Wireframe && Mode != 2)
                Graphics.DrawMeshNow(wireMesh, Handle.Renderer.transform.localToWorldMatrix);
            if (Paint != null && Paint.Handle == Handle && !Paint.SelectionStale && selectionCount > 0)
            {
                Graphics.DrawMeshNow(selectionMesh, Handle.Renderer.transform.localToWorldMatrix);
                if (outlineCount > 0)
                    Graphics.DrawMeshNow(selectionOutline, Handle.Renderer.transform.localToWorldMatrix);
                if (Paint.BackFaces)
                {
                    if (through)
                    {
                        weightMaterial.SetFloat("_AuthorHidden", 1);
                        weightMaterial.SetColor("_Color", new Color(1, 1, 1, .3f));
                        weightMaterial.SetPass(2);
                    }
                    else
                    {
                        material.SetInt("_ZTest", (int)CompareFunction.Greater);
                        material.SetColor("_Color", new Color(1, 1, 1, .3f));
                        material.SetPass(0);
                    }
                    Graphics.DrawMeshNow(selectionMesh, Handle.Renderer.transform.localToWorldMatrix);
                    if (outlineCount > 0)
                        Graphics.DrawMeshNow(selectionOutline, Handle.Renderer.transform.localToWorldMatrix);
                    material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                    material.SetColor("_Color", Color.white);
                    if (through)
                    {
                        weightMaterial.SetFloat("_AuthorHidden", 0);
                        weightMaterial.SetColor("_Color", Color.white);
                    }
                }
            }

            if (DrawAuthorCursor && Paint != null && Paint.HasHit)
            {
                GL.PushMatrix();
                material.SetInt("_ZTest", (int)(CursorThrough ? CompareFunction.Always : CompareFunction.LessEqual));
                material.SetPass(0);
                GL.Begin(GL.LINES);
                GL.Color(Color.white);
                var center = Paint.HitWorld;
                var normal = Paint.HitNormal.normalized;
                var right = Vector3.Cross(normal, Vector3.up).normalized;
                if (right.sqrMagnitude < .1f)
                    right = Vector3.Cross(normal, Vector3.right).normalized;
                var up = Vector3.Cross(normal, right);
                for (int i = 0; i < 64; i++)
                {
                    float a = i * Mathf.PI / 32, b = (i + 1) * Mathf.PI / 32;
                    GL.Vertex(center + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * Paint.Radius);
                    GL.Vertex(center + (right * Mathf.Cos(b) + up * Mathf.Sin(b)) * Paint.Radius);
                }

                GL.Vertex(center);
                GL.Vertex(center + normal * Paint.Depth);
                GL.Color(new Color(1, 1, 1, .35f));
                GL.Vertex(center);
                GL.Vertex(center - normal * Paint.Depth);
                if (!Paint.Sphere)
                    for (int side = -1; side <= 1; side += 2)
                        for (int i = 0; i < 64; i++)
                        {
                            float a = i * Mathf.PI / 32, b = (i + 1) * Mathf.PI / 32;
                            var offset = center + normal * (Paint.Depth * side);
                            GL.Vertex(offset + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * Paint.Radius);
                            GL.Vertex(offset + (right * Mathf.Cos(b) + up * Mathf.Sin(b)) * Paint.Radius);
                        }

                GL.End();
                GL.PopMatrix();
                material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }

            if (DrawAuthorCursor && Paint != null && Paint.BoxActive)
            {
                material.SetInt("_ZTest", (int)CompareFunction.Always);
                material.SetPass(0);
                GL.PushMatrix();
                GL.LoadPixelMatrix();
                GL.Begin(GL.LINES);
                GL.Color(new Color(1, .78f, .2f, 1));
                var a = Paint.BoxStart;
                var b = Paint.BoxEnd;
                GL.Vertex3(a.x, a.y, 0);
                GL.Vertex3(b.x, a.y, 0);
                GL.Vertex3(b.x, a.y, 0);
                GL.Vertex3(b.x, b.y, 0);
                GL.Vertex3(b.x, b.y, 0);
                GL.Vertex3(a.x, b.y, 0);
                GL.Vertex3(a.x, b.y, 0);
                GL.Vertex3(a.x, a.y, 0);
                GL.End();
                GL.PopMatrix();
                material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }
        }

        public void Dispose()
        {
            if (nativePreview != null) nativePreview.Dispose();
            ReleaseAuthorDepth();
            if (depthCommands != null)
                depthCommands.Release();
            if (depthMesh != null)
                UnityEngine.Object.Destroy(depthMesh);
            foreach (var layer in groupLayers.Values)
                layer.Dispose();
            groupLayers.Clear();
            if (wireMesh != null)
                UnityEngine.Object.Destroy(wireMesh);
            if (mesh != null)
                UnityEngine.Object.Destroy(mesh);
            if (material != null)
                UnityEngine.Object.Destroy(material);
            if (weightMaterial != null)
                UnityEngine.Object.Destroy(weightMaterial);
            if (ramp != null)
                UnityEngine.Object.Destroy(ramp);
            if (selectionMesh != null)
                UnityEngine.Object.Destroy(selectionMesh);
            if (selectionOutline != null)
                UnityEngine.Object.Destroy(selectionOutline);
        }
    }
}
