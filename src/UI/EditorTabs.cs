using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.UI
{
    public sealed partial class EditorWindow
    {
        void BuildForm()
        {
            view.ClearForm(resetScroll, (meshKey ?? "") + ":" + (bindingId ?? "") + ":" + tab, tab);
            resetScroll = false;
            view.SetTabs(tab, Full);
            var entry = engine.Catalog.Resolve(meshKey);
            var target = Target;
            var binding = Binding;
            view.Context.text = entry != null ? entry.Renderer.name : target != null ? target.Name : "选择一个目标网格";
            view.ContextHint.text = entry != null ? entry.Label + "\n" + entry.Vertices.ToString("N0") + " 顶点  /  " + entry.Faces.ToString("N0") + " 面  ·  " + (entry.Locator.Skinned ? "蒙皮网格" : "静态网格") + "  ·  " + entry.Category : "按角色或物件浏览，选择后自动高亮";
            form = new UiForm(view.Kit, view.DetailContent, () =>
            {
                dirty = listsDirty = true;
                CommitParameters();
            }, CommitParameters, cardStates, tab + ".", () => plugin.InspectorCards.Value = string.Join(";", cardStates.OrderBy(p => p.Key).Select(p => p.Key + "=" + (p.Value ? "1" : "0")).ToArray()));
            if (tab == 4)
                SaveTab();
            else if (tab == 5)
                DiagnosticsTab();
            else if (target == null)
            {
                form.Section(entry != null ? "准备建立挤压关系" : "从目标开始", "01  选择身体或其他网格\n02  添加衣服、饰品或场景来源\n03  调参并绘制压力 / 保护");
                if (entry != null)
                {
                    form.Note(entry.Label + "\n" + entry.Locator.Path, 90);
                    if (entry.Unavailable != null)
                        form.Note(entry.Unavailable, 30, UiKit.Accent);
                    if (Full)
                        form.Action("+ 为选中目标添加来源", () => OpenSources(), true, entry.Unavailable == null);
                }
            }
            else if (tab == 0)
                ParametersTab();
            else if (tab == 1)
                PaintTab();
            else if (tab == 2)
                SubdivisionTab();
            else if (tab == 3)
                BakeTab();
            form.Finish();
            UpdateStatus();
        }

        void Param(Action<Parameters> write)
        {
            var b = Binding;
            if (b == null)
                return;
            parameterEdits.Edit(b, write, plugin.LiveParameterPreview.Value);
        }

        void ParametersTab()
        {
            var t = Target;
            var b = Binding;
            form.Card("target", "运行方式与目标 · " + (t.Static ? "静态" : "实时"), b == null, "来源位移累积后应用目标上限。");
            form.Toggle("当前角色 / 物件效果", () => engine.OwnerEnabled(t.Mesh.Owner), v => engine.SetOwner(t.Mesh.Owner, v));
            form.Toggle("目标启用", () => t.Enabled, v => t.Enabled = v);
            form.Choice("运行方式", new[] { "实时", "静态 · 改参数时更新" }, t.Static ? 1 : 0, i => Act(() => editor.Graph("切换运行方式", () => engine.State.Targets.Find(x => x.Id == t.Id).Static = i == 1, t.Mesh.Key)), 2);
            if (t.Static)
            {
                form.Note("按当前姿态计算挤压增量并固定，角色继续动画。改参数／权重、穿脱或网格重载会刷新；身体／来源运动不触发重算。加载后计算一次。烘焙仍使用参考姿态。", 90);
                form.Action("按当前姿态刷新静态效果", () => { CommitParameters(); engine.Static.Refresh(t.Id); });
            }

            form.Number("总位移上限 ×100 · 0 关闭", () => parameterEdits.Limit(t), v => parameterEdits.EditLimit(t, v, plugin.LiveParameterPreview.Value), 0, 10, 100, 0);
            form.Toggle("拖动参数时实时预览形变", () => plugin.LiveParameterPreview.Value, v =>
            {
                CommitParameters();
                plugin.LiveParameterPreview.Value = v;
            });
            if (b != null)
                form.Toggle("忽略当前来源可见性", () => b.IgnoreVisibility, v => b.IgnoreVisibility = v);
            form.Card("correction", "目标矫正", true, "对全部来源合成后的勒肉位移进行矫正，保留原身体细节。");
            form.Number("矫正平滑 · 0 关闭", () => parameterEdits.Correction(t), v => parameterEdits.EditCorrection(t, v, plugin.LiveParameterPreview.Value), 0, 1, 1, 0);
            if (b == null)
            {
                if (Full) form.Action("+ 为当前目标添加来源", () => OpenSources(), true);
                return;
            }

            if (b.SourceGroup)
                form.Note("来源组 " + (b.Variants.Count + 1) + " 个网格 · 勒肉、跟随和保形参数统一，各网格绘制数据独立。", 44);
            form.Card("shape", "常用调节", true, "长度显示为模型单位 ×100。");
            form.Toggle("当前来源启用", () => b.Enabled, v => b.Enabled = v);
            form.Number("总强度", () => parameterEdits.Body(b).Strength, v => Param(p => p.Strength = v), 0, 10, 1, 1);
            form.Number("凹陷深度 ×100", () => parameterEdits.Body(b).Depth, v => Param(p => p.Depth = v), 0, 1000, 100, .002f);
            form.Number("外鼓高度 ×100", () => parameterEdits.Body(b).Bulge, v => Param(p => p.Bulge = v), 0, 1000, 100, .001f);
            form.Number("外鼓宽度 ×100", () => parameterEdits.Body(b).Width, v => Param(p => p.Width = v), 0, 1000, 100, .01f);
            form.Card("transition", "曲线、过渡与平滑", false);
            form.Number("压陷过渡宽度 ×100", () => parameterEdits.Body(b).Transition, v => Param(p => p.Transition = v), 0, 1000, 100, .003f);
            form.Number("外沿平滑宽度 ×100 · 0 原版", () => parameterEdits.Body(b).OuterFeather, v => Param(p => p.OuterFeather = v), 0, 1, 100, .003f);
            if (parameterEdits.Body(b).OuterFeather > 0)
                form.Note("扩展外鼓回落段，边界权重连续衰减到 0；凹陷和外鼓峰值保留。先从外鼓宽度的 0.5–1 倍比较。", 70);
            form.Number("最大投影距离 ×100", () => parameterEdits.Body(b).Projection, v => Param(p => p.Projection = v), 1e-6f, 1, 100, .02f);
            form.Choice("曲线", new[] { "原版平滑曲线", "原版多项式曲线" }, parameterEdits.Body(b).Polynomial ? 1 : 0, i => Param(p => p.Polynomial = i == 1), 2);
            if (parameterEdits.Body(b).Polynomial)
                form.Number("渐变形状", () => parameterEdits.Body(b).Exponent, v => Param(p => p.Exponent = v), 1.1f, 24, 1, 12);
            form.Number("棱角平滑强度", () => parameterEdits.Body(b).Smoothing, v => Param(p => p.Smoothing = v), 0, 1, 1, .5f);
            form.Number("棱角平滑次数", () => parameterEdits.Body(b).Iterations, v => Param(p => p.Iterations = (int)v), 0, 20, 1, 6);
            form.Card("weights", "压力与身体保护", false);
            form.Toggle("使用服装压力", () => parameterEdits.Body(b).Pressure, v => Param(p => p.Pressure = v));
            form.Choice("压力用途", new[] { "投影裁剪", "原版减压" }, parameterEdits.Body(b).PressureProjection ? 0 : 1, i => Param(p => p.PressureProjection = i == 0), 2);
            form.Note(parameterEdits.Body(b).PressureProjection ? "0 排除来源投影，所有正值完整参与。0／正值边界在网格边中点裁剪；灰值不削弱挤压强度。软过渡由过渡／外沿宽度控制。" : "原版模式：压力同时参与投影筛选并缩放身体挤压。旧绑定保持此模式，可切到投影裁剪后使用原绘制数据。", 74);
            form.Toggle("启用身体保护", () => parameterEdits.Body(b).Protection, v => Param(p => p.Protection = v));
            form.Toggle("反转身体保护", () => parameterEdits.Body(b).InvertProtection, v => Param(p => p.InvertProtection = v));
            FollowControls(b);
            if (!Full)
                return;
            form.Card("binding", "绑定管理", false, "归属决定随角色卡、坐标卡或 Studio 场景保存的位置。");
            form.Dynamic(() => engine.BindingStatus(b, true), 50 + (b.Variants.Count + 1) * 30);
            form.Note("归属变更只影响可编辑绑定；已完成的烘焙记录保留原归属。旧存档默认保留手动归属。", 48);
            form.Toggle("自动判断保存归属", () => b.AutomaticScope, v => Act(() => editor.Graph("保存归属策略", () =>
            {
                Binding.AutomaticScope = v;
                engine.RefreshBindingScope(Binding);
            }, Target.Mesh.Key)));
            form.Choice("保存归属 · 当前坐标 " + b.Coordinate, new[] { "角色卡", "当前坐标", "Studio 场景" }, b.Scope == "character" ? 0 : b.Scope == "coordinate" ? 1 : 2, i =>
            {
                if (i != 2 && (b.Source.Owner != b.Owner || b.Variants.Any(v => v.Mesh.Owner != b.Owner)))
                    status = "跨角色 / 物件绑定使用 Studio 场景归属";
                else if (i == 2 && !KKAPI.Studio.StudioAPI.InsideStudio)
                    status = "场景归属仅在 Studio 中使用";
                else
                {
                    Act(() => editor.Graph("手动指定保存归属", () =>
                    {
                        Binding.AutomaticScope = false;
                        Binding.Scope = i == 0 ? "character" : i == 1 ? "coordinate" : "scene";
                        Binding.Coordinate = engine.Catalog.Coordinate(Binding.Owner);
                    }, Target.Mesh.Key));
                }
            });
            form.Action("多选网格，加入当前来源组", () => OpenSources(true));
            form.Input("来源组名称", b.Name, value => b.Name = value);
            if (!b.SourceGroup && b.Variants.Count > 0)
                form.Action("统一组内跟随 / 保形参数", () => Act(() =>
                {
                    ExitPaint();
                    editor.Graph("统一来源组参数", () =>
                    {
                        Binding.SourceGroup = true;
                        Binding.SynchronizeGroupParameters();
                    }, Target.Mesh.Key);
                }));
            for (int part = 0; part <= b.Variants.Count; part++)
            {
                int member = part;
                var locator = b.SourceAt(part);
                var resolved = engine.Catalog.Resolve(locator);
                string label = resolved != null ? resolved.Renderer.name : locator.Path + "（未解析）";
                form.Action("重新绑定组内网格 · " + label, () => OpenSources(false, member));
                form.Action("移除组内网格 · " + label, () => Act(() =>
                {
                    ExitPaint();
                    editor.Graph("移除来源组网格", () => engine.RemoveGroupMember(Binding, member), Target.Mesh.Key);
                    paintVariant = 0;
                }), false, b.Variants.Count > 0);
            }

            form.Action("复制当前绑定 · 独立挂接与绘制数据", () => Act(() =>
            {
                ExitPaint();
                editor.Graph("复制绑定", DuplicateBinding, Target.Mesh.Key);
            }));
            form.Action("删除当前绑定 · 可撤销", () => Act(() =>
            {
                ExitPaint();
                var entry = engine.Catalog.Resolve(Target.Mesh);
                var key = entry != null ? entry.Key : Target.Mesh.Key;
                editor.DeleteBinding(b.Id);
                plugin.Store.Trace("unbind " + b.Id + " target=" + key);
                meshKey = key;
                bindingId = null;
                paintVariant = 0;
                ResetSources();
                status = "已解绑，保留当前目标，可直接添加来源";
            }));
        }

        int lastSourceField;
        void ChangeField(int kind)
        {
            bool active = Paint.Handle != null;
            ExitPaint();
            paintKind = kind;
            if (kind != 1 && kind != 4) lastSourceField = kind;
            if (active) plugin.Try(() => Paint.Begin(Binding, (PaintField)kind, live, paintVariant));
            dirty = true;
        }

        void SetBrush(int tool)
        {
            ReleaseInput();
            Paint.Tool = tool;
            dirty = true;
        }

        void PaintTab()
        {
            var b = Binding;
            if (!Full || b == null)
            {
                form.Note("先选择一个来源绑定。", 40);
                return;
            }

            if (paintVariant > b.Variants.Count)
                paintVariant = 0;
            form.Card("field", "绘制对象 · " + b.Name);
            form.Choice(null, new[] { "来源", "目标 · 保护" }, paintKind == 1 ? 1 : 0, i => ChangeField(i == 1 ? 1 : lastSourceField), 2);
            if (paintKind != 1)
            {
                form.Choice(null, new[] { "施压", "跟随", "保形" }, paintKind == 4 ? -1 : paintKind == 0 ? 0 : paintKind - 1,
                    i => ChangeField(i == 0 ? 0 : i + 1), 3);
                if (paintKind == 4) form.Note("高级 · 正在编辑独立固定约束", 28, UiKit.Accent);
            }
            if (paintKind < 2)
                form.Toggle(paintKind == 0 ? "使用施压权重" : "使用保护权重",
                    () => paintKind == 0 ? parameterEdits.Body(b).Pressure : parameterEdits.Body(b).Protection,
                    v => Param(p => { if (paintKind == 0) p.Pressure = v; else p.Protection = v; }));
            else if (!b.FollowAt(paintVariant).Enabled)
                form.Action("当前跟随关闭 · 启用来源跟随", () => Act(() => editor.Graph("启用来源跟随", () =>
                {
                    Binding.FollowAt(Binding.SourceGroup ? 0 : paintVariant).Enabled = true;
                    Binding.SynchronizeGroupParameters();
                }, Target.Mesh.Key)));
            if (paintKind == 0 && b.Parameters.PressureProjection)
                form.Note("投影裁剪中 0 排除，正值全部参与。默认显示原始权重，可在诊断页切换投影范围。", 60);
            if (paintKind != 1 && b.Variants.Count > 0)
                form.Choice("来源部件", SourceMemberLabels(b), paintVariant, i =>
                {
                    bool active = Paint.Handle != null;
                    ExitPaint();
                    paintVariant = i;
                    if (active)
                        Paint.Begin(Binding, (PaintField)paintKind, live, paintVariant);
                }, 1);
            form.Action(Paint.Handle != null ? "退出绘制 · 恢复角色状态" : "开始绘制", () => Act(() =>
            {
                if (Paint.Handle != null)
                    ExitPaint();
                else
                    Paint.Begin(Binding, (PaintField)paintKind, live, paintVariant);
            }), true);
            form.Dynamic(() => Paint.Handle != null ? (Paint.Gesture == 3 ? "权重绘制 · " + Paint.FieldName : "仅编辑选区") + " · " + Paint.Handle.Renderer.name + "\n" + Paint.WeightRange + " · " + (live ? "角色运行" : "角色暂停") : "开始后直接绘制权重，无需先选区。默认暂停当前角色。", 48);
            if (Paint.Handle != null)
            {
                form.Choice(null, new[] { "权重绘制", "编辑选区" }, Paint.Gesture == 3 ? 0 : 1, i =>
                {
                    ReleaseInput();
                    Paint.Gesture = i == 0 ? 3 : 2;
                }, 2);
                if (Paint.Gesture != 3)
                {
                    form.Number("刷选半径 ×100", () => Paint.SelectionRadius, v => Paint.SelectionRadius = v, .00001f, 10, 100);
                    AuthorSelectionActions();
                    return;
                }
            }
            form.Card("brush", "权重笔刷");
            form.Choice(null, new[] { "绘制", "模糊", "平均", "涂抹" }, Paint.GradientTool ? -1 : Paint.Tool >= 3 && Paint.Tool <= 5 ? Paint.Tool - 2 : 0,
                i => SetBrush(i + 2), 4);
            if (!Paint.GradientTool && (Paint.Tool < 3 || Paint.Tool >= 6))
            {
                int[] modes = { 2, 0, 1, 6, 7, 8 };
                form.Choice(null, new[] { "混合", "增加", "减少", "乘法", "变亮", "变暗" }, Array.IndexOf(modes, Paint.Tool), i => SetBrush(modes[i]), 3);
                form.Toggle("笔划内累积", () => Paint.Accumulative, v => Paint.Accumulative = v);
            }
            if (Paint.Tool < 3 || Paint.Tool >= 6)
                form.Number("权重", () => Paint.SetValue, v => Paint.SetValue = v, 0, 1);
            form.Number("强度", () => Paint.Strength, v => Paint.Strength = v, 0, 1);
            if (!Paint.GradientTool)
            {
                if (Paint.ScreenSpace)
                    form.Number("半径 px", () => Paint.PixelRadius, v => Paint.PixelRadius = v, 1, 600);
                else
                    form.Number("半径 ×100", () => Paint.BrushRadius, v => Paint.BrushRadius = v, .00001f, 10, 100);
            }
            form.Toggle("选区遮罩 · 仅影响选中区域", () => Paint.SelectionOnly, v => Paint.SelectionOnly = v);
            form.Toggle("左右镜像 · 角色本地 X", () => Paint.Mirror, v => Paint.Mirror = v);
            form.Choice("渐变 · 拖动预览，松手应用，Esc 取消", new[] { "线性", "径向" }, Paint.GradientTool ? Paint.Tool - 9 : -1, i => SetBrush(9 + i), 2);
            if (Paint.Handle != null)
            {
                form.Action("填充当前权重", () => Act(() => Paint.Fill(Paint.SetValue)));
                form.Action(Paint.SelectionOnly ? "选区填充 1" : "全字段填充 1", () => Act(() => Paint.Fill(1)));
                form.Action(Paint.SelectionOnly ? "选区清空 0" : "全字段清空 0", () => Act(() => Paint.Fill(0)));
            }
            if (paintKind != 1)
            {
                form.Card("advanced-fixed", "高级 · 固定约束", false);
                form.Action("编辑独立固定权重", () => ChangeField(4));
            }
            form.Card("brush-options", "范围、衰减与更新", false);
            form.Note("默认 F 调半径，Shift+F 调强度，S 吸取。Shift 拖动临时模糊，Ctrl 交还相机。", 54);
            form.Toggle("绘制时保持角色动画", () => live, v =>
            {
                ExitPaint();
                live = v;
            });
            form.Dynamic(() => "镜像覆盖率 " + Paint.MirrorConfidence.ToString("P1"), 28);
            if (paintKind == 0)
                form.Note(b.Parameters.PressureProjection ? "投影裁剪：清空到 0 排除此处，任何正值均完整参与；建议用 0／1 绘制。颜色仍显示存储权重，灰值不会降低身体挤压。" : "原版减压：灰值按比例减弱身体。需要排除来源投影时，到参数页将压力用途切换为“投影裁剪”。", 67);
            form.Toggle("绘制时实时更新形变", () => Paint.RealtimeUpdates, v =>
            {
                Paint.ReleasePointer();
                Paint.RealtimeUpdates = v;
                plugin.DeferPaintUpdates.Value = !v;
            });
            form.Note("实时更新形变默认关闭：拖动只预览权重和笔刷，松开后统一提交。开启后随笔更新形变；角色动画开关独立。切换此开关、工具、相机或退出都会结束当前笔划。", 80);
            form.Toggle("屏幕像素半径", () => Paint.ScreenSpace, v => Paint.ScreenSpace = v);
            form.Number("笔划间距 · 半径百分比", () => Paint.Spacing, v => Paint.Spacing = v, .02f, 1, 100);
            form.Choice("衰减", new[] { "平滑", "线性", "锐利", "恒定", "指数" }, Paint.FalloffMode, i => Paint.FalloffMode = i, 3);
            if (Paint.FalloffMode == 4) form.Number("衰减指数", () => Paint.Falloff, v => Paint.Falloff = v, .01f, 10);
            form.Toggle("穿透绘制 / 背面", () => Paint.BackFaces, v => Paint.BackFaces = v);
            form.Toggle("限制首笔命中的连通域", () => Paint.ConnectedOnly, v =>
            {
                Paint.ConnectedOnly = v;
                Paint.ResetConnected();
            });
            form.Choice("笔刷形状", new[] { "法线投射", "空间球形" }, Paint.Sphere ? 1 : 0, i => Paint.Sphere = i == 1, 2);
            form.Toggle("半深度跟随半径", () => Paint.FollowRadius, v =>
            {
                Paint.HalfDepth = Paint.Depth;
                Paint.FollowRadius = v;
            });
            form.Number("投射半深度 ×100", () => Paint.Depth, v =>
            {
                Paint.FollowRadius = false;
                Paint.HalfDepth = v;
            }, .00001f, 100, 100);
            if (paintKind >= 2)
            {
                form.Card("rigid", "刚性区域", false);
                bool shell = MaterialSettings(b).Algorithm == FollowAlgorithm.GlobalShell;
                form.Note(paintKind == 3 ? "保形：0 软区；接近 1 的连通区域作为刚性组，优先保持形状。" : FollowPaintMeaning(shell, paintKind == 4), 89);
                form.Action("将当前来源选区创建为刚性组", () => Act(AddRigidRegion), false, Paint.Handle != null && Paint.Selection.Count > 0);
                form.Action("查看实际刚性区域 · 显示为选区", () => Act(() => SelectRigidRegion(false)), false, Paint.Handle != null);
                form.Action(shell ? "查看含固定点的刚性区域 · 显示为选区" : "查看实际锁定区域 · 显示为选区", () => Act(() => SelectRigidRegion(true)), false, Paint.Handle != null);
                foreach (var region in b.FollowAt(paintVariant).Groups.ToArray())
                {
                    string id = region.Id;
                    form.Action("移除 " + region.Name, () => Act(() =>
                    {
                        ExitPaint();
                        editor.Graph("移除来源刚性组", () =>
                        {
                            Binding.FollowAt(paintVariant).Groups.RemoveAll(g => g.Id == id);
                            var used = new HashSet<string>(engine.State.Bindings.SelectMany(v => v.FieldIds()));
                            engine.State.Fields.RemoveAll(item => item.Id == region.MaskId && !used.Contains(item.Id));
                        }, Target.Mesh.Key);
                    }));
                }
            }

            form.Note("绘制自动显示当前字段热力图＋线框；区域选择使用线框。退出后恢复诊断页的视图设置。", 48);
            string field = b.FieldId((PaintField)paintKind, paintVariant);
            int users = field == null ? 0 : engine.State.Bindings.Count(x => x.FieldIds().Contains(field));
            form.Card("paint-data", "绘制数据与复用", false, users + " 个使用者 · 独立粘贴可重投影，共享复用要求相同签名。");
            form.Action("复制绘制数据", () =>
            {
                fieldCopy = field;
                dirty = true;
            });
            if (fieldCopy != null)
            {
                form.Action("独立粘贴", () => Act(() => editor.Graph("独立粘贴绘制", () => CopyField(fieldCopy, false), Target.Mesh.Key)));
                form.Action("共享复用", () => Act(() => editor.Graph("共享绘制", () => CopyField(fieldCopy, true), Target.Mesh.Key)));
            }

            if (users > 1)
                form.Action("复制后编辑当前绑定", () => Act(() => editor.Graph("拆分共享绘制", () => CopyField(field, false), Target.Mesh.Key)));
            var f = engine.State.Field(field);
            if (f != null && f.Paused)
            {
                form.Note(f.Reason, 60, UiKit.Accent);
                form.Action("保留备份并接受近似重投影", () => Act(() => AcceptProjection(f)));
            }
        }

        string[] SourceMemberLabels(BindingRecord binding)
        {
            return Enumerable.Range(0, binding.Variants.Count + 1).Select(part =>
            {
                var entry = engine.Catalog.Resolve(binding.SourceAt(part));
                return entry != null ? entry.Renderer.name : binding.SourceAt(part).Path + "（未解析）";
            }).ToArray();
        }

        void FollowControls(BindingRecord b)
        {
            if (paintVariant > b.Variants.Count)
                paintVariant = 0;
            form.Card("follow", "来源保形跟随", false, "身体挤压后带动来源。长度为世界单位 ×100。");
            if (!b.SourceGroup && b.Variants.Count > 0)
                form.Choice("设置来源部件", SourceMemberLabels(b), paintVariant, i =>
                {
                    ExitPaint();
                    paintVariant = i;
                }, 1);
            else if (b.SourceGroup && b.Variants.Count > 0)
                form.Choice("查看成员残差 · 参数仍统一", SourceMemberLabels(b), paintVariant, i =>
                {
                    ExitPaint();
                    paintVariant = i;
                }, 1);
            var s = MaterialSettings(b);
            var impact = engine.Follow.MaterialScope(b, b.SourceGroup ? 0 : paintVariant);
            form.Note("算法与保形材料影响：" + string.Join("、", impact.Select(m => m.Binding.Name + (m.Binding.Variants.Count > 0 ? " / 部件 " + (m.Part + 1) : "")).ToArray()) + "。挂接强度、贴合刚度与绘制字段仍各自独立。", 70);
            form.Toggle(b.SourceGroup ? "启用来源组跟随" : "启用当前部件跟随", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).Enabled, v => FollowParam(p => p.Enabled = v));
            form.Choice("跟随算法 · 可随时 A/B", new[] { "Global Shell 全局壳", "Legacy FollowGraph" }, (int)s.Algorithm, i => FollowParam(p => p.Algorithm = (FollowAlgorithm)i), 1);
            bool globalShell = s.Algorithm == FollowAlgorithm.GlobalShell;
            form.Number("跟随强度", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).Strength, v => FollowParam(p => p.Strength = v), 0, 1, 1, 1);
            form.Number("身体搜索范围 ×100", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).Range, v => FollowParam(p => p.Range = v), .00001f, 10, 100, .05f);
            form.Choice("跟随起始参数 · 保留绘制分区", new[] { "柔软贴合", "保留褶皱", "强保形" }, -1, i =>
            {
                FollowParam(p =>
                {
                    p.Preserve = i == 0 ? .15f : i == 1 ? .35f : .8f;
                    p.Correction = i == 0 ? .15f : i == 1 ? .35f : .6f;
                    p.Thickness = 1;
                    p.StableContact = p.BalancedConstraints = true;
                });
            });
            form.Note(FollowPaintMeaning(globalShell, true), 64);
            form.Number("软区保形", () => MaterialSettings(b).Preserve, v => FollowParam(p => p.Preserve = v), 0, 1, 1, .35f);
            form.Number(globalShell ? "原曲率保持" : "局部形状矫正", () => MaterialSettings(b).Correction, v => FollowParam(p => p.Correction = v), 0, 1, 1, .35f);
            form.Note(globalShell ? "保留原二面角和褶皱，减少额外折线；只改变全局约束权重，不做末尾平滑。过强会增加贴合残差。" : "矫正跟随后局部边形状，保留原褶皱；硬区与固定区保持原约束。过强时会降低贴合，可设为 0 关闭。", 56);
            form.Card("follow-shape", "来源厚度、体积与贴合", false);
            form.Number("材质厚度保留", () => MaterialSettings(b).Thickness, v => FollowParam(p => p.Thickness = v), 0, 1, 1, 1);
            form.Number("厚度配对范围 ×100", () => MaterialSettings(b).ThicknessRange, v => FollowParam(p => p.ThicknessRange = v), .00001f, 10, 100, .02f);
            form.Number("闭合实体体积保留", () => MaterialSettings(b).Volume, v => FollowParam(p => p.Volume = v), 0, 1, 1, 0);
            form.Note("厚度只约束同一连通壳层的有效对边；体积仅用于闭合实体。软硬冲突时硬区保形，剩余误差可在下方查看。", 56);
            form.Toggle("调整整体贴合间距", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).SetGap, v => FollowParam(p => p.SetGap = v));
            if (parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).SetGap)
                form.Number("最小控制点间距 ×100", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).Gap, v => FollowParam(p => p.Gap = v), 0, 10, 100, .001f);
            form.Number("来源位移上限 ×100 · 0 关闭", () => MaterialSettings(b).MaxMove, v => FollowParam(p => p.MaxMove = v), 0, 10, 100, .05f);
            form.Card("follow-solve", "来源求解与残差", false);
            form.Toggle("稳定身体匹配", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).StableContact, v => FollowParam(p => p.StableContact = v));
            if (!globalShell) form.Toggle("共同衡量贴合与保形约束", () => MaterialSettings(b).BalancedConstraints, v => FollowParam(p => p.BalancedConstraints = v));
            form.Note("稳定匹配减少近距离面切换，不跨独立身体壳层。首次对应不合适、来源移出范围后，可在当前姿态重新匹配。旧存档保留原选择。", 70);
            form.Action("按当前姿态重新匹配身体", () => Act(() => engine.Follow.ResetContacts(b.Id)));
            form.Number(globalShell ? "厚度采样预算" : "控制节点预算", () => MaterialSettings(b).Nodes, v => FollowParam(p => p.Nodes = (int)v), 16, 2048, 1, 256);
            form.Number("求解迭代", () => MaterialSettings(b).Iterations, v => FollowParam(p => p.Iterations = (int)v), 1, 24, 1, 6);
            if (globalShell)
            {
                form.Card("shell-material", "全局壳 · 材料与精度", false);
                Func<ShellSettings> shell = () => MaterialSettings(b).Shell;
                form.Choice("材料计权 · 可 A/B", new[] { "面积计权（默认）", "原版顶点计权" }, (int)s.Shell.Integration, i => FollowParam(p => p.Shell.Integration = (ShellIntegration)i), 1);
                form.Note("面积计权减少细分密度带来的材料偏差；保形与贴合比例会改变，也可能增加刷新耗时。可切换原版计权对照。", 56);
                var priorMaterial = b.FollowAt(b.SourceGroup ? 0 : paintVariant).MaterialBeforeSharing;
                if (priorMaterial != null)
                {
                    form.Note("此绑定原有材料差异已保留备份；统一材料修改会影响上方列出的绑定。", 48);
                    form.Action("将此绑定的旧材料应用到共享来源", () => FollowParam(p => FollowMaterials.Copy(priorMaterial,p)));
                }
                form.Number("软区最小应变", () => shell().SoftMin, v => FollowParam(p => p.Shell.SoftMin = v), .1f, 1, 1, .9f);
                form.Number("软区最大应变", () => shell().SoftMax, v => FollowParam(p => p.Shell.SoftMax = v), 1, 2, 1, 1.1f);
                form.Number("硬区最小应变", () => shell().HardMin, v => FollowParam(p => p.Shell.HardMin = v), .1f, 1, 1, .98f);
                form.Number("硬区最大应变", () => shell().HardMax, v => FollowParam(p => p.Shell.HardMax = v), 1, 2, 1, 1.02f);
                form.Number("贴合刚度 · 当前绑定", () => parameterEdits.Follow(b, b.SourceGroup ? 0 : paintVariant).Shell.Attachment, v => FollowParam(p => p.Shell.Attachment = v), 0, 128, 1, 16);
                form.Number("面内保形刚度", () => shell().Strain, v => FollowParam(p => p.Shell.Strain = v), 0, 256, 1, 32);
                form.Number("曲率刚度", () => shell().Bending, v => FollowParam(p => p.Shell.Bending = v), 0, 128, 1, 32);
                form.Number("刚性组刚度", () => shell().Rigid, v => FollowParam(p => p.Shell.Rigid = v), 0, 4096, 1, 1024);
                form.Number("线性求解上限", () => shell().LinearIterations, v => FollowParam(p => p.Shell.LinearIterations = (int)v), 4, 128, 1, 32);
                form.Note("应变范围是局部投影目标；有限软刚度下会有残差，诊断展示实际奇异值。防退化始终启用，不随曲率滑条关闭。", 64);
            }
            form.Dynamic(() =>
            {
                if (engine.Follow.Error != null)
                    return engine.Follow.Error;
                var member = engine.Catalog.Resolve(b.SourceAt(paintVariant));
                return member == null ? "当前成员未解析，绘制记录保留；在绑定管理中重新绑定" : engine.Follow.Diagnostic(b.Id, member.Renderer);
            }, globalShell ? 240 : 94);
        }

        void FollowParam(Action<FollowSettings> write)
        {
            var b = Binding;
            if (b == null)
                return;
            parameterEdits.EditFollow(b, b.SourceGroup ? 0 : paintVariant, write, plugin.LiveParameterPreview.Value, engine.Follow.MaterialScope(b, b.SourceGroup ? 0 : paintVariant));
        }

        FollowSettings MaterialSettings(BindingRecord b) => parameterEdits.Material(b, b.SourceGroup ? 0 : paintVariant, engine.Follow.Material(b, b.SourceGroup ? 0 : paintVariant));
        static string FollowPaintMeaning(bool shell, bool fixedField)
        {
            if (!shell) return fixedField ? "Legacy：固定 1 锁定该点；刚性组内完全固定／零跟随点会锁住整组。" : "Legacy：跟随 0 保持该点输入；刚性组内有零跟随点时整组固定。";
            return fixedField ? "Global Shell：固定 1 锚定该点。刚性组可绕单点旋转、绕两点连线旋转；三个非共线锚点才约束整体姿态。" : "Global Shell：跟随 0 只取消身体挂接，并不锁定位置；该点仍会响应保形、曲率和邻近约束。";
        }

        void AuthorSelectionActions()
        {
            if (Paint.Handle == null)
                return;
            form.Card("selection", "选区操作", false, "Shift 加选 · Alt 减选 · Ctrl 临时相机。");
            form.Dynamic(() => Paint.Handle == null ? "编辑已结束" : Paint.Members.Any(p => p.SelectionStale) ? "网格拓扑已改变：旧选区暂停，清空后可重新选择" : (Paint.Faces ? "面" : "顶点") + "选区 " + Paint.Members.Sum(p => p.State.Mask.Indices.Count) + " · " + Paint.MeshCount + " 个网格", 40);
            form.Action("全选", () => Act(() => Paint.SelectCommand(1)));
            form.Action("清空选区", () => Act(() => Paint.SelectCommand(0)));
            form.Action("反选", () => Act(() => Paint.SelectCommand(2)));
            form.Action("扩展一圈", () => Act(() => Paint.SelectCommand(3)));
            form.Action("收缩一圈", () => Act(() => Paint.SelectCommand(4)));
            foreach (var member in Paint.Members)
                WeldSettings(member.Locator);
        }

        void WeldSettings(MeshLocator mesh)
        {
            var locator = mesh.Copy();
            var settings = engine.Settings(locator, false);
            var entry = engine.Catalog.Resolve(locator);
            if (entry == null)
                return;
            var h = Target != null && Target.Mesh.Key == locator.Key ? engine.Target(Target) : engine.Handle(entry);
            form.Card("seams:" + locator.Key, "虚拟焊接 · " + entry.Renderer.name, false, h.EditWeld.Count + " 个有效接缝组 · 参考网格排除 " + h.Weld.RejectedEdges + " 个边候选");
            form.Note("绿色：有效接缝；橙色：手动排除；粉色：拒绝配对。" + string.Join("；", h.Weld.Rejected.Values.Distinct().ToArray()), 48);
            form.Toggle("同步接缝 · 平均位移", () =>
            {
                var current = engine.Settings(locator, false);
                return current == null || current.Weld;
            }, v => Act(() =>
            {
                ExitPaint();
                editor.Graph("虚拟焊接开关", () => engine.Settings(locator, true).Weld = v, locator.Key, true);
            }));
            var author = Paint.Members.FirstOrDefault(p => p.Handle == h);
            if (author != null)
                form.Action("排除选区涉及的接缝组", () => Act(() =>
                {
                    var groups = new HashSet<int>(author.Selection.Select(i => h.Weld.Groups[i]));
                    var signature = h.Signature;
                    ExitPaint();
                    editor.Graph("排除接缝组", () =>
                    {
                        var options = engine.Settings(locator, true);
                        groups.UnionWith(options.Signature == signature ? options.Excluded : new int[0]);
                        options.Signature = signature;
                        options.Excluded = groups.OrderBy(i => i).ToArray();
                    }, locator.Key, true);
                }));
            form.Action("恢复自动接缝识别", () => Act(() =>
            {
                ExitPaint();
                editor.Graph("恢复自动焊接", () =>
                {
                    var options = engine.Settings(locator, true);
                    options.Weld = true;
                    options.Excluded = new int[0];
                    options.Signature = null;
                }, locator.Key, true);
            }));
        }

        void SubdivisionTab()
        {
            if (!Full)
                return;
            form.Card("subdivide", "细分区域");
            form.Choice("编辑网格", new[] { "目标", "来源（组）", "目标与来源（组）" }, subdivisionMode, i =>
            {
                bool active = Paint.Handle != null;
                ExitPaint();
                if (editor.Building || editor.Prepared)
                    editor.CancelSubdivision();
                subdivisionMode = i;
                if (active)
                    BeginSubdivisionSelection();
            }, 1);
            if (subdivisionMode != 0 && Binding == null)
            {
                form.Note("请先选择来源组绑定，再进入来源或共同细分编辑。", 50);
                return;
            }

            form.Note("同时编辑模式内全部网格，选区分别保留；无选区的网格不细分。构建和撤销整批执行。", 52);
            form.Action(Paint.Handle != null ? "结束选择 · 恢复角色" : "开始区域选择", () => Act(() =>
            {
                if (Paint.Handle != null)
                    ExitPaint();
                else
                {
                    BeginSubdivisionSelection();
                }
            }), true);
            form.Card("selection-depth", "选区笔刷范围", false);
            form.Number("选区半径 ×100", () => Paint.SelectionRadius, v => Paint.SelectionRadius = v, .00001f, 10, 100);
            form.Toggle("半深度跟随半径", () => Paint.FollowRadius, v =>
            {
                Paint.HalfDepth = Paint.Depth;
                Paint.FollowRadius = v;
            });
            form.Number("投射半深度 ×100", () => Paint.Depth, v =>
            {
                Paint.FollowRadius = false;
                Paint.HalfDepth = v;
            }, .00001f, 100, 100);
            AuthorSelectionActions();
            form.Card("auto-selection", "自动选区", false);
            form.Number("自动选区权重阈值", () => threshold, v => threshold = v, 0, 1);
            form.Action("分析当前来源，预览自动选区", () => Act(() =>
            {
                ExitPaint();
                selectedFaces = editor.AutoSelection(Target, Binding, threshold);
            }), false, Binding != null && subdivisionMode != 1);
            form.Card("candidate", "细分构建与提交");
            form.Choice("切割次数", new[] { "1 次 · 4 倍", "2 次 · 9 倍", "3 次 · 16 倍" }, subdivisionCuts - 1, i => subdivisionCuts = i + 1, 3);
            form.Dynamic(SubdivisionGrowth, 52);
            form.Dynamic(() => "当前选区：" + SubdivisionSelectionCount() + " 个面 · " + SubdivisionMeshes().Length + " 个编辑网格", 28);
            form.Dynamic(() => editor.Status ?? "先构建候选，再确认提交；构建期间原网格保持。", 76);
            if (editor.Building)
                form.Action("取消构建", () => Act(editor.CancelSubdivision));
            else if (editor.Prepared)
            {
                if (!editor.PreparedFor(SubdivisionContext()))
                    form.Note("细分候选属于另一个目标。返回原目标后可提交，也可在这里丢弃候选。", 55);
                form.Action("确认提交细分候选", () => Act(() =>
                {
                    ExitPaint();
                    editor.CommitSubdivision(SubdivisionContext());
                    plugin.Store.Trace("subdivide committed " + SubdivisionContext());
                    BeginSubdivisionSelection();
                }), true, editor.PreparedFor(SubdivisionContext()));
                form.Action("丢弃候选", () => Act(editor.CancelSubdivision));
#if KK
                if (editor.CandidateBoneNotice.Length > 0)
                {
                    form.Card("candidate-bones", "骨骼适配详情", false, "KK 四骨近似显示，完整权重保留。");
                    form.Note(editor.CandidateBoneNotice, Math.Max(140, editor.CandidateBoneNotice.Split('\n').Length * 140));
                }
#endif
            }
            else
                form.Action("分析并构建细分候选", () => Act(() =>
                {
                    var requests = SubdivisionRequests();
                    ExitPaint();
                    plugin.Store.Trace("subdivide begin " + SubdivisionContext());
                    editor.StartSubdivisionCuts(requests, subdivisionCuts, SubdivisionContext());
                }), true);
            form.Card("restore", "细分恢复与备份", false, "保留后续绘制与烘焙；映射不可靠时保留完整备份。");
            form.Action("恢复细分 · 保留后续编辑", () => Act(() =>
            {
                ExitPaint();
                editor.RestoreMeshes(SubdivisionMeshes(), false);
            }));
            form.Action("保留备份并接受近似恢复", () => Act(() =>
            {
                ExitPaint();
                editor.RestoreMeshes(SubdivisionMeshes(), true);
            }));
        }

        void BakeTab()
        {
            if (!Full || Binding == null)
            {
                form.Note("请选择需要烘焙的来源绑定。", 40);
                return;
            }

            form.Card("bake", "烘焙设置", true, "按参考姿态保存增量，成功后关闭被烘焙来源。");
            form.Note("部分烘焙保证本次参考状态的组合误差。之后改变姿态、形态或来源参数，剩余来源会重新求解，结果可能变化。", 55);
            form.Input("输出名称", bakeName, value => bakeName = value);
            form.Card("blendshape", "形态键输出");
            form.Action("当前来源 → 形态键", () => Bake(false, true), true);
            form.Action("全部来源 → 形态键", () => Bake(true, true));
            form.Card("basis", "基础网格输出", false);
            form.Action("当前来源 → 基础网格", () => Bake(false, false));
            form.Action("全部来源 → 基础网格", () => Bake(true, false));
            form.Card("bake-result", "已有烘焙与验证", false);
            foreach (var op in engine.ActiveOperations(Target).Where(o => o.Kind == "blendshape"))
                form.Number("形态键 · " + op.Name, () => op.Weight, value => op.Weight = value, 0, 100);
            var verified = Target.Operations.LastOrDefault(o => o.Bake != null);
            if (verified != null)
                form.Note("最近烘焙验证：" + verified.Bake.SourceIds.Length + " 个来源，参考状态误差 " + verified.Bake.Error.ToString("G3") + " / 容差 " + verified.Bake.Tolerance.ToString("G3") + "。记录包含输入指纹、参数和总上限。", 65);
            foreach (var op in Target.Operations.Where(o => o.Paused))
                form.Note("保留的拓扑分支：" + op.Reason, 70, UiKit.Accent);
        }

        void Bake(bool all, bool shape)
        {
            Act(() =>
            {
                ExitPaint();
                editor.Bake(Target, Binding, all, shape, bakeName);
            });
        }

        void CheckSaveStatus()
        {
            var lines = new List<string>();
            if (Target != null && Target.Mesh.Owner.StartsWith("char:"))
            {
                lines.Add(plugin.Store.DescribeSave("character", Target.Mesh.Owner, plugin.Store.Character(Target.Mesh.Owner)));
                lines.Add(plugin.Store.DescribeSave("coordinate", Target.Mesh.Owner, plugin.Store.Character(Target.Mesh.Owner, true)));
            }

            if (KKAPI.Studio.StudioAPI.InsideStudio)
            {
                var document = plugin.Store.SceneSnapshot(engine.Catalog.StudioMap(true));
                lines.Add(plugin.Store.DescribeSave("scene", "", document));
            }

            saveStatus = string.Join("\n", lines.ToArray());
        }

        void SaveTab()
        {
            form.Card("save", "保存状态", true, "通用数据随角色卡，衣装随坐标，物件随 Studio 场景。");
            form.Note(engine.SaveNotice, 60);
            form.Dynamic(SaveSummary, 85);
            if (Target != null)
            {
                var summary = plugin.Store.CardSummary(Target.Mesh.Owner);
                if (summary.Length > 0)
                    form.Note(summary, 26 * summary.Split('\n').Length + 14);
            }
            form.Card("save-check", "完整核对保存内容", false);
            if (saveStatus != null)
                form.Note(saveStatus + "\n这是上次完整核对的结果；之后修改请重新核对。", 110);
            form.Action("完整核对保存内容 · 含网格数据", () => Act(CheckSaveStatus));
            form.Card("preset-path", "预设路径");
            form.Input("预设文件路径", presetPath, value => presetPath = value);
            if (Binding != null)
            {
                form.Card("parameter-preset", "来源参数预设", false);
                form.Action("导出当前来源参数", () => Act(() =>
                {
                    Persistence.Store.ExportParameters(Path.ChangeExtension(presetPath, "params.json"), Binding.Parameters);
                    status = "参数预设已导出；卡与场景尚需宿主保存";
                }));
                form.Action("载入参数到当前来源 · 保留绑定与网格", () => Act(() =>
                {
                    var next = Persistence.Store.ReadParameters(Path.ChangeExtension(presetPath, "params.json"));
                    ExitPaint();
                    var prior = Binding.Parameters.Copy();
                    string id = Binding.Id;
                    Binding.Parameters = next;
                    History.Add("参数预设", () =>
                    {
                        var b = engine.State.Bindings.Find(v => v.Id == id);
                        if (b != null)
                            b.Parameters = prior.Copy();
                    }, () =>
                    {
                        var b = engine.State.Bindings.Find(v => v.Id == id);
                        if (b != null)
                            b.Parameters = next.Copy();
                    });
                    status = "参数预设已载入当前来源";
                }));
            }

            form.Card("complete-preset", "完整预设", false, "导出预设不会替代角色卡或场景保存。");
            form.Action("导出完整预设", () => Act(() =>
            {
                ExitPaint();
                plugin.Store.Export(presetPath);
                status = "预设已保存：" + presetPath;
            }), true);
            if (Full)
                form.Action("读取预设并匹配所属对象", () => Act(() =>
                {
                    ExitPaint();
                    pendingPreset = DocumentCodec.Decode(File.ReadAllBytes(presetPath));
                    presetOwners.Clear();
                }));
            if (pendingPreset != null)
            {
                form.Card("import", "导入预览", true, pendingPreset.Targets.Count + " 目标 / " + pendingPreset.Bindings.Count + " 绑定；衣装索引空间 " + pendingPreset.CoordinateSpace + " → " + DataIdentity.Platform + "。未映射对象保留为待解析数据。" + (pendingPreset.CoordinateSpace == DataIdentity.Platform ? "" : "跨版本仅自动匹配常服、泳装、睡衣；其他衣装分支暂停在完整备份中。"));
                var owners = pendingPreset.Targets.Select(t => t.Mesh.Owner).Concat(pendingPreset.Bindings.Select(b => b.Source.Owner)).Concat(pendingPreset.Bindings.SelectMany(b => b.Variants.Select(v => v.Mesh.Owner))).Distinct().ToArray();
                var candidates = engine.Catalog.Owners.ToArray();
                foreach (string owner in owners)
                {
                    string mapped;
                    presetOwners.TryGetValue(owner, out mapped);
                    var labels = new[]
                    {
                        "保留未解析记录"
                    }.Concat(candidates.Select(p => p.Value != null ? p.Value.name + " (" + p.Key + ")" : p.Key)).ToArray();
                    int index = Array.FindIndex(candidates, p => p.Key == mapped) + 1;
                    form.Choice(owner, labels, index, i =>
                    {
                        if (i > 0)
                            presetOwners[owner] = candidates[i - 1].Key;
                        else
                            presetOwners.Remove(owner);
                    }, 1);
                }

                form.Action("按上述映射导入", () => Act(() =>
                {
                    Persistence.Store.RemapOwners(pendingPreset, presetOwners);
                    editor.Graph("导入预设", () => status = plugin.Store.LoadPreset(pendingPreset));
                    pendingPreset = null;
                }), true);
                form.Action("取消预设导入", () =>
                {
                    pendingPreset = null;
                    dirty = true;
                });
            }

            form.Card("recovery", "恢复备份", false, "当前保留 " + engine.State.Recoveries.Count + " 条恢复记录。");
            if (Full && engine.State.Recoveries.Count > 0)
                form.Action("恢复最近目标备份 · 其他目标保留", () => Act(() =>
                {
                    ExitPaint();
                    var backup = engine.State.Recoveries.Last();
                    editor.Graph("恢复拓扑备份", () => plugin.Store.RestoreRecovery(backup));
                    status = "已恢复备份涉及的目标";
                }));
        }

        string PerformanceText()
        {
            var stages = engine.StageMilliseconds;
            string rebuild = "重建提交 " + engine.Rebuilds + " / 相同拓扑复用 " + engine.RebuildReuse + "\n重建切片 " + engine.RebuildTiming.Report() + "\n叠加顶点上传 " + Overlay.GeometryUploads + " / 颜色上传 " + Overlay.ColorUploads + " / 选区重建 " + Overlay.SelectionRebuilds + " / 线框索引 " + Overlay.WireIndices + "\n";
            return rebuild + "本帧身体求解 " + engine.BodySolves + " 次 / 来源跟随求解 " + engine.Follow.Solves + " 次\n静态累计刷新 " + engine.Static.Refreshes + " 次\n运行链总耗时（最近 600 帧，含最终输出）\n" + engine.Timing.Report() + "\n最近帧 CPU 计时 ms（含 GPU 等待）\n解析 " + stages[0].ToString("F2") + " / 采样 " + stages[1].ToString("F2") + " / 来源 " + stages[2].ToString("F2") + " / 提交 " + stages[3].ToString("F2") + " / 输出 " + stages[4].ToString("F2") + "\n求解调试读回 " + engine.SolveReadbacks + " / 最终网格读回 " + engine.OutputReadbacks + " 次/帧\n来源跟随 " + engine.Follow.Milliseconds.ToString("F2") + " ms / 接触查询读回 " + engine.Follow.QueryReadbacks + " 次/帧\n预览准备 " + previewTiming.Report() + "\n托管堆采样峰值 " + (engine.PeakManagedBytes / 1048576f).ToString("F1") + " MiB / 进程 Gen0 GC " + engine.GcCollections + "\n历史估计 " + (History.Bytes / 1048576f).ToString("F1") + " MiB / " + History.Status + "\nUI Update " + uiTiming.Report() + "\n选择 / 绘制 " + Paint.Timing.Report() + "\n拓扑主线程分片 " + editor.BuildTiming.Report() + "\n目录扫描 " + engine.Catalog.ScanCount + " 次 / CPU " + engine.Catalog.LastScanMilliseconds.ToString("F3") + " ms / 分片峰值 " + engine.Catalog.PeakSliceMilliseconds.ToString("F3") + " ms\n" + (view != null ? view.LiveRows : 0) + " 个 UI 行对象 / " + engine.Catalog.Entries.Count + " 网格 / " + engine.State.Targets.Count + " 目标 / " + engine.State.Bindings.Count + " 来源";
        }

        void DiagnosticsTab()
        {
#if KK
            form.Card("bones", "KK 骨骼显示适配", false, "完整权重用于细分与保存回放；显示使用最强四骨并归一化。实际位置误差取决于姿态。静态模式不增加逐帧完整蒙皮计算。");
            form.Dynamic(engine.BoneDiagnostics, 240);
            form.Action("测量当前姿态的骨骼近似误差", () => Act(() => status = engine.MeasureBoneApproximation()));
#endif
            form.Card("debug", "调试视图", true, "绘制时自动切换热力图／线框，退出恢复。");
            if (Overlay.Mode == 5)
                form.Note("实际投影区域：蓝＝排除，红＝完整参与；正权重之间不按颜色削弱强度，边界按三角形内部裁剪。关闭下方选项可查看完整权重色谱。", 72);
            else
                form.WeightLegend(Overlay.Ramp);
            form.Choice(null, new[] { "材质＋热力图", "纯热力图", "线框", "作用范围", "接缝诊断" }, Overlay.Mode, i => Overlay.Mode = i, 2);
            form.Toggle("附加线框", () => Overlay.Wireframe, v => Overlay.Wireframe = v);
            form.Toggle("压力绘制显示实际投影区域", () => Overlay.EffectivePressure, v => Overlay.EffectivePressure = v);
            form.Toggle("编辑对象穿过其他物体显示", () => Overlay.AuthorThrough, v =>
            {
                Overlay.AuthorThrough = plugin.AuthorThrough.Value = v;
                Overlay.SyncAuthor();
            });
            form.Toggle("笔刷始终可见", () => Overlay.CursorThrough, v => Overlay.CursorThrough = plugin.CursorThrough.Value = v);
            form.Note("透显只在编辑会话生效：热力图、线框和选区穿过其他物体，仍保留编辑网格自身及编辑组之间的遮挡。透显不等于透选，不改变笔刷的实际作用范围。", 80);
            form.Number("叠加透明度", () => Overlay.Alpha, v => Overlay.Alpha = v, 0, 1);
            form.Toggle("显示调试视图", () => Overlay.Enabled, v =>
            {
                Overlay.Enabled = v;
                SynchronizePreviewDemand();
            });
            form.Card("performance", "性能统计", false, "目录按事件或手动刷新。静置窗口不持续扫描。");
            form.Dynamic(PerformanceText, 640);
            form.Action("重新开始性能采样", () =>
            {
                engine.ResetMetrics();
                previewTiming.Clear();
                uiTiming.Clear();
                Paint.Timing.Clear();
                editor.BuildTiming.Clear();
                engine.RebuildTiming.Clear();
            });
            form.Card("backend", "计算后端与资源预算", false);
            form.Number("撤销历史预算 MiB", () => plugin.HistoryMemoryMiB.Value, v => plugin.HistoryMemoryMiB.Value = (int)v, 16, 4096);
            form.Number("细分期间合计内存预算 MiB", () => plugin.SubdivisionMemoryMiB.Value, v => plugin.SubdivisionMemoryMiB.Value = (int)v, 64, 8192);
            form.Note("预算检查包含运行网格、绘制、历史与候选估计；不等同于进程全部内存。原生单次网格拷贝仍可能超过分片时间，诊断会记录实际峰值。", 64);
            form.Dynamic(() => engine.BackendStatus, 50);
            form.Dynamic(MeshInterop.Diagnostic, 50);
            form.Toggle("使用已验证的 GPU 计算后端", () => plugin.UseGpu.Value, value => plugin.UseGpu.Value = value);
            form.Number("CPU 工作线程", () => plugin.Workers.Value, value => plugin.Workers.Value = (int)value, 1, 16);
            form.Number("界面缩放", () => plugin.Scale.Value, value => plugin.Scale.Value = value, .6f, 2, 1, 1);
            form.Card("reports", "诊断与报告");
            if (Binding != null)
                form.Dynamic(() =>
                {
                    BindingState b;
                    return Binding != null && engine.Bindings.TryGetValue(Binding.Id, out b) ? b.Error ?? (b.Result != null ? "投影覆盖面 " + b.Result.CoveredFaces : "绑定解析中") : "等待绑定";
                }, 50);
            form.Action("导出诊断报告", () => Act(() =>
            {
                string path = Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "FleshSqueeze"), "diagnostic-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "FleshSqueeze " + DataIdentity.Platform + " 0.1.0-preview." + DataIdentity.Preview + " · UGUI\nUnity " + Application.unityVersion + "\nGPU " + SystemInfo.graphicsDeviceName + "\n" + engine.BackendStatus + "\n" + MeshInterop.Diagnostic() + "\n" + PerformanceText() + "\n" + Paint.Diagnostic() + "\nOverlay: " + Overlay.ResourceIssue + " / geometry uploads=" + Overlay.GeometryUploads + " / color uploads=" + Overlay.ColorUploads + "\n" + engine.LastError);
                File.AppendAllText(path, "\n" + BindingDiagnostic() + "\n" + engine.BoneDiagnostics() + "\n" + plugin.Store.Diagnostics);
                plugin.Log("Diagnostic saved: " + path);
                status = path;
            }));
            form.Action("执行宿主网格自检", () => Act(() => status = HostChecks.Run()));
            form.Card("shortcuts", "快捷键", false, "使用 BepInEx 格式，例如 Z + LeftControl。");
            Shortcut("显示 / 隐藏窗口", plugin.Toggle);
            Shortcut("撤销", plugin.Undo);
            Shortcut("重做", plugin.Redo);
            Shortcut("备用重做", plugin.RedoAlternate);
            Shortcut("笔刷放大", plugin.Larger);
            Shortcut("笔刷缩小", plugin.Smaller);
            Shortcut("退出绘制", plugin.Cancel);
            string[] tools =
            {
                "增加",
                "减少",
                "设值",
                "平滑"
            };
            for (int i = 0; i < 4; i++)
                Shortcut(tools[i], plugin.ToolKeys[i]);
            form.Note("中文 UGUI 文本已标记 XUAIGNORE；不改变游戏或其他插件的翻译设置。", 50);
        }

        string SaveSummary()
        {
            var lines = new List<string>();
            if (Target != null && Target.Mesh.Owner.StartsWith("char:"))
            {
                lines.Add(plugin.Store.DescribeReceipt("character", Target.Mesh.Owner));
                lines.Add(plugin.Store.DescribeReceipt("coordinate", Target.Mesh.Owner));
            }

            if (KKAPI.Studio.StudioAPI.InsideStudio)
                lines.Add(plugin.Store.DescribeReceipt("scene", ""));
            return string.Join("\n", lines.ToArray());
        }

        void Shortcut(string label, BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut> config)
        {
            form.Input(label, config.Value.Serialize(), value => plugin.Try(() => config.Value = BepInEx.Configuration.KeyboardShortcut.Deserialize(value)), true);
        }
    }
}
