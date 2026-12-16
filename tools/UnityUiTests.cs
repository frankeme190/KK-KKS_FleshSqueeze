using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class UnityUiTests
{
    static int checks;
#if KK
    const string ReportFile = "kk-ui.txt";
#else
    const string ReportFile = "unity-ui.txt";
#endif
    static string directory;
    static List<string> lines = new List<string>();
    static void Check(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
        checks++;
    }

    static UnityUiTests()
    {
#if KK
        EditorApplication.playmodeStateChanged += () =>
        {
            if (EditorApplication.isPlaying && SessionState.GetBool("FleshSqueeze.Ui.Pending", false))
#else
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("FleshSqueeze.Ui.Pending", false))
#endif
            {
                SessionState.SetBool("FleshSqueeze.Ui.Pending", false);
                EditorApplication.delayCall += Execute;
            }
        };
    }

    public static void Run()
    {
        SessionState.SetBool("FleshSqueeze.Ui.Pending", true);
        EditorApplication.isPlaying = true;
    }

    static void Execute()
    {
        directory = UnityTestCompat.ReportDirectory;
        try
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Contains("-fleshShellProfile"))
            {
                ShellComparison.Run(Path.Combine(directory, "global-shell/unity"), 40);
                File.WriteAllText(Path.Combine(directory, ReportFile), "SHELL PROFILE ONLY; separate regression invocation required");
                EditorApplication.Exit(0); return;
            }
            int staticProfile = Array.IndexOf(args, "-fleshStaticProfile");
            if (staticProfile >= 0)
            {
                UnityStaticPerformance.Run(directory, args[staticProfile + 1]);
                File.WriteAllText(Path.Combine(directory, ReportFile), "STATIC PROFILE ONLY; separate regression invocation required");
                EditorApplication.Exit(0);
                return;
            }

            int brushProfile = Array.IndexOf(args, "-fleshBrushProfile");
            if (brushProfile >= 0)
            {
                UnityBrushPerformance.Run(directory, args[brushProfile + 1]);
                File.WriteAllText(Path.Combine(directory, ReportFile), "BRUSH PROFILE ONLY; separate regression invocation required");
                EditorApplication.Exit(0);
                return;
            }

            if (Environment.GetCommandLineArgs().Contains("-fleshAuthorProfile"))
            {
                UnityAuthorPerformance.Run(directory);
                File.WriteAllText(Path.Combine(directory, ReportFile), "AUTHOR PROFILE ONLY; separate regression invocation required");
                EditorApplication.Exit(0);
                return;
            }

            if (Environment.GetCommandLineArgs().Contains("-fleshFollowProfile"))
            {
                UnityEnginePerformance.FollowProfile(directory);
                File.WriteAllText(Path.Combine(directory, ReportFile), "PROFILE ONLY; no UI/author verification on this invocation");
                EditorApplication.Exit(0);
                return;
            }

            CatalogTests();
            WorkspaceScopeTests();
            UiTests();
            UnityWeightPaintTests.Run(Check);
            lines.Add("Author visibility: actual occluder pixels, front/rear author depth, perspective/orthographic and negative scale, viewport resize, cursor independent toggle, group self-occlusion, idle depth reuse and exit cleanup; no external material changes.");
            UnityAuthorTests.Run(Check);
            UnityFollowTests.Run(Check);
            UnityGlobalShellTests.Run(Check);
            UnityFunctionalTests.Run(Check);
            lines.Add("Hidden preview: off/closed/collapsed/modal releases mesh display/picking and solver readback; camera orbit with linked bone motion performs no static solve, input/display BakeMesh or readback. Switching meshes releases the previous preview; active author rendering remains separate.");
            lines.Add("Target correction: disabled default, UGUI saved value and separate gesture draft, CPU/GPU composed displacement then cap, static animation with no repeated solves, live output, current/all body basis/blendshape bake, all-source paired shapes, nonconvergent partial-preservation rollback, undo/redo, saved rebuild and 1/2/3-level corrected topology replacement.");
            UnityRebuildTests.Run(Check);
            UnityGroupTests.Run(Check);
            lines.Add("Groups: candidate multiselect, one union solve, shared coefficients/independent fields, member removal, simultaneous visible/through box and brush, one-step group selection history, cached multi-mesh debug layers, 1/2/3-level batch subdivide/undo/redo/save rebuild/restore and cancellation/stale/field/memory rollback.");
            lines.Add("Defaults: polynomial/exponent 12, smoothing .5 x 6, enabled source follow on new Engine.Add; CPU/GPU actual follower output, static bone motion cache, exponent 24 refresh and paired basis/blendshape reference bake/undo.");
            if (!Environment.GetCommandLineArgs().Contains("-fleshUiOnly"))
                UnityEnginePerformance.Run(directory);
            File.WriteAllText(Path.Combine(directory, ReportFile), "PASS Unity " + Application.unityVersion + " · " + checks + " UI/catalog/author assertions\n" + string.Join("\n", lines.ToArray()) + "\nWeights: pressure/follow stale-selection clear/subtract/set, canonical document rebind and history, all fields/variants, full rainbow fragment pixels and shared legends, visibility invalidation/cache and lazy face index.\nRestore/static/strokes: saved nondefault UGUI values and canonical callbacks, discarded GPU preview refresh, clear/restore IDs, no input bakes during closed static animation, final display follows animated output without bind mesh rewrite, five-field deferred preview/release/undo/redo and stale candidate cancellation; realtime deformation defaults off, enabled writes before release and retains stroke undo.\nProjection: new bindings default crop, static purpose switch/settle, positive magnitude, unchanged source topology/weights, CPU/GPU native output, both reference bake outputs, undo/redo and reload.\nAuthor: box/through/normal-depth/negative-scale/mirror/input takeover, topology history/cancel/stale/restore, schema1 replay, welded CPU/GPU and partial/all bake. Deterministic AuthorInput dispatch; real game mouse remains user acceptance.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(directory, ReportFile), "FAIL " + ex);
            UnityEngine.Debug.LogException(ex);
            EditorApplication.Exit(1);
        }
    }

    static void CatalogTests()
    {
        var root = new GameObject("UI catalog fixture");
        var mesh = new Mesh
        {
            name = "triangle"
        };
        mesh.vertices = new[]
        {
            Vector3.zero,
            Vector3.right,
            Vector3.up
        };
        mesh.triangles = new[]
        {
            0,
            1,
            2
        };
        var character = root.AddComponent<ChaControl>();
        for (int i = 0; i < 5000; i++)
        {
            var node = new GameObject("node" + i);
            node.transform.SetParent(root.transform, false);
            if (i < 300)
            {
                node.AddComponent<MeshFilter>().sharedMesh = mesh;
                node.AddComponent<MeshRenderer>();
            }

            if (i % 3 == 0)
                node.SetActive(false);
        }

        var helper = new GameObject("excluded");
        helper.transform.SetParent(root.transform);
        helper.AddComponent<OwnedHelper>();
        var hiddenMesh = new GameObject("helper renderer");
        hiddenMesh.transform.SetParent(helper.transform);
        hiddenMesh.AddComponent<MeshFilter>().sharedMesh = mesh;
        hiddenMesh.AddComponent<MeshRenderer>();
        var c = new Catalog();
        root.SetActive(false);
        c.Owners[Catalog.CharacterOwner(character)] = root.transform;
        int slices = 0;
        var timer = Stopwatch.StartNew();
        while (c.Busy && slices++ < 10000)
            c.Tick();
        Check(!c.Busy && slices > 1, "catalog must complete across multiple slices");
        Check(c.Entries.Count == 300, "inactive meshes included; helper subtree excluded");
        Check(c.Entries.All(e => e.Character == character && e.Locator.Owner == Catalog.CharacterOwner(character)), "inactive character hierarchy retains owner identity");
        Check(c.Entries.All(e => e.Faces == 1 && e.Vertices == 3), "index-count metadata");
        Check(c.Entries.Select(e => e.Key).Distinct().Count() == 300, "no duplicate roots");
        Check(c.Resolve(c.Entries[0].Locator) == c.Entries[0], "indexed resolver");
        Check(!Catalog.RefreshMetadata(c.Entries[0]), "unchanged selected mesh metadata is cached");
        lines.Add("catalog 5000 nodes / 300 meshes: " + slices + " slices, wall " + timer.Elapsed.TotalMilliseconds.ToString("F3") + " ms, CPU " + c.LastScanMilliseconds.ToString("F3") + " ms, peak slice " + c.PeakSliceMilliseconds.ToString("F3") + " ms");
        int scans = c.ScanCount, revision = c.Revision;
        timer.Restart();
        for (int i = 0; i < 10000; i++)
            c.Tick();
        Check(c.ScanCount == scans && c.Revision == revision, "idle must not rescan");
        lines.Add("10000 idle catalog ticks: " + timer.Elapsed.TotalMilliseconds.ToString("F3") + " ms; scans unchanged");
        c.Refresh();
        c.Tick();
        Check(c.Revision == revision && c.Entries.Count == 300, "old snapshot retained during scan");
        Object.DestroyImmediate(root.transform.GetChild(0).gameObject);
        c.Refresh();
        slices = 0;
        while (c.Busy && slices++ < 10000)
            c.Tick();
        Check(c.Entries.Count == 299 && c.Revision == revision + 1, "restart cancels stale candidate and handles deletion");
        c.Refresh();
        c.Refresh();
        c.Refresh();
        scans = c.ScanCount;
        c.Tick();
        Check(c.ScanCount == scans + 1, "refresh requests coalesce");
        Object.DestroyImmediate(root);
        while (c.Busy)
            c.Tick();
        Check(c.Entries.Count == 0, "destroyed roots safe mid-scan");
        var persistent = new GameObject("persistent fixture");
        persistent.AddComponent<MeshFilter>().sharedMesh = mesh;
        persistent.AddComponent<MeshRenderer>();
        Object.DontDestroyOnLoad(persistent);
        c.PersistentAnchor = persistent.transform;
        c.Refresh();
        while (c.Busy)
            c.Tick();
        Check(c.Entries.Count == 1 && c.Entries[0].Renderer.gameObject == persistent, "persistent scene discovered through anchor without global scan");
        var replacement = new Mesh();
        replacement.vertices = new[]
        {
            Vector3.zero,
            Vector3.right,
            Vector3.up,
            Vector3.one
        };
        replacement.triangles = new[]
        {
            0,
            1,
            2,
            1,
            2,
            3
        };
        persistent.GetComponent<MeshFilter>().sharedMesh = replacement;
        scans = c.ScanCount;
        Check(Catalog.RefreshMetadata(c.Entries[0]) && c.Entries[0].Faces == 2 && c.Entries[0].Vertices == 4 && c.ScanCount == scans, "selected topology metadata updates without scene scan");
        Object.DestroyImmediate(replacement);
        Object.DestroyImmediate(persistent);
        c.Refresh();
        while (c.Busy)
            c.Tick();
        Check(c.Entries.Count == 0, "destroyed persistent anchor handled");
        var nestedRoot = new GameObject("nested discovery fixture");
        var outer = nestedRoot.AddComponent<ChaControl>();
        var innerObject = new GameObject("nested character"); innerObject.transform.SetParent(nestedRoot.transform, false);
        var inner = innerObject.AddComponent<ChaControl>();
        var nestedPart = new GameObject("visible mesh"); nestedPart.transform.SetParent(innerObject.transform, false);
        nestedPart.AddComponent<MeshFilter>().sharedMesh = mesh;
        var nestedRenderer = nestedPart.AddComponent<MeshRenderer>();
        var nestedCatalog = new Catalog(); nestedCatalog.SetDiscovery(new[] { nestedRoot.transform, innerObject.transform });
        while (nestedCatalog.Busy) nestedCatalog.Tick();
        Check(nestedCatalog.Owners.ContainsKey(Catalog.CharacterOwner(outer)) && nestedCatalog.Owners.ContainsKey(Catalog.CharacterOwner(inner)), "renderer collection retains characters with no renderer on their root");
        Check(nestedCatalog.Entries.Count == 1 && nestedCatalog.Entries[0].Character == inner && nestedCatalog.Entries[0].Renderer == nestedRenderer, "overlapping scoped roots deduplicate renderers and choose the nearest nested character");
        nestedPart.SetActive(false); nestedCatalog.Refresh(); while (nestedCatalog.Busy) nestedCatalog.Tick();
        Check(nestedCatalog.Entries.Count == 0, "default scoped catalog excludes inactive renderers");
        nestedPart.SetActive(true); nestedCatalog.Refresh(); while (nestedCatalog.Busy) nestedCatalog.Tick();
        Check(nestedCatalog.Entries.Count == 1 && nestedCatalog.Resolve(nestedCatalog.Entries[0].Locator) != null, "visible scoped renderer returns with stable locator identity");
        Object.DestroyImmediate(nestedRoot);
        Object.DestroyImmediate(mesh);
    }

    static void UiTests()
    {
        var cameraObject = new GameObject("UI camera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = UiKit.Hex(0x0b1018);
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 100;
        camera.transform.position = new Vector3(0, 0, -10);
        var rt = new RenderTexture(1440, 960, 24);
        rt.Create();
        camera.targetTexture = rt;
        var view = new WorkspaceView();
        view.Canvas.renderMode = RenderMode.ScreenSpaceCamera;
        view.Canvas.worldCamera = camera;
        view.Canvas.planeDistance = 1;
        view.Geometry = new Rect(100, 80, 1240, 800);
        Canvas.ForceUpdateCanvases();
        view.Tick(1);
        Canvas.ForceUpdateCanvases();
        var objects = new List<ListItem>
        {
            new ListItem
            {
                Title = "当前工作区",
                Detail = "10,000 网格"
            },
            new ListItem
            {
                Title = "− 角色"
            },
            new ListItem
            {
                Title = "角色 A",
                Detail = "128 网格",
                Indent = 1,
                Selected = true
            },
            new ListItem
            {
                Title = "角色 B",
                Detail = "96 网格",
                Indent = 1
            },
            new ListItem
            {
                Title = "− Studio 物件"
            },
            new ListItem
            {
                Title = "沙发",
                Detail = "12 网格",
                Indent = 1
            },
            new ListItem
            {
                Title = "+ 其他工作区物件"
            }
        };
        view.Objects.Set(objects);
        int clicked = -1;
        var items = new List<ListItem>();
        for (int i = 0; i < 10000; i++)
        {
            int index = i;
            items.Add(new ListItem { Id = "mesh" + i, Title = i == 0 ? "o_body_a" : "网格 " + i, Detail = "身体 / 角色 · 40,401 顶点 · 可见", Selected = i == 0, Click = () => clicked = index });
        }

        view.Meshes.Set(items);
        Canvas.ForceUpdateCanvases();
        view.Tick(1);
        int max = Mathf.CeilToInt(view.Meshes.Scroll.viewport.rect.height / 52) + 2;
        Check(view.Meshes.RowCount <= max, "virtualized row count independent of 10000 items");
        int binds = view.Meshes.BindCount;
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
            view.Tick(1);
        Check(view.Meshes.BindCount == binds, "idle retained list does not rebind");
        lines.Add("10000 mesh items -> " + view.Meshes.RowCount + " row objects; 1000 idle view ticks " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms; no row rebinds");
        view.Meshes.Scroll.content.anchoredPosition = new Vector2(0, 52000);
        view.Meshes.Refresh();
        view.Meshes.Scroll.content.GetComponentsInChildren<Button>().First(b => b.gameObject.activeSelf).onClick.Invoke();
        Check(clicked == 1000, "recycled row click uses current item");
        items[1000].Selected = true;
        view.Meshes.Set(items);
        Check(view.Meshes.Scroll.content.anchoredPosition.y == 52000, "mesh selection highlight rebuild keeps the current list scroll offset");
        view.Meshes.Scroll.content.GetComponentsInChildren<Button>().First(b => b.gameObject.activeSelf).onClick.Invoke();
        Check(clicked == 1000, "selection rebuild keeps the same visible row and click target");
        view.Meshes.Scroll.content.anchoredPosition = Vector2.zero;
        view.Meshes.Refresh();
        view.Bindings.Set(new List<ListItem> { new ListItem { Title = "● ct_bra_01", Detail = "当前坐标 · 1 个部件", Selected = true }, new ListItem { Title = "● belt_mesh", Detail = "当前坐标 · 2 个部件" } });
        view.Context.text = "o_body_a";
        view.ContextHint.text = "40,401 顶点 / 80,000 面 · 蒙皮网格 · 身体 / 角色";
        view.MeshCount.text = "目标 · 10,000";
        view.BindingCount.text = "绑定来源  2";
        view.ScanStatus.text = "目录已缓存 · 10,000 网格";
        view.Status.text = "隔离 UI 测试样本 · 选择网格自动高亮，F8 显示 / 隐藏";
        float strength = 1;
        int commits = 0;
        var form = new UiForm(view.Kit, view.DetailContent, null, () => commits++);
        form.Section("来源 · ct_bra_01", "衣服、饰品和场景网格均可成为独立挤压来源。");
        bool on = true;
        form.Toggle("当前来源启用", () => on, v => on = v);
        form.Toggle("忽略来源可见性", () => false, v =>
        {
        });
        form.Number("总强度", () => strength, v => strength = v, 0, 10, 1, 1);
        form.Section("凹陷与外鼓", "长度显示为模型单位 ×100，滑条与数值输入同步。");
        form.Number("凹陷深度 ×100", () => .002f, v =>
        {
        }, 0, 1000, 100, .002f);
        form.Number("压陷过渡宽度 ×100", () => .003f, v =>
        {
        }, 0, 1000, 100, .003f);
        form.Number("外鼓高度 ×100", () => .001f, v =>
        {
        }, 0, 1000, 100, .001f);
        form.Choice("曲线", new[] { "原版平滑曲线", "原版多项式曲线" }, 0, i =>
        {
        }, 2);
        form.Finish();
        var inputs = view.DetailContent.GetComponentsInChildren<InputField>();
        inputs[0].onEndEdit.Invoke("2.5");
        Check(Math.Abs(strength - 2.5f) < 1e-5 && commits == 1, "numeric input commits");
        inputs[0].onEndEdit.Invoke("NaN");
        Check(strength == 2.5f, "nonfinite input rejected");
        inputs[0].onEndEdit.Invoke("999");
        Check(strength == 10, "input clamped");
        inputs[0].onEndEdit.Invoke("1");
        var texts = view.Root.GetComponentsInChildren<Text>(true);
        Check(texts.All(t => t.name.Contains("XUAIGNORE")), "all text including input/placeholder opts out of translator");
        Check(texts.All(t => t.font != null && t.font.HasCharacter('中')), "Chinese font coverage");
        Capture(view, camera, rt, "ui-workspace.png");
        view.ShowSources(true);
        view.SourceList.Set(items);
        view.Tick(1);
        Check(view.SourceList.RowCount < 16, "source picker virtualized");
        view.SourceList.Scroll.content.anchoredPosition = new Vector2(0, 10400);
        view.SourceList.Set(items);
        Check(view.SourceList.Scroll.content.anchoredPosition.y == 10400, "source selection list rebuild keeps the current scroll offset");
        view.SourceList.Set(new List<ListItem> { new ListItem { Title = "− 角色 A", Detail = "32 个可见网格" }, new ListItem { Title = "− 服装", Detail = "12 网格", Indent = 1 }, new ListItem { Title = "ct_bra_01", Detail = "服装 · 4,816 顶点", Indent = 2, Selected = true }, new ListItem { Title = "ct_panties_01", Detail = "服装 · 3,420 顶点", Indent = 2 }, new ListItem { Title = "+ 饰品", Detail = "18 网格", Indent = 1 }, new ListItem { Title = "+ 身体／角色", Detail = "2 网格", Indent = 1 }, new ListItem { Title = "+ 沙发", Detail = "4 个可见网格" } });
        view.SourceHint.text = "来源：角色 A / ct_bra_01 · 选择后自动高亮";
        Capture(view, camera, rt, "ui-source-picker.png");
        view.ShowSources(false);
        view.SetTabs(1, true);
        view.ClearForm(true);
        var paint = new UiForm(view.Kit, view.DetailContent, null, null);
        paint.Section("绘制字段", "来源压力控制挤压分布，目标保护控制身体保留区域。");
        paint.Choice(null, new[] { "来源压力", "目标保护" }, 0, i =>
        {
        }, 2);
        paint.Action("开始绘制", () =>
        {
        }, true);
        paint.Toggle("实时绘制 · 不暂停当前角色", () => false, v =>
        {
        });
        paint.Note("绘制未开始 · 默认只暂停当前角色，相机仍可操作。");
        paint.Section("笔刷");
        paint.Choice(null, new[] { "增加", "减少", "设值", "平滑" }, 0, i =>
        {
        }, 4);
        paint.Number("笔刷半径 ×100", () => .03f, v =>
        {
        }, .00001f, 10, 100);
        paint.Toggle("左右镜像 · 角色本地 X", () => true, v =>
        {
        });
        paint.Finish();
        view.ClearForm(true, "scroll:paint");
        var longForm = new UiForm(view.Kit, view.DetailContent, null, null);
        for (int i = 0; i < 30; i++)
            longForm.Note("参数 " + i, 45);
        longForm.Finish();
        view.DetailContent.anchoredPosition = new Vector2(0, 310);
        view.ClearForm(false, "scroll:paint");
        longForm = new UiForm(view.Kit, view.DetailContent, null, null);
        for (int i = 0; i < 31; i++)
            longForm.Note("参数 " + i, 45);
        longForm.Finish();
        Check(Math.Abs(view.DetailContent.anchoredPosition.y - 310) < .1f, "choice-triggered form rebuild preserves pixel scroll position");
        view.ClearForm(true, "scroll:diagnostics");
        longForm = new UiForm(view.Kit, view.DetailContent, null, null);
        for (int i = 0; i < 30; i++)
            longForm.Note("诊断 " + i, 45);
        longForm.Finish();
        Check(view.DetailContent.anchoredPosition.y == 0, "new tab starts at top");
        view.DetailContent.anchoredPosition = new Vector2(0, 120);
        view.ClearForm(true, "scroll:paint");
        longForm = new UiForm(view.Kit, view.DetailContent, null, null);
        for (int i = 0; i < 30; i++)
            longForm.Note("参数 " + i, 45);
        longForm.Finish();
        Check(Math.Abs(view.DetailContent.anchoredPosition.y - 310) < .1f, "returning to tab restores its independent scroll position");
        view.ClearForm(true, "target:one:parameters", 0);
        view.DetailContent.sizeDelta = new Vector2(0, 2400);
        view.DetailContent.anchoredPosition = new Vector2(0, 480);
        view.ClearForm(true, "target:two:parameters", 0);
        Check(view.DetailContent.anchoredPosition.y == 480, "first selection of another target preserves position within the same page");
        view.DetailContent.anchoredPosition = new Vector2(0, 630);
        view.ClearForm(true, "target:one:parameters", 0);
        Check(view.DetailContent.anchoredPosition.y == 480, "returning to target restores its saved page position");
        view.ClearForm(true, "target:one:diagnostics", 5);
        Check(view.DetailContent.anchoredPosition.y == 0, "first visit to another page starts at its own top");
        view.ClearForm(true);
        paint = new UiForm(view.Kit, view.DetailContent, null, null);
        paint.Section("绘制", "调试设置位于诊断页；当前工具自动临时切换视图。");
        paint.Choice(null, new[] { "来源压力", "目标保护", "来源保形" }, 0, i =>
        {
        });
        paint.Note("热力图＋线框 · 退出绘制恢复之前视图");
        paint.Finish();
        Capture(view, camera, rt, "ui-paint.png");
        view.Geometry = new Rect(20, 20, 900, 540);
        Capture(view, camera, rt, "ui-compact.png");
        Check(view.DetailContent.rect.width > 350, "minimum-size inspector readable");
        var sourceButtonRect = (RectTransform)view.AddSource.transform;
        var bindingRect = (RectTransform)view.Bindings.Scroll.transform;
        Check(-bindingRect.anchoredPosition.y + bindingRect.rect.height <= -sourceButtonRect.anchoredPosition.y, "compact binding list does not overlap add button");
        Check(EventSystem.current != null, "fallback EventSystem exists");
        view.TrackPointer(true, true, true);
        view.TrackPointer(false, true, false);
        Check(view.CapturedPointer, "drag begun in UI remains captured outside");
        view.TrackPointer(false, false, false);
        Check(!view.CapturedPointer, "pointer release restores viewport input");
        view.TrackPointer(true, true, false);
        Check(!view.CapturedPointer, "viewport strokes remain uncaptured");
        var pointer = new PointerEventData(EventSystem.current);
        var hits = new List<RaycastResult>();
        var corners = new Vector3[4];
        view.Window.GetWorldCorners(corners);
        pointer.position = RectTransformUtility.WorldToScreenPoint(camera, Vector3.Lerp(corners[0], corners[2], .5f));
        EventSystem.current.RaycastAll(pointer, hits);
        Check(hits.Any(h => h.gameObject.transform.IsChildOf(view.Root.transform)), "UI blocks pointer over window");
        pointer.position = new Vector2(1438, 958);
        hits.Clear();
        EventSystem.current.RaycastAll(pointer, hits);
        Check(hits.Count == 0, "viewport outside window is not blocked");
        int owned = view.Root.GetComponentsInChildren<EventSystem>(true).Length;
        for (int i = 0; i < 10; i++)
        {
            view.Show(false);
            view.Show(true);
            view.Tick(1);
        }

        Check(view.Root.GetComponentsInChildren<EventSystem>(true).Length == owned, "reopen does not duplicate EventSystem");
        view.SetCollapsed(true);
        Check(!view.Body.gameObject.activeSelf, "collapse hides all editor content");
        view.SetCollapsed(false);
        view.Show(false);
        Check(!view.Root.activeSelf, "closing hides root");
        view.Show(true);
        view.Tick(1);
        EventSystem.current.SetSelectedGameObject(view.Search.gameObject);
        view.Show(false);
        Check(EventSystem.current == null || EventSystem.current.currentSelectedGameObject == null, "close releases only owned text focus");
        view.Show(true);
        lines.Add("screenshots: actual UGUI, isolated sample data, not in-game acceptance");
        view.Show(false);
        PreviewTests(camera, rt);
        view.Show(true);
        view.Tick(1);
        CardTests(view, camera, rt);
        var hostEvents = new GameObject("host EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        EventSystem.current = hostEvents.GetComponent<EventSystem>();
        view.Tick(1);
        Check(!view.Root.GetComponentInChildren<EventSystem>(true).gameObject.activeSelf, "owned fallback yields to host EventSystem");
        view.Dispose();
        Check(hostEvents != null && hostEvents.activeSelf && EventSystem.current == hostEvents.GetComponent<EventSystem>(), "disposal preserves host EventSystem");
        Object.DestroyImmediate(hostEvents);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(rt);
    }

    static PointerEventData UiPointer(WorkspaceView view, Camera camera, Vector3 world, PointerEventData.InputButton button = PointerEventData.InputButton.Left)
    {
        var data = new PointerEventData(EventSystem.current)
        {
            position = RectTransformUtility.WorldToScreenPoint(camera, world),
            button = button
        };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(data, hits);
        data.pointerPressRaycast = data.pointerCurrentRaycast = hits.First(h => h.gameObject.transform.IsChildOf(view.Root.transform));
        data.pressPosition = data.position;
        return data;
    }

    static void CardTests(WorkspaceView view, Camera camera, RenderTexture texture)
    {
        view.Geometry = new Rect(100, 80, 1240, 800);
        view.SetTabs(0, true);
        view.ClearForm(true, "cards:one", 0);
        view.Tick(1);
        Canvas.ForceUpdateCanvases();
        var states = new Dictionary<string, bool>();
        int changes = 0, folds = 0, reads = 0, writes = 0;
        float strength = 1;
        Func<UiForm> build = () =>
        {
            var result = new UiForm(view.Kit, view.DetailContent, () => changes++, null, states, "0.", () => folds++);
            result.Card("shape", "常用调节", true, "长度显示为模型单位 ×100。空白处可按住左键拖动。");
            result.Toggle("当前来源启用", () => true, v => writes++);
            result.Number("总强度", () => strength, v =>
            {
                strength = v;
                writes++;
            }, 0, 10, 1, 1);
            result.Number("凹陷深度 ×100", () => .002f, v => writes++, 0, 1000, 100, .002f);
            result.Number("外鼓高度 ×100", () => .001f, v => writes++, 0, 1000, 100, .001f);
            result.Number("外鼓宽度 ×100", () => .01f, v => writes++, 0, 1000, 100, .01f);
            result.Card("transition", "曲线、过渡与平滑", false);
            result.Dynamic(() =>
            {
                reads++;
                return "原版多项式曲线 · 默认指数 12 · 上限 24";
            }, 40);
            for (int i = 0; i < 15; i++)
                result.Number("高级参数 " + i, () => 12, v => writes++, 1.1f, 24, 1, 12);
            result.Card("follow", "来源保形跟随", false);
            result.Number("跟随强度", () => 1, v => writes++, 0, 1);
            result.Card("weights", "压力与身体保护", false);
            result.Toggle("使用服装压力", () => true, v => writes++);
            result.Card("binding", "绑定管理", false);
            result.Action("复制绑定", () => writes++);
            result.Finish();
            return result;
        };
        var form = build();
        Canvas.ForceUpdateCanvases();
        var panel = view.DetailContent.Find("FS XUAIGNORE card transition");
        var body = panel.Find("FS XUAIGNORE card body");
        var header = panel.GetComponentsInChildren<Button>(true).Single(b => b.transform.parent == panel);
        var scroll = view.DetailContent.GetComponentInParent<UiPageScroll>();
        Check(scroll != null && !body.gameObject.activeSelf && reads == 0, "inspector uses blank-drag scroll and collapsed card skips dynamic evaluation");
        int childCount = view.DetailContent.GetComponentsInChildren<RectTransform>(true).Length;
        float shortHeight = view.DetailContent.rect.height;
        for (int i = 0; i < 100; i++)
            form.Refresh();
        Check(reads == 0 && writes == 0, "idle folded cards never evaluate hidden statistics or alter parameters");
        Capture(view, camera, texture, "ui-cards-default.png");
        var click = UiPointer(view, camera, ((RectTransform)header.transform).TransformPoint(((RectTransform)header.transform).rect.center));
        ExecuteEvents.Execute(header.gameObject, click, ExecuteEvents.pointerClickHandler);
        Canvas.ForceUpdateCanvases();
        Check(body.gameObject.activeSelf && states["0.transition"] && folds == 1 && changes == 0 && writes == 0, "actual card click expands in place without model edits or form rebuild notification");
        Check(view.DetailContent.rect.height > shortHeight + 900 && view.DetailContent.GetComponentsInChildren<RectTransform>(true).Length == childCount, "expand reflows page height while retaining all existing controls");
        var keptInput = body.GetComponentInChildren<InputField>();
        view.DetailContent.anchoredPosition = new Vector2(0, 65);
        header.onClick.Invoke();
        Canvas.ForceUpdateCanvases();
        Check(!body.gameObject.activeSelf && Math.Abs(view.DetailContent.anchoredPosition.y - 65) < .1f && view.DetailContent.rect.height == shortHeight, "collapse preserves valid pixel scroll offset and removes hidden body height");
        int priorReads = reads;
        form.Refresh();
        Check(reads == priorReads, "collapsing resumes hidden refresh suppression");
        header.onClick.Invoke();
        Check(ReferenceEquals(keptInput, body.GetComponentInChildren<InputField>()), "reopen retains numeric input and callbacks instead of recreating them");
        EventSystem.current.SetSelectedGameObject(keptInput.gameObject);
        header.onClick.Invoke();
        Check(EventSystem.current.currentSelectedGameObject == null && !body.gameObject.activeSelf, "collapsing a focused card releases hidden text focus");
        header.onClick.Invoke();
        view.DetailContent.anchoredPosition = new Vector2(0, 140);
        view.ClearForm(false, "cards:two", 0);
        form = build();
        Canvas.ForceUpdateCanvases();
        panel = view.DetailContent.Cast<Transform>().Single(t => t.gameObject.activeSelf && t.name == "FS XUAIGNORE card transition");
        Check(panel.Find("FS XUAIGNORE card body").gameObject.activeSelf && Math.Abs(view.DetailContent.anchoredPosition.y - 140) < .1f, "changing target or rebuilding page retains card preference and scroll position");
        view.ClearForm(true, "cards:diagnostics", 5);
        var other = new UiForm(view.Kit, view.DetailContent, null, null, states, "5.");
        other.Card("transition", "另一个页面", false);
        other.Note("独立折叠设置");
        other.Finish();
        panel = view.DetailContent.Cast<Transform>().Single(t => t.gameObject.activeSelf && t.name == "FS XUAIGNORE card transition");
        Check(!panel.Find("FS XUAIGNORE card body").gameObject.activeSelf, "fold preference is isolated by page key");
        view.ClearForm(false, "cards:two", 0);
        form = build();
        foreach (float scale in new[]
        {
            1f,
            1.3f
        }

        )
        {
            view.Tick(scale);
            Canvas.ForceUpdateCanvases();
            scroll.StopMovement();
            view.DetailContent.anchoredPosition = Vector2.zero;
            var rect = scroll.viewport;
            var pointer = UiPointer(view, camera, rect.TransformPoint(new Vector3(rect.rect.xMin + 4, rect.rect.center.y, 0)));
            var handler = ExecuteEvents.GetEventHandler<IDragHandler>(pointer.pointerPressRaycast.gameObject);
            Check(handler == scroll.gameObject, "blank viewport raycast routes to page drag handler");
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.beginDragHandler);
            pointer.position += new Vector2(0, 110);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.dragHandler);
            Check(scroll.DraggingBlank && Math.Abs(view.DetailContent.anchoredPosition.y - 110 / scale) < 1, "left blank drag follows pointer in canvas units at scale " + scale);
            view.TrackPointer(true, true, true);
            view.TrackPointer(false, true, false);
            Check(view.CapturedPointer, "page drag remains captured when pointer leaves window");
            pointer.position -= new Vector2(0, 55);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.dragHandler);
            Check(Math.Abs(view.DetailContent.anchoredPosition.y - 55 / scale) < 1, "reverse blank drag scrolls back rather than restarting at top");
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.endDragHandler);
            view.TrackPointer(false, false, false);
            scroll.StopMovement();
            Check(!scroll.DraggingBlank && !view.CapturedPointer, "release restores viewport access and ends blank drag");
        }

        view.Tick(1);
        scroll.StopMovement();
        view.DetailContent.anchoredPosition = Vector2.zero;
        Canvas.ForceUpdateCanvases();
        foreach (var control in view.DetailContent.GetComponentsInChildren<Selectable>().Where(c => c is Button || c is Slider || c is InputField).Take(8))
        {
            var rect = (RectTransform)control.transform;
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)),
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = control.gameObject
                }
            };
            scroll.OnBeginDrag(pointer);
            pointer.position += Vector2.up * 80;
            scroll.OnDrag(pointer);
            scroll.OnEndDrag(pointer);
            Check(!scroll.DraggingBlank && view.DetailContent.anchoredPosition.y == 0 && writes == 0, "button/slider/input drag cannot pan page or write through another control");
        }

        var right = UiPointer(view, camera, scroll.viewport.TransformPoint(scroll.viewport.rect.center), PointerEventData.InputButton.Right);
        scroll.OnBeginDrag(right);
        right.position += Vector2.up * 100;
        scroll.OnDrag(right);
        Check(!scroll.DraggingBlank && view.DetailContent.anchoredPosition.y == 0, "right-button drag is not page panning");
        var wheel = new PointerEventData(EventSystem.current)
        {
            scrollDelta = new Vector2(0, -2)
        };
        scroll.OnScroll(wheel);
        Check(view.DetailContent.anchoredPosition.y > 0, "mouse wheel remains available with blank drag enabled");
        scroll.StopMovement();
        view.Geometry = new Rect(100, 80, 1240, 800);
        view.Tick(1);
        view.DetailContent.anchoredPosition = Vector2.zero;
        Canvas.ForceUpdateCanvases();
        var common = view.DetailContent.Cast<Transform>().Single(t => t.gameObject.activeSelf && t.name == "FS XUAIGNORE card shape").Find("FS XUAIGNORE card body");
        var blank = UiPointer(view, camera, common.TransformPoint(new Vector3(((RectTransform)common).rect.xMin + 4, -120, 0)));
        var blankHandler = ExecuteEvents.GetEventHandler<IDragHandler>(blank.pointerPressRaycast.gameObject);
        Check(blankHandler == scroll.gameObject, "card body blank area bubbles through card background to page drag");
        ExecuteEvents.Execute(blankHandler, blank, ExecuteEvents.beginDragHandler);
        blank.position += Vector2.up * 60;
        ExecuteEvents.Execute(blankHandler, blank, ExecuteEvents.dragHandler);
        Check(Math.Abs(view.DetailContent.anchoredPosition.y - 60) < 1 && writes == 0, "blank inside card pans without changing a nearby number");
        ExecuteEvents.Execute(blankHandler, blank, ExecuteEvents.endDragHandler);
        scroll.StopMovement();
        view.DetailContent.anchoredPosition = new Vector2(0, 430);
        Capture(view, camera, texture, "ui-cards-expanded.png");
        view.Geometry = new Rect(20, 20, 900, 540);
        view.DetailContent.anchoredPosition = Vector2.zero;
        Capture(view, camera, texture, "ui-cards-compact.png");
        Check(view.DetailContent.GetComponentsInChildren<Text>().All(t => t.name.Contains("XUAIGNORE")), "card headers and body preserve translator exclusion");
        lines.Add("Cards/drag: retained fold/expand, hidden refresh suppression, page-key preference, rebuild/target scroll preservation, actual UGUI blank raycasts and drag events at 1/1.3 scale, reverse/release/outside capture, control/right-button exclusion and wheel fallback; native screenshots default/expanded/compact. Actual game mouse remains user acceptance.");
    }

    static void WorkspaceScopeTests()
    {
        var root = new GameObject("Scoped workspace fixture");
        var map = new GameObject("Map layer");
        var mesh = new Mesh
        {
            vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up
            },
            triangles = new[]
            {
                0,
                1,
                2
            }
        };
        var studio = new Studio.Studio();
        Studio.Studio.Instance = studio;
        var folder = root.AddComponent<Studio.TreeNodeObject>();
        folder.textName = "工作区分组";
        var nodes = new List<Studio.TreeNodeObject>();
        var renderers = new List<Renderer>();
        try
        {
            for (int i = 0; i < 3; i++)
            {
                var node = new GameObject("workspace item " + i);
                node.transform.SetParent(root.transform);
                var tree = node.AddComponent<Studio.TreeNodeObject>();
                tree.textName = "来源归属 " + i;
                tree.parent = i == 0 ? folder : null;
                tree.visible = i != 2;
                var child = new GameObject(i == 0 ? "ct_cloth" : "accessory");
                child.transform.SetParent(node.transform);
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderers.Add(child.AddComponent<MeshRenderer>());
                nodes.Add(tree);
                studio.dicObjectCtrl[i] = new Studio.OCIItem
                {
                    objectItem = node,
                    treeNodeObject = tree,
                    objectInfo = new Studio.ObjectInfo
                    {
                        dicKey = i
                    }
                };
            }

            map.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mapRenderer = map.AddComponent<MeshRenderer>();
            studio.treeNodeCtrl.selectNodes = new[]
            {
                folder
            };
            var c = new Catalog();
            c.SetDiscovery(Catalog.WorkspaceRoots(false));
            while (c.Busy)
                c.Tick();
            Check(c.Entries.Count == 1 && c.Entries[0].Renderer == renderers[0], "selected workspace folder scans descendants only; map excluded");
            Check(c.OwnerLabel(c.Entries[0]) == "来源归属 0", "source grouping uses workspace owner name");
            var expanded = new HashSet<string>();
            string chosen = null;
            Action<string> toggle = key =>
            {
                if (!expanded.Remove(key))
                    expanded.Add(key);
            };
            var rows = WorkspaceView.SourceRows(c, c.Entries.ToArray(), null, "", expanded, toggle, key => chosen = key);
            Check(rows.Count == 1 && rows[0].Indent == 0, "source owners start collapsed");
            rows[0].Click();
            rows = WorkspaceView.SourceRows(c, c.Entries.ToArray(), null, "", expanded, toggle, key => chosen = key);
            Check(rows.Count == 2 && rows[1].Indent == 1, "owner expands to mesh categories, not all meshes");
            rows[1].Click();
            rows = WorkspaceView.SourceRows(c, c.Entries.ToArray(), null, "", expanded, toggle, key => chosen = key);
            rows[2].Click();
            Check(rows.Count == 3 && rows[2].Indent == 2 && chosen == c.Entries[0].Key, "category expands to selectable source mesh");
            c.SetDiscovery(Catalog.WorkspaceRoots(true), true);
            while (c.Busy)
                c.Tick();
            Check(c.Entries.Count == 2 && c.Entries.All(e => e.Renderer != mapRenderer && e.Renderer != renderers[2]), "all objects expands workspace only and omits hidden tree nodes");
            var required = c.Entries.Single(e => e.Renderer == renderers[1]).Locator.Copy();
            c.RequiredMeshes = () => new[]
            {
                required
            };
            c.SetDiscovery(Catalog.WorkspaceRoots(false));
            while (c.Busy)
                c.Tick();
            Check(c.Resolve(required) != null && !c.CanBrowse(c.Resolve(required)), "unselected saved binding resolves directly without entering source search");
            renderers[0].enabled = false;
            Check(!c.CanBrowse(c.Entries.Single(e => e.Renderer == renderers[0])), "renderer visibility is respected immediately");
            renderers[1].gameObject.SetActive(false);
            c.Refresh();
            while (c.Busy)
                c.Tick();
            Check(c.Resolve(required) != null && !c.CanBrowse(c.Resolve(required)), "hidden saved binding is retained while browser omits it");
            int scans = c.ScanCount;
            c.SetDiscovery(Catalog.WorkspaceRoots(false));
            c.Tick();
            Check(c.ScanCount == scans, "unchanged workspace selection does not rescan");
            var summaryEngine = new Engine();
            var store = new FleshSqueeze.Persistence.Store(summaryEngine);
            summaryEngine.State.Fields.Add(new FleshSqueeze.Core.WeightField { Values = null });
            Check(store.DescribeReceipt("scene", "").Contains("尚未"), "save page summary never validates or serializes geometry");
            summaryEngine.Dispose();
        }
        finally
        {
            Studio.Studio.Instance = null;
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(map);
            Object.DestroyImmediate(mesh);
        }
    }

    static Color Pixel(Camera camera, RenderTexture texture)
    {
        camera.Render();
        RenderTexture.active = texture;
        var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
        pixel.ReadPixels(new Rect(texture.width / 2, texture.height / 2, 1, 1), 0, 0);
        pixel.Apply();
        var result = pixel.GetPixel(0, 0);
        Object.DestroyImmediate(pixel);
        RenderTexture.active = null;
        return result;
    }

    static void PreviewTests(Camera camera, RenderTexture texture)
    {
        foreach (var c in Camera.allCameras)
            c.tag = "Untagged";
        camera.tag = "MainCamera";
        var mesh = new Mesh
        {
            name = "preview fixture"
        };
        mesh.vertices = new[]
        {
            new Vector3(-1, -1, 0),
            new Vector3(1, -1, 0),
            new Vector3(1, 1, 0),
            new Vector3(-1, 1, 0)
        };
        mesh.triangles = new[]
        {
            0,
            2,
            1,
            0,
            3,
            2
        };
        mesh.RecalculateNormals();
        var go = new GameObject("static preview");
        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        var material = new Material(Shader.Find("Unlit/Color"));
        material.color = new Color(.25f, .25f, .25f);
        renderer.sharedMaterial = material;
        Color before = Pixel(camera, texture);
        var preview = new SelectionPreview();
        Camera.CameraCallback draw = c => preview.Render(c);
        Camera.onPostRender += draw;
        preview.Select(renderer);
        Color after = Pixel(camera, texture);
        Check(Math.Abs(before.r - after.r) > .03f, "selection overlay changes visible pixels");
        Check(filter.sharedMesh == mesh && renderer.sharedMaterial == material, "preview retains original mesh and material");
        preview.Clear();
        Color clear = Pixel(camera, texture);
        Check(Math.Abs(clear.r - before.r) < .01f, "selection clear restores image");
        var bone = new GameObject("bone");
        var skinnedObject = new GameObject("skinned preview");
        var skinned = skinnedObject.AddComponent<SkinnedMeshRenderer>();
        mesh.bindposes = new[]
        {
            Matrix4x4.identity
        };
        mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 4).ToArray();
        skinned.sharedMesh = mesh;
        skinned.bones = new[]
        {
            bone.transform
        };
        skinned.rootBone = bone.transform;
        skinned.sharedMaterial = material;
#if !KK
        skinned.updateWhenOffscreen = true;
#endif
        renderer.enabled = false;
        before = Pixel(camera, texture);
        preview.Select(skinned);
        after = Pixel(camera, texture);
        Check(Math.Abs(before.r - after.r) > .03f, "skinned renderer selection renders");
        Check(skinned.sharedMesh == mesh && skinned.sharedMaterial == material, "skinned preview does not swap resources");
        Camera.onPostRender -= draw;
        preview.Dispose();
        Object.DestroyImmediate(go);
        Object.DestroyImmediate(skinnedObject);
        Object.DestroyImmediate(bone);
        Object.DestroyImmediate(mesh);
        Object.DestroyImmediate(material);
        lines.Add("selection preview: static/skinned render pixels verified; original mesh/material retained; clear restores pixels");
        UnityPreviewTests.Run(camera, texture, Check);
#if KK
        lines.Add("Idle preview: Unity 5.6 display-only fallback, actual rainbow pixels, BlendShapes and signed scale; zero input BakeMesh/inverse skin/BVH, immutable external presentation and author purpose switching. Native disabled skinned Renderer path is not enabled on KK.");
#else
        lines.Add("Idle preview: native animated/skinned rainbow pixels, BlendShapes and signed scale; zero pose-only uploads, readonly external presentation, no duplicate BakeMesh/skin/BVH and author purpose switching.");
#endif
    }

    static void Capture(WorkspaceView view, Camera camera, RenderTexture texture, string name)
    {
        view.Tick(1);
        Canvas.ForceUpdateCanvases();
        view.Tick(1);
        Canvas.ForceUpdateCanvases();
        camera.Render();
        RenderTexture.active = texture;
        var shot = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
        shot.Apply();
        File.WriteAllBytes(Path.Combine(UnityTestCompat.AssetsDirectory, name), shot.EncodeToPNG());
        RenderTexture.active = null;
        Object.DestroyImmediate(shot);
    }
}
