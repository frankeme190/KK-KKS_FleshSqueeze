"""Build the illustrated, six-page preview.13 user guide from project UI evidence."""

from pathlib import Path
from xml.sax.saxutils import escape
import math

from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib.utils import ImageReader
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas
from reportlab.platypus import Paragraph, Table, TableStyle
from pypdf import PdfReader


ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "output" / "pdf" / "FleshSqueeze_Quick_Guide_zh-CN.pdf"
IMAGES = ROOT / "docs" / "test-results"
PW, PH = A4
MARGIN = 36
WIDTH = PW - 2 * MARGIN
INK = colors.HexColor("#1D2733")
MUTED = colors.HexColor("#596779")
ACCENT = colors.HexColor("#F39B95")
ROSE = colors.HexColor("#FFF0ED")
MINT = colors.HexColor("#E9F4EE")
LINE = colors.HexColor("#D9E0E8")
BG = colors.HexColor("#F7F8FA")

pdfmetrics.registerFont(TTFont("Guide", "C:/Windows/Fonts/msyh.ttc", subfontIndex=0))
pdfmetrics.registerFont(TTFont("GuideBold", "C:/Windows/Fonts/msyhbd.ttc", subfontIndex=0))
pdfmetrics.registerFontFamily("Guide", normal="Guide", bold="GuideBold")
OUT.parent.mkdir(parents=True, exist_ok=True)
c = canvas.Canvas(str(OUT), pagesize=A4, pageCompression=1)
c.setTitle("FleshSqueeze 简明图文使用说明书")
c.setAuthor("FleshSqueeze")
c.setSubject("KKS preview.13 常用绑定、参数、绘制、细分、跟随、烘焙及保存")


def paragraph(text, top, x=MARGIN, width=WIDTH, size=10.3, leading=16, color=INK):
    style = ParagraphStyle(
        "body", fontName="Guide", fontSize=size, leading=leading,
        textColor=color, wordWrap="CJK", splitLongWords=True,
    )
    p = Paragraph(text, style)
    _, height = p.wrap(width, PH)
    p.drawOn(c, x, PH - top - height)
    return top + height


def label(text, x, top, size=11, bold=False, color=INK):
    c.setFont("GuideBold" if bold else "Guide", size)
    c.setFillColor(color)
    c.drawString(x, PH - top - size, text)


def panel(x, top, width, height, fill=colors.white, stroke=LINE):
    c.setFillColor(fill)
    c.setStrokeColor(stroke)
    c.setLineWidth(.6)
    c.roundRect(x, PH - top - height, width, height, 8, stroke=1, fill=1)


def heading(text, top):
    label(text, MARGIN, top, 13, True)
    return top + 24


def page(index, title, subtitle):
    c.bookmarkPage(f"section-{index}")
    c.addOutlineEntry(title, f"section-{index}", level=0)
    c.setFillColor(BG)
    c.rect(0, 0, PW, PH, fill=1, stroke=0)
    panel(MARGIN, 27, 31, 31, ACCENT, ACCENT)
    label("FS", MARGIN + 6, 34, 13, True)
    label("FleshSqueeze", MARGIN + 43, 29, 17, True)
    label("KKS / preview.13 / 简明使用说明", MARGIN + 43, 51, 9, color=MUTED)
    label(f"{index:02d}", PW - MARGIN - 32, 29, 22, True, MUTED)
    label(title, MARGIN, 85, 23, True)
    paragraph(subtitle, 119, size=10.2, leading=15, color=MUTED)
    c.setStrokeColor(LINE)
    c.line(MARGIN, 39, PW - MARGIN, 39)
    label("FleshSqueeze · KKS · 2026-10-03", MARGIN, PH - 29, 8.5, color=MUTED)
    c.setFont("Guide", 8.5)
    c.drawRightString(PW - MARGIN, 18, f"{index} / 6")


def finish(bottom):
    if bottom > PH - 55:
        raise ValueError(f"Content overlaps footer: {bottom:.1f} > {PH - 55:.1f}")
    c.showPage()


def screenshot(name, top, crop, width=WIDTH, x=MARGIN, caption=None, marks=()):
    source = ImageReader(str(IMAGES / name))
    iw, ih = source.getSize()
    cx, cy, cw, ch = crop
    scale = width / cw
    height = ch * scale
    c.saveState()
    clip = c.beginPath()
    clip.rect(x, PH - top - height, width, height)
    c.clipPath(clip, stroke=0, fill=0)
    c.drawImage(source, x - cx * scale, PH - top - (ih - cy) * scale,
                width=iw * scale, height=ih * scale)
    c.restoreState()
    for number, sx, sy in marks:
        bx, by = x + (sx - cx) * scale, PH - top - (sy - cy) * scale
        c.setFillColor(ACCENT)
        c.setStrokeColor(colors.white)
        c.setLineWidth(1)
        c.circle(bx, by, 9, fill=1, stroke=1)
        c.setFillColor(INK)
        c.setFont("GuideBold", 10)
        c.drawCentredString(bx, by - 3.5, str(number))
    bottom = top + height
    if caption:
        bottom = paragraph(caption, bottom + 7, x, width, 8.4, 12, MUTED)
    return bottom


def note(text, top, fill=ROSE, size=10.1):
    style = ParagraphStyle("note", fontName="Guide", fontSize=size,
                           leading=15, wordWrap="CJK", textColor=INK)
    p = Paragraph(text, style)
    _, height = p.wrap(WIDTH - 26, PH)
    panel(MARGIN, top, WIDTH, height + 24, fill)
    p.drawOn(c, MARGIN + 13, PH - top - 12 - height)
    return top + height + 24


def table(headers, rows, widths, top, size=10):
    style = ParagraphStyle("table", fontName="Guide", fontSize=size,
                           leading=14.5, wordWrap="CJK", textColor=INK)
    data = [[Paragraph("<b>" + escape(x) + "</b>", style) for x in headers]]
    data.extend([[Paragraph(x, style) for x in row] for row in rows])
    t = Table(data, colWidths=widths, hAlign="LEFT")
    t.setStyle(TableStyle([
        ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#E8EDF2")),
        ("ROWBACKGROUNDS", (0, 1), (-1, -1), [colors.white, BG]),
        ("VALIGN", (0, 0), (-1, -1), "TOP"),
        ("LEFTPADDING", (0, 0), (-1, -1), 10),
        ("RIGHTPADDING", (0, 0), (-1, -1), 10),
        ("TOPPADDING", (0, 0), (-1, -1), 7),
        ("BOTTOMPADDING", (0, 0), (-1, -1), 7),
        ("LINEBELOW", (0, 0), (-1, 0), .6, LINE),
    ]))
    _, height = t.wrap(WIDTH, PH)
    t.drawOn(c, MARGIN, PH - top - height)
    return top + height


def step(number, title, body, x, top, width):
    panel(x, top, width, 64)
    label(str(number), x + 11, top + 10, 15, True, colors.HexColor("#BF625C"))
    label(title, x + 35, top + 10, 10.5, True)
    paragraph(body, top + 30, x + 12, width - 24, 9.3, 13.5, MUTED)


def arrow(x1, x2, top):
    y = PH - top
    c.setStrokeColor(MUTED)
    c.setLineWidth(1.2)
    c.line(x1, y, x2, y)
    c.line(x2 - 4, y + 3, x2, y)
    c.line(x2 - 4, y - 3, x2, y)


def mini_card(title, body, x, top, width, height, fill=colors.white):
    panel(x, top, width, height, fill)
    paragraph("<b>" + title + "</b>", top + 12, x + 13, width - 26, 11.2, 16)
    bottom = paragraph(body, top + 39, x + 13, width - 26, 10, 15, MUTED)
    if bottom > top + height - 8:
        raise ValueError(f"Card text exceeds panel: {title}")


# 1: Binding and the new workspace.
page(1, "第一次使用：建立绑定", "目标是被挤压的身体；来源是衣服、饰品或工作区网格。先从一个目标、一个来源开始。")
y = screenshot("ui-cards-default.png", 157, (96, 77, 1238, 801),
               caption="主界面示意：编号对应下方步骤。图片来自隔离 UGUI 样本，网格名称与数量仅作示例。",
               marks=((1, 257, 355), (2, 513, 365), (3, 508, 795), (4, 670, 292)))
y += 12
half = (WIDTH - 12) / 2
step(1, "选中角色，打开窗口", "Studio 工作区选角色／物件后按 F8；Maker 使用当前角色。", MARGIN, y, half)
step(2, "选择目标身体", "在对象、目标列表中选身体网格；选择后自动高亮。", MARGIN + half + 12, y, half)
step(3, "添加衣服或饰品", "点“+ 添加来源”，展开归属与类别，选择可见网格。", MARGIN, y + 76, half)
step(4, "确认绑定，再调参", "在弹窗点“确认绑定到目标”，回到参数页调节效果。", MARGIN + half + 12, y + 76, half)
y = note("<b>页面操作：</b>点击卡片标题展开／收起；空白或卡片间隙按住左键上下拖动。顶栏“实时效果 ON”是总开关，静态／实时模式在参数页。", y + 152, size=9.6)
finish(y)


# 2: Parameters, defaults, and static vs realtime.
page(2, "调参：先掌握四个常用量", "参数页的常用项直接展开；曲线、过渡、平滑和跟随设置按需展开。")
y = screenshot("ui-cards-default.png", 154, (558, 329, 735, 419),
               caption="常用调节卡片示意。数字可直接输入，右侧小按钮重置为默认值。")
y = table(["常用参数", "主要控制"], [
    ["总强度", "整体挤压幅度。先小幅调整，避免一次拉得过大。"],
    ["凹陷深度", "向身体内部压入的深度。"],
    ["外鼓高度", "挤压区域附近的外部凸起高度。"],
    ["外鼓宽度", "外鼓分布的范围；边界过渡再用外沿平滑调节。"],
], [117, WIDTH - 117], y + 13)
y = paragraph("<b>新绑定默认：</b>原版多项式曲线，渐变形状 12；棱角平滑 0.5／6 次；外沿平滑宽度显示 0.3。距离 ×100 是界面缩放单位，不能直接当作所有模型的厘米。", y + 10, size=9.4, leading=14)
y += 12
mini_card("静态（默认）", "动画继续，调参／绘制或换装后刷新。手动按新姿态更新，点“按当前姿态刷新静态效果”。", MARGIN, y, half, 98, MINT)
mini_card("实时", "跟随身体和来源运动重新计算。需要动态接触变化时，在运行方式卡片切换。", MARGIN + half + 12, y, half, 98)
finish(y + 98)


# 3: Painting, field semantics, and deferred deformation.
page(3, "绘制：先确认画在谁身上", "绘制页选字段 → 点“开始绘制” → 作者工具条选“绘制” → 调笔刷 → 在模型上操作。")
y = screenshot("ui-author.png", 154, (496, 282, 750, 143),
               caption="作者工具条示意。热力图从蓝色 0 到红色 1；红色含义取决于当前字段。")
y = table(["字段／实际网格", "0 与 1 的意义"], [
    ["来源压力／衣服", "投影裁剪：<b>0 排除</b>，所有正值完整参与。用“设值 0”排除绳头；灰值不减弱身体挤压。"],
    ["目标保护／身体", "默认解释下，0 允许挤压，1 完全保护。需要禁止身体某处变形时用它。"],
    ["来源跟随／衣服", "0 不接受该点驱动，1 完整跟随身体挤压。"],
    ["来源保形／衣服", "0 为软区；接近 1 的区域优先保持原形。硬扣件可设为 1。"],
    ["来源固定／衣服", "0 不固定，1 保持来源的动画输入位置，并约束邻近求解，属于高级锚点。"],
], [133, WIDTH - 133], y + 15, size=9.8)
y = paragraph("旧绑定如仍为原版减压：参数 → 压力与身体保护 → 压力用途，切为投影裁剪后再按上表绘制。", y + 9, size=9.1, leading=13.5, color=MUTED)
y = heading("最常用的一笔", y + 12)
y = paragraph("看顶部“正在绘制”确认网格；选择增加／减少／设值／平滑，再调半径和强度。已有权重为 1 时增加不会改变，改用减少或设值。填充／清空是一次整字段操作，可切为仅选区。", y, leading=16)
y = note("<b>默认松开后更新形变。</b>拖动时预览权重；松开统一刷新身体与来源。想随笔变形，展开“范围、衰减与更新”，开启“绘制时实时更新形变”。开始绘制默认暂停当前角色，退出后恢复。", y + 14, size=9.8)
y = paragraph("<b>结束：</b>点“退出绘制 · 恢复角色状态”或 Esc。<b>快捷：</b>1／2／3／4 切笔刷，［／］改半径，Ctrl+Z／Ctrl+Y 撤销／重做。进入压力或保护绘制会自动启用对应字段作用。", y + 11, size=9.5, leading=14.5)
finish(y)


# 4: Selection and subdivision, with a vector topology diagram.
page(4, "选择区域，再局部细分", "需要更多局部细节时先从 1 级开始。每批可选 1-3 级，可继续叠加。")
y = paragraph("<b>细分 → 开始区域选择</b>默认进入“面／框选”。框选可以从空白开始；刷选适合沿局部表面选取。开启透选可包含当前网格背面与自身遮挡部分。", 155)
y += 17
panel(MARGIN, y, WIDTH, 171)
cell = WIDTH / 3
for index, (division, title, detail) in enumerate(((1, "原面", "1 个面"), (2, "1 级", "4 个子面"), (8, "3 级", "64 个子面"))):
    x = MARGIN + index * cell
    label(title, x + 16, y + 12, 11, True)
    tx, ty, side = x + 30, PH - y - 133, 111
    altitude = side * math.sqrt(3) / 2
    path = c.beginPath()
    path.moveTo(tx, ty)
    path.lineTo(tx + side, ty)
    path.lineTo(tx + side / 2, ty + altitude)
    path.close()
    c.setFillColor(ROSE)
    c.drawPath(path, stroke=0, fill=1)
    c.setStrokeColor(colors.HexColor("#B5736D"))
    c.setLineWidth(.65)
    for k in range(division + 1):
        t = k / division
        c.line(tx + side * t / 2, ty + altitude * t, tx + side - side * t / 2, ty + altitude * t)
        c.line(tx + side * t, ty, tx + side * t / 2, ty + altitude * t)
        c.line(tx + side * t, ty, tx + side / 2 + side * t / 2, ty + altitude * (1 - t))
    label(detail, x + 16, y + 146, 9.5, color=MUTED)
y = paragraph("拓扑示意：选中父面的子面继续选中；边界修补可能额外拆分邻面，实际数量看候选提示。", y + 180, size=9, leading=13, color=MUTED)
y = heading("提交顺序", y + 15)
gap = 14
boxw = (WIDTH - gap * 3) / 4
for i, title in enumerate(("开始区域选择", "选择 1／2／3 级", "分析并构建\n细分候选", "确认提交\n细分候选")):
    x = MARGIN + i * (boxw + gap)
    panel(x, y, boxw, 49, MINT if i == 3 else colors.white)
    paragraph("<b>" + title.replace("\n", "<br/>") + "</b>", y + 10, x + 8, boxw - 16, 9.6, 14)
    if i < 3:
        arrow(x + boxw + 2, x + boxw + gap - 2, y + 25)
y += 65
y = table(["选择操作", "用法"], [
    ["加选／减选", "Shift+左键加选；Alt+左键减选。也可用工具条按钮。"],
    ["临时操作相机", "按住 Ctrl；释放后重新按鼠标开始编辑，不会接着旧笔划。"],
    ["恢复／撤销", "Ctrl+Z／Y；或展开“细分恢复与备份”。候选不满意可取消构建／丢弃。"],
], [119, WIDTH - 119], y, size=9.7)
y = note("<b>保留与接缝：</b>细分后选区继承，UV、骨骼与原生形态同步。虚拟焊接默认开启。选区只属于本次会话，不写入卡或场景；无法可靠恢复时先保留备份。", y + 14, size=9.7)
finish(y)


# 5: Following and both bake outputs, with button diagrams.
page(5, "让来源跟随，并选择烘焙输出", "新绑定默认跟随身体。旧绑定请展开“来源保形跟随”，开启“启用当前部件跟随”。")
third = (WIDTH - 24) / 3
for i, (title, body, fill) in enumerate((
    ("软衣服：跟随", "跟随权重通常为 1。保形保持较低，让衣服跟着身体移动。", ROSE),
    ("硬扣件：保形", "来源保形涂 1。<br/>需要完整硬区时，选择来源区域并创建刚性组。", MINT),
    ("锚点：固定", "固定 1 保持动画输入位置。<br/>仍随动画移动，并约束邻区。", colors.white),
)):
    mini_card(title, body, MARGIN + i * (third + 12), 156, third, 130, fill)
y = paragraph("默认局部形状矫正为 0.35。加强保形可能保留更多间距；先比较默认效果。刚性组有跟随 0 或完全固定的成员时，整组固定。", 301, size=9.7, leading=15)
y = heading("烘焙页：按当前来源或全部来源选择按钮", y + 25)
for index, (title, buttons, body) in enumerate((
    ("形态键输出", ("当前来源 → 形态键", "全部来源 → 形态键"), "生成可调权重的形态键。展开“已有烘焙与验证”，用 0-100 控制效果。"),
    ("基础网格输出", ("当前来源 → 基础网格", "全部来源 → 基础网格"), "展开该卡片后操作。直接形成插件管理的基础层；仍可撤销，不改游戏原始模型文件。"),
)):
    x = MARGIN + index * (half + 12)
    panel(x, y, half, 205)
    label(title, x + 14, y + 13, 12, True)
    for j, button in enumerate(buttons):
        panel(x + 13, y + 45 + j * 43, half - 26, 33, ACCENT if index == 0 and j == 0 else colors.HexColor("#E8EDF2"), LINE)
        paragraph(button, y + 53 + j * 43, x + 22, half - 44, 10, 14)
    paragraph(body, y + 136, x + 14, half - 28, 9.8, 15, MUTED)
y = paragraph("上方为按钮与输出关系示意。选择一个已有绑定，填写输出名称，再按对应按钮。", y + 214, size=9, leading=13, color=MUTED)
y = note("<b>烘焙使用参考／静止姿态和基础形态，不保存当前动作。</b>成功后只关闭被烘焙来源的运行作用；来源跟随输出一并保留。失败时保留当前结果，先看状态提示。Ctrl+Z 可撤销。", y + 15, size=9.8)
y = paragraph("<b>静态 ≠ 烘焙：</b>只是想减少运动时重算，保持静态即可，不必烘焙。参考姿态与当前动作不同，烘焙外观也可能不同。", y + 15, size=10, leading=16)
finish(y)


# 6: Saving and concise troubleshooting.
page(6, "保存：使用游戏自己的保存按钮", "通用数据、衣装绑定和场景物件各有归属；预设便于复用。关闭窗口不会替你保存。")
for i, (title, body) in enumerate((
    ("角色卡", "角色通用数据；衣装分支按已有记录保留。"),
    ("坐标卡", "当前衣装绑定。衣服／饰品通常选此归属。"),
    ("Studio 场景", "场景物件、跨角色绑定及场景编辑结果。"),
)):
    mini_card(title, body, MARGIN + i * (third + 12), 158, third, 108)
y = paragraph("在 <b>参数 → 绑定管理 → 保存归属</b>检查当前绑定；然后用游戏按钮保存角色卡、坐标卡或 Studio 场景。已有卡重载恢复对应参数、权重、细分和烘焙记录。", 282)
y = note("<b>要导出复用：</b>保存 → 完整预设 → 导出完整预设（.fsq）。导入时先读取并匹配所属对象，再确认映射。参数预设只保存当前来源参数，不代替完整预设或游戏保存。", y + 13, MINT, 9.8)
y = heading("遇到问题，先检查这四处", y + 22)
y = table(["现象", "先做什么"], [
    ["列表找不到衣服", "先选 Studio 工作区节点，并确认来源可见。<br/>其他工作区物件可开启“全部对象”；地图仍不在范围内。"],
    ["角色运动，勒肉没变化", "先看是否静态。点“按当前姿态刷新静态效果”，或切到实时；静态本来就不因运动重算。"],
    ["全红，画了看不出变化", "先确认“正在绘制”的网格与字段；用减少／设值 0 或清空对照。默认松开后才更新形变。"],
    ["看不到调试图／效果", "诊断 → 调试视图；再检查总开关、目标／来源开关、来源可见性与底部失配提示。"],
], [125, WIDTH - 125], y, size=9.7)
y = paragraph("绘制会临时显示热力图与线框，退出后恢复诊断设置。需要反馈时：<b>诊断 → 导出诊断报告</b>，附版本、失败步骤与 BepInEx/LogOutput.log。", y + 15, size=9.8, leading=15)
y = paragraph("本说明对应 preview.13。示意图使用隔离界面样本；正式游戏视觉与完整兼容仍在验收。", y + 12, size=8.7, leading=13, color=MUTED)
finish(y)

c.save()
reader = PdfReader(OUT)
assert len(reader.pages) == 6
assert len(reader.outline) == 6
text = "\n".join(p.extract_text() or "" for p in reader.pages)
for required in ("确认绑定到目标", "静态", "所有正值完整参与", "松开", "1-3", "参考", "不会替你保存"):
    assert required in text, required
print(f"Created {OUT} | {len(reader.pages)} pages | {OUT.stat().st_size:,} bytes | text/steps present")
