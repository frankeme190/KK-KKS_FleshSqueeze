using FleshSqueeze.Core;
using UnityEngine;
using UnityEngine.UI;

namespace FleshSqueeze.UI
{
    public static class WeightPalette
    {
        public const string ShaderName = "Hidden/FleshSqueeze/WeightOverlay";
        public static Color Evaluate(float value)
        {
            float x = Numbers.Unit(value) * 4;
            if (x < 1)
                return Color.Lerp(Color.blue, Color.cyan, x);
            if (x < 2)
                return Color.Lerp(Color.cyan, Color.green, x - 1);
            if (x < 3)
                return Color.Lerp(Color.green, Color.yellow, x - 2);
            return Color.Lerp(Color.yellow, Color.red, x - 3);
        }

        public static Texture2D CreateTexture()
        {
            var texture = new Texture2D(256, 1, TextureFormat.RGBA32, false, false)
            {
                name = "FleshSqueeze weight ramp",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var colors = new Color[256];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = Evaluate(i / 255f);
            texture.SetPixels(colors);
            texture.Apply(false, true);
            return texture;
        }

        public static void Legend(UiKit kit, RectTransform parent, Texture texture)
        {
            var ramp = UiKit.Node(parent, "weight gradient").gameObject.AddComponent<RawImage>();
            ramp.texture = texture;
            ramp.raycastTarget = false;
            UiKit.Row(ramp.rectTransform, 2, 10, 3, 3);
            for (int i = 0; i < 5; i++)
            {
                var label = kit.Label(parent, (i * .25f).ToString("0.##"), 11, UiKit.Muted);
                label.alignment = i == 0 ? TextAnchor.MiddleLeft : i == 4 ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter;
                var rect = label.rectTransform;
                rect.anchorMin = new Vector2(i == 0 ? 0 : i == 4 ? .8f : i * .25f - .1f, 1);
                rect.anchorMax = new Vector2(i == 0 ? .2f : i == 4 ? 1 : i * .25f + .1f, 1);
                rect.offsetMin = new Vector2(3, -31);
                rect.offsetMax = new Vector2(-3, -12);
            }
        }
    }
}
