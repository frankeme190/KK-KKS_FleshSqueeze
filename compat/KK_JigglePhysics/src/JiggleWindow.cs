using System;
using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleWindow
    {
        private const int WindowId = 19840317;
        private const float BoneRowHeight = 42f;
        private const float BoneRowPitch = 47f;
        private static readonly string[] PagesChinese =
        {
            "01  \u8bbe\u7f6e", "02  Renderer", "03  \u9aa8\u9abc", "04  \u53c2\u6570",
            "05  \u78b0\u649e", "06  \u6027\u80fd", "07  \u8c03\u8bd5"
        };
        private static readonly string[] PagesEnglish =
        {
            "01  Setup", "02  Renderers", "03  Bones", "04  Parameters",
            "05  Collisions", "06  Performance", "07  Debug"
        };
        private static readonly string[] RenderModes = { "Auto", "FastRig", "PostSkin" };
        private static readonly string[] Rates = { "60 Hz", "30 Hz", "20 Hz" };
        private static readonly string[] AutoBoolLabels = { "Auto", "On", "Off" };
        private static readonly string[] TailModeLabels = { "Auto", "Child", "Parent", "Custom" };
        private static readonly string[] SubdivisionLabels = { "Original", "1x / 4 tri", "2x / 16 tri" };
        private static readonly string[] WeightModeLabels = { "Interpolate", "Jiggle Smooth", "Full Smooth" };
        private static readonly string[] SeamModeLabels = { "Safe", "Strict", "Off" };

        private readonly JiggleRuntime _runtime;
        private readonly JiggleUiStyles _styles = new JiggleUiStyles();
        private Vector2 _contentScroll;
        private Vector2 _boneScroll;
        private Vector2 _rendererScroll;
        private Vector2 _presetScroll;
        private string _boneFilter = string.Empty;
        private string _selectedBone = string.Empty;
        private readonly HashSet<string> _selectedBones = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<JiggleBoneCatalogEntry> _visibleBones = new List<JiggleBoneCatalogEntry>();
        private readonly List<JiggleBonePresetInfo> _presetInfos = new List<JiggleBonePresetInfo>();
        private JiggleBoneSettings _parameterDraft;
        private JiggleBoneSettings _parameterClipboard;
        private string _draftBone = string.Empty;
        private int _boneSelectionCharacterId = -1;
        private int _boneContextRevision = -1;
        private int _visibleBoneRevision = -1;
        private string _visibleBoneFilter = string.Empty;
        private bool _visibleOnlyEnabledBones;
        private int _selectedPresetIndex = -1;
        private string _presetFileName = "MyJigglePreset";
        private string _presetDisplayName = "My Jiggle Preset";
        private string _presetDescription = string.Empty;
        private int _selectedRendererIndex = -1;
        private bool _onlyEnabledBones;
        private bool _showAdvanced;
        private bool _showRendererAdvanced;
        private bool _confirmReset;
        private bool _confirmClear;
        private bool _confirmPresetOverwrite;
        private bool _confirmPresetDelete;
        private bool _resizing;
        private Vector2 _resizeStart;
        private Vector2 _resizeSize;

        public Rect Rect = new Rect(90f, 90f, 920f, 650f);
        public bool Visible;
        public bool Chinese = true;
        public int Page;
        public bool ShowDebugOverlay;
        public bool InputBlocked { get; private set; }

        public JiggleWindow(JiggleRuntime runtime)
        {
            _runtime = runtime;
            RefreshPresets(null);
        }

        public void Draw()
        {
            if (!Visible)
            {
                InputBlocked = false;
                return;
            }
            _styles.Ensure();
            Rect = GUI.Window(WindowId, Rect, DrawWindow, string.Empty, _styles.Window);
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            InputBlocked = Rect.Contains(mouse);
            HandleResize(mouse);
        }

        public void Destroy()
        {
            _styles.Destroy();
        }

        public void SuppressForCapture()
        {
            InputBlocked = false;
        }

        private void DrawWindow(int id)
        {
            DrawHeader();
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawSidebar();
            GUILayout.BeginVertical(_styles.Content, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            _contentScroll = GUILayout.BeginScrollView(_contentScroll, false, true);
            DrawCurrentPage();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            DrawFooter();
            GUI.DragWindow(new Rect(0f, 0f, Rect.width - 230f, 52f));
        }

        private void DrawHeader()
        {
            GUILayout.BeginHorizontal(_styles.Header, GUILayout.Height(52f));
            GUILayout.Label("JIGGLE PHYSICS", _styles.SectionTitle, GUILayout.Width(170f));
            GUILayout.Label("KK Studio  |  " + JigglePhysicsPlugin.Version, _styles.MutedLabel, GUILayout.Width(190f));
            GUILayout.FlexibleSpace();
            _runtime.Enabled = GUILayout.Toggle(_runtime.Enabled, T("\u542f\u7528", "Simulation"), GUILayout.Width(90f));
            if (GUILayout.Button(Chinese ? "EN" : "\u4e2d\u6587", GUILayout.Width(54f), GUILayout.Height(28f)))
                Chinese = !Chinese;
            if (!_confirmReset)
            {
                if (GUILayout.Button(T("\u91cd\u7f6e", "Reset"), GUILayout.Width(64f), GUILayout.Height(28f)))
                    _confirmReset = true;
            }
            else
            {
                if (GUILayout.Button(T("\u786e\u8ba4", "Confirm"), _styles.DangerButton, GUILayout.Width(72f)))
                {
                    _runtime.ResetAll();
                    _confirmReset = false;
                }
                if (GUILayout.Button(T("\u53d6\u6d88", "Cancel"), GUILayout.Width(54f), GUILayout.Height(28f)))
                    _confirmReset = false;
            }
            GUILayout.EndHorizontal();
        }

        private void DrawSidebar()
        {
            string[] pages = Chinese ? PagesChinese : PagesEnglish;
            GUILayout.BeginVertical(_styles.Sidebar, GUILayout.Width(166f), GUILayout.ExpandHeight(true));
            GUILayout.Label(T("\u5de5\u4f5c\u6d41", "WORKFLOW"), _styles.MutedLabel);
            for (int i = 0; i < pages.Length; i++)
            {
                if (GUILayout.Button(pages[i], Page == i ? _styles.NavSelected : _styles.NavButton))
                {
                    Page = i;
                    _contentScroll = Vector2.zero;
                }
            }
            GUILayout.FlexibleSpace();
            JigglePerformanceStats perf = _runtime.Performance;
            GUILayout.Label(perf.ActiveCharacters + " " + T("\u89d2\u8272", "characters"), _styles.MutedLabel);
            GUILayout.Label(perf.ActiveBones + " " + T("\u9aa8\u9abc", "bones"), _styles.MutedLabel);
            float total = perf.TotalMilliseconds;
            GUILayout.Label(total.ToString("0.00") + " ms", _styles.SuccessLabel);
            GUILayout.EndVertical();
        }

        private void DrawCurrentPage()
        {
            switch (Page)
            {
                case 0: DrawSetup(); break;
                case 1: DrawRenderers(); break;
                case 2: DrawBones(); break;
                case 3: DrawParameters(); break;
                case 4: DrawCollisions(); break;
                case 5: DrawPerformance(); break;
                default: DrawDebug(); break;
            }
        }

        private void DrawSetup()
        {
            Section(T("\u89d2\u8272\u8bbe\u7f6e", "Character setup"),
                T("\u9009\u62e9 Studio \u89d2\u8272\uff0c\u626b\u63cf\u540e\u518d\u542f\u7528\u9700\u8981\u6a21\u62df\u7684\u9aa8\u9abc\u3002",
                  "Select Studio characters, scan them, then enable the bones to simulate."));
            if (GUILayout.Button(T("\u626b\u63cf\u5f53\u524d\u9009\u62e9", "Scan selected"), _styles.PrimaryButton, GUILayout.Width(180f)))
                _runtime.ScanSelected();
            GUILayout.Space(10f);
            if (_runtime.Characters.Count == 0)
            {
                GUILayout.Label(T("\u5c1a\u672a\u7ed1\u5b9a\u89d2\u8272\u3002", "No characters are bound."), _styles.WarningLabel);
                return;
            }
            for (int i = 0; i < _runtime.Characters.Count; i++)
            {
                JiggleCharacterBinding character = _runtime.Characters[i];
                GUILayout.BeginHorizontal(_styles.Row);
                bool selected = _runtime.SelectedCharacterIndex == i;
                if (GUILayout.Toggle(selected, string.Empty, GUILayout.Width(22f)) && !selected)
                    _runtime.SelectedCharacterIndex = i;
                character.Enabled = GUILayout.Toggle(character.Enabled, string.Empty, GUILayout.Width(22f));
                GUILayout.Label(character.DisplayName, GUILayout.ExpandWidth(true));
                GUILayout.Label(character.Renderers.Count + " SMR", _styles.MutedLabel, GUILayout.Width(70f));
                GUILayout.Label(character.EnabledBoneCount + " " + T("\u5df2\u542f\u7528", "enabled"), _styles.MutedLabel, GUILayout.Width(84f));
                GUILayout.EndHorizontal();
            }
        }

        private void DrawRenderers()
        {
            JiggleCharacterBinding character = RequireCharacter();
            if (character == null)
                return;
            Section("Renderer", T("Auto \u9ed8\u8ba4\u4f7f\u7528 FastRig\uff1b\u53ea\u5728\u9700\u8981\u4e25\u683c\u540e\u8499\u76ae\u65f6\u4f7f\u7528 PostSkin\u3002",
                "Auto uses FastRig. Use PostSkin only when strict post-skin deformation is required."));
            bool rebuildRequested = false;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u5168\u90e8\u4e00\u952e\u5e73\u6ed1", "Smooth all renderers"), _styles.PrimaryButton, GUILayout.Width(170f)))
            {
                for (int rendererIndex = 0; rendererIndex < character.Renderers.Count; rendererIndex++)
                {
                    if (!character.Renderers[rendererIndex].HasJiggleBoneBindings)
                        continue;
                    JiggleRendererSettings batch = character.Renderers[rendererIndex].Settings;
                    batch.SubdivisionLevel = 1;
                    batch.WeightSmoothing = JiggleWeightSmoothingMode.JiggleBones;
                    batch.SmoothingIterations = 2;
                    batch.SmoothingStrength = 0.25f;
                    batch.SeamMode = JiggleSeamMode.Safe;
                    batch.PreserveDominantBone = true;
                    batch.MaxProcessedVertices = JiggleMeshCompat.MaximumVertices;
                    batch.RenderMode = JiggleRenderMode.Auto;
                }
                rebuildRequested = true;
            }
            if (GUILayout.Button(T("\u5168\u90e8\u6062\u590d", "Restore all"), GUILayout.Width(100f)))
            {
                for (int rendererIndex = 0; rendererIndex < character.Renderers.Count; rendererIndex++)
                {
                    JiggleRendererSettings batch = character.Renderers[rendererIndex].Settings;
                    batch.SubdivisionLevel = 0;
                    batch.WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly;
                }
                rebuildRequested = true;
            }
            GUILayout.EndHorizontal();
            if (character.Renderers.Count == 0)
            {
                GUILayout.Label(T("\u6ca1\u6709\u627e\u5230\u53ef\u7528\u7684 SkinnedMeshRenderer\u3002", "No usable SkinnedMeshRenderer found."), _styles.WarningLabel);
                return;
            }
            if (_selectedRendererIndex < 0 || _selectedRendererIndex >= character.Renderers.Count)
                _selectedRendererIndex = 0;
            GUILayout.Label(T("Renderer \u5217\u8868", "Renderer list"), _styles.SectionTitle);
            GUILayout.Label(T("\u70b9\u51fb\u540d\u79f0\u9009\u62e9 renderer\uff1b\u5b8c\u6574\u914d\u7f6e\u53ea\u663e\u793a\u5728\u5f53\u524d\u9009\u4e2d\u9879\u3002", "Select a renderer by name; full settings appear only for the selected item."), _styles.MutedLabel);
            _rendererScroll = GUILayout.BeginScrollView(_rendererScroll, GUILayout.Height(Mathf.Clamp(Rect.height * 0.34f, 180f, 270f)));
            for (int i = 0; i < character.Renderers.Count; i++)
            {
                JiggleRendererBinding renderer = character.Renderers[i];
                JiggleRendererSettings settings = renderer.Settings;
                GUILayout.BeginVertical(i == _selectedRendererIndex ? _styles.RowSelected : _styles.Row);
                GUILayout.BeginHorizontal();
                settings.Enabled = GUILayout.Toggle(settings.Enabled, string.Empty, GUILayout.Width(22f));
                string duplicate = RendererDuplicateBadge(character, i);
                if (GUILayout.Button(new GUIContent(renderer.ShortName + duplicate, renderer.Path),
                    i == _selectedRendererIndex ? _styles.NavSelected : _styles.NavButton,
                    GUILayout.ExpandWidth(true), GUILayout.Height(28f)))
                    _selectedRendererIndex = i;
                GUILayout.Label(renderer.VertexCount + " v", _styles.MutedLabel, GUILayout.Width(70f));
                GUILayout.Label(renderer.AffectedVertexCount + " " + T("\u53d7\u5f71\u54cd", "affected"), _styles.MutedLabel, GUILayout.Width(95f));
                GUILayout.Label(RenderModeText(renderer), _styles.MutedLabel, GUILayout.Width(92f));
                GUILayout.EndHorizontal();
                if (i == _selectedRendererIndex)
                {
                settings.RenderMode = (JiggleRenderMode)GUILayout.SelectionGrid((int)settings.RenderMode, RenderModes, 3);
                if (_showRendererAdvanced)
                {
                    settings.RecalculateNormals = GUILayout.Toggle(settings.RecalculateNormals,
                        T("\u91cd\u65b0\u8ba1\u7b97\u6cd5\u7ebf", "Recalculate normals"));
                }
                GUILayout.Label(renderer.Status ?? string.Empty, _styles.MutedLabel);
                if (!string.IsNullOrEmpty(renderer.FallbackReason))
                    GUILayout.Label("Auto -> PostSkin: " + renderer.FallbackReason, _styles.WarningLabel);
                GUILayout.Label(
                    renderer.SourceVertexCount + " -> " + renderer.VertexCount + " vertices  |  "
                    + renderer.SourceTriangleCount + " -> " + renderer.TriangleCount + " triangles",
                    _styles.MutedLabel);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(T("\u4e00\u952e\u5e73\u6ed1\u5f62\u53d8", "One-click smooth deformation"), _styles.PrimaryButton, GUILayout.Width(180f)))
                {
                    settings.SubdivisionLevel = 1;
                    settings.WeightSmoothing = JiggleWeightSmoothingMode.JiggleBones;
                    settings.SmoothingIterations = 2;
                    settings.SmoothingStrength = 0.25f;
                    settings.SeamMode = JiggleSeamMode.Safe;
                    settings.PreserveDominantBone = true;
                    settings.RenderMode = JiggleRenderMode.Auto;
                    rebuildRequested = true;
                }
                if (GUILayout.Button(T("\u6062\u590d\u539f\u7f51\u683c", "Restore mesh"), GUILayout.Width(110f)))
                {
                    settings.SubdivisionLevel = 0;
                    settings.WeightSmoothing = JiggleWeightSmoothingMode.InterpolateOnly;
                    rebuildRequested = true;
                }
                GUILayout.EndHorizontal();
                if (_showRendererAdvanced)
                {
                    GUILayout.Label(T("\u7ec6\u5206\u7ea7\u522b", "Subdivision level"), _styles.MutedLabel);
                    settings.SubdivisionLevel = GUILayout.SelectionGrid(settings.SubdivisionLevel, SubdivisionLabels, 3);
                    GUILayout.Label(T("\u6743\u91cd\u5904\u7406", "Weight processing"), _styles.MutedLabel);
                    settings.WeightSmoothing = (JiggleWeightSmoothingMode)GUILayout.SelectionGrid((int)settings.WeightSmoothing, WeightModeLabels, 3);
                    GUILayout.Label(T("Seam \u91cd\u5408\u9876\u70b9", "Coincident seam vertices"), _styles.MutedLabel);
                    settings.SeamMode = (JiggleSeamMode)GUILayout.SelectionGrid((int)settings.SeamMode, SeamModeLabels, 3);
                    if (settings.WeightSmoothing != JiggleWeightSmoothingMode.InterpolateOnly)
                    {
                        settings.SmoothingIterations = Mathf.RoundToInt(SliderField(T("\u5e73\u6ed1\u6b21\u6570", "Smooth iterations"), settings.SmoothingIterations, 1f, 4f));
                        settings.SmoothingStrength = SliderField(T("\u5e73\u6ed1\u5f3a\u5ea6", "Smooth strength"), settings.SmoothingStrength, 0f, 1f);
                    settings.PreserveDominantBone = GUILayout.Toggle(settings.PreserveDominantBone,
                            T("\u4fdd\u7559\u4e3b\u9aa8\u9abc", "Preserve dominant bone"));
                    }
                    GUILayout.Label(T("Seam \u7ec4: ", "Seam groups: ") + renderer.SeamGroupCount
                        + T("  \u9876\u70b9: ", "  vertices: ") + renderer.SeamVertexCount, _styles.MutedLabel);
                    settings.MaxProcessedVertices = Mathf.RoundToInt(SliderField(
                        T("\u6700\u5927\u5904\u7406\u9876\u70b9", "Processed vertex limit"),
                        settings.MaxProcessedVertices, 1000f, 1000000f));
                    GUILayout.Label(T("KK 单网格有效上限：", "KK effective single-mesh limit: ")
                        + Mathf.Min(settings.MaxProcessedVertices, JiggleMeshCompat.MaximumVertices), _styles.WarningLabel);
                    if (settings.SubdivisionLevel >= 2)
                        GUILayout.Label(T("\u4e8c\u7ea7\u7ec6\u5206\u4f1a\u4ea7\u751f 16 \u500d\u4e09\u89d2\u5f62\uff0c\u8bf7\u68c0\u67e5\u6027\u80fd\u3002",
                            "Level 2 produces 16x triangles. Verify performance."), _styles.WarningLabel);
                    if (settings.RenderMode == JiggleRenderMode.PostSkinProxy && settings.SubdivisionLevel > 0)
                        GUILayout.Label(T("PostSkin \u6210\u672c\u4f1a\u6309\u7ec6\u5206\u540e\u9876\u70b9\u6570\u589e\u957f\uff0c\u63a8\u8350 FastRig\u3002",
                            "PostSkin cost scales with processed vertices; FastRig is recommended."), _styles.WarningLabel);
                }
                }
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();
            _showRendererAdvanced = GUILayout.Toggle(_showRendererAdvanced,
                T("\u663e\u793a\u5f53\u524d Renderer \u9ad8\u7ea7\u8bbe\u7f6e", "Show selected renderer advanced settings"));
            if (GUILayout.Button(T("\u5e94\u7528\u5e76\u91cd\u5efa", "Apply and rebuild"), _styles.PrimaryButton, GUILayout.Width(180f)))
                rebuildRequested = true;
            if (GUILayout.Button(T("\u4ee5\u5f53\u524d\u59ff\u6001\u91cd\u65b0\u7ed1\u5b9a", "Rebind current pose"), GUILayout.Width(180f)))
                rebuildRequested = true;
            if (rebuildRequested)
                character.Rebuild();
        }

        private static string RenderModeText(JiggleRendererBinding renderer)
        {
            if (renderer == null)
                return string.Empty;
            string actual = renderer.ActualMode == JiggleRenderMode.PostSkinProxy ? "PostSkin" : "FastRig";
            return renderer.Settings.RenderMode == JiggleRenderMode.Auto ? "Auto/" + actual : actual;
        }

        private void DrawBones()
        {
            JiggleCharacterBinding character = RequireCharacter();
            if (character == null)
                return;
            EnsureBoneContext(character);
            Section(T("\u9aa8\u9abc\u9009\u62e9", "Bone selection"),
                T("\u9759\u6001\u4e2d\u95f4\u9aa8\u548c merge \u9aa8\u4f1a\u5728\u91cd\u5efa\u65f6\u81ea\u52a8\u6807\u8bb0\u3002",
                  "Static intermediate and merge bones are classified automatically during rebuild."));
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("\u641c\u7d22", "Search"), GUILayout.Width(44f));
            _boneFilter = GUILayout.TextField(_boneFilter, GUILayout.ExpandWidth(true));
            _onlyEnabledBones = GUILayout.Toggle(_onlyEnabledBones, T("\u4ec5\u5df2\u542f\u7528", "Enabled only"), GUILayout.Width(96f));
            GUILayout.EndHorizontal();
            RefreshVisibleBones(character);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u9009\u62e9\u7b5b\u9009\u7ed3\u679c", "Select filtered"), GUILayout.Width(118f)))
                for (int i = 0; i < _visibleBones.Count; i++) _selectedBones.Add(_visibleBones[i].Path);
            if (GUILayout.Button(T("\u53cd\u9009", "Invert"), GUILayout.Width(70f)))
                InvertVisibleSelection();
            if (GUILayout.Button(T("\u6e05\u7a7a", "Clear"), GUILayout.Width(70f)))
                _selectedBones.Clear();
            GUILayout.FlexibleSpace();
            GUILayout.Label(_selectedBones.Count + " " + T("\u5df2\u9009", "selected"), _styles.MutedLabel, GUILayout.Width(90f));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u6279\u91cf\u542f\u7528", "Enable selected"), _styles.PrimaryButton, GUILayout.Width(120f)))
                SetSelectedBonesEnabled(character, true);
            if (GUILayout.Button(T("\u6279\u91cf\u7981\u7528", "Disable selected"), GUILayout.Width(120f)))
                SetSelectedBonesEnabled(character, false);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("\u9009", "Sel"), _styles.MutedLabel, GUILayout.Width(22f));
            GUILayout.Label(T("\u542f", "On"), _styles.MutedLabel, GUILayout.Width(22f));
            GUILayout.Label(T("\u9aa8\u9abc / \u5f53\u524d\u7f16\u8f91\u9879", "Bone / active editor"), _styles.MutedLabel, GUILayout.ExpandWidth(true));
            GUILayout.Label(T("\u6a21\u5f0f", "Mode"), _styles.MutedLabel, GUILayout.Width(58f));
            GUILayout.EndHorizontal();
            float boneListHeight = Mathf.Max(260f, Rect.height - 250f);
            _boneScroll = GUILayout.BeginScrollView(_boneScroll, GUILayout.Height(boneListHeight));
            int firstVisible = Mathf.Max(0, Mathf.FloorToInt(_boneScroll.y / BoneRowPitch) - 2);
            int visibleCount = Mathf.CeilToInt(boneListHeight / BoneRowPitch) + 5;
            int lastVisible = Mathf.Min(_visibleBones.Count, firstVisible + visibleCount);
            if (firstVisible > 0)
                GUILayout.Space(firstVisible * BoneRowPitch);
            for (int i = firstVisible; i < lastVisible; i++)
            {
                JiggleBoneCatalogEntry entry = _visibleBones[i];
                string name = entry.Path;
                JiggleBoneSettings settings;
                bool hasSettings = character.TryGetBoneSettings(name, out settings);
                bool isEnabled = hasSettings && settings.Enabled;
                JiggleBoneMode mode = hasSettings ? settings.Mode : JiggleBoneMode.None;
                GUILayout.BeginHorizontal(_styles.Row, GUILayout.Height(BoneRowHeight));
                bool selected = _selectedBones.Contains(name);
                bool nextSelected = GUILayout.Toggle(selected, string.Empty, GUILayout.Width(22f));
                if (nextSelected != selected)
                {
                    if (nextSelected) _selectedBones.Add(name);
                    else _selectedBones.Remove(name);
                }
                bool enabled = GUILayout.Toggle(isEnabled, string.Empty, GUILayout.Width(22f));
                if (enabled != isEnabled)
                {
                    string error;
                    if (!character.TrySetBonesEnabled(new[] { name }, enabled, out error))
                        _runtime.Status = error;
                    else if (_draftBone == name)
                        LoadParameterDraft(character, name);
                }
                if (GUILayout.Button(new GUIContent(entry.ShortName, name), _selectedBone == name ? _styles.NavSelected : _styles.NavButton, GUILayout.Height(28f)))
                    ActivateBone(character, name);
                GUILayout.Label(mode.ToString(), _styles.MutedLabel, GUILayout.Width(58f));
                GUILayout.EndHorizontal();
            }
            if (lastVisible < _visibleBones.Count)
                GUILayout.Space((_visibleBones.Count - lastVisible) * BoneRowPitch);
            GUILayout.EndScrollView();
            if (GUILayout.Button(T("\u91cd\u5efa\u9aa8\u9abc\u6811", "Rebuild bone tree"), _styles.PrimaryButton, GUILayout.Width(170f)))
                character.Rebuild();
        }

        private void DrawParameters()
        {
            JiggleCharacterBinding character = RequireCharacter();
            if (character == null)
                return;
            EnsureBoneContext(character);
            if (string.IsNullOrEmpty(_selectedBone))
            {
                GUILayout.Label(T("\u8bf7\u5148\u5728\u9aa8\u9abc\u9875\u9009\u62e9\u9aa8\u9abc\u3002", "Select a bone on the Bones page first."), _styles.WarningLabel);
                return;
            }
            if (_parameterDraft == null || _draftBone != _selectedBone)
                LoadParameterDraft(character, _selectedBone);
            JiggleBoneSettings settings = _parameterDraft;
            JiggleBoneCatalogEntry selectedEntry;
            if (!character.TryGetBoneCatalogEntry(_selectedBone, out selectedEntry))
                return;
            Section(selectedEntry.ShortName, T("\u53c2\u6570\u4e0e Blender Jiggle Physics \u4fdd\u6301\u540c\u540d\u8bed\u4e49\u3002",
                "Parameters preserve Blender Jiggle Physics semantics."));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u67d4\u8f6f", "Soft"), GUILayout.Width(80f))) ApplyPreset(settings, 0);
            if (GUILayout.Button(T("\u5e73\u8861", "Balanced"), GUILayout.Width(80f))) ApplyPreset(settings, 1);
            if (GUILayout.Button(T("\u7d27\u81f4", "Firm"), GUILayout.Width(80f))) ApplyPreset(settings, 2);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(T("\u590d\u5236", "Copy"), GUILayout.Width(70f)))
            {
                _parameterClipboard = JiggleBoneParameterData.FromSettings(settings).ToSettings();
                _runtime.Status = T("\u5df2\u590d\u5236\u5f53\u524d\u9aa8\u9abc\u53c2\u6570\u3002", "Bone parameters copied.");
            }
            GUI.enabled = _parameterClipboard != null;
            if (GUILayout.Button(T("\u7c98\u8d34\u5f53\u524d", "Paste active"), GUILayout.Width(100f)))
                ApplySettings(character, new[] { _selectedBone }, _parameterClipboard, T("\u5df2\u7c98\u8d34\u5230\u5f53\u524d\u9aa8\u9abc\u3002", "Pasted to active bone."));
            if (GUILayout.Button(T("\u7c98\u8d34\u5df2\u9009", "Paste selected"), GUILayout.Width(110f)))
                ApplySettings(character, GetSelectedBonePaths(), _parameterClipboard, T("\u5df2\u7c98\u8d34\u5230\u6240\u6709\u9009\u4e2d\u9aa8\u9abc\u3002", "Pasted to selected bones."));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            settings.Enabled = GUILayout.Toggle(settings.Enabled, T("\u542f\u7528\u8be5\u9aa8\u9abc", "Enable bone"));
            settings.Blend = SliderField(T("\u6df7\u5408", "Blend"), settings.Blend, 0f, 1f);
            settings.Gravity = SliderField(T("\u91cd\u529b\u500d\u7387", "Gravity"), settings.Gravity, -4f, 4f);
            settings.AirDrag = SliderField(T("\u7a7a\u6c14\u963b\u529b", "Air drag"), settings.AirDrag, 0f, 1f);
            settings.Friction = SliderField(T("\u5185\u90e8\u6469\u64e6", "Friction"), settings.Friction, 0f, 1f);
            _showAdvanced = GUILayout.Toggle(_showAdvanced, T("\u5c55\u5f00\u9ad8\u7ea7\u53c2\u6570", "Advanced parameters"));
            if (_showAdvanced)
            {
                settings.RootElasticity = SliderField(T("\u6839\u90e8\u5f39\u6027", "Root elasticity"), settings.RootElasticity, 0f, 1f);
                settings.AngleElasticity = SliderField(T("\u89d2\u5ea6\u5f39\u6027", "Angle elasticity"), settings.AngleElasticity, 0f, 1f);
                settings.LengthElasticity = SliderField(T("\u957f\u5ea6\u5f39\u6027", "Length elasticity"), settings.LengthElasticity, 0f, 1f);
                settings.ElasticitySoften = SliderField(T("\u5f39\u6027\u8f6f\u5316", "Elasticity soften"), settings.ElasticitySoften, 0f, 1f);
                settings.CollisionRadius = SliderField(T("\u78b0\u649e\u534a\u5f84", "Collision radius"), settings.CollisionRadius, 0f, 0.5f);
                GUILayout.Label(T("Connected (\u63a8\u65ad: ", "Connected (resolved: ") + character.GetResolvedConnected(_selectedBone) + ")", _styles.MutedLabel);
                settings.Connected = (JiggleAutoBool)GUILayout.SelectionGrid((int)settings.Connected, AutoBoolLabels, 3);
                GUILayout.Label("Inherit Rotation", _styles.MutedLabel);
                settings.InheritRotation = (JiggleAutoBool)GUILayout.SelectionGrid((int)settings.InheritRotation, AutoBoolLabels, 3);
                GUILayout.Label(T("Tail \u6765\u6e90", "Tail source"), _styles.MutedLabel);
                settings.TailMode = (JiggleTailMode)GUILayout.SelectionGrid((int)settings.TailMode, TailModeLabels, 4);
                if (settings.TailMode == JiggleTailMode.Custom)
                {
                    settings.TailDirectionX = SliderField("Tail X", settings.TailDirectionX, -1f, 1f);
                    settings.TailDirectionY = SliderField("Tail Y", settings.TailDirectionY, -1f, 1f);
                    settings.TailDirectionZ = SliderField("Tail Z", settings.TailDirectionZ, -1f, 1f);
                    settings.TailLength = SliderField(T("Tail \u957f\u5ea6", "Tail length"), settings.TailLength, 0f, 1f);
                }
                string warning = character.GetGeometryWarning(_selectedBone);
                if (!string.IsNullOrEmpty(warning))
                    GUILayout.Label(warning, _styles.WarningLabel);
            }
            GUILayout.Space(8f);
            GUILayout.Label(T("\u573a\u666f\u529b", "Scene forces"), _styles.SectionTitle);
            character.Gravity.x = SliderField("Gravity X", character.Gravity.x, -20f, 20f);
            character.Gravity.y = SliderField("Gravity Y", character.Gravity.y, -20f, 20f);
            character.Gravity.z = SliderField("Gravity Z", character.Gravity.z, -20f, 20f);
            character.WindEnabled = GUILayout.Toggle(character.WindEnabled, T("\u542f\u7528\u98ce\u573a", "Enable wind"));
            if (character.WindEnabled)
            {
                character.WindDirection.x = SliderField("Wind X", character.WindDirection.x, -1f, 1f);
                character.WindDirection.y = SliderField("Wind Y", character.WindDirection.y, -1f, 1f);
                character.WindDirection.z = SliderField("Wind Z", character.WindDirection.z, -1f, 1f);
                character.WindSpeed = SliderField(T("\u98ce\u901f", "Wind speed"), character.WindSpeed, 0f, 10f);
                character.WindTurbulence = SliderField(T("\u6e4d\u6d41\u5c3a\u5ea6", "Turbulence scale"), character.WindTurbulence, 0f, 10f);
                character.WindEvolution = SliderField(T("\u6f14\u5316\u901f\u5ea6", "Evolution speed"), character.WindEvolution, 0f, 1f);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u5e94\u7528\u5230\u5f53\u524d", "Apply to active"), _styles.PrimaryButton, GUILayout.Width(150f)))
                ApplySettings(character, new[] { _selectedBone }, settings, T("\u5df2\u5e94\u7528\u5f53\u524d\u9aa8\u9abc\u53c2\u6570\u3002", "Active bone parameters applied."));
            GUI.enabled = _selectedBones.Count > 0;
            if (GUILayout.Button(T("\u5e94\u7528\u5230\u5df2\u9009", "Apply to selected"), GUILayout.Width(160f)))
                ApplySettings(character, GetSelectedBonePaths(), settings, T("\u5df2\u6279\u91cf\u5e94\u7528\u53c2\u6570\u3002", "Parameters applied to selected bones."));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            DrawExternalPresets(character);
        }

        private void DrawCollisions()
        {
            JiggleCharacterBinding character = RequireCharacter();
            if (character == null)
                return;
            Section(T("\u78b0\u649e\u8bbe\u7f6e", "Collision settings"),
                T("\u78b0\u649e\u4f7f\u7528 Unity Collider\uff0c\u4f46\u6267\u884c\u987a\u5e8f\u548c\u534a\u5f84\u7f29\u653e\u5df2\u4e0e Blender \u5bf9\u9f50\u3002",
                  "Unity Colliders are used with Blender-aligned solve order and radius scaling."));
            character.OnlyMarkedColliders = GUILayout.Toggle(character.OnlyMarkedColliders,
                T("\u4ec5\u4f7f\u7528\u5df2\u6807\u8bb0\u78b0\u649e\u4f53", "Only marked colliders"));
            character.CollisionLayerMask = IntField(T("Layer Mask", "Layer mask"), character.CollisionLayerMask);
            GUILayout.Label(T("\u5df2\u8bc6\u522b\u78b0\u649e\u4f53: ", "Recognized colliders: ") + character.ColliderCount,
                character.ColliderCount > 0 ? _styles.SuccessLabel : _styles.WarningLabel);
            if (character.MeshColliderFallbackCount > 0)
                GUILayout.Label(T("MeshCollider \u672a\u8fdb\u884c\u5b50\u6b65\u63d2\u503c: ", "MeshCollider not substep-interpolated: ")
                    + character.MeshColliderFallbackCount, _styles.WarningLabel);
            if (character.NonUniformColliderCount > 0)
                GUILayout.Label(T("\u975e\u5747\u5300\u7f29\u653e\u78b0\u649e\u4f53\u4f7f\u7528\u4fdd\u5b88\u534a\u5f84: ", "Non-uniform colliders use conservative radius: ")
                    + character.NonUniformColliderCount, _styles.WarningLabel);
            int contacts = 0;
            for (int i = 0; i < character.Particles.Count; i++)
                if (character.Particles[i].HadCollision)
                    contacts++;
            GUILayout.Label(T("\u5f53\u524d\u63a5\u89e6: ", "Active contacts: ") + contacts,
                contacts > 0 ? _styles.SuccessLabel : _styles.MutedLabel);
        }

        private void DrawPerformance()
        {
            JiggleCharacterBinding character = RequireCharacter();
            if (character == null)
                return;
            JigglePerformanceStats p = _runtime.Performance;
            Section(T("Blender Exact \u6027\u80fd", "Blender Exact performance"),
                T("\u7269\u7406\u4e25\u683c\u6309 Blender \u903b\u8f91\u5e27\u5b8c\u6574\u63a8\u8fdb\uff1b\u6027\u80fd\u964d\u7ea7\u53ea\u964d\u4f4e Renderer \u8f93\u51fa\u9891\u7387\u3002",
                  "Physics advances every Blender logical frame; performance scaling only throttles Renderer output."));
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && !p.CaptureActive;
            GUILayout.Label(T("\u7269\u7406\u6c42\u89e3\u9891\u7387 / Blender Simulation FPS", "Physics rate / Blender Simulation FPS"), _styles.MutedLabel);
            int rateIndex = GUILayout.SelectionGrid(RateIndex(character.BlenderSimulationRate), Rates, 3);
            if (!p.CaptureActive)
                character.BlenderSimulationRate = RateFromIndex(rateIndex);
            GUILayout.Label(T("\u753b\u9762\u8f93\u51fa\u9891\u7387 / Renderer Output FPS", "Display rate / Renderer Output FPS"), _styles.MutedLabel);
            int outputRateIndex = GUILayout.SelectionGrid(RateIndex(character.RendererOutputRate), Rates, 3);
            if (!p.CaptureActive)
                character.RendererOutputRate = RateFromIndex(outputRateIndex);
            GUI.enabled = previousEnabled;
            if (p.CaptureActive)
                GUILayout.Label(T("\u6355\u83b7\u671f\u95f4\u9891\u7387\u5df2\u9501\u5b9a\uff1bVE Camera.Render \u4e0d\u63a8\u8fdb\u7269\u7406\u3002",
                    "Rates are locked during capture; VE Camera.Render never advances physics."), _styles.WarningLabel);
            GUILayout.Label(T("\u7269\u7406\u5b8c\u6574\uff1b\u753b\u9762\u53ef\u80fd\u6309 Renderer Output FPS \u964d\u9891\u3002",
                "Physics complete; display may be throttled by Renderer Output FPS."), _styles.SuccessLabel);
            character.TeleportDistance = SliderField(T("\u77ac\u79fb\u8ddd\u79bb", "Teleport distance"), character.TeleportDistance, 0.1f, 20f);
            character.TeleportAngle = SliderField(T("\u77ac\u79fb\u65cb\u8f6c", "Teleport angle"), character.TeleportAngle, 1f, 180f);
            character.TeleportScaleRatio = SliderField(T("\u77ac\u79fb\u7f29\u653e\u6bd4", "Teleport scale ratio"), character.TeleportScaleRatio, 1.01f, 5f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u5e73\u8861", "Balanced"), GUILayout.Width(90f))) ApplyPerformancePreset(JigglePerformancePreset.Balanced);
            if (GUILayout.Button(T("\u9ad8\u8d28\u91cf", "Quality"), GUILayout.Width(90f))) ApplyPerformancePreset(JigglePerformancePreset.Quality);
            if (GUILayout.Button(T("\u4f4e CPU", "Low CPU"), GUILayout.Width(90f))) ApplyPerformancePreset(JigglePerformancePreset.LowCpu);
            GUILayout.EndHorizontal();
            Metric(T("物理与骨骼", "Physics / bone pose"), p.SimulationMilliseconds, new Color(0.3f, 0.85f, 0.75f));
            Metric(T("联动输入准备", "Interop input preparation"), p.InputMilliseconds, new Color(0.5f, 0.75f, 0.8f));
            Metric("FleshSqueeze", p.FleshSqueezeMilliseconds, new Color(0.6f, 0.8f, 0.45f));
            Metric("BakeMesh", p.BakeMilliseconds, new Color(0.95f, 0.63f, 0.25f));
            Metric(T("表面数据准备", "Surface data preparation"), p.SurfaceMilliseconds, new Color(0.9f, 0.8f, 0.3f));
            Metric(T("表面与形变融合", "Fused surface / deformation"), p.FusedSurfaceMilliseconds, new Color(0.65f, 0.8f, 0.35f));
            Metric(T("\u9876\u70b9\u4fee\u6b63", "Vertex deformation"), p.VertexMilliseconds, new Color(0.45f, 0.65f, 1f));
            Metric(T("Mesh \u4e0a\u4f20", "Mesh upload"), p.UploadMilliseconds, new Color(0.82f, 0.45f, 0.84f));
            Metric(T("显示维护", "Renderer maintenance"), p.RendererMilliseconds, new Color(0.7f, 0.7f, 0.7f));
            Metric(T("编辑显示快照", "Author display snapshot"), p.SnapshotMilliseconds, new Color(0.7f, 0.6f, 0.8f));
            StatRow(T("联动总耗时", "Total pipeline time"), p.TotalMilliseconds.ToString("0.00") + " ms");
            StatRow("FastRig / PostSkin", p.FastRigRenderers + " / " + p.PostSkinRenderers);
            StatRow(T("输入 → 显示顶点", "Input → display vertices"), p.InputVertices + " → " + p.DisplayVertices);
            StatRow(T("蒙皮采样 / 网格上传", "Bake calls / mesh uploads"), p.BakeCalls + " / " + p.MeshUploads);
            StatRow(T("骨骼变换构建 / 输入顶点变换", "Bone-table builds / input vertex transforms"), p.BoneTransformBuilds + " / " + p.PostSkinInputVertices);
            StatRow(T("表面重映射顶点 / 并行批次", "Remapped surface vertices / parallel passes"), p.SurfaceRemapVertices + " / " + p.ParallelPasses);
            StatRow(T("融合处理顶点", "Fused surface vertices"), p.FusedSurfaceVertices.ToString());
            StatRow(T("\u6d3b\u52a8\u89d2\u8272", "Characters"), p.ActiveCharacters.ToString());
            StatRow(T("\u6d3b\u52a8 Renderer", "Renderers"), p.ActiveRenderers.ToString());
            StatRow(T("\u6d3b\u52a8\u9aa8\u9abc", "Bones"), p.ActiveBones.ToString());
            StatRow(T("\u53d7\u5f71\u54cd\u9876\u70b9", "Affected vertices"), p.AffectedVertices.ToString());
            StatRow(T("\u8df3\u8fc7\u66f4\u65b0", "Skipped updates"), p.SkippedUpdates.ToString());
            StatRow(T("\u5f53\u524d Blender \u903b\u8f91\u5e27", "Current Blender logical frame"), p.LogicalFrameIndex.ToString());
            StatRow(T("\u672c\u8f93\u51fa\u5e27\u903b\u8f91\u6b65\u6570", "Logical steps this output frame"), p.LogicalSteps.ToString());
            StatRow(T("\u5b9e\u65f6\u5927\u8df3\u5e27\u8df3\u8fc7", "Realtime large-jump skipped frames"), p.SkippedLogicalFrames.ToString());
            StatRow(T("\u672c\u5e27\u753b\u9762\u8f93\u51fa", "Display updated this frame"), p.OutputUpdated ? T("\u5df2\u66f4\u65b0", "Updated") : T("\u964d\u9891\u4fdd\u6301", "Throttled/held"));
            StatRow(T("\u7269\u7406\u5b8c\u6574", "Physics complete"), p.PhysicsComplete ? T("\u662f", "Yes") : T("\u5426", "No"));
            StatRow(T("\u59ff\u6001\u91c7\u6837\u9636\u6bb5", "Sampling stage"), p.SamplingStage ?? string.Empty);
            StatRow(T("\u52a8\u6001\u9aa8\u9abc\u4fe1\u53f7", "Dynamic pose signals"), p.DynamicPoseSignals.ToString());
            StatRow(T("\u6355\u83b7\u72b6\u6001", "Capture"), p.CaptureActive
                ? p.CaptureFrameRate + " FPS / " + p.LogicalSteps + " logical steps"
                : T("\u672a\u6fc0\u6d3b", "Inactive"));
            StatRow("Video Export", JiggleVideoExportCompatibility.Status);
            StatRow("FleshSqueeze", JiggleFleshSqueezeCompatibility.Diagnostic());
        }

        private void DrawDebug()
        {
            Section(T("\u8c03\u8bd5\u4e0e\u8bca\u65ad", "Diagnostics"),
                T("\u7d2b\u8272\u7ebf\u4e3a\u6a21\u62df\u4f4d\u7f6e\uff0c\u7eff\u8272\u7ebf\u4e3a\u52a8\u753b\u53c2\u8003\u3002",
                  "Purple lines show simulation; green lines show the animated reference."));
            ShowDebugOverlay = GUILayout.Toggle(ShowDebugOverlay,
                T("\u663e\u793a\u7c92\u5b50\u548c\u8fde\u63a5", "Show particles and links"));
            GUILayout.BeginHorizontal();
            JiggleDebugOverlay.ShowAnimated = GUILayout.Toggle(JiggleDebugOverlay.ShowAnimated,
                T("\u52a8\u753b\u76ee\u6807", "Animated target"), GUILayout.Width(110f));
            JiggleDebugOverlay.ShowSimulation = GUILayout.Toggle(JiggleDebugOverlay.ShowSimulation,
                T("\u6a21\u62df\u4f4d\u7f6e", "Simulated"), GUILayout.Width(100f));
            JiggleDebugOverlay.ShowWorking = GUILayout.Toggle(JiggleDebugOverlay.ShowWorking,
                T("\u6c42\u89e3\u4e2d\u95f4\u4f4d\u7f6e", "Working"), GUILayout.Width(110f));
            JiggleDebugOverlay.ShowLinks = GUILayout.Toggle(JiggleDebugOverlay.ShowLinks,
                T("\u7ea6\u675f\u8fde\u7ebf", "Constraint links"), GUILayout.Width(120f));
            GUILayout.EndHorizontal();
            JiggleDebugOverlay.ShowRadius = GUILayout.Toggle(JiggleDebugOverlay.ShowRadius,
                T("\u663e\u793a\u78b0\u649e\u534a\u5f84", "Show collision radius"));
            GUILayout.BeginVertical(_styles.DetailPanel);
            GUILayout.Label(T("Debug \u56fe\u4f8b", "Debug legend"), _styles.SectionTitle);
            DebugLegendRow(T("\u7eff\u8272", "Green"), T("\u52a8\u753b\u76ee\u6807 Pose / \u539f\u59cb\u9aa8\u9abc\u53c2\u8003", "Animated target Pose / source bone reference"), new Color(0.25f, 0.95f, 0.45f));
            DebugLegendRow(T("\u7d2b\u8272", "Magenta"), T("\u6a21\u62df\u7c92\u5b50 Position\uff1b\u7ea2\u8272\u8868\u793a\u53d1\u751f\u78b0\u649e", "Simulated particle Position; red means collision"), new Color(0.9f, 0.25f, 0.95f));
            DebugLegendRow(T("\u6a59\u8272", "Orange"), T("\u672c\u6b21\u6c42\u89e3 Working \u4e2d\u95f4\u4f4d\u7f6e\u548c\u78b0\u649e\u534a\u5f84", "Solver Working position and collision radius"), new Color(1f, 0.65f, 0.2f));
            DebugLegendRow(T("\u84dd\u8272", "Blue"), T("\u52a8\u753b\u9aa8\u9abc\u539f\u70b9\u5230\u8f93\u51fa\u9aa8\u9abc\u539f\u70b9\u7684\u4f4d\u79fb", "Animated bone origin to output bone origin delta"), new Color(0.35f, 0.65f, 1f));
            GUILayout.EndVertical();
            GUILayout.Label("Scene data: V6", _styles.SuccessLabel);
            GUILayout.Label(T("\u59ff\u6001\u65f6\u5e8f\u94a9\u5b50: ", "Pose timing hooks: ") + JigglePoseTimingHooks.PatchedCount,
                JigglePoseTimingHooks.PatchedCount > 0 ? _styles.SuccessLabel : _styles.WarningLabel);
            GUILayout.Label(_runtime.Status, _styles.MutedLabel);
            JiggleCharacterBinding selected = _runtime.SelectedCharacter;
            if (selected != null)
            {
                GUILayout.Label(T("\u91c7\u6837: ", "Sampling: ") + selected.SamplingStage, _styles.MutedLabel);
                GUILayout.Label(T("\u7c92\u5b50: ", "Particles: ") + selected.Particles.Count
                    + " | " + T("\u6fc0\u6d3b renderer: ", "active renderers: ") + selected.Renderers.Count, _styles.MutedLabel);
                if (!string.IsNullOrEmpty(_selectedBone))
                {
                    JiggleBoneCatalogEntry selectedEntry;
                    Transform selectedTransform = selected.TryGetBoneCatalogEntry(_selectedBone, out selectedEntry)
                        ? selectedEntry.Transform : null;
                    JiggleParticle selectedParticle;
                    if (selected.TryGetParticle(selectedTransform, out selectedParticle) && selectedParticle != null)
                    {
                        GUILayout.BeginVertical(_styles.DetailPanel);
                        GUILayout.Label(T("\u5f53\u524d\u7c92\u5b50", "Selected particle") + ": " + JiggleStudioAdapter.ShortName(_selectedBone, selectedTransform), _styles.SectionTitle);
                        GUILayout.Label(T("\u7c7b\u578b: ", "Type: ") + selectedParticle.ParticleType
                            + " | " + T("\u6a21\u5f0f: ", "Mode: ") + selectedParticle.Mode
                            + " | " + T("\u7236\u7c92\u5b50: ", "Parent: ")
                            + (selectedParticle.Parent != null && selectedParticle.Parent.Bone != null
                                ? JiggleStudioAdapter.ShortName(selectedParticle.Parent.Bone.name, selectedParticle.Parent.Bone) : "-") , _styles.MutedLabel);
                        StatRow(T("\u52a8\u753b\u76ee\u6807 Pose", "Animated target Pose"), FormatVector(selectedParticle.Pose));
                        StatRow(T("\u6a21\u62df\u4f4d\u7f6e Position", "Simulated Position"), FormatVector(selectedParticle.Position));
                        StatRow(T("\u6c42\u89e3\u4e2d\u95f4 Working", "Solver Working"), FormatVector(selectedParticle.Working));
                        StatRow(T("\u76ee\u6807\u5230\u6a21\u62df\u504f\u79fb", "Target to simulated offset"), FormatVector(selectedParticle.Position - selectedParticle.Pose));
                        GUILayout.EndVertical();
                    }
                }
                if (!string.IsNullOrEmpty(selected.LastResetReason))
                    GUILayout.Label(selected.LastResetReason, _styles.WarningLabel);
                if (!string.IsNullOrEmpty(selected.LastError))
                    GUILayout.Label(selected.LastError, _styles.WarningLabel);
            }
            if (!string.IsNullOrEmpty(_runtime.Performance.LastError))
                GUILayout.Label(_runtime.Performance.LastError, _styles.WarningLabel);
            if (!_confirmClear)
            {
                if (GUILayout.Button(T("\u6e05\u7406\u5168\u90e8\u8fd0\u884c\u65f6\u5bf9\u8c61", "Clear runtime objects"), _styles.DangerButton, GUILayout.Width(190f)))
                    _confirmClear = true;
            }
            else
            {
                GUILayout.Label(T("\u5c06\u6062\u590d\u539f Renderer \u5e76\u5220\u9664 proxy\u3002",
                    "Original renderers will be restored and proxies removed."), _styles.WarningLabel);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(T("\u786e\u8ba4\u6e05\u7406", "Confirm clear"), _styles.DangerButton, GUILayout.Width(110f)))
                {
                    _runtime.Clear();
                    _confirmClear = false;
                }
                if (GUILayout.Button(T("\u53d6\u6d88", "Cancel"), GUILayout.Width(70f)))
                    _confirmClear = false;
                GUILayout.EndHorizontal();
            }
        }

        private void EnsureBoneContext(JiggleCharacterBinding character)
        {
            if (character == null)
                return;
            bool characterChanged = _boneSelectionCharacterId != character.StudioObjectId;
            bool catalogChanged = _boneContextRevision != character.BoneCatalogRevision;
            if (!characterChanged && !catalogChanged)
                return;
            if (characterChanged)
            {
                _boneSelectionCharacterId = character.StudioObjectId;
                _selectedBones.Clear();
                _selectedBone = string.Empty;
                _draftBone = string.Empty;
                _parameterDraft = null;
            }
            _boneContextRevision = character.BoneCatalogRevision;
            _visibleBoneRevision = -1;
            _selectedBones.RemoveWhere(delegate(string path)
            {
                JiggleBoneCatalogEntry ignored;
                return !character.TryGetBoneCatalogEntry(path, out ignored);
            });
            JiggleBoneCatalogEntry selectedEntry;
            if (!string.IsNullOrEmpty(_selectedBone)
                && !character.TryGetBoneCatalogEntry(_selectedBone, out selectedEntry))
            {
                _selectedBone = string.Empty;
                _draftBone = string.Empty;
                _parameterDraft = null;
            }
        }

        private void RefreshVisibleBones(JiggleCharacterBinding character)
        {
            if (character == null)
                return;
            if (_visibleBoneRevision == character.BoneCatalogRevision
                && string.Equals(_visibleBoneFilter, _boneFilter, StringComparison.Ordinal)
                && _visibleOnlyEnabledBones == _onlyEnabledBones)
                return;

            _visibleBones.Clear();
            IList<JiggleBoneCatalogEntry> catalog = character.BoneCatalog;
            for (int i = 0; i < catalog.Count; i++)
            {
                JiggleBoneCatalogEntry entry = catalog[i];
                if (entry == null || entry.Transform == null)
                    continue;
                if (!string.IsNullOrEmpty(_boneFilter)
                    && entry.ShortName.IndexOf(_boneFilter, StringComparison.OrdinalIgnoreCase) < 0
                    && entry.Path.IndexOf(_boneFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                JiggleBoneSettings settings;
                if (_onlyEnabledBones
                    && (!character.TryGetBoneSettings(entry.Path, out settings) || !settings.Enabled))
                    continue;
                _visibleBones.Add(entry);
            }
            _visibleBoneRevision = character.BoneCatalogRevision;
            _visibleBoneFilter = _boneFilter;
            _visibleOnlyEnabledBones = _onlyEnabledBones;
            float maxScroll = Mathf.Max(0f, _visibleBones.Count * BoneRowPitch - Mathf.Max(260f, Rect.height - 250f));
            _boneScroll.y = Mathf.Min(_boneScroll.y, maxScroll);
        }

        private void ActivateBone(JiggleCharacterBinding character, string path)
        {
            _selectedBone = path ?? string.Empty;
            LoadParameterDraft(character, _selectedBone);
        }

        private void LoadParameterDraft(JiggleCharacterBinding character, string path)
        {
            JiggleBoneSettings source = character != null ? character.GetBoneSettings(path) : null;
            _parameterDraft = source != null
                ? JiggleBoneParameterData.FromSettings(source).ToSettings()
                : null;
            _draftBone = source != null ? path : string.Empty;
        }

        private void InvertVisibleSelection()
        {
            for (int i = 0; i < _visibleBones.Count; i++)
            {
                string path = _visibleBones[i].Path;
                if (!_selectedBones.Remove(path))
                    _selectedBones.Add(path);
            }
        }

        private List<string> GetSelectedBonePaths()
        {
            List<string> result = new List<string>(_selectedBones);
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private void SetSelectedBonesEnabled(JiggleCharacterBinding character, bool enabled)
        {
            string error;
            if (!character.TrySetBonesEnabled(GetSelectedBonePaths(), enabled, out error))
            {
                _runtime.Status = error;
                return;
            }
            if (!string.IsNullOrEmpty(_selectedBone))
                LoadParameterDraft(character, _selectedBone);
            _runtime.Status = enabled
                ? T("\u5df2\u6279\u91cf\u542f\u7528\u9009\u4e2d\u9aa8\u9abc\u3002", "Selected bones enabled.")
                : T("\u5df2\u6279\u91cf\u7981\u7528\u9009\u4e2d\u9aa8\u9abc\u3002", "Selected bones disabled.");
        }

        private void ApplySettings(JiggleCharacterBinding character, IList<string> targets, JiggleBoneSettings settings, string success)
        {
            if (character == null || settings == null)
                return;
            string error;
            if (!character.TryApplyBoneSettings(targets, settings, out error))
            {
                _runtime.Status = error;
                return;
            }
            bool activeChanged = false;
            for (int i = 0; targets != null && i < targets.Count; i++)
            {
                if (targets[i] == _selectedBone)
                {
                    activeChanged = true;
                    break;
                }
            }
            if (activeChanged)
                LoadParameterDraft(character, _selectedBone);
            _runtime.Status = success;
        }

        private void DrawExternalPresets(JiggleCharacterBinding character)
        {
            GUILayout.Space(14f);
            Section(T("\u5916\u90e8\u9aa8\u9abc\u9884\u8bbe", "External bone presets"),
                T("\u9884\u8bbe\u5305\u542b\u7269\u7406\u3001Connected\u3001Inherit Rotation \u548c\u5b8c\u6574 Tail \u8bbe\u7f6e\u3002",
                  "Presets include physics, Connected, Inherit Rotation, and complete tail settings."));
            GUILayout.Label(new GUIContent(T("\u9884\u8bbe\u76ee\u5f55", "Preset directory"), JiggleBonePresetManager.DirectoryPath), _styles.MutedLabel);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("\u6587\u4ef6\u540d", "File name"), GUILayout.Width(90f));
            _presetFileName = GUILayout.TextField(_presetFileName, GUILayout.Width(180f));
            GUILayout.Label(T("\u663e\u793a\u540d", "Display name"), GUILayout.Width(90f));
            _presetDisplayName = GUILayout.TextField(_presetDisplayName, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("\u63cf\u8ff0", "Description"), GUILayout.Width(90f));
            _presetDescription = GUILayout.TextField(_presetDescription, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (!_confirmPresetOverwrite)
            {
                if (GUILayout.Button(T("\u4fdd\u5b58\u5f53\u524d\u8349\u7a3f", "Save draft"), _styles.PrimaryButton, GUILayout.Width(130f)))
                {
                    if (JiggleBonePresetManager.Exists(_presetFileName))
                        _confirmPresetOverwrite = true;
                    else
                        SavePreset(false);
                }
            }
            else
            {
                if (GUILayout.Button(T("\u786e\u8ba4\u8986\u76d6", "Confirm overwrite"), _styles.DangerButton, GUILayout.Width(130f)))
                {
                    SavePreset(true);
                    _confirmPresetOverwrite = false;
                }
                if (GUILayout.Button(T("\u53d6\u6d88", "Cancel"), GUILayout.Width(70f)))
                    _confirmPresetOverwrite = false;
            }
            if (GUILayout.Button(T("\u5237\u65b0", "Refresh"), GUILayout.Width(80f)))
                RefreshPresets(null);
            GUILayout.EndHorizontal();

            _presetScroll = GUILayout.BeginScrollView(_presetScroll, GUILayout.Height(120f));
            for (int i = 0; i < _presetInfos.Count; i++)
            {
                JiggleBonePresetInfo info = _presetInfos[i];
                GUILayout.BeginHorizontal(i == _selectedPresetIndex ? _styles.RowSelected : _styles.Row);
                if (GUILayout.Button(new GUIContent(info.Name, info.FileName),
                    i == _selectedPresetIndex ? _styles.NavSelected : _styles.NavButton,
                    GUILayout.ExpandWidth(true), GUILayout.Height(26f)))
                    SelectPreset(i);
                GUILayout.Label(info.IsValid ? "OK" : "Invalid",
                    info.IsValid ? _styles.SuccessLabel : _styles.WarningLabel, GUILayout.Width(58f));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            JiggleBonePresetInfo selected = _selectedPresetIndex >= 0 && _selectedPresetIndex < _presetInfos.Count
                ? _presetInfos[_selectedPresetIndex] : null;
            if (selected != null)
                GUILayout.Label(selected.IsValid ? selected.Description : selected.Error,
                    selected.IsValid ? _styles.MutedLabel : _styles.WarningLabel);
            GUI.enabled = selected != null && selected.IsValid;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("\u8f7d\u5165\u8349\u7a3f", "Load draft"), GUILayout.Width(110f)))
                LoadPresetDraft(selected.FileName);
            if (GUILayout.Button(T("\u5e94\u7528\u5230\u5f53\u524d", "Apply active"), _styles.PrimaryButton, GUILayout.Width(120f)))
                ApplyPresetFile(character, selected.FileName, new[] { _selectedBone });
            GUI.enabled = selected != null && selected.IsValid && _selectedBones.Count > 0;
            if (GUILayout.Button(T("\u5e94\u7528\u5230\u5df2\u9009", "Apply selected"), GUILayout.Width(130f)))
                ApplyPresetFile(character, selected.FileName, GetSelectedBonePaths());
            GUI.enabled = selected != null;
            if (!_confirmPresetDelete)
            {
                if (GUILayout.Button(T("\u5220\u9664", "Delete"), _styles.DangerButton, GUILayout.Width(80f)))
                    _confirmPresetDelete = true;
            }
            else
            {
                if (GUILayout.Button(T("\u786e\u8ba4\u5220\u9664", "Confirm delete"), _styles.DangerButton, GUILayout.Width(110f)))
                {
                    DeleteSelectedPreset();
                    _confirmPresetDelete = false;
                }
                if (GUILayout.Button(T("\u53d6\u6d88", "Cancel"), GUILayout.Width(70f)))
                    _confirmPresetDelete = false;
            }
            GUILayout.EndHorizontal();
            GUI.enabled = true;
        }

        private void SavePreset(bool overwrite)
        {
            if (_parameterDraft == null)
            {
                _runtime.Status = "No parameter draft is active.";
                return;
            }
            string error;
            if (!JiggleBonePresetManager.Save(
                _presetFileName, _presetDisplayName, _presetDescription, _parameterDraft, overwrite, out error))
            {
                _runtime.Status = error ?? "No parameter draft is active.";
                return;
            }
            string selectedFile = _presetFileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? _presetFileName : _presetFileName + ".json";
            RefreshPresets(selectedFile);
            _runtime.Status = T("\u9884\u8bbe\u5df2\u4fdd\u5b58\u3002", "Preset saved.");
        }

        private void LoadPresetDraft(string fileName)
        {
            JiggleBoneParameterPreset preset;
            JiggleBoneSettings settings;
            string error;
            if (!JiggleBonePresetManager.Load(fileName, out preset, out settings, out error))
            {
                _runtime.Status = error;
                return;
            }
            _parameterDraft = settings;
            _draftBone = _selectedBone;
            _runtime.Status = T("\u9884\u8bbe\u5df2\u8f7d\u5165\u8349\u7a3f\u3002", "Preset loaded into the draft.");
        }

        private void ApplyPresetFile(JiggleCharacterBinding character, string fileName, IList<string> targets)
        {
            JiggleBoneParameterPreset preset;
            JiggleBoneSettings settings;
            string error;
            if (!JiggleBonePresetManager.Load(fileName, out preset, out settings, out error))
            {
                _runtime.Status = error;
                return;
            }
            ApplySettings(character, targets, settings, T("\u5916\u90e8\u9884\u8bbe\u5df2\u5e94\u7528\u3002", "External preset applied."));
        }

        private void DeleteSelectedPreset()
        {
            if (_selectedPresetIndex < 0 || _selectedPresetIndex >= _presetInfos.Count)
                return;
            string error;
            if (!JiggleBonePresetManager.Delete(_presetInfos[_selectedPresetIndex].FileName, out error))
            {
                _runtime.Status = error;
                return;
            }
            RefreshPresets(null);
            _runtime.Status = T("\u9884\u8bbe\u5df2\u5220\u9664\u3002", "Preset deleted.");
        }

        private void RefreshPresets(string preferredFile)
        {
            string current = preferredFile;
            if (current == null && _selectedPresetIndex >= 0 && _selectedPresetIndex < _presetInfos.Count)
                current = _presetInfos[_selectedPresetIndex].FileName;
            string error;
            if (!JiggleBonePresetManager.GetPresetInfos(_presetInfos, out error))
            {
                _runtime.Status = error;
                _selectedPresetIndex = -1;
                return;
            }
            _selectedPresetIndex = -1;
            for (int i = 0; i < _presetInfos.Count; i++)
            {
                if (!string.IsNullOrEmpty(current)
                    && string.Equals(_presetInfos[i].FileName, current, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedPresetIndex = i;
                    break;
                }
            }
            if (_selectedPresetIndex < 0 && _presetInfos.Count > 0)
                _selectedPresetIndex = 0;
        }

        private void SelectPreset(int index)
        {
            if (index < 0 || index >= _presetInfos.Count)
                return;
            _selectedPresetIndex = index;
            JiggleBonePresetInfo info = _presetInfos[index];
            _presetFileName = info.FileName;
            _presetDisplayName = info.Name;
            _presetDescription = info.Description;
            _confirmPresetDelete = false;
            _confirmPresetOverwrite = false;
        }

        private JiggleCharacterBinding RequireCharacter()
        {
            JiggleCharacterBinding character = _runtime.SelectedCharacter;
            if (character == null)
                GUILayout.Label(T("\u8bf7\u5148\u626b\u63cf\u5e76\u9009\u62e9\u89d2\u8272\u3002", "Scan and select a character first."), _styles.WarningLabel);
            return character;
        }

        private void DrawFooter()
        {
            GUILayout.BeginHorizontal(_styles.Footer, GUILayout.Height(32f));
            GUILayout.Label(_runtime.Status, _styles.MutedLabel, GUILayout.ExpandWidth(true));
            GUILayout.Label(string.IsNullOrEmpty(_runtime.Performance.LastError) ? T("\u5c31\u7eea", "Ready") : T("\u9519\u8bef", "Error"),
                string.IsNullOrEmpty(_runtime.Performance.LastError) ? _styles.SuccessLabel : _styles.WarningLabel,
                GUILayout.Width(72f));
            GUILayout.EndHorizontal();
        }

        private void Section(string title, string description)
        {
            GUILayout.Label(title, _styles.SectionTitle);
            GUILayout.Label(description, _styles.MutedLabel);
            GUILayout.Space(8f);
        }

        private void Metric(string label, float value, Color color)
        {
            GUILayout.BeginHorizontal(_styles.Row);
            GUILayout.Label(label, GUILayout.Width(160f));
            Color previous = GUI.color;
            GUI.color = color;
            GUILayout.HorizontalSlider(Mathf.Clamp01(value / 8f), 0f, 1f, GUILayout.ExpandWidth(true));
            GUI.color = previous;
            GUILayout.Label(value.ToString("0.000") + " ms", GUILayout.Width(86f));
            GUILayout.EndHorizontal();
        }

        private void StatRow(string label, string value)
        {
            GUILayout.BeginHorizontal(_styles.Row);
            GUILayout.Label(label);
            GUILayout.FlexibleSpace();
            GUILayout.Label(value, _styles.SuccessLabel);
            GUILayout.EndHorizontal();
        }

        private void DebugLegendRow(string label, string description, Color color)
        {
            GUILayout.BeginHorizontal();
            Color previous = GUI.color;
            GUI.color = color;
            GUILayout.Label("*", GUILayout.Width(18f));
            GUI.color = previous;
            GUILayout.Label(label, _styles.MutedLabel, GUILayout.Width(70f));
            GUILayout.Label(description, _styles.MutedLabel, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        private static string FormatVector(Vector3 value)
        {
            return "(" + value.x.ToString("0.000") + ", " + value.y.ToString("0.000") + ", " + value.z.ToString("0.000") + ")";
        }

        private static string RendererDuplicateBadge(JiggleCharacterBinding character, int rendererIndex)
        {
            if (character == null || rendererIndex < 0 || rendererIndex >= character.Renderers.Count)
                return string.Empty;
            string name = character.Renderers[rendererIndex].ShortName;
            int total = 0;
            int ordinal = 0;
            for (int i = 0; i < character.Renderers.Count; i++)
            {
                if (!string.Equals(character.Renderers[i].ShortName, name, StringComparison.Ordinal))
                    continue;
                total++;
                if (i <= rendererIndex)
                    ordinal++;
            }
            return total > 1 ? "  #" + ordinal : string.Empty;
        }

        private float SliderField(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(150f));
            float next = GUILayout.HorizontalSlider(value, min, max, GUILayout.ExpandWidth(true));
            string text = GUILayout.TextField(next.ToString("0.###"), GUILayout.Width(64f));
            float parsed;
            if (float.TryParse(text, out parsed))
                next = Mathf.Clamp(parsed, min, max);
            GUILayout.EndHorizontal();
            return next;
        }

        private int IntField(string label, int value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(150f));
            string text = GUILayout.TextField(value.ToString(), GUILayout.Width(120f));
            int parsed;
            if (int.TryParse(text, out parsed))
                value = parsed;
            GUILayout.EndHorizontal();
            return value;
        }

        private void ApplyPerformancePreset(JigglePerformancePreset preset)
        {
            JiggleCharacterBinding character = _runtime.SelectedCharacter;
            if (character == null)
                return;
            character.BlenderSimulationRate = preset == JigglePerformancePreset.LowCpu
                ? JiggleFrameRate.Hz30
                : JiggleFrameRate.Hz60;
            character.RendererOutputRate = preset == JigglePerformancePreset.Quality
                ? JiggleFrameRate.Hz60
                : JiggleFrameRate.Hz30;
            for (int i = 0; i < character.Renderers.Count; i++)
            {
                JiggleRendererSettings settings = character.Renderers[i].Settings;
                if (preset == JigglePerformancePreset.Quality)
                {
                    settings.RecalculateNormals = false;
                }
                else if (preset == JigglePerformancePreset.LowCpu)
                {
                    settings.RenderMode = JiggleRenderMode.FastRig;
                    settings.RecalculateNormals = false;
                }
                else
                {
                    settings.RenderMode = JiggleRenderMode.Auto;
                    settings.RecalculateNormals = false;
                }
            }
            character.Rebuild();
            _runtime.Status = T("\u5df2\u5e94\u7528\u6027\u80fd\u9884\u8bbe\u3002", "Performance preset applied.");
        }

        private static void ApplyPreset(JiggleBoneSettings settings, int preset)
        {
            if (preset == 0)
            {
                settings.AngleElasticity = 0.35f;
                settings.LengthElasticity = 0.65f;
                settings.AirDrag = 0f;
                settings.Friction = 0.08f;
            }
            else if (preset == 1)
            {
                settings.AngleElasticity = 0.6f;
                settings.LengthElasticity = 0.8f;
                settings.AirDrag = 0f;
                settings.Friction = 0.1f;
            }
            else
            {
                settings.AngleElasticity = 0.85f;
                settings.LengthElasticity = 1f;
                settings.AirDrag = 0.2f;
                settings.Friction = 0.35f;
            }
        }

        private static int RateIndex(JiggleFrameRate rate)
        {
            return rate == JiggleFrameRate.Hz60 ? 0 : rate == JiggleFrameRate.Hz30 ? 1 : 2;
        }

        private static JiggleFrameRate RateFromIndex(int index)
        {
            return index == 0 ? JiggleFrameRate.Hz60 : index == 1 ? JiggleFrameRate.Hz30 : JiggleFrameRate.Hz20;
        }

        private string T(string chinese, string english)
        {
            return Chinese ? chinese : english;
        }

        private void HandleResize(Vector2 mouse)
        {
            Rect handle = new Rect(Rect.xMax - 18f, Rect.yMax - 18f, 18f, 18f);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && handle.Contains(mouse))
            {
                _resizing = true;
                _resizeStart = mouse;
                _resizeSize = Rect.size;
                Event.current.Use();
            }
            if (_resizing)
            {
                if (Input.GetMouseButton(0))
                {
                    Vector2 delta = mouse - _resizeStart;
                    Rect.width = Mathf.Clamp(_resizeSize.x + delta.x, 720f, Screen.width - 20f);
                    Rect.height = Mathf.Clamp(_resizeSize.y + delta.y, 520f, Screen.height - 20f);
                }
                else
                {
                    _resizing = false;
                }
            }
        }
    }
}
