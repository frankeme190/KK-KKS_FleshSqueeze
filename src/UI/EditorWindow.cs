using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using FleshSqueeze.Editing;
using FleshSqueeze.Integration.KKS;
using UnityEngine;

namespace FleshSqueeze.UI
{
    public sealed partial class EditorWindow : IDisposable
    {
        readonly Plugin plugin;
        readonly Engine engine;
        readonly MeshEditor editor;
        public readonly History History = new History();
        public readonly PaintSession Paint;
        public readonly Overlay Overlay = new Overlay();
        readonly SelectionPreview preview = new SelectionPreview();
        readonly PreviewDemand previewDemand = new PreviewDemand();
        readonly SelectionSessions selections = new SelectionSessions();
        AuthorToolbar authorToolbar;
        int subdivisionCuts = 1, subdivisionMode;
        WorkspaceView view;
        UiForm form;
        readonly Dictionary<string, bool> cardStates = new Dictionary<string, bool>();
        bool visible, live, dirty = true, listsDirty = true, resetScroll = true, selectContext;
        int tab, paintKind, paintVariant, categoryFilter, revision = -1, generation = -1;
        readonly EditorBindingContext context = new EditorBindingContext();
        string targetId
        {
            get
            {
                return context.TargetId;
            }

            set
            {
                context.TargetId = value;
            }
        }

        string bindingId
        {
            get
            {
                return context.BindingId;
            }

            set
            {
                context.BindingId = value;
            }
        }

        string meshKey
        {
            get
            {
                return context.MeshKey;
            }

            set
            {
                context.MeshKey = value;
            }
        }

        string sourceKey, objectKey = "all", search = "", sourceSearch = "", presetPath, bakeName = "FleshSqueeze", status, fieldCopy;
        readonly HashSet<string> collapsedGroups = new HashSet<string>();
        readonly HashSet<string> sourceKeys = new HashSet<string>();
        readonly HashSet<string> expandedSources = new HashSet<string>();
        bool allSources;
        int[] selectedFaces
        {
            get
            {
                if (Target == null)
                    return noFaces;
                if (!engine.Ready(Target))
                    return noFaces;
                var h = engine.Target(Target);
                if (faceSelectionHandle != h || faceSelectionRevision != selections.Revision)
                {
                    var e = selections.Get(selections.Key(engine, Target.Mesh), h.Signature);
                    faceSelectionCache = e.Signature == h.Signature ? e.Mask.FaceIndices(h.Rest.Triangles) : noFaces;
                    faceSelectionHandle = h;
                    faceSelectionRevision = selections.Revision;
                }

                return faceSelectionCache;
            }

            set
            {
                if (Target == null)
                    return;
                var h = engine.Target(Target);
                var m = new FleshSqueeze.Geometry.SelectionMask
                {
                    Faces = true
                };
                m.Indices.UnionWith(value);
                selections.Change(selections.Key(engine, Target.Mesh), h.Signature, m, History, "设置面选区");
            }
        }

        readonly int[] noFaces = new int[0];
        int[] faceSelectionCache;
        MeshHandle faceSelectionHandle;
        int faceSelectionRevision = -1;
        float[] selectionValues;
        MeshHandle selectionValueHandle;
        int selectionValueRevision = -1;
        readonly SampleWindow previewTiming = new SampleWindow();
        readonly SampleWindow uiTiming = new SampleWindow();
        float threshold = .3f;
        DocumentState pendingPreset;
        readonly Dictionary<string, string> presetOwners = new Dictionary<string, string>();
        readonly ParameterEdits parameterEdits = new ParameterEdits();
        string saveStatus;
        string bindingStatusSignature;
        int replaceSourcePart = -1;
        float nextStatus;
        bool priorFull;
        bool boundOnly;
        public double PreviewMilliseconds { get; private set; }

        bool Full
        {
            get
            {
                return KKAPI.Maker.MakerAPI.InsideMaker || KKAPI.Studio.StudioAPI.InsideStudio;
            }
        }

        TargetRecord Target
        {
            get
            {
                return engine.State.Targets.Find(t => t.Id == targetId);
            }
        }

        BindingRecord Binding
        {
            get
            {
                return engine.State.Bindings.Find(b => b.Id == bindingId && b.TargetId == targetId);
            }
        }

        public bool Visible
        {
            get
            {
                return visible;
            }

            set
            {
                if (visible == value)
                    return;
                if (value)
                {
                    RefreshDiscovery();
                    EnsureView();
                    dirty = listsDirty = true;
                }
                else
                {
                    CommitParameters();
                    ExitPaint();
                    preview.Clear();
                }

                visible = value;
                if (view != null)
                    view.Show(value);
            }
        }

        public static bool HostTextFocus
        {
            get
            {
                var system = UnityEngine.EventSystems.EventSystem.current;
                var selected = system != null ? system.currentSelectedGameObject : null;
                if (selected == null)
                    return false;
                var input = selected.GetComponent<UnityEngine.UI.InputField>();
                if (input != null)
                    return input.isFocused;
                return selected.GetComponents<Component>().Any(c => c != null && c.GetType().Name == "TMP_InputField");
            }
        }

        int adjustment;
        float adjustmentX, initialValue;
        bool viewportDrag;
        float BrushSize
        {
            get { return Paint.ScreenSpace ? Paint.PixelRadius : Paint.BrushRadius; }
            set
            {
                if (Paint.ScreenSpace) Paint.PixelRadius = Mathf.Clamp(value, 1, 600);
                else Paint.BrushRadius = Mathf.Clamp(value, .00001f, 10);
            }
        }
        void EndAdjustment(bool restore)
        {
            if (adjustment == 0) return;
            if (restore)
            {
                if (adjustment == 1) BrushSize = initialValue;
                else Paint.Strength = initialValue;
            }
            adjustment = 0;
            dirty = true;
        }
        readonly List<UnityEngine.EventSystems.RaycastResult> uiHits = new List<UnityEngine.EventSystems.RaycastResult>();
        UnityEngine.EventSystems.PointerEventData pointer;
        UnityEngine.EventSystems.EventSystem pointerSystem;
        bool HostControl()
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            if (system == null) return false;
            if (system != pointerSystem)
            {
                pointerSystem = system;
                pointer = new UnityEngine.EventSystems.PointerEventData(system);
            }
            pointer.Reset();
            pointer.position = Input.mousePosition;
            system.RaycastAll(pointer, uiHits);
            foreach (var hit in uiHits)
            {
                if (!(hit.module is UnityEngine.UI.GraphicRaycaster)) continue;
                var obj = hit.gameObject;
                if (UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerDownHandler>(obj) != null ||
                    UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IDragHandler>(obj) != null ||
                    UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(obj) != null)
                    return true;
            }
            return false;
        }

        public void ReleaseInput()
        {
            EndAdjustment(true);
            viewportDrag = false;
            Paint.ReleasePointer();
        }

        public bool ClaimMouse
        {
            get
            {
                return Visible && view != null && (view.ContainsMouse || view.CapturedPointer || viewportDrag);
            }
        }

        public EditorWindow(Plugin owner)
        {
            plugin = owner;
            engine = owner.Engine;
            editor = new MeshEditor(engine, History, selections);
            Paint = new PaintSession(engine, History, selections);
            Paint.RealtimeUpdates = !owner.DeferPaintUpdates.Value;
            foreach (string value in owner.InspectorCards.Value.Split(';'))
            {
                var pair = value.Split('=');
                if (pair.Length == 2 && pair[0].Length > 0 && (pair[1] == "0" || pair[1] == "1"))
                    cardStates[pair[0]] = pair[1] == "1";
            }

            Overlay.Paint = Paint;
            Overlay.AuthorThrough = owner.AuthorThrough.Value;
            Overlay.CursorThrough = owner.CursorThrough.Value;
            presetPath = Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "FleshSqueeze"), "preset.fsq");
        }

        void EnsureView()
        {
            if (view != null)
                return;
            view = new WorkspaceView();
            authorToolbar = new AuthorToolbar(view.Kit, view.AuthorContent, Paint, Act, Overlay.Ramp, () => Overlay.EffectivePressure);
            view.Root.AddComponent<OwnedHelper>();
            view.Geometry = new Rect(plugin.X.Value, plugin.Y.Value, plugin.Width.Value, plugin.Height.Value);
            view.Close = () => Visible = false;
            view.Fold = ExitPaint;
            view.GeometryChanged = () =>
            {
                plugin.X.Value = view.Geometry.x;
                plugin.Y.Value = view.Geometry.y;
                plugin.Width.Value = view.Geometry.width;
                plugin.Height.Value = view.Geometry.height;
            };
            view.Refresh = () =>
            {
                plugin.QueueRefresh();
                status = "正在分帧刷新目录；旧列表保持可用";
            };
            view.SearchChanged = value =>
            {
                search = value;
                listsDirty = true;
            };
            view.SourceSearchChanged = value =>
            {
                sourceSearch = value;
                listsDirty = true;
            };
            view.AllSources.onClick.AddListener(() =>
            {
                allSources = !allSources;
                view.AllSources.GetComponentInChildren<UnityEngine.UI.Text>().text = "全部对象：" + (allSources ? "开启" : "关闭");
                RefreshDiscovery();
            });
            view.FilterChanged = value =>
            {
                categoryFilter = value;
                listsDirty = true;
                view.SetFilter(value);
            };
            view.BoundOnly.onClick.AddListener(() =>
            {
                boundOnly = !boundOnly;
                listsDirty = true;
                view.BoundOnly.GetComponent<UnityEngine.UI.Image>().color = boundOnly ? UiKit.Accent : UiKit.Raised;
                view.BoundOnly.GetComponentInChildren<UnityEngine.UI.Text>().color = boundOnly ? UiKit.Background : UiKit.Ink;
            });
            view.TabChanged = value =>
            {
                if (value == tab)
                    return;
                CommitParameters();
                ExitPaint();
                tab = value;
                dirty = resetScroll = true;
            };
            view.Global.onClick.AddListener(() =>
            {
                plugin.Global.Value = !plugin.Global.Value;
            });
            view.OwnerEffect.onClick.AddListener(() =>
            {
                var target = Target;
                if (target != null)
                    engine.SetOwner(target.Mesh.Owner, !engine.OwnerEnabled(target.Mesh.Owner));
            });
            view.BindingEffect.onClick.AddListener(() =>
            {
                var binding = Binding;
                if (binding != null)
                {
                    binding.Enabled = !binding.Enabled;
                    listsDirty = true;
                }
            });
            view.Preview.onClick.AddListener(() =>
            {
                Overlay.Enabled = !Overlay.Enabled;
                SynchronizePreviewDemand();
                if (!Overlay.Enabled)
                {
                    preview.Clear();
                    Overlay.Handle = null;
                }
            });
            view.Undo.onClick.AddListener(() => Act(() =>
            {
                CommitParameters();
                RunHistory(false);
            }));
            view.Redo.onClick.AddListener(() => Act(() =>
            {
                CommitParameters();
                RunHistory(true);
            }));
            view.Add = () => OpenSources();
            view.CancelSource = () =>
            {
                replaceSourcePart = -1;
                view.ShowSources(false);
                preview.Clear();
            };
            view.ClearSources = () =>
            {
                sourceKeys.Clear();
                sourceKey = null;
                preview.Clear();
                listsDirty = true;
            };
            view.BindSource = () => SubmitSources(appendGroup || replaceSourcePart >= 0);
            view.VariantSource = () => SubmitSources(true);
            view.SuggestSource = () => Act(SuggestSource);
        }

        void Act(Action action)
        {
            plugin.Queue(() =>
            {
                CommitParameters();
                status = null;
                action();
                dirty = listsDirty = true;
            });
        }

        void RunHistory(bool redo)
        {
            bool active = Paint.Handle != null, selectionOnly = Paint.Field == null;
            var kind = Paint.Kind;
            int gesture = Paint.Gesture;
            string binding = Binding != null ? Binding.Id : null;
            ExitPaint();
            if (redo)
                History.Redo();
            else
                History.Undo();
            if (active && Target != null)
            {
                if (selectionOnly)
                    BeginSubdivisionSelection();
                else if (binding != null && Binding != null)
                    Paint.Begin(Binding, kind, live, paintVariant);
                Paint.Gesture = gesture;
            }
        }

        public void ClearAuthorState(string owner = null)
        {
            parameterEdits.Clear();
            replaceSourcePart = -1;
            if (view != null)
                view.ShowSources(false);
            ExitPaint();
            selections.Clear(owner);
            History.Clear();
            editor.CancelSubdivision();
        }

        public void ExitPaint()
        {
            EndAdjustment(true);
            viewportDrag = false;
            Paint.Dispose();
            Overlay.SyncAuthor();
            previewDemand.Clear();
            engine.InspectBinding = null;
            Overlay.Handle = null;
            Overlay.Values = null;
            if (view != null)
                dirty = true;
        }

        public void SelectContext()
        {
            selectContext = engine.Catalog.Busy;
            ChaControl character = KKAPI.Maker.MakerAPI.InsideMaker ? KKAPI.Maker.MakerAPI.GetCharacterControl() : KKAPI.Studio.StudioAPI.InsideStudio ? KKAPI.Studio.StudioAPI.GetSelectedCharacters().Select(c => c.charInfo).FirstOrDefault() : null;
            var entry = character != null ? engine.Catalog.Entries.FirstOrDefault(e => e.Character == character && e.Category == "身体／角色" && e.Label.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) : null;
            if (entry == null && character != null)
                entry = engine.Catalog.Entries.FirstOrDefault(e => e.Character == character);
            if (entry != null)
            {
                objectKey = entry.Locator.Owner;
                SelectMesh(entry.Key);
            }
            else if (meshKey == null && engine.State.Targets.Any(t => !t.SourceOnly))
                SelectMesh(engine.State.Targets.First(t => !t.SourceOnly).Mesh.Key);
        }

        public void RefreshDiscovery(bool force = false)
        {
            if (KKAPI.Studio.StudioAPI.InsideStudio)
                engine.Catalog.SetDiscovery(Catalog.WorkspaceRoots(allSources), allSources);
            else if (KKAPI.Maker.MakerAPI.InsideMaker)
            {
                var c = KKAPI.Maker.MakerAPI.GetCharacterControl();
                engine.Catalog.SetDiscovery(c != null ? new[] { c.transform } : new Transform[0]);
            }
            else
                engine.Catalog.SetDiscovery(engine.Catalog.Owners.Where(p => p.Key.StartsWith("char:")).Select(p => p.Value));
            if (force)
                engine.Catalog.Refresh();
            listsDirty = true;
        }

        void SelectMesh(string key)
        {
            if (meshKey != key)
            {
                CommitParameters();
                ExitPaint();
                preview.Clear();
            }

            meshKey = key;
            var target = engine.State.Targets.Find(t => !t.SourceOnly && t.Mesh.Key == key);
            targetId = target != null ? target.Id : null;
            bindingId = target != null ? engine.State.Bindings.Where(b => b.TargetId == target.Id && engine.Active(b)).Select(b => b.Id).FirstOrDefault() : null;
            dirty = listsDirty = true;
        }

        void SelectBinding(string id)
        {
            if (bindingId == id)
                return;
            CommitParameters();
            ExitPaint();
            bindingId = id;
            paintVariant = 0;
            dirty = listsDirty = true;
        }

        public void Update()
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                UpdateView();
            }
            finally
            {
                if (Visible)
                    uiTiming.Add((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
        }

        void UpdateView()
        {
            string oldMesh = meshKey, oldBinding = bindingId;
            if (context.Synchronize(engine))
            {
                parameterEdits.Clear();
                if (view != null && (oldMesh != meshKey || oldBinding != bindingId))
                {
                    replaceSourcePart = -1;
                    view.ShowSources(false);
                }
                previewDemand.Clear();
                Overlay.Handle = null;
                Overlay.Values = null;
                preview.Clear();
                dirty = listsDirty = true;
            }

            SynchronizePreviewDemand();
            editor.CandidateMemoryBytes = (long)Math.Max(64, Math.Min(8192, plugin.SubdivisionMemoryMiB.Value)) * 1024 * 1024;
            if (editor.Building)
            {
                plugin.Try(editor.TickSubdivision);
                if (!editor.Building)
                    dirty = true;
            }

            if (!Visible)
                return;
            view.Tick(plugin.Scale.Value);
            if (view.Collapsed)
                return;
            if (revision != engine.Catalog.Revision || generation != engine.Generation || priorFull != Full)
            {
                revision = engine.Catalog.Revision;
                generation = engine.Generation;
                priorFull = Full;
                dirty = listsDirty = true;
                if (!Full && tab != 0 && tab != 4 && tab != 5)
                    tab = 0;
                if (selectContext && !engine.Catalog.Busy)
                {
                    selectContext = false;
                    SelectContext();
                }
            }

            if (Paint.Handle != null && Paint.Handle.Replaced)
            {
                ExitPaint();
                status = "网格已替换，绘制数据保留。";
            }

            bool typing = HostTextFocus, over = view.ContainsMouse || view.CapturedPointer || view.ModalOpen;
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool down = Input.GetMouseButtonDown(0), held = Input.GetMouseButton(0), up = Input.GetMouseButtonUp(0);
            if (Paint.Handle != null && !over)
                over = HostControl() || Input.mousePosition.x < 0 || Input.mousePosition.y < 0 ||
                    Input.mousePosition.x >= Screen.width || Input.mousePosition.y >= Screen.height;
            if (down)
                viewportDrag = Paint.Handle != null && !ctrl && !typing && !over;
            if (ctrl || typing || !held && !up)
            {
                if (viewportDrag) ReleaseInput();
                viewportDrag = false;
            }
            bool cancel = !typing && Paint.Handle != null && plugin.Cancel.Value.IsDown();
            bool switchTool = false;
            bool drawing = Paint.Handle != null && Paint.Gesture == 3 && Paint.Field != null;
            if (adjustment != 0 && (!drawing || typing || ctrl || over)) EndAdjustment(true);
            if (drawing && !typing && !over && !ctrl)
            {
                if (adjustment == 0 && !held && (plugin.AdjustStrength.Value.IsDown() || plugin.AdjustRadius.Value.IsDown()))
                {
                    adjustment = plugin.AdjustStrength.Value.IsDown() ? 2 : 1;
                    adjustmentX = Input.mousePosition.x;
                    initialValue = adjustment == 1 ? BrushSize : Paint.Strength;
                }
                if (adjustment != 0)
                {
                    float dx = Input.mousePosition.x - adjustmentX;
                    if (adjustment == 1) BrushSize = initialValue * Mathf.Exp(dx * .008f);
                    else Paint.Strength = Mathf.Clamp01(initialValue + dx * .005f);
                    if (cancel || down || Input.GetMouseButtonDown(1))
                    {
                        EndAdjustment(!down);
                        Paint.ReleasePointer();
                        switchTool = true;
                        cancel = false;
                    }
                }
                else if (!held && plugin.SampleWeight.Value.IsDown())
                    dirty |= Paint.Sample(Camera.main, Input.mousePosition);
                else if (!held)
                {
                    for (int i = 0; i < 4; i++)
                        if (plugin.ToolKeys[i].Value.IsDown())
                        {
                            SetBrush(i);
                            switchTool = true;
                        }
                    if (plugin.Larger.Value.IsDown()) BrushSize *= 1.1f;
                    if (plugin.Smaller.Value.IsDown()) BrushSize /= 1.1f;
                }
            }
            if (cancel)
            {
                if (Paint.GradientActive) ReleaseInput();
                else ExitPaint();
            }

            if (!typing && adjustment == 0 && (Paint.Handle != null || Full && over))
            {
                if (plugin.Redo.Value.IsDown() || plugin.RedoAlternate.Value.IsDown())
                    Act(() =>
                    {
                        CommitParameters();
                        RunHistory(true);
                    });
                else if (plugin.Undo.Value.IsDown())
                    Act(() =>
                    {
                        CommitParameters();
                        RunHistory(false);
                    });
            }

            if (Paint.Handle != null)
            {
                if (adjustment != 0)
                    Paint.Update(Camera.main, false, false);
                else if (viewportDrag && over && !up)
                    Paint.SuspendPointer();
                else if (viewportDrag && over && up)
                    ReleaseInput();
                else
                    Paint.Update(Camera.main, over || switchTool || cancel || held && !viewportDrag && !ctrl, typing);
            }
            if (up) viewportDrag = false;
            Overlay.SyncAuthor();
            view.ShowAuthor(Paint.Handle != null && Full);
            authorToolbar.Refresh();
            if (listsDirty)
            {
                RebuildLists();
                listsDirty = false;
            }

            if (dirty)
            {
                BuildForm();
                dirty = false;
            }

            if (Time.unscaledTime >= nextStatus)
            {
                nextStatus = Time.unscaledTime + .25f;
                if (form != null)
                    form.Refresh();
                UpdateStatus();
            }
        }

        void UpdateStatus()
        {
            string currentStatuses = string.Join("\n", engine.State.Bindings.Where(b => b.TargetId == targetId).Select(b => b.Id + ":" + engine.BindingStatus(b)).ToArray());
            if (bindingStatusSignature != currentStatuses)
            {
                bindingStatusSignature = currentStatuses;
                listsDirty = true;
            }
            var selected = engine.Catalog.Resolve(meshKey);
            if (Catalog.RefreshMetadata(selected))
            {
                listsDirty = true;
                view.ContextHint.text = selected.Label + "\n" + selected.Vertices.ToString("N0") + " 顶点 / " + selected.Faces.ToString("N0") + " 面 · " + selected.Category;
            }

            if (view.ModalOpen && Catalog.RefreshMetadata(engine.Catalog.Resolve(sourceKey)))
                listsDirty = true;
            if (Paint.Handle != null)
            {
                string gesture = Paint.Gesture == 0 ? "点选" : Paint.Gesture == 1 ? "框选" : Paint.Gesture == 2 ? "刷选" : "绘制";
                string input = Paint.Phase == AuthorPhase.Camera ? " · 相机接管" : Paint.Phase == AuthorPhase.UiBlocked ? " · 界面接管" : "";
                view.ContextHint.text = adjustment != 0 ? (adjustment == 1 ? "半径 " + BrushSize.ToString("G4") : "强度 " + Paint.Strength.ToString("F3")) + " · 左键确认 / Esc 取消" : (Paint.MeshCount > 1 ? "同时编辑 " + Paint.MeshCount + " 个网格" : Paint.Handle.Renderer.name) + " · " + (Paint.Field == null ? "区域选择" : Paint.FieldName) + input + "\n" + gesture + " · " + (Paint.Gesture == 3 ? (Paint.HasHit ? "命中 " + Paint.HitWeight.ToString("F3") : "权重") : Paint.Faces ? "面" : "顶点") + " · " + (Paint.BackFaces ? "透选" : "仅可见") + (Paint.SelectionOnly ? " · 仅选区" : " · 全网格") + (Paint.ConnectedOnly ? " · 连通域" : "") + (Paint.Mirror ? " · 镜像" : "");
            }

            WorkspaceView.Caption(view.Global, plugin.Global.Value ? "插件效果 ON" : "插件效果 OFF");
            WorkspaceView.Caption(view.Preview, Overlay.Enabled ? "自动预览 ON" : "自动预览 OFF");
            var target = Target;
            var binding = Binding;
            view.OwnerEffect.interactable = target != null;
            view.BindingEffect.interactable = binding != null;
            WorkspaceView.Caption(view.OwnerEffect, target != null && !engine.OwnerEnabled(target.Mesh.Owner) ? "对象 OFF" : "对象 ON");
            WorkspaceView.Caption(view.BindingEffect, binding != null && !binding.Enabled ? "来源 OFF" : "来源 ON");
            view.Status.text = plugin.Store.LoadStatus ?? engine.RebuildStatus ?? Paint.Issue ?? Overlay.ResourceIssue ?? (parameterEdits.Pending ? "参数待应用：松开滑条或结束输入后刷新形变" : null) ?? (Paint.PendingStroke ? "笔划待应用：松开鼠标后刷新形变" : null) ?? engine.LastError ?? status ?? History.Notice ?? editor.Status ?? (binding != null ? engine.BindingStatus(binding) : "就绪 · 选择网格自动高亮，F8 显示 / 隐藏");
            view.Metrics.text = engine.LastMilliseconds.ToString("F2") + " ms  ·  " + view.LiveRows + " UI 行";
            view.ScanStatus.text = engine.Catalog.Busy ? "刷新中 · " + engine.Catalog.Visited + " 个节点" : "目录已缓存 · " + engine.Catalog.Entries.Count + " 网格";
        }

        void RebuildLists()
        {
            var selectedTarget = engine.State.Targets.Find(t => !t.SourceOnly && t.Mesh.Key == meshKey);
            targetId = selectedTarget != null ? selectedTarget.Id : null;
            if (!engine.State.Bindings.Any(b => b.Id == bindingId && b.TargetId == targetId))
                bindingId = engine.State.Bindings.Where(b => b.TargetId == targetId && (b.Scope != "coordinate" || b.Coordinate == engine.Catalog.Coordinate(b.Owner))).Select(b => b.Id).FirstOrDefault();
            var catalog = engine.Catalog;
            var browse = catalog.Entries.Where(catalog.CanBrowse).ToArray();
            var owners = new Dictionary<string, string>();
            var counts = new Dictionary<string, int>();
            foreach (var e in browse)
            {
                string owner = e.Locator.Owner;
                if (!owners.ContainsKey(owner))
                    owners[owner] = catalog.OwnerLabel(e);
                counts[owner] = counts.ContainsKey(owner) ? counts[owner] + 1 : 1;
            }

            foreach (var t in engine.State.Targets)
                if (!owners.ContainsKey(t.Mesh.Owner))
                {
                    owners[t.Mesh.Owner] = t.Mesh.Owner + "（未解析）";
                    counts[t.Mesh.Owner] = 0;
                }

            var tree = new List<ListItem>
            {
                new ListItem
                {
                    Id = "all",
                    Title = "当前工作区",
                    Detail = browse.Length + " 个可见网格",
                    Selected = objectKey == "all",
                    Click = () =>
                    {
                        objectKey = "all";
                        listsDirty = true;
                    }
                }
            };
            string[] groups =
            {
                "char:",
                "oci:",
                "world:"
            }, groupNames =
            {
                "角色",
                "Studio 物件",
                "其他场景对象"
            };
            for (int i = 0; i < groups.Length; i++)
            {
                string group = groups[i];
                bool closed = collapsedGroups.Contains(group);
                tree.Add(new ListItem { Title = (closed ? "+ " : "− ") + groupNames[i], Click = () =>
                {
                    if (!collapsedGroups.Remove(group))
                        collapsedGroups.Add(group);
                    listsDirty = true;
                } });
                if (closed)
                    continue;
                foreach (var pair in owners.Where(p => p.Key.StartsWith(group)).OrderBy(p => p.Value))
                {
                    string key = pair.Key;
                    tree.Add(new ListItem { Id = key, Title = pair.Value, Detail = counts[key] + " 网格", Indent = 1, Selected = objectKey == key, Click = () =>
                    {
                        objectKey = key;
                        listsDirty = true;
                    } });
                }
            }

            view.Objects.Set(tree);
            string[] categories =
            {
                "全部",
                "身体／角色",
                "服装",
                "饰品",
                "场景",
                "头发"
            };
            var meshes = new List<ListItem>();
            var known = new HashSet<string>();
            Func<MeshEntry, bool> matches = e => (objectKey == "all" || objectKey == e.Locator.Owner) && (categoryFilter == 0 || categories[categoryFilter] == e.Category) && Matches(e, search);
            foreach (var t in engine.State.Targets.Where(t => !t.SourceOnly))
            {
                var entry = catalog.Resolve(t.Mesh);
                string key = t.Mesh.Key;
                known.Add(key);
                if (entry != null)
                    known.Add(entry.Locator.Key);
                if (entry != null ? !matches(entry) : (objectKey != "all" && objectKey != t.Mesh.Owner) || !Contains(t.Name, search))
                    continue;
                meshes.Add(new ListItem { Id = key, Title = "● " + (entry != null ? (objectKey == "all" ? entry.Label : entry.Renderer.name) : t.Name), Detail = entry != null ? EntryDetail(entry) : "等待网格 · 数据已保留", Selected = meshKey == key, Click = () => SelectMesh(key) });
            }

            if (Full && !boundOnly)
                foreach (var entry in browse)
                {
                    if (entry.Renderer == null || known.Contains(entry.Key) || !matches(entry))
                        continue;
                    string key = entry.Key;
                    meshes.Add(new ListItem { Id = key, Title = objectKey == "all" ? entry.Label : entry.Renderer.name, Detail = EntryDetail(entry), Selected = meshKey == key, Click = () => SelectMesh(key) });
                }

            view.Meshes.Set(meshes);
            view.MeshCount.text = "目标 · " + meshes.Count;
            var sources = new List<ListItem>();
            foreach (var b in engine.State.Bindings.Where(b => b.TargetId == targetId && (b.Scope != "coordinate" || b.Coordinate == catalog.Coordinate(b.Owner))))
            {
                string id = b.Id;
                sources.Add(new ListItem { Id = id, Title = (b.Enabled ? "● " : "○ ") + b.Name, Detail = engine.BindingStatus(b), Selected = bindingId == id, Click = () => SelectBinding(id) });
            }

            view.Bindings.Set(sources);
            view.BindingCount.text = "来源组 / 绑定  " + sources.Count;
            view.AddSource.interactable = catalog.Resolve(meshKey) != null;
            if (view.ModalOpen)
            {
                var available = browse.Where(e => e.Key != meshKey && Matches(e, sourceSearch)).ToArray();
                sourceKeys.RemoveWhere(key => !browse.Any(e => e.Key == key && e.Key != meshKey));
                var choices = WorkspaceView.SourceRows(catalog, available, sourceKeys, sourceSearch, expandedSources, ToggleSourceGroup, key =>
                {
                    if (replaceSourcePart >= 0 && !sourceKeys.Contains(key))
                        sourceKeys.Clear();
                    if (!sourceKeys.Remove(key))
                        sourceKeys.Add(key);
                    sourceKey = sourceKeys.Contains(key) ? key : sourceKeys.FirstOrDefault();
                    listsDirty = true;
                    preview.Clear();
                });
                if (!sourceKeys.Contains(sourceKey))
                {
                    sourceKey = sourceKeys.FirstOrDefault();
                    preview.Clear();
                }

                view.SourceList.Set(choices);
                view.SetSourceReplacement(replaceSourcePart >= 0, appendGroup, Binding != null);
                var selected = catalog.Resolve(sourceKey);
                var destination = catalog.Resolve(meshKey);
                string scope = "";
                if (selected != null && destination != null)
                {
                    var scopes = sourceKeys.Select(key => catalog.Resolve(key)).Where(e => e != null).Select(e => Engine.BindingScope(destination, e)).ToArray();
                    scope = scopes.Contains("scene") ? "Studio 场景" : scopes.Contains("coordinate") ? "人物卡和坐标卡" : "人物卡";
                }
                view.SourceHint.text = "目标：" + (destination != null ? destination.Label : "尚未选择") + "\n" + (replaceSourcePart >= 0 ? "重新绑定成员 " + (replaceSourcePart + 1) + " · 请选择一个网格 · 原绘制数据保留" : selected != null ? "已勾选 " + sourceKeys.Count + " 个来源 · " + scope : allSources ? "工作区全部对象 · 仅可见网格" : "工作区选中对象及子节点 · 仅可见网格");
            }
        }

        void ToggleSourceGroup(string group)
        {
            if (!expandedSources.Remove(group))
                expandedSources.Add(group);
            listsDirty = true;
        }

        static bool Contains(string value, string query)
        {
            return string.IsNullOrEmpty(query) || (value ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool Matches(MeshEntry entry, string query)
        {
            return Contains(entry.Search, query);
        }

        static string EntryDetail(MeshEntry entry)
        {
            return entry.Category + " · " + entry.Vertices.ToString("N0") + " 顶点 · " + (entry.Unavailable ?? (entry.Renderer != null && entry.Renderer.enabled && entry.Renderer.gameObject.activeInHierarchy ? "可见" : "隐藏"));
        }

        void SynchronizePreviewDemand()
        {
            previewDemand.Synchronize(engine, Visible && view != null, view != null && view.Collapsed, Paint.Handle != null, Overlay.Enabled, view != null && view.ModalOpen, tab == 2, Binding != null ? Binding.Id : null);
        }

        public void CaptureSelected()
        {
            SynchronizePreviewDemand();
            if (!Visible || view == null || view.Collapsed)
                return;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            plugin.Try(() =>
            {
                Overlay.Handle = null;
                preview.ClearSelection();
                previewDemand.Clear();
                if (!Overlay.Enabled && Paint.Handle == null)
                    return;
                if (Paint.Handle != null)
                {
                    Paint.SynchronizeField();
                    Overlay.CaptureGroup();
                    if (Paint.Handle.LastCapturedFrame != Time.frameCount)
                        Paint.Handle.Capture();
                    Overlay.Handle = Paint.Handle;
                    if (Paint.Field != null && Paint.Gesture == 3)
                        Overlay.Values = Paint.Values;
                    else
                    {
                        if (selectionValues == null || selectionValues.Length != Paint.Handle.Rest.Positions.Length)
                            selectionValues = new float[Paint.Handle.Rest.Positions.Length];
                        if (selectionValueHandle != Paint.Handle || selectionValueRevision != selections.Revision)
                        {
                            Array.Clear(selectionValues, 0, selectionValues.Length);
                            foreach (int i in Paint.Selection)
                                selectionValues[i] = 1;
                            selectionValueHandle = Paint.Handle;
                            selectionValueRevision = selections.Revision;
                            Overlay.ValuesVersion++;
                        }

                        Overlay.Values = selectionValues;
                    }

                    return;
                }

                if (view.ModalOpen || Target == null)
                {
                    var entry = engine.Catalog.Resolve(view.ModalOpen ? sourceKey : meshKey);
                    preview.Select(entry != null ? entry.Renderer : null);
                    return;
                }

                if (!engine.Ready(Target))
                {
                    var entry = engine.Catalog.Resolve(meshKey);
                    preview.Select(entry != null ? entry.Renderer : null);
                    return;
                }

                if (tab == 2)
                {
                    var h = engine.Target(Target);
                    previewDemand.Use(h, false);
                    if (selectionValues == null || selectionValues.Length != h.Input.Positions.Length)
                        selectionValues = new float[h.Input.Positions.Length];
                    if (selectionValueHandle != h || selectionValueRevision != selections.Revision)
                    {
                        Array.Clear(selectionValues, 0, selectionValues.Length);
                        foreach (int f in selectedFaces)
                            if (f >= 0 && f < h.Input.Triangles.Length / 3)
                                for (int j = 0; j < 3; j++)
                                    selectionValues[h.Input.Triangles[f * 3 + j]] = 1;
                        selectionValueHandle = h;
                        selectionValueRevision = selections.Revision;
                        Overlay.ValuesVersion++;
                    }
                    Overlay.Handle = h;
                    Overlay.Values = selectionValues;
                    return;
                }

                BindingState state;
                if (Binding != null)
                    engine.InspectResult(Binding.Id);
                if (Binding != null && engine.Bindings.TryGetValue(Binding.Id, out state) && state.Result != null)
                {
                    Overlay.Handle = engine.Target(Target);
                    previewDemand.Use(Overlay.Handle, false);
                    Overlay.Values = state.Result.Preview;
                    if (engine.BodySolves > 0)
                        Overlay.ValuesVersion++;
                }
                else
                {
                    var entry = engine.Catalog.Resolve(meshKey);
                    preview.Select(entry != null ? entry.Renderer : null);
                }
            });
            PreviewMilliseconds = timer.Elapsed.TotalMilliseconds;
            previewTiming.Add(PreviewMilliseconds);
        }

        public void Render(Camera camera)
        {
            if (!Visible || view == null || view.Collapsed)
                return;
            Overlay.Render(camera);
            if (Overlay.Enabled)
                preview.Render(camera);
        }

        public void Dispose()
        {
            ExitPaint();
            editor.CancelSubdivision();
            Overlay.Dispose();
            preview.Dispose();
            if (view != null)
                view.Dispose();
        }
    }
}
