using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Runtime;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FleshSqueeze.UI
{
    public sealed class WorkspaceView : IDisposable
    {
        public readonly UiKit Kit = new UiKit();
        public readonly GameObject Root;
        public readonly Canvas Canvas;
        public readonly RectTransform Window, Body, DetailContent, AuthorContent;
        public readonly VirtualList Objects, Meshes, Bindings, SourceList;
        public readonly InputField Search, SourceSearch;
        public readonly Text Context, ContextHint, Status, Metrics, ScanStatus, MeshCount, BindingCount, SourceHint;
        public readonly Button AddSource, Global, Preview, Undo, Redo, BoundOnly, OwnerEffect, BindingEffect, AllSources;
        public Action Close, Fold, Refresh, Add, CancelSource, BindSource, VariantSource, SuggestSource, ClearSources, GeometryChanged;
        public Action<string> SearchChanged, SourceSearchChanged;
        public Action<int> TabChanged, FilterChanged;
        readonly RectTransform header, toolbar, objectsPanel, meshPanel, detailPanel, tabs, footer, sourcePanel;
        readonly RectTransform meshListRect, bindingListRect;
        readonly ScrollRect detailScroll;
        readonly GameObject modal;
        readonly Button[] tabButtons, filters;
        readonly RectTransform sourceDialog;
        readonly Button sourceBind, sourceVariant;
        GameObject ownEvents;
        readonly Dictionary<string, float> formPositions = new Dictionary<string, float>();
        int formPage = -1;
        string formKey;
        public bool Collapsed { get; private set; }

        public bool ModalOpen
        {
            get
            {
                return modal.activeSelf;
            }
        }

        public bool CapturedPointer { get; private set; }

        float scale = 1, previousWidth, previousHeight, previousScale;
        Rect previousGeometry;
        public Rect Geometry = new Rect(30, 60, 1120, 740);
        public int LiveRows
        {
            get
            {
                return Objects.RowCount + Meshes.RowCount + Bindings.RowCount + (ModalOpen ? SourceList.RowCount : 0);
            }
        }

        public WorkspaceView()
        {
            Root = new GameObject("FleshSqueeze XUAIGNORE", typeof(RectTransform));
            if (Application.isPlaying)
                UnityEngine.Object.DontDestroyOnLoad(Root);
            Canvas = Root.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.pixelPerfect = true;
            Canvas.sortingOrder = 29000;
            Root.AddComponent<GraphicRaycaster>();
            var shadow = Kit.Box(Root.transform, "window shadow", new Color(0, 0, 0, .4f));
            Window = Kit.Box(shadow.transform, "workspace", UiKit.Background).rectTransform;
            UiKit.Fill(Window, -3, -3, 6, 6); // Shadow stays outside the workspace.
            header = Kit.Box(Window, "header", UiKit.Panel).rectTransform;
            var mark = Kit.Box(header, "mark", UiKit.Accent);
            UiKit.Place(mark.rectTransform, 14, 11, 34, 34);
            var monogram = Kit.Label(mark.transform, "FS", 17, UiKit.Background);
            monogram.fontStyle = FontStyle.Bold;
            monogram.alignment = TextAnchor.MiddleCenter;
            UiKit.Fill(monogram.rectTransform);
            var title = Kit.Label(header, "FleshSqueeze", 21);
            title.fontStyle = FontStyle.Bold;
            UiKit.Place(title.rectTransform, 60, 8, 210, 27);
            var sub = Kit.Label(header, "网格形变工作台  /  " + Core.DataIdentity.Platform + " · PREVIEW " + Core.DataIdentity.Preview + "  ·  页面空白处可左键拖动", 11, UiKit.Muted);
            UiKit.Place(sub.rectTransform, 61, 33, 600, 17);
            var drag = header.gameObject.AddComponent<UiDrag>();
            drag.Move = delta =>
            {
                Geometry.x += delta.x / scale;
                Geometry.y -= delta.y / scale;
                Layout();
            };
            drag.Finished = () =>
            {
                if (GeometryChanged != null)
                    GeometryChanged();
            };
            var close = Kit.Button(header, "×", () =>
            {
                if (Close != null)
                    Close();
            });
            Right((RectTransform)close.transform, 10, 12, 34, 30);
            var fold = Kit.Button(header, "−", () =>
            {
                SetCollapsed(!Collapsed);
                if (Fold != null)
                    Fold();
            });
            Right((RectTransform)fold.transform, 50, 12, 34, 30);
            toolbar = UiKit.Node(Window, "toolbar");
            Global = Kit.Button(toolbar, "插件效果 ON", null, true);
            UiKit.Place((RectTransform)Global.transform, 0, 0, 136, 32);
            Preview = Kit.Button(toolbar, "自动预览 ON", null);
            UiKit.Place((RectTransform)Preview.transform, 146, 0, 142, 32);
            Undo = Kit.Button(toolbar, "撤销", null);
            UiKit.Place((RectTransform)Undo.transform, 300, 0, 64, 32);
            Redo = Kit.Button(toolbar, "重做", null);
            UiKit.Place((RectTransform)Redo.transform, 370, 0, 64, 32);
            var refresh = Kit.Button(toolbar, "刷新目录", () =>
            {
                if (Refresh != null)
                    Refresh();
            });
            Right((RectTransform)refresh.transform, 0, 0, 98, 32);
            ScanStatus = Kit.Label(toolbar, "目录准备中", 12, UiKit.Muted);
            UiKit.Fill(ScanStatus.rectTransform, 450, 0, 114, 0);
            ScanStatus.alignment = TextAnchor.MiddleRight;
            Body = UiKit.Node(Window, "body");
            objectsPanel = Kit.Box(Body, "objects", UiKit.Panel).rectTransform;
            var objectTitle = Kit.Label(objectsPanel, "对象", 16);
            objectTitle.fontStyle = FontStyle.Bold;
            UiKit.Place(objectTitle.rectTransform, 14, 10, 130, 28);
            var objectHint = Kit.Label(objectsPanel, "角色与场景物件", 11, UiKit.Muted);
            UiKit.Place(objectHint.rectTransform, 14, 37, 150, 21);
            Objects = new VirtualList(Kit, objectsPanel, 42);
            UiKit.Fill((RectTransform)Objects.Scroll.transform, 6, 66, 6, 8);
            meshPanel = Kit.Box(Body, "meshes", UiKit.Panel).rectTransform;
            MeshCount = Kit.Label(meshPanel, "目标网格", 15);
            MeshCount.fontStyle = FontStyle.Bold;
            UiKit.Row(MeshCount.rectTransform, 9, 30, 12, 78);
            BoundOnly = Kit.Button(meshPanel, "已绑定", null);
            Right((RectTransform)BoundOnly.transform, 10, 11, 64, 26);
            Search = Kit.Input(meshPanel, "", "搜索网格名称 / 路径", value =>
            {
                if (SearchChanged != null)
                    SearchChanged(value);
            });
            UiKit.Row((RectTransform)Search.transform, 46, 32, 10, 10);
            string[] categories =
            {
                "全部",
                "身体",
                "服装",
                "饰品",
                "场景",
                "头发"
            };
            filters = new Button[categories.Length];
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                filters[i] = Kit.Button(meshPanel, categories[i], () =>
                {
                    if (FilterChanged != null)
                        FilterChanged(index);
                });
                var r = (RectTransform)filters[i].transform;
                r.anchorMin = new Vector2((i % 3) / 3f, 1);
                r.anchorMax = new Vector2((i % 3 + 1) / 3f, 1);
                r.offsetMin = new Vector2(10, -112 - (i / 3) * 32);
                r.offsetMax = new Vector2(-5, -84 - (i / 3) * 32);
            }

            Meshes = new VirtualList(Kit, meshPanel);
            meshListRect = (RectTransform)Meshes.Scroll.transform;
            BindingCount = Kit.Label(meshPanel, "当前目标的来源", 13, UiKit.Muted);
            Bindings = new VirtualList(Kit, meshPanel, 46);
            bindingListRect = (RectTransform)Bindings.Scroll.transform;
            AddSource = Kit.Button(meshPanel, "+ 添加来源", () =>
            {
                if (Add != null)
                    Add();
            }, true);
            detailPanel = Kit.Box(Body, "details", UiKit.Panel).rectTransform;
            Context = Kit.Label(detailPanel, "选择一个目标网格", 19);
            Context.fontStyle = FontStyle.Bold;
            UiKit.Row(Context.rectTransform, 12, 29, 18, 212);
            OwnerEffect = Kit.Button(detailPanel, "角色 ON", null);
            Right((RectTransform)OwnerEffect.transform, 112, 12, 92, 28);
            BindingEffect = Kit.Button(detailPanel, "来源 ON", null);
            Right((RectTransform)BindingEffect.transform, 14, 12, 92, 28);
            ContextHint = Kit.Label(detailPanel, "按角色或物件浏览，选择后自动高亮", 12, UiKit.Muted);
            UiKit.Row(ContextHint.rectTransform, 45, 30, 18, 18);
            tabs = UiKit.Node(detailPanel, "tabs");
            UiKit.Row(tabs, 84, 34, 12, 12);
            string[] names =
            {
                "参数",
                "绘制",
                "细分",
                "烘焙",
                "保存",
                "诊断"
            };
            tabButtons = new Button[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                tabButtons[i] = Kit.Button(tabs, names[i], () =>
                {
                    if (TabChanged != null)
                        TabChanged(index);
                });
            }

            detailScroll = Kit.Scroll(detailPanel, "inspector", out DetailContent, true);
            UiKit.Fill((RectTransform)detailScroll.transform, 2, 132, 2, 8);
            AuthorContent = Kit.Box(detailPanel, "author tools", UiKit.Panel).rectTransform;
            UiKit.Row(AuthorContent, 132, 150, 8, 8);
            AuthorContent.gameObject.SetActive(false);
            footer = UiKit.Node(Window, "footer");
            Status = Kit.Label(footer, "就绪", 12, UiKit.Muted);
            UiKit.Fill(Status.rectTransform, 0, 0, 220, 0);
            Metrics = Kit.Label(footer, "", 11, UiKit.Muted);
            UiKit.Fill(Metrics.rectTransform);
            Metrics.alignment = TextAnchor.MiddleRight;
            var corner = Kit.Label(Window, "◢", 16, UiKit.Muted);
            corner.raycastTarget = true;
            corner.rectTransform.anchorMin = corner.rectTransform.anchorMax = Vector2.right;
            corner.rectTransform.pivot = Vector2.right;
            corner.rectTransform.anchoredPosition = Vector2.zero;
            corner.rectTransform.sizeDelta = new Vector2(18, 18);
            var resize = corner.gameObject.AddComponent<UiDrag>();
            resize.Move = delta =>
            {
                Geometry.width += delta.x / scale;
                Geometry.height -= delta.y / scale;
                Layout();
            };
            resize.Finished = drag.Finished;
            modal = Kit.Box(Window, "source modal blocker", new Color(.03f, .04f, .07f, .94f), false).gameObject;
            UiKit.Fill((RectTransform)modal.transform);
            sourceDialog = Kit.Box(modal.transform, "source picker", UiKit.Panel).rectTransform;
            var sourceTitle = Kit.Label(sourceDialog, "选择挤压来源", 21);
            sourceTitle.fontStyle = FontStyle.Bold;
            UiKit.Row(sourceTitle.rectTransform, 14, 32, 22, 22);
            SourceHint = Kit.Label(sourceDialog, "选择后自动高亮；确认后建立独立绑定", 12, UiKit.Muted);
            UiKit.Row(SourceHint.rectTransform, 50, 32, 22, 22);
            SourceSearch = Kit.Input(sourceDialog, "", "搜索选中对象的衣服、饰品和网格", value =>
            {
                if (SourceSearchChanged != null)
                    SourceSearchChanged(value);
            });
            UiKit.Row((RectTransform)SourceSearch.transform, 94, 36, 22, 190);
            AllSources = Kit.Button(sourceDialog, "全部对象：关闭", null);
            Right((RectTransform)AllSources.transform, 22, 94, 158, 36);
            SourceList = new VirtualList(Kit, sourceDialog, 52);
            UiKit.Fill((RectTransform)SourceList.Scroll.transform, 18, 142, 18, 110);
            sourcePanel = UiKit.Node(sourceDialog, "source actions");
            sourcePanel.anchorMin = Vector2.zero;
            sourcePanel.anchorMax = Vector2.right;
            sourcePanel.pivot = Vector2.zero;
            sourcePanel.offsetMin = new Vector2(22, 18);
            sourcePanel.offsetMax = new Vector2(-22, 98);
            var suggest = Kit.Button(sourcePanel, "建议附近来源", () =>
            {
                if (SuggestSource != null)
                    SuggestSource();
            });
            UiKit.Place((RectTransform)suggest.transform, 0, 0, 150, 32);
            var clear = Kit.Button(sourcePanel, "清空勾选", () => ClearSources?.Invoke());
            UiKit.Place((RectTransform)clear.transform, 158, 0, 100, 32);
            sourceVariant = Kit.Button(sourcePanel, "勾选网格加入当前来源组", () =>
            {
                if (VariantSource != null)
                    VariantSource();
            });
            Right((RectTransform)sourceVariant.transform, 0, 0, 218, 32);
            var cancel = Kit.Button(sourcePanel, "取消", () =>
            {
                if (CancelSource != null)
                    CancelSource();
            });
            UiKit.Place((RectTransform)cancel.transform, 0, 44, 100, 36);
            sourceBind = Kit.Button(sourcePanel, "建立来源组并绑定目标", () =>
            {
                if (BindSource != null)
                    BindSource();
            }, true);
            Right((RectTransform)sourceBind.transform, 0, 44, 218, 36);
            modal.SetActive(false);
            Layout();
            SetTabs(0, true);
        }

        static void Right(RectTransform r, float right, float top, float width, float height)
        {
            r.anchorMin = r.anchorMax = Vector2.one;
            r.pivot = Vector2.one;
            r.anchoredPosition = new Vector2(-right, -top);
            r.sizeDelta = new Vector2(width, height);
        }

        public static void Caption(Button button, string text)
        {
            var label = button.GetComponentInChildren<Text>();
            if (label.text != text)
                label.text = text;
        }

        public void SetSourceReplacement(bool replacement, bool append = false, bool hasBinding = true)
        {
            Caption(sourceBind, replacement ? "确认重新绑定此成员" : append ? "确认追加到当前组" : "建立来源组并绑定目标");
            sourceVariant.gameObject.SetActive(!replacement && !append && hasBinding);
        }

        public void SetTabs(int selected, bool full)
        {
            int count = full ? 6 : 3, column = 0;
            for (int i = 0; i < tabButtons.Length; i++)
            {
                bool active = full || i == 0 || i == 4 || i == 5;
                tabButtons[i].gameObject.SetActive(active);
                if (!active)
                    continue;
                var r = (RectTransform)tabButtons[i].transform;
                r.anchorMin = new Vector2(column / (float)count, 0);
                r.anchorMax = new Vector2((column + 1) / (float)count, 1);
                r.offsetMin = Vector2.zero;
                r.offsetMax = new Vector2(-4, 0);
                tabButtons[i].GetComponent<Image>().color = i == selected ? UiKit.Accent : UiKit.Raised;
                tabButtons[i].GetComponentInChildren<Text>().color = i == selected ? UiKit.Background : UiKit.Ink;
                column++;
            }

            AddSource.gameObject.SetActive(full);
            Undo.gameObject.SetActive(full);
            Redo.gameObject.SetActive(full);
            BoundOnly.gameObject.SetActive(full);
        }

        public void SetFilter(int index)
        {
            for (int i = 0; i < filters.Length; i++)
                filters[i].GetComponent<Image>().color = i == index ? UiKit.Border : UiKit.Background;
        }

        public void ClearForm(bool reset, string key = null, int page = -1)
        {
            float position = DetailContent.anchoredPosition.y;
            if (key != null)
            {
                if (formKey != null)
                    formPositions[formKey] = position;
                if (key != formKey)
                {
                    float saved;
                    if (formPositions.TryGetValue(key, out saved))
                        position = saved;
                    else if (page < 0 || page != formPage)
                        position = 0;
                    formKey = key;
                }

                formPage = page;
                reset = false;
            }

            for (int i = DetailContent.childCount - 1; i >= 0; i--)
            {
                var child = DetailContent.GetChild(i).gameObject;
                child.SetActive(false);
                UiKit.Destroy(child);
            }

            detailScroll.StopMovement();
            DetailContent.anchoredPosition = new Vector2(DetailContent.anchoredPosition.x, reset ? 0 : position);
        }

        public static List<ListItem> SourceRows(Catalog catalog, MeshEntry[] available, ICollection<string> selected, string query, ICollection<string> expanded, Action<string> toggle, Action<string> select)
        {
            selected = selected ?? new HashSet<string>();
            var choices = new List<ListItem>();
            foreach (var owner in available.GroupBy(e => e.Locator.Owner).OrderBy(g => catalog.OwnerLabel(g.First())))
            {
                string ownerId = "owner:" + owner.Key;
                bool open = expanded.Contains(ownerId) || !string.IsNullOrEmpty(query);
                choices.Add(new ListItem { Id = ownerId, Title = (open ? "− " : "+ ") + catalog.OwnerLabel(owner.First()), Detail = owner.Count() + " 个可见网格", Click = () => toggle(ownerId) });
                if (!open)
                    continue;
                foreach (var category in owner.GroupBy(e => e.Category).OrderBy(g => g.Key))
                {
                    string group = ownerId + ":" + category.Key;
                    bool show = expanded.Contains(group) || !string.IsNullOrEmpty(query);
                    choices.Add(new ListItem { Id = group, Title = (show ? "− " : "+ ") + category.Key, Detail = category.Count() + " 网格", Indent = 1, Click = () => toggle(group) });
                    if (show)
                        foreach (var entry in category)
                        {
                            string key = entry.Key;
                            choices.Add(new ListItem { Id = key, Title = (selected.Contains(key) ? "☑ " : "☐ ") + entry.Renderer.name, Detail = entry.Category + " · " + entry.Vertices.ToString("N0") + " 顶点", Indent = 2, Selected = selected.Contains(key), Disabled = entry.Unavailable != null, Click = () => select(key) });
                        }
                }
            }

            return choices;
        }

        public bool ContainsMouse
        {
            get
            {
                return Root.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(Window, Input.mousePosition, Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : Canvas.worldCamera);
            }
        }

        public void ShowSources(bool show)
        {
            modal.SetActive(show);
            SourceList.Refresh();
        }

        public void SetCollapsed(bool value)
        {
            Collapsed = value;
            toolbar.gameObject.SetActive(!value);
            Body.gameObject.SetActive(!value);
            footer.gameObject.SetActive(!value);
            if (value)
                modal.SetActive(false);
            Layout();
        }

        public void Show(bool visible)
        {
            if (!visible)
            {
                CapturedPointer = false;
                var system = EventSystem.current;
                if (system != null && system.currentSelectedGameObject != null && system.currentSelectedGameObject.transform.IsChildOf(Root.transform))
                    system.SetSelectedGameObject(null);
            }

            Root.SetActive(visible);
            if (!visible && ownEvents != null)
                ownEvents.SetActive(false);
        }

        public void TrackPointer(bool pressed, bool held, bool overWindow)
        {
            if (!held)
                CapturedPointer = false;
            else if (pressed && overWindow)
                CapturedPointer = true;
        }

        public void Tick(float requestedScale)
        {
            TrackPointer(Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2), Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2), ContainsMouse);
            float width = Canvas.pixelRect.width, height = Canvas.pixelRect.height;
            if (width < 1 || height < 1)
            {
                width = Screen.width;
                height = Screen.height;
            }

            scale = Mathf.Min(Mathf.Clamp(requestedScale, .6f, 2), width / 900f, height / 540f);
            Canvas.scaleFactor = scale;
            if (previousWidth != width || previousHeight != height || previousScale != scale || previousGeometry != Geometry)
                Layout();
            if (EventSystem.current == null)
            {
                if (ownEvents == null)
                {
                    ownEvents = new GameObject("FleshSqueeze XUAIGNORE EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                    ownEvents.transform.SetParent(Root.transform, false);
                }

                ownEvents.SetActive(true);
            }
            else if (ownEvents != null && EventSystem.current.gameObject != ownEvents)
                ownEvents.SetActive(false);
            Objects.Refresh();
            Meshes.Refresh();
            Bindings.Refresh();
            if (ModalOpen)
                SourceList.Refresh();
        }

        void Layout()
        {
            previousWidth = Canvas.pixelRect.width;
            previousHeight = Canvas.pixelRect.height;
            previousScale = scale;
            if (previousWidth < 1 || previousHeight < 1)
            {
                previousWidth = Screen.width;
                previousHeight = Screen.height;
            }

            float sw = Math.Max(900, previousWidth / scale), sh = Math.Max(540, previousHeight / scale);
            Geometry.width = Mathf.Clamp(Geometry.width, 900, sw);
            Geometry.height = Mathf.Clamp(Geometry.height, 540, sh);
            Geometry.x = Mathf.Clamp(Geometry.x, 0, sw - Geometry.width);
            Geometry.y = Mathf.Clamp(Geometry.y, 0, sh - (Collapsed ? 58 : Geometry.height));
            UiKit.Place((RectTransform)Window.parent, Geometry.x, Geometry.y, Geometry.width, Collapsed ? 58 : Geometry.height);
            UiKit.Row(header, 0, 58);
            UiKit.Row(toolbar, 70, 32, 14, 14);
            UiKit.Fill(Body, 12, 114, 12, 45);
            footer.anchorMin = Vector2.zero;
            footer.anchorMax = Vector2.right;
            footer.offsetMin = new Vector2(16, 9);
            footer.offsetMax = new Vector2(-22, 36);
            float bodyWidth = Geometry.width - 33, bodyHeight = Geometry.height - 168, left = Math.Min(174, bodyWidth * .18f), middle = Math.Min(248, bodyWidth * .24f);
            UiKit.Place(objectsPanel, 0, 0, left, bodyHeight);
            UiKit.Place(meshPanel, left + 8, 0, middle, bodyHeight);
            UiKit.Place(detailPanel, left + middle + 16, 0, bodyWidth - left - middle - 16, bodyHeight);
            float listHeight = Math.Max(64, (bodyHeight - 250) * .63f);
            UiKit.Row(meshListRect, 154, listHeight, 5, 5);
            UiKit.Row(BindingCount.rectTransform, 160 + listHeight, 26, 12, 8);
            UiKit.Row(bindingListRect, 192 + listHeight, Math.Max(35, bodyHeight - listHeight - 246), 5, 5);
            UiKit.Row((RectTransform)AddSource.transform, bodyHeight - 44, 34, 10, 10);
            float width = Math.Min(650, Geometry.width - 70), height = Math.Min(590, Geometry.height - 60);
            sourceDialog.anchorMin = sourceDialog.anchorMax = new Vector2(.5f, .5f);
            sourceDialog.pivot = new Vector2(.5f, .5f);
            sourceDialog.anchoredPosition = Vector2.zero;
            sourceDialog.sizeDelta = new Vector2(width, height);
            previousGeometry = Geometry;
        }

        public void Dispose()
        {
            UiKit.Destroy(Root);
            Kit.Dispose();
        }

        public void ShowAuthor(bool show)
        {
            if (AuthorContent.gameObject.activeSelf == show)
                return;
            AuthorContent.gameObject.SetActive(show);
            UiKit.Fill((RectTransform)detailScroll.transform, 2, show ? 286 : 132, 2, 8);
        }
    }
}
