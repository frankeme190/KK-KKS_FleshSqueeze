using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.Editing
{
    public struct AuthorInput
    {
        public Vector2 Position;
        public bool Down, Held, Up, Control, Shift, Alt, Blocked;
    }

    public enum AuthorPhase
    {
        AwaitPress,
        Ready,
        Painting,
        Selecting,
        Camera,
        UiBlocked
    }

    public sealed partial class PaintSession : IDisposable
    {
        readonly Engine engine;
        readonly History history;
        public readonly SelectionSessions Sessions;
        public MeshHandle Handle { get; private set; }
        public WeightField Field { get; private set; }
        public MeshLocator Locator { get; private set; }
        public string SelectionKey { get; private set; }

        public BindingRecord Binding;
        public bool Pressure, Mirror, Live, BackFaces, SelectionOnly, ConnectedOnly, Sphere;
        public PaintField Kind;
        public bool ProjectionPressure => Kind == PaintField.Pressure && Binding != null && Binding.Parameters.PressureProjection;
        static readonly string[] fieldNames =
        {
            "来源压力",
            "目标保护",
            "来源跟随",
            "来源保形",
            "来源固定"
        };
        public string FieldName
        {
            get
            {
                return fieldNames[(int)Kind];
            }
        }

        public int Tool = 2, Gesture = 3, SelectionOperation;
        public bool Accumulative, ScreenSpace;
        public float BrushRadius = .025f, SelectionRadius = .025f, PixelRadius = 55, Spacing = .2f;
        float screenWorldRadius = .025f;
        public float Radius
        {
            get { return Gesture != 3 ? SelectionRadius : ScreenSpace ? screenWorldRadius : BrushRadius; }
            set { if (Gesture == 3) BrushRadius = value; else SelectionRadius = value; }
        }
        public int FalloffMode = 4;
        int previewFalloffMode;
        public float HitWeight { get; private set; }
        readonly Dictionary<int,float> peaks = new Dictionary<int,float>();
        readonly Dictionary<int,float> starts = new Dictionary<int,float>();
        readonly Dictionary<int,float> dab = new Dictionary<int,float>();
        float spacingRemainder;
        Vector3 previousDab;
        bool smearReady;
        public bool GradientActive { get; private set; }
        Vector2 gradientStart, gradientLast;
        float[] gradientPreview;
        public bool GradientTool => Tool == 9 || Tool == 10;
        public bool FollowRadius = true;
        public float HalfDepth = .025f;
        public float Strength = .25f, Falloff = 2, SetValue = 1;
        public float Depth
        {
            get
            {
                return FollowRadius ? Radius : HalfDepth;
            }
        }

        public float MirrorConfidence;
        public Vector3 HitWorld, HitNormal;
        public bool HasHit;
        public AuthorPhase Phase { get; private set; }

        public bool BoxActive
        {
            get
            {
                return Phase == AuthorPhase.Selecting && Gesture == 1;
            }
        }

        public Vector2 BoxStart, BoxEnd;
        public int FieldRevision { get; private set; }
        public int PreviewRevision { get; private set; }
        public string Issue { get; private set; }

        public bool RealtimeUpdates;
        float[] strokeValues;
        public float[] Values
        {
            get
            {
                return gradientPreview ?? strokeValues ?? Field?.Values;
            }
        }

        public bool PendingStroke
        {
            get
            {
                return strokeValues != null;
            }
        }

        int fieldVariant;
        string authorSignature;
        WeightField rangeField;
        float[] rangeValues;
        int rangeRevision = -1;
        float rangeMinimum, rangeMaximum;
        string lastDiagnostic;
        public string WeightRange
        {
            get
            {
                if (Field == null || Field.Values == null || Field.Values.Length == 0)
                    return "无可编辑权重";
                if (rangeField != Field || rangeValues != Values || rangeRevision != FieldRevision)
                {
                    rangeMinimum = 1;
                    rangeMaximum = 0;
                    foreach (float value in Values)
                    {
                        rangeMinimum = Math.Min(rangeMinimum, value);
                        rangeMaximum = Math.Max(rangeMaximum, value);
                    }

                    rangeField = Field;
                    rangeValues = Values;
                    rangeRevision = FieldRevision;
                }

                return FieldName + " · 权重 " + rangeMinimum.ToString("0.###") + "–" + rangeMaximum.ToString("0.###");
            }
        }

        public string Diagnostic()
        {
            if (Handle == null)
                return lastDiagnostic == null ? "Author: inactive" : "Last completed author session:\n" + lastDiagnostic;
            return "Author mesh: " + (Handle.Renderer == null ? "destroyed" : Handle.Renderer.name) + " / " + Locator.Key + "\nField: " + FieldName + " / " + (Field?.Id ?? "selection") + " / canonical=" + (Field != null && ReferenceEquals(Field, engine.State.Field(Field.Id))) + "\n" + WeightRange + " / paused=" + (Field != null && Field.Paused) + " / issue=" + Issue + "\nTopology: " + Handle.Signature + " / field=" + Field?.Signature + " / selection stale=" + SelectionStale + "\nInput: " + Phase + " / gesture=" + Gesture + " / tool=" + Tool + " / selection only=" + SelectionOnly + " / through=" + BackFaces + "\nStroke: realtime deformation=" + RealtimeUpdates + " / pending=" + PendingStroke + " / committed field revision=" + Field?.Revision + "\nBrush: radius=" + Radius + " / half depth=" + Depth + " / footprint=" + Preview.Count + "\nAuthor CPU: " + Timing.Report() + " / visibility queries=" + VisibilityQueries + " / spatial rebuilds=" + SpatialRebuilds + " / face rebuilds=" + FaceSpatialRebuilds;
        }

        public readonly SampleWindow Timing = new SampleWindow();
        public readonly Dictionary<int, float> Preview = new Dictionary<int, float>();
        public bool SelectionStale
        {
            get
            {
                return Handle != null && State.Signature != Handle.Signature;
            }
        }

        public SelectionSessions.Entry State
        {
            get
            {
                return Sessions.Get(SelectionKey, Handle.Signature);
            }
        }

        readonly HashSet<int> emptySelection = new HashSet<int>();
        HashSet<int> selectionCache;
        int selectionRevision = -1;
        public HashSet<int> Selection
        {
            get
            {
                if (Handle == null || SelectionStale)
                    return emptySelection;
                if (selectionCache == null || selectionRevision != Sessions.Revision)
                {
                    selectionCache = State.Mask.Vertices(Handle.Rest.Triangles);
                    Handle.EditWeld.Close(selectionCache);
                    selectionRevision = Sessions.Revision;
                }

                return selectionCache;
            }
        }

        public bool Faces
        {
            get
            {
                return Handle != null && State.Mask.Faces;
            }
        }

        PauseLease pause;
        string owner;
        int[][] mirrorMap;
        int[][] faceMirror;
        readonly HashSet<int> smoothNeighbors = new HashSet<int>();
        Vector3 previewPoint, previewNormal;
        Matrix4x4 previewCamera;
        int previewDisplay, previewSelection;
        float previewRadius, previewDepth, previewFalloff;
        bool previewMirror, previewBack, previewSphere, previewOnly, previewConnected;
        Matrix4x4 previewTransform;
        bool previewCached;
        HashSet<int> connected;
        readonly Dictionary<int, float> before = new Dictionary<int, float>();
        readonly List<int> candidates = new List<int>();
        readonly List<int> activeCandidates = new List<int>();
        readonly List<float> activeWeights = new List<float>();
        struct VisibilityRay
        {
            public int Vertex;
            public V3 Point, Origin, Direction;
        }

        VisibilityRay[] visibilityRays;
        readonly FleshSqueeze.Core.WorkOptions visibilityParallel = new FleshSqueeze.Core.WorkOptions();
        readonly Dictionary<int, float> groupInfluences = new Dictionary<int, float>();
        bool hasLast;
        int selectionMode;
        SelectionMask selectionBefore;
        Vector2 lastMouse;
        V3[] world, centers;
        PointIndex vertexIndex, faceIndex;
        int spatialVersion = -1;
        Matrix4x4 spatialMatrix, spatialInverse, normalMatrix;
        int spatialRevision, faceSpatialRevision = -1, faceIndexRevision = -1;
        int visibilityEpoch = 1, visibilitySpatial = -1;
        Matrix4x4 visibilityCamera;
        Camera visibilityCameraObject;
        float visibilityRadius;
        int[] vertexVisibilityEpoch, faceVisibilityEpoch;
        bool[] vertexVisibility, faceVisibility;
        public int VisibilityQueries { get; private set; }
        public int SpatialRebuilds { get; private set; }
        public int FaceSpatialRebuilds { get; private set; }

        public PaintSession(Engine e, History h, SelectionSessions sessions = null)
        {
            engine = e;
            history = h;
            Sessions = sessions ?? new SelectionSessions();
        }

        public void Begin(BindingRecord binding, bool pressure, bool live, int variant = 0)
        {
            Begin(binding, pressure ? PaintField.Pressure : PaintField.Protection, live, variant);
        }

        public void Begin(BindingRecord binding, PaintField kind, bool live, int variant = 0)
        {
            try
            {
                var target = engine.State.Targets.Find(t => t.Id == binding.TargetId);
                var locator = kind == PaintField.Protection ? target.Mesh : binding.SourceAt(variant);
                BeginMesh(locator, live, engine.State.Targets.Find(t => t.Mesh.Key == locator.Key));
                Binding = binding;
                fieldVariant = variant;
                Kind = kind;
                Pressure = kind == PaintField.Pressure;
                Field = engine.EnsureField(binding.FieldId(kind, variant), Handle, kind == PaintField.Pressure || kind == PaintField.Follow ? 1 : 0);
                if (Field.Paused)
                    throw new InvalidOperationException(Field.Reason);
                binding.SetField(kind, variant, Field.Id);
                Gesture = 3;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void BeginSelection(TargetRecord target, bool live)
        {
            try
            {
                BeginMesh(target.Mesh, live, target);
                Gesture = 1;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void BeginMesh(MeshLocator locator, bool live, TargetRecord target)
        {
            Dispose();
            Locator = locator.Copy();
            Live = live;
            var entry = engine.Catalog.Resolve(locator);
            if (entry == null)
                throw new InvalidOperationException("编辑网格未解析");
            Handle = target == null ? engine.Handle(entry) : engine.Target(target);
            authorSignature = Handle.Signature;
            Handle.PickNeeded = true;
            Handle.Capture();
            Handle.PickBvh.Refit();
            SelectionKey = Sessions.Key(engine, locator);
            Sessions.Get(SelectionKey, Handle.Signature);
            owner = locator.Owner;
            var character = entry.Character;
            var root = character != null ? character.transform : Handle.Renderer.transform;
            var transform = root.worldToLocalMatrix * Handle.Renderer.transform.localToWorldMatrix;
            var nm = transform.inverse.transpose;
            var reference = Handle.Rest.Positions.Select(p => MeshData.V(transform.MultiplyPoint3x4(MeshData.V(p)))).ToArray();
            var normals = Handle.Rest.Normals.Select(n => MeshData.V(nm.MultiplyVector(MeshData.V(n)).normalized)).ToArray();
            mirrorMap = MirrorMap.Build(reference, normals, Math.Max(Handle.Rest.Diagonal * 1e-4f, 1e-6f), out MirrorConfidence);
            BuildFaceMirror();
            if (!live && character != null)
            {
                pause = new PauseLease(character);
                engine.PausedOwners.Add(owner);
            }

            Phase = AuthorPhase.AwaitPress;
            spatialVersion = -1;
            VisibilityQueries = SpatialRebuilds = FaceSpatialRebuilds = 0;
            FieldRevision++;
        }

        public void Freeze()
        {
            foreach (var member in groupMembers)
                member.Freeze();
            if (pause != null)
                pause.Freeze();
        }

        public void ResetConnected()
        {
            connected = null;
            previewCached = false;
        }

        public void SetFaces(bool faces)
        {
            if (GroupCommand(p => p.SetFaces(faces), "切换整组选区粒度"))
                return;
            if (Handle == null || SelectionStale || Faces == faces)
                return;
            ReleasePointer();
            var next = new SelectionMask
            {
                Faces = faces
            };
            if (faces)
                next.Indices.UnionWith(State.Mask.FaceIndices(Handle.Rest.Triangles));
            else
                next.Indices.UnionWith(State.Mask.Vertices(Handle.Rest.Triangles));
            if (!faces)
                Handle.EditWeld.Close(next.Indices);
            Sessions.Change(SelectionKey, Handle.Signature, next, SelectionHistory, "切换选择粒度");
        }

        public void SelectCommand(int command)
        {
            if (GroupCommand(p => p.SelectCommand(command), "修改整组选区"))
                return;
            if (Handle == null)
                return;
            ReleasePointer();
            var next = SelectionStale ? new SelectionMask
            {
                Faces = Faces
            }

            : State.Mask.Copy();
            int count = next.Faces ? Handle.Rest.Triangles.Length / 3 : Handle.Rest.Positions.Length;
            if (command == 0)
                next.Indices.Clear();
            else if (command == 1)
                for (int i = 0; i < count; i++)
                    next.Indices.Add(i);
            else if (command == 2)
                for (int i = 0; i < count; i++)
                {
                    if (!next.Indices.Remove(i))
                        next.Indices.Add(i);
                }
            else
            {
                var old = new HashSet<int>(next.Indices);
                if (next.Faces)
                {
                    var at = new Dictionary<int, List<int>>();
                    var tris = Handle.Rest.Triangles;
                    var groups = Handle.EditWeld.Groups;
                    for (int f = 0; f < count; f++)
                        for (int j = 0; j < 3; j++)
                        {
                            int g = groups[tris[f * 3 + j]];
                            List<int> list;
                            if (!at.TryGetValue(g, out list))
                                at[g] = list = new List<int>();
                            list.Add(f);
                        }

                    for (int f = 0; f < count; f++)
                        for (int j = 0; j < 3; j++)
                            foreach (int other in at[groups[tris[f * 3 + j]]])
                                if (command == 3 && old.Contains(other))
                                    next.Indices.Add(f);
                                else if (command == 4 && !old.Contains(other))
                                    next.Indices.Remove(f);
                }
                else
                    for (int i = 0; i < count; i++)
                        foreach (int twin in Handle.EditWeld.Members[Handle.EditWeld.Groups[i]])
                            foreach (int other in Handle.Rest.Neighbors[twin])
                                if (command == 3 && old.Contains(other))
                                    next.Indices.Add(i);
                                else if (command == 4 && !old.Contains(other))
                                    next.Indices.Remove(i);
            }

            if (!next.Faces)
                Handle.EditWeld.Close(next.Indices);
            Sessions.Change(SelectionKey, Handle.Signature, next, SelectionHistory, "修改选区");
        }

        public void Fill(float value)
        {
            if (Field == null || Gesture != 3)
                throw new InvalidOperationException("请先切换到权重绘制");
            if (!SynchronizeField() || SelectionOnly && SelectionStale)
                throw new InvalidOperationException(Issue);
            ReleasePointer();
            var selected = Selection;
            if (SelectionOnly && selected.Count == 0)
            {
                Issue = "选区为空；请建立选区或关闭“仅选区”";
                throw new InvalidOperationException(Issue);
            }

            for (int i = 0; i < Field.Values.Length; i++)
                if (!SelectionOnly || selected.Contains(i))
                    foreach (int v in Handle.EditWeld.Members[Handle.EditWeld.Groups[i]])
                        Write(v, value);
            FinishStroke();
        }

        public bool SynchronizeField()
        {
            if (Handle == null)
                return false;
            string fault = Handle.Replaced ? "编辑网格已替换，请重新开始绘制" : Handle.Signature != authorSignature ? "编辑网格拓扑已改变，请重新开始绘制" : null;
            if (Field == null && fault == null)
                return true;
            var binding = Binding == null ? null : engine.State.Bindings.Find(b => b.Id == Binding.Id);
            var field = Field == null ? null : engine.State.Field(Field.Id);
            var target = binding == null ? null : engine.State.Targets.Find(t => t.Id == binding.TargetId);
            var locator = binding == null || fieldVariant > binding.Variants.Count ? null : Kind == PaintField.Protection ? target?.Mesh : binding.SourceAt(fieldVariant);
            if (fault == null)
            {
                if (binding == null || target == null || field == null)
                    fault = "绘制绑定、目标或字段已移除，请重新开始绘制";
                else if (locator == null || locator.Key != Locator.Key || binding.FieldId(Kind, fieldVariant) != field.Id)
                    fault = "绘制字段归属已改变，请重新开始绘制";
                else if (field.Paused)
                    fault = field.Reason ?? "字段已暂停";
                else if (field.Signature != Handle.Signature || field.Values == null || field.Values.Length != Handle.Rest.Positions.Length)
                    fault = "绘制字段与当前拓扑不匹配，已暂停写入并保留数据";
            }

            if (fault != null)
            {
                CancelGradient();
                Issue = fault;
                // A replacement record must never receive indices from an unfinished stroke.
                before.Clear();
                strokeValues = null;
                CancelSelection();
                Phase = AuthorPhase.AwaitPress;
                hasLast = false;
                ClearInfluence();
                return false;
            }

            if (!ReferenceEquals(Field, field))
            {
                CancelGradient();
                bool copiedStroke = Field.Signature == field.Signature && before.Keys.All(i => i < field.Values.Length && field.Values[i] == Field.Values[i]);
                if (copiedStroke)
                {
                    Field = field;
                    FinishStroke();
                }
                else
                {
                    before.Clear();
                    strokeValues = null;
                }

                CancelSelection();
                Field = field;
                FieldRevision++;
                Phase = AuthorPhase.AwaitPress;
                hasLast = false;
                ClearInfluence();
            }

            Binding = binding;
            Issue = SelectionStale ? "旧选区与当前网格不匹配；全网格绘制可继续，使用选区前请清空或重建选区" : null;
            return true;
        }

        void ClearInfluence()
        {
            HasHit = false;
            if (Preview.Count > 0)
                PreviewRevision++;
            Preview.Clear();
            previewCached = false;
        }

        void Write(int i, float value)
        {
            value = Numbers.Unit(value);
            if (Values[i] == value)
                return;
            if (!RealtimeUpdates && strokeValues == null)
                strokeValues = (float[])Field.Values.Clone();
            Phase = AuthorPhase.Painting;
            if (!before.ContainsKey(i))
                before[i] = Field.Values[i];
            Values[i] = value;
            if (RealtimeUpdates)
                Field.Revision++;
            FieldRevision++;
        }

        void EnsureSpatial()
        {
            var matrix = Handle.Renderer.transform.localToWorldMatrix;
            if (spatialVersion == Handle.DisplayVersion && spatialMatrix == matrix && vertexIndex != null)
                return;
            spatialMatrix = matrix;
            spatialInverse = matrix.inverse;
            normalMatrix = spatialInverse.transpose;
            spatialVersion = Handle.DisplayVersion;
            spatialRevision++;
            SpatialRebuilds++;
            if (world == null || world.Length != Handle.DisplayPositions.Length)
            {
                world = new V3[Handle.DisplayPositions.Length];
                vertexIndex = null;
            }

            if (vertexVisibilityEpoch == null || vertexVisibilityEpoch.Length != world.Length)
            {
                vertexVisibilityEpoch = new int[world.Length];
                vertexVisibility = new bool[world.Length];
            }

            for (int i = 0; i < world.Length; i++)
                world[i] = MeshData.V(matrix.MultiplyPoint3x4(MeshData.V(Handle.DisplayPositions[i])));
            float cell = Math.Max(Radius, 1e-5f);
            if (vertexIndex == null)
                vertexIndex = new PointIndex(world, cell);
            else
                vertexIndex.Refit();
        }

        void EnsureFaceSpatial(bool index)
        {
            int faces = Handle.Rest.Triangles.Length / 3;
            if (faceSpatialRevision != spatialRevision)
            {
                FaceSpatialRebuilds++;
                if (centers == null || centers.Length != faces)
                {
                    centers = new V3[faces];
                    faceIndex = null;
                }

                if (faceVisibilityEpoch == null || faceVisibilityEpoch.Length != faces)
                {
                    faceVisibilityEpoch = new int[faces];
                    faceVisibility = new bool[faces];
                }

                for (int i = 0; i < faces; i++)
                {
                    int k = i * 3;
                    var t = Handle.Rest.Triangles;
                    centers[i] = (world[t[k]] + world[t[k + 1]] + world[t[k + 2]]) / 3;
                }

                faceSpatialRevision = spatialRevision;
            }

            if (index && faceIndexRevision != spatialRevision)
            {
                if (faceIndex == null)
                    faceIndex = new PointIndex(centers, Math.Max(Radius, 1e-5f));
                else
                    faceIndex.Refit();
                faceIndexRevision = spatialRevision;
            }
        }

        public bool Pick(Camera camera, Vector2 screen, out SurfaceHit hit)
        {
            var ray = camera.ScreenPointToRay(screen);
            var matrix = Handle.Renderer.transform.worldToLocalMatrix;
            hit = Handle.PickBvh.Ray(MeshData.V(matrix.MultiplyPoint3x4(ray.origin)), MeshData.V(matrix.MultiplyVector(ray.direction).normalized), true);
            if (!hit.Valid)
                return false;
            int k = hit.Face * 3;
            var t = Handle.Rest.Triangles;
            var n = Handle.Pick.Normals[t[k]] * hit.Barycentric.X + Handle.Pick.Normals[t[k + 1]] * hit.Barycentric.Y + Handle.Pick.Normals[t[k + 2]] * hit.Barycentric.Z;
            HitWorld = Handle.Renderer.transform.TransformPoint(MeshData.V(hit.Position));
            if (Gesture == 3 && Field != null)
            {
                HitWeight = Values[t[k]] * hit.Barycentric.X + Values[t[k + 1]] * hit.Barycentric.Y + Values[t[k + 2]] * hit.Barycentric.Z;
                if (ScreenSpace)
                {
                    var p = camera.WorldToScreenPoint(HitWorld);
                    screenWorldRadius = Math.Max(.00001f, Vector3.Distance(HitWorld, camera.ScreenToWorldPoint(p + Vector3.right * PixelRadius)));
                    EnsureVisibility(camera);
                }
            }
            HitNormal = normalMatrix.MultiplyVector(MeshData.V(n)).normalized;
            if (HitNormal.sqrMagnitude < .5f)
                HitNormal = Vector3.Cross(MeshData.V(world[t[k + 1]] - world[t[k]]), MeshData.V(world[t[k + 2]] - world[t[k]])).normalized;
            return HitNormal.sqrMagnitude > .5f && (BackFaces || Vector3.Dot(HitNormal, -ray.direction) > 0 && (groupVisibility == null || groupVisibility(camera, MeshData.V(HitWorld))));
        }

        bool Visible(Camera camera, V3 point, V3 normal)
        {
            if (BackFaces)
                return true;
            var screen = camera.WorldToScreenPoint(MeshData.V(point));
            if (screen.z <= 0)
                return false;
            var ray = camera.ScreenPointToRay(screen);
            if (V3.Dot(MeshData.V(ray.direction), normal) >= 0)
                return false;
            VisibilityQueries++;
            var hit = Handle.PickBvh.Ray(MeshData.V(spatialInverse.MultiplyPoint3x4(ray.origin)), MeshData.V(spatialInverse.MultiplyVector(ray.direction).normalized), true);
            return hit.Valid && (spatialMatrix.MultiplyPoint3x4(MeshData.V(hit.Position)) - MeshData.V(point)).magnitude <= Math.Max(1e-5f, Radius * .002f) && (groupVisibility == null || groupVisibility(camera, point));
        }

        void EnsureVisibility(Camera camera)
        {
            var matrix = camera.projectionMatrix * camera.worldToCameraMatrix;
            if (visibilitySpatial == spatialRevision && visibilityCamera == matrix && visibilityCameraObject == camera && visibilityRadius == Radius)
                return;
            visibilitySpatial = spatialRevision;
            visibilityCamera = matrix;
            visibilityCameraObject = camera;
            visibilityRadius = Radius;
            visibilityEpoch++;
        }

        bool VertexVisible(Camera camera, int i)
        {
            if (BackFaces)
                return true;
            if (vertexVisibilityEpoch[i] != visibilityEpoch)
            {
                vertexVisibility[i] = Visible(camera, world[i], VertexNormal(i));
                vertexVisibilityEpoch[i] = visibilityEpoch;
            }

            return vertexVisibility[i];
        }

        bool FaceVisible(Camera camera, int i)
        {
            if (BackFaces)
                return true;
            if (faceVisibilityEpoch[i] != visibilityEpoch)
            {
                faceVisibility[i] = Visible(camera, centers[i], FaceNormal(i));
                faceVisibilityEpoch[i] = visibilityEpoch;
            }

            return faceVisibility[i];
        }

        void PrepareVisibility(Camera camera)
        {
            if (groupVisibility != null || BackFaces || activeCandidates.Count < 256 || engine.Workers < 2)
                return;
            if (visibilityRays == null || visibilityRays.Length < activeCandidates.Count)
                visibilityRays = new VisibilityRay[Math.Max(activeCandidates.Count, visibilityRays == null ? 256 : visibilityRays.Length * 2)];
            int count = 0;
            foreach (int i in activeCandidates)
            {
                if (vertexVisibilityEpoch[i] == visibilityEpoch)
                    continue;
                vertexVisibility[i] = false;
                vertexVisibilityEpoch[i] = visibilityEpoch;
                var screen = camera.WorldToScreenPoint(MeshData.V(world[i]));
                if (screen.z <= 0)
                    continue;
                var ray = camera.ScreenPointToRay(screen);
                if (V3.Dot(MeshData.V(ray.direction), VertexNormal(i)) >= 0)
                    continue;
                visibilityRays[count++] = new VisibilityRay
                {
                    Vertex = i,
                    Point = world[i],
                    Origin = MeshData.V(spatialInverse.MultiplyPoint3x4(ray.origin)),
                    Direction = MeshData.V(spatialInverse.MultiplyVector(ray.direction).normalized)
                };
            }

            if (count == 0)
                return;
            VisibilityQueries += count;
            var bvh = Handle.PickBvh;
            var matrix = spatialMatrix;
            float tolerance = Math.Max(1e-5f, Radius * .002f);
            int partitions = Math.Min(engine.Workers, Math.Max(1, (count + 127) / 128));
            visibilityParallel.MaxDegreeOfParallelism = partitions;
            // Unity camera APIs run above on the main thread. Workers only query
            // immutable BVH data and write disjoint cached vertex results.
            FleshSqueeze.Core.Work.For(0, partitions, visibilityParallel, part =>
            {
                for (int r = count * part / partitions; r < count * (part + 1) / partitions; r++)
                {
                    var ray = visibilityRays[r];
                    var hit = bvh.Ray(ray.Origin, ray.Direction, true);
                    vertexVisibility[ray.Vertex] = hit.Valid && (matrix.MultiplyPoint3x4(MeshData.V(hit.Position)) - MeshData.V(ray.Point)).magnitude <= tolerance;
                }
            });
        }

        V3 VertexNormal(int i)
        {
            return MeshData.V(normalMatrix.MultiplyVector(MeshData.V(Handle.Pick.Normals[i])).normalized);
        }

        V3 FaceNormal(int f)
        {
            int k = f * 3;
            var t = Handle.Rest.Triangles;
            return (VertexNormal(t[k]) + VertexNormal(t[k + 1]) + VertexNormal(t[k + 2])).Normalized;
        }

        void Connect(int face)
        {
            if (!ConnectedOnly || connected != null)
                return;
            previewCached = false;
            connected = new HashSet<int>();
            var queue = new Queue<int>();
            int seed = Handle.Rest.Triangles[face * 3];
            connected.Add(seed);
            queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                int v = queue.Dequeue();
                foreach (int twin in Handle.EditWeld.Members[Handle.EditWeld.Groups[v]])
                {
                    if (connected.Add(twin))
                        queue.Enqueue(twin);
                    foreach (int other in Handle.Rest.Neighbors[twin])
                        if (connected.Add(other))
                            queue.Enqueue(other);
                }
            }

            if (Mirror)
                foreach (int i in connected.ToArray())
                    foreach (int v in mirrorMap[i])
                        connected.Add(v);
        }

        void Influence(Camera camera)
        {
            var cameraMatrix = camera.projectionMatrix * camera.worldToCameraMatrix;
            if (previewCached && previewPoint == HitWorld && previewNormal == HitNormal && previewCamera == cameraMatrix && previewTransform == spatialMatrix && previewDisplay == Handle.DisplayVersion && previewSelection == Sessions.Revision && previewRadius == Radius && previewDepth == Depth && previewFalloffMode == FalloffMode && previewFalloff == Falloff && previewMirror == Mirror && previewBack == BackFaces && previewSphere == Sphere && previewOnly == SelectionOnly && previewConnected == ConnectedOnly)
                return;
            previewCached = true;
            previewPoint = HitWorld;
            previewNormal = HitNormal;
            previewCamera = cameraMatrix;
            previewTransform = spatialMatrix;
            previewDisplay = Handle.DisplayVersion;
            previewSelection = Sessions.Revision;
            previewRadius = Radius;
            previewDepth = Depth;
            previewFalloffMode = FalloffMode;
            previewFalloff = Falloff;
            previewMirror = Mirror;
            previewBack = BackFaces;
            previewSphere = Sphere;
            previewOnly = SelectionOnly;
            previewConnected = ConnectedOnly;
            PreviewRevision++;
            Preview.Clear();
            groupInfluences.Clear();
            activeCandidates.Clear();
            activeWeights.Clear();
            var selected = Selection;
            vertexIndex.Query(MeshData.V(HitWorld), Sphere ? Radius : Mathf.Sqrt(Radius * Radius + Depth * Depth), candidates);
            foreach (int i in candidates)
            {
                if (SelectionOnly && !selected.Contains(i) || ConnectedOnly && connected != null && !connected.Contains(i))
                    continue;
                float w = BrushFootprint.Weight(world[i], MeshData.V(HitWorld), MeshData.V(HitNormal), Radius, Depth, FalloffMode == 4 ? Falloff : 1, Sphere);
                if (w > 0)
                {
                    if (FalloffMode == 0) w = w * w * (3 - 2 * w);
                    if (FalloffMode == 2) w *= w;
                    if (FalloffMode == 3) w = 1;
                }
                if (w <= 0)
                    continue;
                activeCandidates.Add(i);
                activeWeights.Add(w);
            }

            PrepareVisibility(camera);
            for (int k = 0; k < activeCandidates.Count; k++)
            {
                int i = activeCandidates[k];
                float w = activeWeights[k];
                if (!VertexVisible(camera, i))
                    continue;
                Accumulate(i, w);
                if (Mirror)
                    foreach (int v in mirrorMap[i])
                        if (!SelectionOnly || selected.Contains(v))
                            Accumulate(v, w);
            }

            foreach (var pair in groupInfluences)
                foreach (int v in Handle.EditWeld.Members[pair.Key])
                    Preview[v] = pair.Value;
        }

        void Accumulate(int i, float w)
        {
            int g = Handle.EditWeld.Groups[i];
            float old;
            groupInfluences.TryGetValue(g, out old);
            groupInfluences[g] = Math.Max(old, w);
        }

        float GroupValue(int group)
        {
            float total = 0;
            var members = Handle.EditWeld.Members[group];
            foreach (int v in members) total += Values[v];
            return total / members.Length;
        }

        float Neighborhood(int group, bool smear, V3 direction)
        {
            smoothNeighbors.Clear();
            smoothNeighbors.Add(group);
            float best = 0, source = GroupValue(group);
            foreach (int v in Handle.EditWeld.Members[group])
                foreach (int n in Handle.Rest.Neighbors[v])
                {
                    int other = Handle.EditWeld.Groups[n];
                    if (!smoothNeighbors.Add(other)) continue;
                    if (smear)
                    {
                        float dot = V3.Dot((world[v] - world[n]).Normalized, direction);
                        if (dot > best) { best = dot; source = GroupValue(other); }
                    }
                }
            if (smear) return source;
            float sum = 0;
            foreach (int g in smoothNeighbors) sum += GroupValue(g);
            return sum / smoothNeighbors.Count;
        }

        void Stamp(Camera camera, bool blur)
        {
            Influence(camera);
            if (Field == null) return;
            int tool = blur ? 3 : Tool;
            var direction = MeshData.V(HitWorld - previousDab).Normalized;
            bool first = !smearReady;
            previousDab = HitWorld;
            smearReady = true;
            if (tool == 5 && first) return;
            float mean = 0;
            if (tool == 4 && groupInfluences.Count > 0)
            {
                foreach (int group in groupInfluences.Keys) mean += GroupValue(group);
                mean /= groupInfluences.Count;
            }
            // Delay writes until all averages and directional samples have read the same field.
            dab.Clear();
            foreach (var pair in groupInfluences)
            {
                int g = pair.Key;
                float value = GroupValue(g), w = pair.Value * Strength;
                if (w <= 0) continue;
                if (!Accumulative && (tool < 3 || tool >= 6))
                {
                    float prior;
                    if (peaks.TryGetValue(g, out prior) && prior >= w) continue;
                    peaks[g] = w;
                    if (!starts.ContainsKey(g)) starts[g] = value;
                    value = starts[g];
                }
                float target = SetValue;
                switch (tool)
                {
                    case 0: target = value + SetValue; break;
                    case 1: target = value - SetValue; break;
                    case 3: case 5: target = Neighborhood(g, tool == 5, direction); break;
                    case 4: target = mean; break;
                    case 6: target = value * SetValue; break;
                    case 7: target = Mathf.Max(value, SetValue); break;
                    case 8: target = Mathf.Min(value, SetValue); break;
                }
                dab[g] = Mathf.Lerp(value, target, w);
            }
            foreach (var pair in dab)
                foreach (int v in Handle.EditWeld.Members[pair.Key])
                    Write(v, pair.Value);
        }

        public void CancelGradient()
        {
            if (GradientActive) FieldRevision++;
            GradientActive = false;
            gradientPreview = null;
        }

        void Gradient(Camera camera, AuthorInput input, SurfaceHit hit)
        {
            if (input.Down && (!ConnectedOnly || HasHit))
            {
                if (HasHit) Connect(hit.Face);
                gradientStart = input.Position;
                GradientActive = true;
                gradientPreview = (float[])Field.Values.Clone();
            }
            if (!GradientActive) return;
            if (!input.Down && !input.Up && gradientLast == input.Position) return;
            gradientLast = input.Position;
            var axis = input.Position - gradientStart;
            if (axis.sqrMagnitude < 4)
            {
                Array.Copy(Field.Values, gradientPreview, gradientPreview.Length);
                FieldRevision++;
                if (input.Up) CancelGradient();
                return;
            }
            groupInfluences.Clear();
            var mask = Selection;
            for (int i = 0; i < world.Length; i++)
            {
                if (SelectionOnly && !mask.Contains(i) || !InConnected(i, false)) continue;
                var point = camera.WorldToScreenPoint(MeshData.V(world[i]));
                if (point.z <= 0 || !camera.pixelRect.Contains(point) || !VertexVisible(camera, i)) continue;
                Vector2 offset = (Vector2)point - gradientStart;
                float w = 1 - Mathf.Clamp01(Tool == 10 ? offset.magnitude / axis.magnitude : Vector2.Dot(offset, axis) / axis.sqrMagnitude);
                if (w <= 0) continue;
                Accumulate(i, w);
                if (Mirror)
                    foreach (int j in mirrorMap[i])
                        if ((!SelectionOnly || mask.Contains(j)) && InConnected(j, false)) Accumulate(j, w);
            }
            Array.Copy(Field.Values, gradientPreview, gradientPreview.Length);
            foreach (var p in groupInfluences)
            {
                var members = Handle.EditWeld.Members[p.Key];
                float value = 0;
                foreach (int v in members) value += Field.Values[v];
                value = Mathf.Lerp(value / members.Length, SetValue, p.Value * Strength);
                foreach (int v in members) gradientPreview[v] = value;
            }
            FieldRevision++;
            if (!input.Up) return;
            var result = gradientPreview;
            CancelGradient();
            for (int i = 0; i < result.Length; i++) Write(i, result[i]);
            FinishStroke();
        }

        public bool Sample(Camera camera, Vector2 position)
        {
            if (Gesture != 3 || camera == null || Field == null || !SynchronizeField()) return false;
            EnsureSpatial();
            SurfaceHit hit;
            if (!Pick(camera, position, out hit)) return false;
            SetValue = HitWeight;
            return true;
        }

        public void Update(Camera camera, bool overUi, bool focus)
        {
            Process(camera, new AuthorInput { Position = Input.mousePosition, Down = Input.GetMouseButtonDown(0), Held = Input.GetMouseButton(0), Up = Input.GetMouseButtonUp(0), Control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl), Shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift), Alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt), Blocked = overUi || focus });
        }

        public void Process(Camera camera, AuthorInput input)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                if (groupMembers.Count > 0)
                    ProcessGroup(camera, input);
                else
                    ProcessInput(camera, input);
            }
            finally
            {
                Timing.Add((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
        }

        void ProcessInput(Camera camera, AuthorInput input)
        {
            if (Handle == null || !SynchronizeField() || camera == null)
                return;
            Freeze();
            if (input.Control || input.Blocked)
            {
                FinishStroke();
                CancelSelection();
                Phase = input.Blocked ? AuthorPhase.UiBlocked : AuthorPhase.Camera;
                HasHit = false;
                if (Preview.Count > 0)
                    PreviewRevision++;
                Preview.Clear();
                previewCached = false;
                return;
            }

            if (SelectionStale && (Gesture != 3 || SelectionOnly))
            {
                Issue = "旧选区与当前网格不匹配；请先清空或重建选区，或关闭“仅选区”后绘制";
                ClearInfluence();
                return;
            }

            EnsureSpatial();
            EnsureVisibility(camera);
            SurfaceHit hit;
            HasHit = Pick(camera, input.Position, out hit);
            if (groupAnchor && Gesture == 2)
            {
                HitWorld = groupHit;
                HitNormal = groupNormal;
                HasHit = true;
            }

            if (input.Down)
            {
                FinishStroke();
                CancelSelection();
                Phase = AuthorPhase.Ready;
                hasLast = false;
                if (Gesture != 3)
                {
                    selectionBefore = State.Mask.Copy();
                    Phase = AuthorPhase.Selecting;
                    selectionMode = input.Alt ? 2 : input.Shift ? 1 : SelectionOperation;
                    if (selectionMode == 0)
                        Sessions.Set(SelectionKey, Handle.Signature, new SelectionMask { Faces = Faces });
                    BoxStart = BoxEnd = input.Position;
                }
            }

            if (Phase == AuthorPhase.AwaitPress || Phase == AuthorPhase.Camera || Phase == AuthorPhase.UiBlocked)
            {
                if (HasHit && Gesture == 3)
                    Influence(camera);
                return;
            }

            if (Gesture == 3 && SelectionOnly && Selection.Count == 0)
            {
                Issue = "选区为空，请先建立选区或关闭选区遮罩";
                ClearInfluence();
                FinishStroke();
                return;
            }
            if (Gesture == 3 && Field != null && GradientTool)
            {
                Gradient(camera, input, hit);
                return;
            }

            if (Gesture == 1 && Phase == AuthorPhase.Selecting)
            {
                BoxEnd = input.Position;
                if (input.Up)
                {
                    BoxSelect(camera);
                    CommitSelection();
                }

                return;
            }

            if (input.Up)
            {
                if (Gesture == 3 && hasLast && HasHit && Field != null && lastMouse != input.Position)
                    DrawPath(camera, input, hit);
                FinishStroke();
                CommitSelection();
                return;
            }

            if (!HasHit)
            {
                smearReady = false;
                hasLast = false;
                if (Preview.Count > 0)
                    PreviewRevision++;
                Preview.Clear();
                previewCached = false;
                return;
            }

            if (!input.Held)
            {
                if (Gesture == 3)
                    Influence(camera);
                return;
            }

            if (hit.Valid)
                Connect(hit.Face);
            if (Gesture == 0)
            {
                if (input.Down)
                {
                    SelectHit(hit);
                    CommitSelection();
                }

                return;
            }

            if (Gesture == 2)
            {
                BrushSelect(camera);
                return;
            }

            if (Field == null)
                return;
            DrawPath(camera, input, hit);
        }

        void DrawPath(Camera camera, AuthorInput input, SurfaceHit hit)
        {
            var point = HitWorld;
            if (!hasLast)
            {
                Stamp(camera, input.Shift);
                spacingRemainder = 0;
            }
            else
            {
                float distance = Vector2.Distance(lastMouse, input.Position);
                float pixels = ScreenSpace ? PixelRadius : Vector3.Distance(camera.WorldToScreenPoint(point), camera.WorldToScreenPoint(point + camera.transform.right * Radius));
                float spacing = Mathf.Max(.5f, pixels * Spacing);
                float step = spacing - Mathf.Min(spacingRemainder, spacing);
                int samples = 0;
                for (; step <= distance && distance > 0 && samples++ < 512; step += spacing)
                {
                    SurfaceHit sample;
                    if (!Pick(camera, Vector2.Lerp(lastMouse, input.Position, step / distance), out sample))
                    {
                        smearReady = false;
                        continue;
                    }
                    Stamp(camera, input.Shift);
                }
                spacingRemainder = Mathf.Clamp(distance + spacing - step, 0, spacing);
                if (samples > 0) Pick(camera, input.Position, out hit);
            }
            lastMouse = input.Position;
            hasLast = true;
        }

        void SelectHit(SurfaceHit hit)
        {
            Connect(hit.Face);
            if (!InConnected(hit.Face, true))
                return;
            var mask = State.Mask.Copy();
            int k = hit.Face * 3;
            var t = Handle.Rest.Triangles;
            if (mask.Faces)
                Mark(mask, hit.Face);
            else
            {
                int v = t[k];
                for (int j = 1; j < 3; j++)
                    if ((world[t[k + j]] - MeshData.V(HitWorld)).LengthSquared < (world[v] - MeshData.V(HitWorld)).LengthSquared)
                        v = t[k + j];
                Mark(mask, v);
            }

            Sessions.Set(SelectionKey, Handle.Signature, mask);
        }

        void Mark(SelectionMask mask, int i)
        {
            if (mask.Faces)
            {
                if (selectionMode == 2)
                    mask.Indices.Remove(i);
                else
                    mask.Indices.Add(i);
                if (Mirror)
                    foreach (int f in faceMirror[i])
                    {
                        if (selectionMode == 2)
                            mask.Indices.Remove(f);
                        else
                            mask.Indices.Add(f);
                    }

                return;
            }

            foreach (int v in Handle.EditWeld.Members[Handle.EditWeld.Groups[i]])
            {
                if (selectionMode == 2)
                    mask.Indices.Remove(v);
                else
                    mask.Indices.Add(v);
            }

            if (Mirror)
                foreach (int m in mirrorMap[i])
                    foreach (int v in Handle.EditWeld.Members[Handle.EditWeld.Groups[m]])
                    {
                        if (selectionMode == 2)
                            mask.Indices.Remove(v);
                        else
                            mask.Indices.Add(v);
                    }
        }

        void BrushSelect(Camera camera)
        {
            var mask = State.Mask.Copy();
            if (mask.Faces)
                EnsureFaceSpatial(true);
            var points = mask.Faces ? centers : world;
            (mask.Faces ? faceIndex : vertexIndex).Query(MeshData.V(HitWorld), Sphere ? Radius : Mathf.Sqrt(Radius * Radius + Depth * Depth), candidates);
            foreach (int i in candidates)
                if (InConnected(i, mask.Faces) && BrushFootprint.Weight(points[i], MeshData.V(HitWorld), MeshData.V(HitNormal), Radius, Depth, Falloff, Sphere) > 0 && (mask.Faces ? FaceVisible(camera, i) : VertexVisible(camera, i)))
                    Mark(mask, i);
            Sessions.Set(SelectionKey, Handle.Signature, mask);
        }

        void BoxSelect(Camera camera)
        {
            if (Vector2.Distance(BoxStart, BoxEnd) < 3)
            {
                SurfaceHit hit;
                if (Pick(camera, BoxEnd, out hit))
                    SelectHit(hit);
                return;
            }

            var rect = Rect.MinMaxRect(Math.Min(BoxStart.x, BoxEnd.x), Math.Min(BoxStart.y, BoxEnd.y), Math.Max(BoxStart.x, BoxEnd.x), Math.Max(BoxStart.y, BoxEnd.y));
            var mask = State.Mask.Copy();
            if (mask.Faces)
                EnsureFaceSpatial(false);
            var points = mask.Faces ? centers : world;
            for (int i = 0; i < points.Length; i++)
            {
                var screen = camera.WorldToScreenPoint(MeshData.V(points[i]));
                if (screen.z > 0 && rect.Contains(screen) && InConnected(i, mask.Faces) && (mask.Faces ? FaceVisible(camera, i) : VertexVisible(camera, i)))
                    Mark(mask, i);
            }

            Sessions.Set(SelectionKey, Handle.Signature, mask);
        }

        void CommitSelection()
        {
            if (Phase != AuthorPhase.Selecting)
                return;
            Phase = AuthorPhase.Ready;
            var next = State.Mask.Copy();
            Sessions.Set(SelectionKey, Handle.Signature, selectionBefore);
            Sessions.Change(SelectionKey, Handle.Signature, next, SelectionHistory, "视口选区");
            selectionBefore = null;
        }

        void CancelSelection()
        {
            if (Phase == AuthorPhase.Selecting && Handle != null)
                Sessions.Set(SelectionKey, Handle.Signature, selectionBefore);
            if (Phase == AuthorPhase.Selecting)
                Phase = AuthorPhase.Ready;
            selectionBefore = null;
        }

        public void FinishStroke()
        {
            CancelGradient();
            peaks.Clear();
            starts.Clear();
            smearReady = false;
            hasLast = false;
            if (Phase != AuthorPhase.Painting || Field == null)
                return;
            var canonical = engine.State.Field(Field.Id);
            var currentBinding = Binding == null ? null : engine.State.Bindings.Find(b => b.Id == Binding.Id);
            var currentTarget = currentBinding == null ? null : engine.State.Targets.Find(t => t.Id == currentBinding.TargetId);
            bool sameOwner = currentBinding != null && currentTarget != null && fieldVariant <= currentBinding.Variants.Count && currentBinding.FieldId(Kind, fieldVariant) == Field.Id && (Kind == PaintField.Protection ? currentTarget.Mesh.Key : currentBinding.SourceAt(fieldVariant).Key) == Locator.Key;
            if (Handle.Replaced || Handle.Signature != authorSignature || canonical == null || canonical.Paused || canonical.Signature != authorSignature || canonical.Values.Length != Handle.Rest.Positions.Length || !sameOwner || strokeValues != null && before.Any(v => canonical.Values[v.Key] != v.Value))
            {
                strokeValues = null;
                before.Clear();
                FieldRevision++;
                Phase = AuthorPhase.AwaitPress;
                Issue = "笔划提交时字段或拓扑已改变，已取消旧笔划并保留当前数据";
                return;
            }

            Field = canonical;
            Phase = AuthorPhase.Ready;
            if (before.Count * 32L + 256 > history.MaxBytes)
            {
                if (strokeValues == null)
                {
                    foreach (var value in before)
                        Field.Values[value.Key] = value.Value;
                    Field.Revision++;
                }

                strokeValues = null;
                before.Clear();
                FieldRevision++;
                history.Notice = "笔划超过历史内存预算，已恢复笔划前权重；请提高 HistoryMemoryMiB 或缩小笔划";
                return;
            }

            var old = new Dictionary<int, float>(before);
            var next = old.Keys.ToDictionary(i => i, i => Values[i]);
            if (strokeValues != null)
            {
                foreach (var v in next)
                    Field.Values[v.Key] = v.Value;
                Field.Revision++;
                strokeValues = null;
                FieldRevision++;
            }

            string id = Field.Id, signature = Field.Signature;
            Action<Dictionary<int, float>> apply = values =>
            {
                var f = engine.State.Field(id);
                if (f == null || f.Signature != signature)
                    throw new InvalidOperationException("笔划拓扑已改变，请先撤销拓扑操作");
                foreach (var v in values)
                    f.Values[v.Key] = v.Value;
                f.Revision++;
                FieldRevision++;
            };
            history.Add("权重笔划", () => apply(old), () => apply(next), old.Count * 32L + 256);
            before.Clear();
        }

        public void Dispose()
        {
            EndGroup();
            FinishStroke();
            CancelSelection();
            if (Handle != null)
                lastDiagnostic = Diagnostic();
            if (pause != null)
            {
                pause.Dispose();
                pause = null;
            }

            if (owner != null)
                engine.PausedOwners.Remove(owner);
            if (Handle != null)
                Handle.PickNeeded = false;
            Handle = null;
            Field = null;
            Binding = null;
            Issue = null;
            rangeField = null;
            rangeValues = null;
            Locator = null;
            authorSignature = null;
            owner = null;
            HasHit = false;
            Preview.Clear();
            connected = null;
            vertexIndex = faceIndex = null;
            faceSpatialRevision = faceIndexRevision = -1;
            vertexVisibilityEpoch = faceVisibilityEpoch = null;
            vertexVisibility = faceVisibility = null;
            visibilityRays = null;
            spatialVersion = -1;
            previewCached = false;
            selectionCache = null;
            faceMirror = null;
            Phase = AuthorPhase.AwaitPress;
        }

        public void SuspendPointer()
        {
            smearReady = false;
            hasLast = false;
            ClearInfluence();
            foreach (var member in groupMembers)
                member.SuspendPointer();
        }

        public void ReleasePointer()
        {
            if (groupMembers.Count > 0)
            {
                foreach (var member in groupMembers)
                    member.ReleasePointer();
                groupGestureBefore = null;
            }

            FinishStroke();
            CancelSelection();
            Phase = AuthorPhase.AwaitPress;
            hasLast = false;
        }

        bool InConnected(int i, bool faces)
        {
            return !ConnectedOnly || connected == null || (!faces ? connected.Contains(i) : connected.Contains(Handle.Rest.Triangles[i * 3]));
        }

        static string FaceKey(int a, int b, int c)
        {
            if (a > b)
            {
                int t = a;
                a = b;
                b = t;
            }

            if (b > c)
            {
                int t = b;
                b = c;
                c = t;
            }

            if (a > b)
            {
                int t = a;
                a = b;
                b = t;
            }

            return a + ":" + b + ":" + c;
        }

        void BuildFaceMirror()
        {
            var t = Handle.Rest.Triangles;
            var g = Handle.EditWeld.Groups;
            faceMirror = new int[t.Length / 3][];
            var lookup = new Dictionary<string, List<int>>();
            for (int f = 0; f < faceMirror.Length; f++)
            {
                string key = FaceKey(g[t[f * 3]], g[t[f * 3 + 1]], g[t[f * 3 + 2]]);
                List<int> list;
                if (!lookup.TryGetValue(key, out list))
                    lookup[key] = list = new List<int>();
                list.Add(f);
            }

            for (int f = 0; f < faceMirror.Length; f++)
            {
                var matches = new HashSet<int>();
                foreach (int a in mirrorMap[t[f * 3]])
                    foreach (int b in mirrorMap[t[f * 3 + 1]])
                        foreach (int c in mirrorMap[t[f * 3 + 2]])
                        {
                            List<int> found;
                            if (lookup.TryGetValue(FaceKey(g[a], g[b], g[c]), out found))
                                matches.UnionWith(found);
                        }

                faceMirror[f] = matches.ToArray();
            }
        }
    }
}
