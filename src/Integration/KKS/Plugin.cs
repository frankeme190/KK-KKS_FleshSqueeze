using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using FleshSqueeze.Runtime;
using FleshSqueeze.Persistence;
using FleshSqueeze.UI;
using FleshSqueeze.Backends;
using KKAPI.Chara;
using KKAPI.Maker;
using KKAPI.Studio.SaveLoad;
using KKAPI.Maker.UI;
#if KK
using KKAPI.Studio.UI;
#else
using KKAPI.Studio.UI.Toolbars;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FleshSqueeze.Integration.KKS
{
    [BepInPlugin(Guid, "FleshSqueeze", "0.1.0")]
    [BepInDependency("marco.kkapi")]
    [BepInDependency("com.bepis.bepinex.extendedsave")]
    public sealed class Plugin : BaseUnityPlugin
    {
#if KK
        public const string Guid = "fleshsqueeze.kk";
#else
        public const string Guid = "fleshsqueeze.kks";
#endif
        public static Plugin Instance;
        public Engine Engine;
        public Store Store;
        public EditorWindow Window;
        public ConfigEntry<KeyboardShortcut> Toggle, Undo, Redo, Larger, Smaller, Cancel, SampleWeight, AdjustRadius, AdjustStrength;
        public ConfigEntry<KeyboardShortcut> RedoAlternate;
        public ConfigEntry<KeyboardShortcut>[] ToolKeys;
        public ConfigEntry<float> Scale, Width, Height, X, Y;
        public ConfigEntry<bool> Global;
        public ConfigEntry<bool> UseGpu;
        public ConfigEntry<bool> DeferPaintUpdates;
        public ConfigEntry<bool> LiveParameterPreview;
        public ConfigEntry<bool> AuthorThrough, CursorThrough;
        public ConfigEntry<string> InspectorCards;
        bool gpuPreference;
        AssetBundle gpuBundle;
        public ConfigEntry<int> Workers;
        public ConfigEntry<int> HistoryMemoryMiB;
        public ConfigEntry<int> SubdivisionMemoryMiB;
        int frame = -1;
        readonly Queue<KeyValuePair<int, Action>> commands = new Queue<KeyValuePair<int, Action>>();
        MakerCategory category;
#if KK
        ToolbarButton studioButton;
#else
        SimpleToolbarButton studioButton;
#endif
        Texture2D icon;
        HarmonyLib.Harmony harmony;
        global::Studio.TreeNodeCtrl workspaceTree;
        public void Queue(Action action)
        {
            commands.Enqueue(new KeyValuePair<int, Action>(Engine.Generation, action));
        }

        sealed class ExportLink
        {
            public WeakReference File, Actor;
        }
        readonly List<ExportLink> exportLinks = new List<ExportLink>();
        CharacterController ExportActor(ChaFile file)
        {
            if (file == null || global::Studio.Studio.Instance == null)
                return null;
            foreach (var obj in global::Studio.Studio.Instance.dicObjectCtrl.Values)
            {
                var actor = obj as global::Studio.OCIChar;
                if (actor != null && actor.charInfo != null && ReferenceEquals(actor.charInfo.chaFile, file))
                    return actor.charInfo.GetComponent<CharacterController>();
            }
            var link = exportLinks.Find(x => ReferenceEquals(x.File.Target, file));
            return link == null ? null : link.Actor.Target as CharacterController;
        }

        void TryAssemblyLog()
        {
            try
            {
                var path = typeof(Plugin).Assembly.Location;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    Logger.LogInfo(path + " sha256=" + BitConverter.ToString(sha.ComputeHash(System.IO.File.ReadAllBytes(path))).Replace("-", ""));
            }
            catch (Exception ex) { Logger.LogWarning(ex.Message); }
        }

        void CopyCard(ChaFile destination, ChaFile source)
        {
            var data = ExtensibleSaveFormat.ExtendedSave.GetExtendedDataById(source, Core.DataIdentity.ExtendedDataId);
            ExtensibleSaveFormat.ExtendedSave.SetExtendedDataById(destination, Core.DataIdentity.ExtendedDataId, data);
            if (!KKAPI.Studio.StudioAPI.InsideStudio)
                return;
            var actor = ExportActor(source);
            exportLinks.RemoveAll(x => !x.File.IsAlive || !x.Actor.IsAlive || ReferenceEquals(x.File.Target, destination));
            if (actor != null)
                exportLinks.Add(new ExportLink { File = new WeakReference(destination), Actor = new WeakReference(actor) });
        }

        void SaveStudioCard(ChaFile file)
        {
            if (!KKAPI.Studio.StudioAPI.InsideStudio)
                return;
            Try(() =>
            {
                var actor = ExportActor(file);
                if (actor == null || !actor.Loaded)
                {
                    Store.Trace("Studio export unresolved, kept existing payload");
                    return;
                }
                Store.FlushLoads();
                Window.FlushAuthorEdits();
                var owner = Catalog.CharacterOwner(actor.GetComponent<ChaControl>());
                Store.RequireReadable(owner);
                var snapshot = Store.Character(owner);
                ExtensibleSaveFormat.ExtendedSave.SetExtendedDataById(file, Core.DataIdentity.ExtendedDataId, Store.Pack(snapshot));
                actor.RememberCard(file);
                Store.RecordSave("character", owner, snapshot);
            });
        }

        void Awake()
        {
#if KK
            // Resolve the old Mono JSON reader on the host thread before card
            // callbacks ask worker threads to deserialize their first payload.
            Core.DocumentCodec.Decode(Core.DocumentCodec.Encode(new Core.DocumentState()));
#endif
            Instance = this;
            TryAssemblyLog();
            Engine = new Engine();
            Engine.Catalog.SetDiscovery(new Transform[0]);
            Engine.Catalog.PersistentAnchor = transform;
            Store = new Store(Engine) { RecoveryDirectory = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "FleshSqueeze/Recovery") };
            Toggle = Config.Bind("Shortcuts", "Toggle", new KeyboardShortcut(KeyCode.F8));
            Undo = Config.Bind("Shortcuts", "Undo", new KeyboardShortcut(KeyCode.Z, KeyCode.LeftControl));
            Redo = Config.Bind("Shortcuts", "Redo", new KeyboardShortcut(KeyCode.Y, KeyCode.LeftControl));
            SampleWeight = Config.Bind("Shortcuts", "SampleWeight", new KeyboardShortcut(KeyCode.S));
            AdjustRadius = Config.Bind("Shortcuts", "BrushRadius", new KeyboardShortcut(KeyCode.F));
            AdjustStrength = Config.Bind("Shortcuts", "BrushStrength", new KeyboardShortcut(KeyCode.F, KeyCode.LeftShift));
            Larger = Config.Bind("Shortcuts", "Larger", new KeyboardShortcut(KeyCode.RightBracket));
            Smaller = Config.Bind("Shortcuts", "Smaller", new KeyboardShortcut(KeyCode.LeftBracket));
            Cancel = Config.Bind("Shortcuts", "Cancel", new KeyboardShortcut(KeyCode.Escape));
            RedoAlternate = Config.Bind("Shortcuts", "RedoAlternate", new KeyboardShortcut(KeyCode.Z, KeyCode.LeftControl, KeyCode.LeftShift));
            ToolKeys = new ConfigEntry<KeyboardShortcut>[4];
            for (int i = 0; i < 4; i++)
                ToolKeys[i] = Config.Bind("Shortcuts", "Tool" + i, new KeyboardShortcut(KeyCode.Alpha1 + i));
            Scale = Config.Bind("Window", "Scale", 1f);
            Width = Config.Bind("Window", "Width", 1080f);
            Height = Config.Bind("Window", "Height", 740f);
            X = Config.Bind("Window", "X", 30f);
            Y = Config.Bind("Window", "Y", 60f);
            Global = Config.Bind("Runtime", "Enabled", true);
            Workers = Config.Bind("Runtime", "Workers", Math.Min(6, Environment.ProcessorCount));
            Engine.Workers = Math.Max(1, Math.Min(16, Workers.Value));
            Engine.Enabled = Global.Value;
            UseGpu = Config.Bind("Runtime", "UseGpu", true, "Use the validated compute backend; fall back to the exact CPU backend if unavailable.");
            DeferPaintUpdates = Config.Bind("Authoring", "DeferPaintUpdates", true, "Legacy storage key: true means the editor's Realtime deformation toggle is OFF (default). False enables deformation updates while dragging; weights and cursor previews always update. Independent of character animation.");
            LiveParameterPreview = Config.Bind("Authoring", "LiveParameterPreview", false, "Apply expensive numeric changes while dragging. Default false commits on release; draft values and undo remain editable.");
            AuthorThrough = Config.Bind("Authoring", "AuthorThrough", true, "Display active editing meshes through other objects while preserving self/group occlusion. Preview only; independent of through-selection.");
            CursorThrough = Config.Bind("Authoring", "CursorThrough", true, "Keep the author brush ring and depth guides visible through scene objects. Preview only; does not change picking or influence.");
            InspectorCards = Config.Bind("Window", "InspectorCards", "", "Local expanded/collapsed inspector cards by page. Does not modify character or scene data.");
            gpuPreference = UseGpu.Value;
            Window = new EditorWindow(this);
            MeshInterop.PreparePhysics = () => Try(Window.Paint.Freeze);
            MeshInterop.EvaluateFrame = EvaluatePreparedFrame;
            MeshInterop.PresentationComplete = () => Try(Engine.RefreshPresentation);
            ConfigureGpu();
            HistoryMemoryMiB = Config.Bind("Authoring", "HistoryMemoryMiB", 256, "Undo memory budget in MiB; recovery backups are retained independently.");
            SubdivisionMemoryMiB = Config.Bind("Authoring", "SubdivisionMemoryMiB", 1024, "Combined estimated resident mesh, field, history and subdivision candidate budget in MiB; rejection leaves original meshes intact. This is an estimate, not total process memory.");
            harmony = new HarmonyLib.Harmony(Guid);
            PauseHooks.Install(harmony);
            var visibility = HarmonyLib.AccessTools.Method(typeof(global::Studio.TreeNodeObject), "SetVisible");
            if (visibility != null)
                harmony.Patch(visibility, postfix: new HarmonyLib.HarmonyMethod(typeof(Plugin), nameof(WorkspaceVisibility)));
            foreach (var method in HarmonyLib.AccessTools.GetDeclaredMethods(typeof(ChaControl)))
                if (method.Name == "SetClothesState" || method.Name == "SetAccessoryState")
                    harmony.Patch(method, postfix: new HarmonyLib.HarmonyMethod(typeof(Plugin), nameof(WorkspaceVisibility)));
            var addItem = HarmonyLib.AccessTools.TypeByName("Studio.AddObjectItem");
            if (addItem != null)
                foreach (var method in HarmonyLib.AccessTools.GetDeclaredMethods(addItem))
                    if (method.Name == "Load" || method.Name == "Add")
                        harmony.Patch(method, postfix: new HarmonyLib.HarmonyMethod(typeof(Plugin), nameof(ItemLoaded)));
            CharacterApi.RegisterExtraBehaviour<CharacterController>(Core.DataIdentity.ExtendedDataId, CopyCard);
            ExtensibleSaveFormat.ExtendedSave.CardBeingSaved += SaveStudioCard;
            StudioSaveLoadApi.RegisterExtraBehaviour<SceneController>(Core.DataIdentity.ExtendedDataId);
#if !KK
            ExtensibleSaveFormat.ExtendedSave.CardBeingImported += CardImported;
#endif
            MakerAPI.RegisterCustomSubCategories += MakerCategories;
            MakerAPI.MakerBaseLoaded += MakerLoaded;
            MakerAPI.MakerExiting += MakerExit;
            Camera.onPreCull += BeforeCamera;
            Camera.onPostRender += AfterCamera;
            SceneManager.sceneLoaded += SceneLoaded;
            SceneManager.sceneUnloaded += SceneUnloaded;
            if (KKAPI.Studio.StudioAPI.InsideStudio)
            {
                icon = new Texture2D(32, 32, TextureFormat.RGBA32, false);
                var pixels = new Color[1024];
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 32; x++)
                    {
                        float edge = Math.Abs(x - 16) + 3 * Mathf.Exp(-Mathf.Pow((y - 16) / 5f, 2));
                        pixels[y * 32 + x] = edge < 11 ? new Color(1, .52f, .62f) : new Color(.12f, .13f, .16f);
                    }

                icon.SetPixels(pixels);
                icon.Apply();
#if KK
                studioButton = CustomToolbarButtons.AddLeftToolbarButton(icon, Open);
#else
                studioButton = new SimpleToolbarButton(Guid, "FleshSqueeze", () => icon, this, button =>
                {
                    if (button == UnityEngine.EventSystems.PointerEventData.InputButton.Left)
                        Open();
                });
                ToolbarManager.AddLeftToolbarControl(studioButton);
#endif
            }

            Logger.LogInfo("FleshSqueeze " + Core.DataIdentity.Platform + " 0.1.0-preview." + Core.DataIdentity.Preview + " UGUI initialized. Shared data ID: " + Core.DataIdentity.ExtendedDataId + "; F8 opens editor.");
        }

#if !KK
        void CardImported(Dictionary<string, ExtensibleSaveFormat.PluginData> data, Dictionary<int, int?> mapping)
        {
            ExtensibleSaveFormat.PluginData payload;
            if (data == null || !data.TryGetValue(Core.DataIdentity.ExtendedDataId, out payload) || payload == null)
                return;
            Try(() =>
            {
                object raw;
                byte[] bytes = payload.data != null && payload.data.TryGetValue("document", out raw) ? raw as byte[] : null;
                if (bytes == null)
                    throw new System.IO.InvalidDataException("Invalid imported FleshSqueeze payload; original data retained");
                var source = Core.DocumentCodec.Decode(bytes);
                var document = source.CoordinateSpace == "KK" ? Core.CoordinateRemap.Apply(source, mapping, bytes) : source;
                data[Core.DataIdentity.ExtendedDataId] = Store.Pack(document);
            });
        }

#endif
        void MakerLoaded(object sender, RegisterCustomControlsEvent args)
        {
            QueueRefresh();
        }

        void MakerCategories(object sender, RegisterSubCategoriesEvent args)
        {
            category = new MakerCategory(MakerConstants.Body.All.CategoryName, "FleshSqueeze", 1500, "FleshSqueeze");
            args.AddSubCategory(category);
            var button = args.AddControl(new MakerButton("Open FleshSqueeze", category, this));
            button.OnClick.AddListener(Open);
        }

        void Open()
        {
            Try(() =>
            {
                if (Engine.Catalog.Revision == 0)
                    Engine.Catalog.Refresh();
                Window.Visible = true;
                Window.SelectContext();
            });
        }

        void MakerExit(object sender, EventArgs args)
        {
            Window.ExitPaint();
            QueueRefresh();
        }

        public void QueueRefresh()
        {
            if (Window != null)
            {
                Window.ExitPaint();
                Window.RefreshDiscovery(true);
            }
            else
                Engine.Catalog.Refresh();
            Engine.Invalidate();
            Engine.LastError = null;
        }

        static void ItemLoaded()
        {
            if (Instance != null)
                Instance.QueueRefresh();
        }

        void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            QueueRefresh();
        }

        void SceneUnloaded(Scene scene)
        {
            QueueRefresh();
        }

        void Update()
        {
            Try(Store.TickLoads);
            TrackWorkspace();
            Engine.Enabled = Global.Value;
            if (gpuPreference != UseGpu.Value)
            {
                gpuPreference = UseGpu.Value;
                ConfigureGpu();
            }

            while (commands.Count > 0)
            {
                var command = commands.Dequeue();
                if (command.Key == Engine.Generation)
                    Try(command.Value);
                else
                    Engine.LastError = "输入已重载，取消旧编辑操作；请重试";
            }

            if (Toggle.Value.IsDown() && !EditorWindow.HostTextFocus)
            {
                if (Window.Visible)
                    Window.Visible = false;
                else
                    Open();
            }

            if (Engine.Catalog.Busy)
                Try(Engine.Catalog.Tick);
            Engine.Workers = Math.Max(1, Math.Min(16, Workers.Value));
            Window.History.MaxBytes = (long)Math.Max(16, Math.Min(4096, HistoryMemoryMiB.Value)) * 1024 * 1024;
            Try(Window.Update);
        }

        void TrackWorkspace()
        {
            var studio = KKAPI.Studio.StudioAPI.InsideStudio ? global::Studio.Studio.Instance : null;
            var tree = studio != null ? studio.treeNodeCtrl : null;
            if (tree == workspaceTree)
                return;
            DetachWorkspace();
            workspaceTree = tree;
            if (tree == null)
                return;
            tree.onSelect += WorkspaceSelection;
            tree.onSelectMultiple += WorkspaceMultiple;
            tree.onDeselect += WorkspaceSelection;
            tree.onParentage += WorkspaceParentage;
            Try(() => Window.RefreshDiscovery());
        }

        void WorkspaceSelection(global::Studio.TreeNodeObject node)
        {
            Window.RefreshDiscovery();
        }

        void WorkspaceMultiple()
        {
            Window.RefreshDiscovery();
        }

        void WorkspaceParentage(global::Studio.TreeNodeObject parent, global::Studio.TreeNodeObject child)
        {
            Window.RefreshDiscovery(true);
        }

        static void WorkspaceVisibility()
        {
            if (Instance != null && Instance.Window != null)
                Instance.Window.RefreshDiscovery(true);
        }

        void DetachWorkspace()
        {
            if (workspaceTree == null)
                return;
            workspaceTree.onSelect -= WorkspaceSelection;
            workspaceTree.onSelectMultiple -= WorkspaceMultiple;
            workspaceTree.onDeselect -= WorkspaceSelection;
            workspaceTree.onParentage -= WorkspaceParentage;
            workspaceTree = null;
        }

        void BeforeCamera(Camera camera)
        {
            EvaluatePreparedFrame();
            Try(Engine.RefreshPresentation);
        }

        void EvaluatePreparedFrame()
        {
            if (frame == Time.frameCount)
                return;
            frame = Time.frameCount;
            Window.Paint.Freeze();
            if (Engine.Catalog.Revision > 0)
                Try(() => Engine.Frame());
            Window.CaptureSelected();
        }

        void AfterCamera(Camera camera)
        {
            Window.Render(camera);
        }

        public void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Engine.LastError = ex.Message;
                Store?.Trace("error " + ex.Message);
                if (Window != null)
                    Window.ExitPaint();
                Logger.LogError(ex);
            }
        }

        public void Log(string text)
        {
            Logger.LogInfo(text);
        }

        void ConfigureGpu()
        {
            Engine.GpuEnabled = UseGpu.Value;
            try
            {
                if (gpuBundle == null)
                {
                    string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "FleshSqueeze.assets");
                    gpuBundle = AssetBundle.LoadFromFile(path);
                    if (gpuBundle == null)
                        throw new InvalidOperationException("未找到有效的 FleshSqueeze.assets");
                }

                Window.Overlay.WeightShader = gpuBundle.LoadAsset<Shader>("Assets/FleshSqueezeChecks/FleshSqueezeWeights.shader");
                if (Window.Overlay.WeightShader == null || !Window.Overlay.WeightShader.isSupported)
                    throw new InvalidOperationException("权重显示 Shader 缺失或不支持，请更新配套资源包");
                if (!UseGpu.Value)
                {
                    Engine.BackendStatus = "CPU 精确（配置选择）";
                    return;
                }

                if (!SystemInfo.supportsComputeShaders)
                    throw new InvalidOperationException("当前图形设备不支持 Compute Shader");
                if (Engine.GpuShader == null)
                {
                    var shader = gpuBundle.LoadAsset<ComputeShader>("Assets/FleshSqueezeChecks/FleshSqueeze.compute");
                    if (shader == null)
                        throw new InvalidOperationException("Compute Shader 资源缺失");
                    GpuCheck.Run(shader);
                    Engine.GpuShader = shader;
                }

                Engine.BackendStatus = "GPU 精确计算，同帧回写原网格";
            }
            catch (Exception error)
            {
                Engine.GpuEnabled = false;
                Engine.BackendStatus = "CPU 精确；GPU 未启用：" + error.Message;
                Logger.LogWarning(Engine.BackendStatus);
            }
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && Window != null) Window.ReleaseInput();
        }

        void OnDestroy()
        {
            ExtensibleSaveFormat.ExtendedSave.CardBeingSaved -= SaveStudioCard;
            MeshInterop.PreparePhysics = null;
            MeshInterop.EvaluateFrame = null;
            MeshInterop.PresentationComplete = null;
            DetachWorkspace();
            Camera.onPreCull -= BeforeCamera;
            Camera.onPostRender -= AfterCamera;
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneUnloaded -= SceneUnloaded;
            MakerAPI.RegisterCustomSubCategories -= MakerCategories;
            MakerAPI.MakerBaseLoaded -= MakerLoaded;
            MakerAPI.MakerExiting -= MakerExit;
            if (studioButton != null)
            {
#if !KK
                ToolbarManager.RemoveControl(studioButton);
#endif
                studioButton.Dispose();
            }

#if !KK
            ExtensibleSaveFormat.ExtendedSave.CardBeingImported -= CardImported;
#endif
            if (icon != null)
                Destroy(icon);
            if (harmony != null)
                harmony.UnpatchSelf();
            if (Window != null)
                Window.Dispose();
            if (Engine != null)
                Engine.Dispose();
            if (Store != null)
                Store.CancelLoads();
            if (gpuBundle != null)
                gpuBundle.Unload(true);
            if (Instance == this)
                Instance = null;
        }
    }
}
