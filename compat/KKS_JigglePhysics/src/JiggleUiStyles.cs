using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleUiStyles
    {
        private Texture2D _windowTexture;
        private Texture2D _panelTexture;
        private Texture2D _accentTexture;
        private Texture2D _selectedTexture;
        private Texture2D _dangerTexture;
        private Texture2D _successTexture;

        public GUIStyle Window;
        public GUIStyle Header;
        public GUIStyle Sidebar;
        public GUIStyle Content;
        public GUIStyle NavButton;
        public GUIStyle NavSelected;
        public GUIStyle PrimaryButton;
        public GUIStyle DangerButton;
        public GUIStyle SuccessLabel;
        public GUIStyle WarningLabel;
        public GUIStyle MutedLabel;
        public GUIStyle SectionTitle;
        public GUIStyle Row;
        public GUIStyle RowSelected;
        public GUIStyle DetailPanel;
        public GUIStyle Footer;

        public void Ensure()
        {
            if (Window != null)
                return;
            _windowTexture = Solid(new Color(0.075f, 0.082f, 0.09f, 0.98f));
            _panelTexture = Solid(new Color(0.105f, 0.115f, 0.125f, 0.98f));
            _accentTexture = Solid(new Color(0.08f, 0.58f, 0.56f, 1f));
            _selectedTexture = Solid(new Color(0.12f, 0.25f, 0.27f, 1f));
            _dangerTexture = Solid(new Color(0.68f, 0.2f, 0.19f, 1f));
            _successTexture = Solid(new Color(0.16f, 0.48f, 0.31f, 1f));

            Window = new GUIStyle(GUI.skin.window);
            Window.normal.background = _windowTexture;
            Window.padding = new RectOffset(0, 0, 0, 0);
            Window.border = new RectOffset(8, 8, 8, 8);

            Header = new GUIStyle(GUI.skin.box);
            Header.normal.background = _panelTexture;
            Header.padding = new RectOffset(16, 14, 10, 10);
            Header.alignment = TextAnchor.MiddleLeft;

            Sidebar = new GUIStyle(GUI.skin.box);
            Sidebar.normal.background = _panelTexture;
            Sidebar.padding = new RectOffset(8, 8, 10, 10);

            Content = new GUIStyle();
            Content.padding = new RectOffset(16, 16, 12, 12);

            NavButton = new GUIStyle(GUI.skin.button);
            NavButton.alignment = TextAnchor.MiddleLeft;
            NavButton.fixedHeight = 34f;
            NavButton.padding = new RectOffset(12, 8, 6, 6);
            NavButton.normal.background = null;

            NavSelected = new GUIStyle(NavButton);
            NavSelected.normal.background = _selectedTexture;
            NavSelected.hover.background = _selectedTexture;
            NavSelected.fontStyle = FontStyle.Bold;
            NavSelected.normal.textColor = new Color(0.7f, 1f, 0.96f);

            PrimaryButton = new GUIStyle(GUI.skin.button);
            PrimaryButton.normal.background = _accentTexture;
            PrimaryButton.hover.background = _accentTexture;
            PrimaryButton.active.background = _selectedTexture;
            PrimaryButton.normal.textColor = Color.white;
            PrimaryButton.fontStyle = FontStyle.Bold;
            PrimaryButton.fixedHeight = 30f;

            DangerButton = new GUIStyle(PrimaryButton);
            DangerButton.normal.background = _dangerTexture;
            DangerButton.hover.background = _dangerTexture;

            SuccessLabel = new GUIStyle(GUI.skin.label);
            SuccessLabel.normal.textColor = new Color(0.42f, 0.9f, 0.59f);
            WarningLabel = new GUIStyle(GUI.skin.label);
            WarningLabel.normal.textColor = new Color(1f, 0.65f, 0.25f);
            WarningLabel.wordWrap = true;
            MutedLabel = new GUIStyle(GUI.skin.label);
            MutedLabel.normal.textColor = new Color(0.62f, 0.67f, 0.7f);
            MutedLabel.wordWrap = true;
            SectionTitle = new GUIStyle(GUI.skin.label);
            SectionTitle.fontSize = 14;
            SectionTitle.fontStyle = FontStyle.Bold;
            SectionTitle.normal.textColor = new Color(0.87f, 0.91f, 0.92f);
            SectionTitle.margin = new RectOffset(0, 0, 4, 6);
            Row = new GUIStyle(GUI.skin.box);
            Row.normal.background = _panelTexture;
            Row.padding = new RectOffset(10, 10, 7, 7);
            Row.margin = new RectOffset(0, 0, 2, 3);
            RowSelected = new GUIStyle(Row);
            RowSelected.normal.background = _selectedTexture;
            RowSelected.hover.background = _selectedTexture;
            DetailPanel = new GUIStyle(GUI.skin.box);
            DetailPanel.normal.background = _panelTexture;
            DetailPanel.padding = new RectOffset(12, 12, 10, 10);
            DetailPanel.margin = new RectOffset(0, 6, 0, 4);
            Footer = new GUIStyle(GUI.skin.box);
            Footer.normal.background = _panelTexture;
            Footer.padding = new RectOffset(12, 12, 7, 7);
            Footer.alignment = TextAnchor.MiddleLeft;
        }

        public void Destroy()
        {
            DestroyTexture(_windowTexture);
            DestroyTexture(_panelTexture);
            DestroyTexture(_accentTexture);
            DestroyTexture(_selectedTexture);
            DestroyTexture(_dangerTexture);
            DestroyTexture(_successTexture);
            Window = null;
        }

        private static Texture2D Solid(Color color)
        {
            Texture2D texture = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            texture.hideFlags = HideFlags.HideAndDontSave;
            return texture;
        }

        private static void DestroyTexture(Texture2D texture)
        {
            if (texture != null)
                Object.Destroy(texture);
        }
    }
}
