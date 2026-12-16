using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FleshSqueeze.UI
{
    public sealed class UiKit : IDisposable
    {
        public static readonly Color Background = Hex(0x141820), Panel = Hex(0x1d232e), Raised = Hex(0x293241), Muted = Hex(0x96a6bb), Ink = Hex(0xe9eff7), Accent = Hex(0xf39b95), Green = Hex(0x88d4bc), Border = Hex(0x354152);
        public readonly Font Font;
        readonly Texture2D texture;
        readonly Sprite round;
        public UiKit()
        {
            Font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Yu Gothic", "Arial" }, 16);
            texture = new Texture2D(32, 32, TextureFormat.RGBA32, false)
            {
                name = "FleshSqueeze UI corners",
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color[1024];
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float dx = Math.Max(0, Math.Abs(x - 15.5f) - 9.5f), dy = Math.Max(0, Math.Abs(y - 15.5f) - 9.5f);
                    pixels[y * 32 + x] = new Color(1, 1, 1, Mathf.Clamp01(6.5f - Mathf.Sqrt(dx * dx + dy * dy)));
                }

            texture.SetPixels(pixels);
            texture.Apply();
            round = Sprite.Create(texture, new Rect(0, 0, 32, 32), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect, new Vector4(8, 8, 8, 8));
        }

        public static Color Hex(uint rgb)
        {
            return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        }

        public static void Destroy(UnityEngine.Object value)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }

        public static RectTransform Node(Transform parent, string name)
        {
            var node = new GameObject("FS XUAIGNORE " + name, typeof(RectTransform));
            var rect = (RectTransform)node.transform;
            rect.SetParent(parent, false);
            rect.pivot = new Vector2(0, 1);
            return rect;
        }

        public static void Place(RectTransform r, float x, float y, float width, float height)
        {
            r.anchorMin = r.anchorMax = new Vector2(0, 1);
            r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(width, height);
        }

        public static void Fill(RectTransform r, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(left, bottom);
            r.offsetMax = new Vector2(-right, -top);
        }

        public static void Row(RectTransform r, float y, float height, float left = 0, float right = 0)
        {
            r.anchorMin = new Vector2(0, 1);
            r.anchorMax = Vector2.one;
            r.pivot = new Vector2(0, 1);
            r.offsetMin = new Vector2(left, -y - height);
            r.offsetMax = new Vector2(-right, -y);
        }

        public Image Box(Transform parent, string name, Color color, bool rounded = true)
        {
            var rect = Node(parent, name);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            if (rounded)
            {
                image.sprite = round;
                image.type = Image.Type.Sliced;
            }

            return image;
        }

        public Text Label(Transform parent, string value, int size = 14, Color? color = null)
        {
            var text = Node(parent, "text").gameObject.AddComponent<Text>();
            text.font = Font;
            text.fontSize = size;
            text.color = color ?? Ink;
            text.text = value;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        public Button Button(Transform parent, string title, Action clicked, bool primary = false)
        {
            var image = Box(parent, title, primary ? Accent : Raised);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation
            {
                mode = Navigation.Mode.None
            };
            var colors = button.colors;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
            colors.pressedColor = new Color(.8f, .8f, .8f);
            colors.disabledColor = new Color(.55f, .55f, .55f, .65f);
            button.colors = colors;
            var text = Label(image.transform, title, 14, primary ? Background : Ink);
            text.alignment = TextAnchor.MiddleCenter;
            Fill(text.rectTransform, 9, 2, 9, 2);
            if (clicked != null)
                button.onClick.AddListener(() => clicked());
            return button;
        }

        public InputField Input(Transform parent, string initial, string placeholder, Action<string> changed, bool onEnd = false)
        {
            var image = Box(parent, "input", Background);
            var input = image.gameObject.AddComponent<InputField>();
            input.targetGraphic = image;
            input.navigation = new Navigation
            {
                mode = Navigation.Mode.None
            };
            var label = Label(image.transform, initial);
            Fill(label.rectTransform, 10, 2, 10, 2);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            input.textComponent = label;
            var hint = Label(image.transform, placeholder, 13, Muted);
            Fill(hint.rectTransform, 10, 2, 10, 2);
            input.placeholder = hint;
            input.text = initial ?? "";
            input.selectionColor = new Color(.95f, .60f, .58f, .3f);
            input.caretColor = Accent;
            input.customCaretColor = true;
            if (changed != null)
            {
                if (onEnd)
                    input.onEndEdit.AddListener(v => changed(v));
                else
                    input.onValueChanged.AddListener(v => changed(v));
            }

            return input;
        }

        public ScrollRect Scroll(Transform parent, string name, out RectTransform content, bool blankDragOnly = false)
        {
            var outer = Node(parent, name);
            var scroll = blankDragOnly ? outer.gameObject.AddComponent<UiPageScroll>() : outer.gameObject.AddComponent<ScrollRect>();
            var viewport = Box(outer, "viewport", new Color(0, 0, 0, 0), false).rectTransform;
            Fill(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Node(viewport, "content");
            Row(content, 0, 0);
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28;
            scroll.inertia = true;
            scroll.decelerationRate = .1f;
            Fill(viewport, 0, 0, 10, 0);
            var barImage = Box(outer, "scrollbar", Background);
            var barRect = barImage.rectTransform;
            barRect.anchorMin = Vector2.right;
            barRect.anchorMax = Vector2.one;
            barRect.offsetMin = new Vector2(-7, 3);
            barRect.offsetMax = new Vector2(-2, -3);
            var bar = barImage.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.navigation = new Navigation
            {
                mode = Navigation.Mode.None
            };
            var handle = Box(barRect, "thumb", Border);
            Fill(handle.rectTransform);
            bar.handleRect = handle.rectTransform;
            bar.targetGraphic = handle;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return scroll;
        }

        public void Dispose()
        {
            Destroy(Font);
            Destroy(round);
            Destroy(texture);
        }
    }

    public sealed class UiPageScroll : ScrollRect
    {
        bool blankDrag;
        public bool DraggingBlank
        {
            get
            {
                return blankDrag;
            }
        }

        public override void OnBeginDrag(PointerEventData data)
        {
            blankDrag = false;
            if (data.button != PointerEventData.InputButton.Left || !IsActive())
                return;
            var hit = data.pointerPressRaycast.gameObject ?? data.pointerCurrentRaycast.gameObject;
            for (var node = hit != null ? hit.transform : null; node != null && node != transform; node = node.parent)
                if (node.GetComponent<Selectable>() != null)
                    return;
            blankDrag = true;
            base.OnBeginDrag(data);
        }

        public override void OnDrag(PointerEventData data)
        {
            if (blankDrag)
                base.OnDrag(data);
        }

        public override void OnEndDrag(PointerEventData data)
        {
            if (blankDrag)
                base.OnEndDrag(data);
            blankDrag = false;
        }

        protected override void OnDisable()
        {
            blankDrag = false;
            base.OnDisable();
        }
    }

    public sealed class UiDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public Action<Vector2> Move;
        public Action Finished;
        public void OnBeginDrag(PointerEventData data)
        {
        }

        public void OnDrag(PointerEventData data)
        {
            if (Move != null)
                Move(data.delta);
        }

        public void OnEndDrag(PointerEventData data)
        {
            if (Finished != null)
                Finished();
        }
    }

    public sealed class UiRelease : MonoBehaviour, IPointerUpHandler
    {
        public Action Released;
        public void OnPointerUp(PointerEventData data)
        {
            if (Released != null)
                Released();
        }
    }

    public sealed class ListItem
    {
        public string Id, Title, Detail;
        public int Indent;
        public bool Selected, Disabled;
        public Action Click;
    }

    public sealed class VirtualList
    {
        sealed class RowView
        {
            public Button Button;
            public Text Title, Detail;
            public ListItem Item;
        }

        readonly UiKit kit;
        readonly List<RowView> pool = new List<RowView>();
        readonly RectTransform content;
        readonly float height;
        IList<ListItem> items = new List<ListItem>();
        int first = -1;
        float viewportHeight = -1;
        bool dirty = true;
        public readonly ScrollRect Scroll;
        public int RowCount
        {
            get
            {
                return pool.Count;
            }
        }

        public int ItemCount
        {
            get
            {
                return items.Count;
            }
        }

        public int BindCount { get; private set; }

        public VirtualList(UiKit kit, Transform parent, float rowHeight = 52)
        {
            this.kit = kit;
            height = rowHeight;
            Scroll = kit.Scroll(parent, "virtual list", out content);
            Scroll.onValueChanged.AddListener(_ => Refresh());
        }

        public void Set(IList<ListItem> values, bool reset = false)
        {
            float position = content.anchoredPosition.y;
            items = values;
            UiKit.Row(content, 0, items.Count * height);
            if (reset)
                content.anchoredPosition = Vector2.zero;
            else
                content.anchoredPosition = new Vector2(0, Mathf.Clamp(position, 0, Math.Max(0, items.Count * height - Scroll.viewport.rect.height)));
            dirty = true;
            Refresh();
        }

        public void Refresh()
        {
            float view = Scroll.viewport.rect.height;
            int start = Mathf.Clamp((int)(content.anchoredPosition.y / height), 0, Math.Max(0, items.Count - 1));
            if (!dirty && start == first && Mathf.Abs(view - viewportHeight) < .1f)
                return;
            first = start;
            viewportHeight = view;
            dirty = false;
            int count = Math.Min(items.Count, Math.Max(0, Mathf.CeilToInt(view / height) + 2));
            while (pool.Count < count)
            {
                var row = new RowView();
                row.Button = kit.Button(content, "", () =>
                {
                    var item = row.Item;
                    if (item != null && item.Click != null)
                        item.Click();
                });
                UiKit.Destroy(row.Button.GetComponentInChildren<Text>().gameObject);
                row.Title = kit.Label(row.Button.transform, "", 14);
                row.Detail = kit.Label(row.Button.transform, "", 11, UiKit.Muted);
                pool.Add(row);
            }

            for (int i = 0; i < pool.Count; i++)
            {
                var row = pool[i];
                int index = start + i;
                bool active = i < count && index < items.Count;
                row.Button.gameObject.SetActive(active);
                if (!active)
                {
                    row.Item = null;
                    continue;
                }

                var item = items[index];
                row.Item = item;
                UiKit.Row((RectTransform)row.Button.transform, index * height, height - 4, 3, 3);
                row.Button.GetComponent<Image>().color = item.Selected ? UiKit.Hex(0x3d343e) : UiKit.Panel;
                row.Button.interactable = !item.Disabled;
                row.Title.text = item.Title;
                row.Title.color = item.Selected ? UiKit.Accent : UiKit.Ink;
                row.Detail.text = item.Detail ?? "";
                UiKit.Fill(row.Title.rectTransform, 12 + item.Indent * 14, 3, 8, string.IsNullOrEmpty(item.Detail) ? 3 : 20);
                UiKit.Row(row.Detail.rectTransform, height - 24, 18, 12 + item.Indent * 14, 8);
                BindCount++;
            }
        }
    }

    public sealed class UiForm
    {
        sealed class Block
        {
            public RectTransform Rect, Body;
            public Text Indicator;
            public float Height, BodyHeight;
            public bool Expanded;
        }

        readonly UiKit kit;
        readonly RectTransform root;
        readonly Action changed, commit;
        readonly List<Action> refresh = new List<Action>();
        readonly List<Block> blocks = new List<Block>();
        readonly Dictionary<string, bool> cards;
        readonly string cardPrefix;
        readonly Action cardsChanged;
        Block currentCard;
        bool finished;
        public UiForm(UiKit kit, RectTransform root, Action changed, Action commit, Dictionary<string, bool> cards = null, string cardPrefix = "", Action cardsChanged = null)
        {
            this.kit = kit;
            this.root = root;
            this.changed = changed;
            this.commit = commit;
            this.cards = cards ?? new Dictionary<string, bool>();
            this.cardPrefix = cardPrefix;
            this.cardsChanged = cardsChanged;
        }

        RectTransform Space(string name, float height)
        {
            var r = UiKit.Node(currentCard != null ? currentCard.Body : root, name);
            if (currentCard != null)
            {
                UiKit.Row(r, currentCard.BodyHeight, height);
                currentCard.BodyHeight += height + 8;
            }
            else
                blocks.Add(new Block { Rect = r, Height = height });
            return r;
        }

        public void Finish()
        {
            finished = true;
            Layout();
        }

        void Layout()
        {
            var position = root.anchoredPosition;
            float y = 8;
            foreach (var block in blocks)
            {
                float height = block.Body == null ? block.Height : 40 + (block.Expanded && block.BodyHeight > 0 ? block.BodyHeight + 6 : 0);
                UiKit.Row(block.Rect, y, height, 12, 12);
                if (block.Body != null)
                    UiKit.Row(block.Body, 44, block.BodyHeight, 12, 12);
                y += height + 8;
            }

            UiKit.Row(root, 0, y + 8);
            root.anchoredPosition = new Vector2(root.anchoredPosition.x, Mathf.Clamp(position.y, 0, Math.Max(0, y + 8 - ((RectTransform)root.parent).rect.height)));
        }

        public void Refresh()
        {
            foreach (var action in refresh)
                action();
        }

        public void Section(string title, string subtitle = null)
        {
            Card(title, title, true, subtitle);
        }

        public void Card(string key, string title, bool expanded = true, string subtitle = null)
        {
            bool saved;
            string id = cardPrefix + key;
            if (cards.TryGetValue(id, out saved))
                expanded = saved;
            var panel = kit.Box(root, "card " + key, UiKit.Border);
            var background = kit.Box(panel.transform, "card background", UiKit.Background);
            UiKit.Fill(background.rectTransform, 1, 1, 1, 1);
            var block = new Block
            {
                Rect = panel.rectTransform,
                Body = UiKit.Node(panel.transform, "card body"),
                Expanded = expanded
            };
            block.Body.gameObject.SetActive(expanded);
            var header = kit.Button(panel.transform, title, () =>
            {
                if (commit != null)
                    commit();
                var system = EventSystem.current;
                if (block.Expanded && system != null && system.currentSelectedGameObject != null && system.currentSelectedGameObject.transform.IsChildOf(block.Body))
                    system.SetSelectedGameObject(null);
                block.Expanded = !block.Expanded;
                cards[id] = block.Expanded;
                block.Body.gameObject.SetActive(block.Expanded);
                block.Indicator.text = block.Expanded ? "−" : "+";
                var scroll = root.GetComponentInParent<ScrollRect>();
                if (scroll != null)
                    scroll.StopMovement();
                if (finished)
                    Layout();
                Refresh();
                if (cardsChanged != null)
                    cardsChanged();
            });
            header.GetComponent<Image>().color = UiKit.Panel;
            UiKit.Row((RectTransform)header.transform, 1, 38, 1, 1);
            var text = header.GetComponentInChildren<Text>();
            text.alignment = TextAnchor.MiddleLeft;
            text.fontStyle = FontStyle.Bold;
            UiKit.Fill(text.rectTransform, 14, 0, 40, 0);
            block.Indicator = kit.Label(header.transform, expanded ? "−" : "+", 18, UiKit.Accent);
            block.Indicator.alignment = TextAnchor.MiddleRight;
            UiKit.Fill(block.Indicator.rectTransform, 0, 0, 14, 0);
            blocks.Add(block);
            currentCard = block;
            if (subtitle != null)
                Note(subtitle);
        }

        public void EndCard()
        {
            currentCard = null;
        }

        public Text Note(string value, float height = 48, Color? color = null)
        {
            var text = kit.Label(Space("note", height), value, 13, color ?? UiKit.Muted);
            UiKit.Fill(text.rectTransform);
            return text;
        }

        public void Dynamic(Func<string> value, float height = 48)
        {
            var label = Note("", height);
            Action update = () =>
            {
                if (!label.gameObject.activeInHierarchy)
                    return;
                string next = value();
                if (label.text != next)
                    label.text = next;
            };
            refresh.Add(update);
            update();
        }

        public void WeightLegend(Texture texture)
        {
            WeightPalette.Legend(kit, Space("weight legend", 33), texture);
        }

        public void Action(string label, Action action, bool primary = false, bool enabled = true)
        {
            var row = Space(label, 36);
            var button = kit.Button(row, label, action, primary);
            UiKit.Fill((RectTransform)button.transform);
            button.interactable = enabled;
        }

        public void Input(string label, string value, Action<string> write, bool onEnd = false)
        {
            var row = Space(label, 64);
            var caption = kit.Label(row, label, 12, UiKit.Muted);
            UiKit.Row(caption.rectTransform, 0, 22);
            var input = kit.Input(row, value, label, write, onEnd);
            UiKit.Row((RectTransform)input.transform, 26, 36);
        }

        public void Toggle(string label, Func<bool> read, Action<bool> write)
        {
            var row = Space(label, 34);
            var button = kit.Button(row, "", () =>
            {
                write(!read());
                if (changed != null)
                    changed();
            });
            UiKit.Fill((RectTransform)button.transform);
            var text = button.GetComponentInChildren<Text>();
            text.alignment = TextAnchor.MiddleLeft;
            UiKit.Fill(text.rectTransform, 12, 0, 60, 0);
            text.text = label;
            var state = kit.Label(button.transform, "", 12);
            state.alignment = TextAnchor.MiddleRight;
            UiKit.Fill(state.rectTransform, 0, 0, 14, 0);
            System.Action sync = () =>
            {
                if (!state.gameObject.activeInHierarchy)
                    return;
                state.text = read() ? "ON" : "OFF";
                state.color = read() ? UiKit.Green : UiKit.Muted;
            };
            refresh.Add(sync);
            sync();
        }

        public void Choice(string label, string[] choices, int selected, Action<int> write, int columns = 3)
        {
            if (!string.IsNullOrEmpty(label))
                Note(label, 22);
            int rows = (choices.Length + columns - 1) / columns;
            var row = Space("choices", rows * 36);
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                var button = kit.Button(row, choices[i], () =>
                {
                    write(index);
                    if (changed != null)
                        changed();
                }, i == selected);
                var r = (RectTransform)button.transform;
                r.anchorMin = new Vector2((i % columns) / (float)columns, 1);
                r.anchorMax = new Vector2((i % columns + 1) / (float)columns, 1);
                r.offsetMin = new Vector2(0, -(i / columns) * 36 - 32);
                r.offsetMax = new Vector2(-5, -(i / columns) * 36);
            }
        }

        public void Number(string label, Func<float> read, Action<float> write, float min, float max, float multiplier = 1, float defaultValue = float.NaN)
        {
            var row = Space(label, 60);
            var caption = kit.Label(row, label, 13);
            UiKit.Row(caption.rectTransform, 0, 23, 0, 124);
            float range = multiplier == 100 ? Math.Min(max, Math.Max(.01f, Mathf.Pow(10, Mathf.Ceil(Mathf.Log10(Math.Max(read(), float.IsNaN(defaultValue) ? 0 : defaultValue) * 10 + 1e-6f))))) : max;
            var input = kit.Input(row, (read() * multiplier).ToString("G6", CultureInfo.InvariantCulture), "", null);
            var inputRect = (RectTransform)input.transform;
            inputRect.anchorMin = inputRect.anchorMax = Vector2.one;
            inputRect.pivot = new Vector2(1, 1);
            inputRect.anchoredPosition = new Vector2(-32, 0);
            inputRect.sizeDelta = new Vector2(86, 30);
            var track = kit.Box(row, "slider", UiKit.Background);
            UiKit.Row(track.rectTransform, 42, 5, 5, 8);
            var slider = track.gameObject.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = range;
            slider.navigation = new Navigation
            {
                mode = Navigation.Mode.None
            };
            var fill = kit.Box(track.transform, "fill", UiKit.Accent);
            UiKit.Fill(fill.rectTransform);
            fill.raycastTarget = false;
            slider.fillRect = fill.rectTransform;
            var area = UiKit.Node(track.transform, "handle area");
            UiKit.Fill(area, 1, -6.5f, 1, -6.5f);
            var handle = kit.Box(area, "handle", UiKit.Ink);
            handle.rectTransform.sizeDelta = new Vector2(12, 0);
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.SetValueWithoutNotify(Mathf.Clamp(read(), min, range));
            slider.onValueChanged.AddListener(v =>
            {
                write(v);
                input.SetTextWithoutNotify((v * multiplier).ToString("G6", CultureInfo.InvariantCulture));
            });
            track.gameObject.AddComponent<UiRelease>().Released = commit;
            input.onEndEdit.AddListener(value =>
            {
                float parsed;
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) && !float.IsNaN(parsed) && !float.IsInfinity(parsed))
                {
                    float next = Mathf.Clamp(parsed / multiplier, min, max);
                    write(next);
                    slider.maxValue = Math.Max(range, next);
                    slider.SetValueWithoutNotify(next);
                }

                input.SetTextWithoutNotify((read() * multiplier).ToString("G6", CultureInfo.InvariantCulture));
                if (commit != null)
                    commit();
            });
            if (!float.IsNaN(defaultValue))
            {
                var reset = kit.Button(row, "↺", () =>
                {
                    write(defaultValue);
                    if (commit != null)
                        commit();
                    Refresh();
                });
                var rr = (RectTransform)reset.transform;
                rr.anchorMin = rr.anchorMax = Vector2.one;
                rr.pivot = Vector2.one;
                rr.anchoredPosition = Vector2.zero;
                rr.sizeDelta = new Vector2(27, 30);
            }

            refresh.Add(() =>
            {
                if (!input.gameObject.activeInHierarchy || input.isFocused || UnityEngine.Input.GetMouseButton(0))
                    return;
                float value = read();
                input.SetTextWithoutNotify((value * multiplier).ToString("G6", CultureInfo.InvariantCulture));
                slider.maxValue = Math.Max(range, value);
                slider.SetValueWithoutNotify(value);
            });
        }
    }
}
