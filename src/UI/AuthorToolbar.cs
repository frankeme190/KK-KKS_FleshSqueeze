using System;
using FleshSqueeze.Editing;
using UnityEngine;
using UnityEngine.UI;

namespace FleshSqueeze.UI
{
    public sealed class AuthorToolbar
    {
        readonly Button[] tools = new Button[4], modes = new Button[4], operations = new Button[3];
        int layout = -1;
        readonly PaintSession paint;
        readonly GameObject rawLegend, regionLegend;
        readonly Func<bool> effectivePressure;
        public AuthorToolbar(UiKit kit, RectTransform parent, PaintSession session, Action<Action> command, Texture weightRamp = null, Func<bool> effectiveMask = null)
        {
            paint = session;
            effectivePressure = effectiveMask;
            string[] names =
            {
                "点选",
                "框选",
                "刷选",
                "绘制"
            };
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                tools[i] = kit.Button(parent, names[i], () => command(() =>
                {
                    paint.ReleasePointer();
                    paint.Gesture = index;
                }));
                Place(tools[i], i, 4, 3);
            }

            string[] labels =
            {
                "顶点",
                "面",
                "透选",
                "镜像"
            };
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                modes[i] = kit.Button(parent, labels[i], () => command(() =>
                {
                    paint.ReleasePointer();
                    if (index < 2)
                        paint.SetFaces(index == 1);
                    else if (index == 2)
                        paint.BackFaces = !paint.BackFaces;
                    else
                        paint.Mirror = !paint.Mirror;
                }));
                Place(modes[i], i, 4, 37);
            }

            string[] ops =
            {
                "替换",
                "+ 加选",
                "− 减选"
            };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                operations[i] = kit.Button(parent, ops[i], () => command(() =>
                {
                    paint.ReleasePointer();
                    paint.SelectionOperation = index;
                }));
                Place(operations[i], i, 3, 71);
            }

            if (weightRamp != null)
            {
                var legend = UiKit.Node(parent, "weight legend");
                rawLegend = legend.gameObject;
                UiKit.Row(legend, 106, 33, 3, 3);
                WeightPalette.Legend(kit, legend, weightRamp);
                var region = kit.Label(parent, "投影区域   蓝＝排除 (0)   红＝完整参与 (>0)", 12);
                UiKit.Row(region.rectTransform, 106, 33, 6, 3);
                regionLegend = region.gameObject;
                regionLegend.SetActive(false);
            }
        }

        static void Place(Button button, int index, int count, float top)
        {
            var r = (RectTransform)button.transform;
            r.anchorMin = new Vector2((float)index / count, 1);
            r.anchorMax = new Vector2((float)(index + 1) / count, 1);
            r.pivot = new Vector2(0, 1);
            r.offsetMin = new Vector2(3, -top - 29);
            r.offsetMax = new Vector2(-3, -top);
        }

        static void Active(Button b, bool active)
        {
            if (!b.gameObject.activeSelf) return;
            b.image.color = active ? UiKit.Accent : UiKit.Panel;
            b.GetComponentInChildren<Text>().color = active ? UiKit.Background : UiKit.Ink;
        }

        public void Refresh()
        {
            if (paint.Handle == null)
                return;
            if (rawLegend != null)
            {
                bool effective = paint.Gesture == 3 && paint.ProjectionPressure && effectivePressure != null && effectivePressure();
                rawLegend.SetActive(!effective);
                regionLegend.SetActive(effective);
            }
            bool drawing = paint.Gesture == 3;
            for (int i = 0; i < tools.Length; i++)
            {
                int next = drawing ? 2 : paint.Field != null ? 1 : 0;
                if (layout != next)
                {
                    tools[i].gameObject.SetActive(drawing ? i >= 2 : i != 3 || paint.Field != null);
                    if (i == 2) WorkspaceView.Caption(tools[i], drawing ? "编辑选区" : "刷选");
                    if (i >= 2) Place(tools[i], drawing ? i - 2 : i, drawing ? 2 : 4, 3);
                    modes[i].gameObject.SetActive(!drawing || i >= 2);
                    if (i >= 2) Place(modes[i], drawing ? i - 2 : i, drawing ? 2 : 4, 37);
                    if (i < operations.Length) operations[i].gameObject.SetActive(!drawing);
                    if (i == tools.Length - 1) layout = next;
                }
                Active(tools[i], paint.Gesture == i);
                tools[i].interactable = i != 3 || paint.Field != null;
            }

            Active(modes[0], !paint.Faces);
            Active(modes[1], paint.Faces);
            Active(modes[2], paint.BackFaces);
            Active(modes[3], paint.Mirror);
            for (int i = 0; i < operations.Length; i++)
                Active(operations[i], paint.SelectionOperation == i);
        }
    }
}
