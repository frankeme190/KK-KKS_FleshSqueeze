# KK Jiggle Physics 测试版

版本 `0.11.4.6-kk-preview.1`，仅 **KK CharaStudio**。插件 GUID 为 `local.kk.jigglephysics`，窗口快捷键默认 **Ctrl+F10**。需要游戏已有 BepInEx、KKAPI 和 ExtendedSave。构建产物位于 `bin/KK_JigglePhysics.dll`。

本版同步 KKS 0.11.4.6 的绑定修复。读档等待角色就绪，晚加载的丝袜或衣服会补绑并继承已保存的 Renderer 设置。换人或重载前恢复原网格并撤下旧代理。FastRig 代理随原网格销毁，FleshSqueeze 在骨骼不变时更新同一个 Renderer 的细分网格仍会单独刷新。

保留 KKS 0.11.4.5 的 Blender 物理核心、Auto/FastRig/PostSkin、网格处理、预设、性能优化和 FleshSqueeze 协议 1 联动。KK 适配使用 Unity 5.6/实际游戏 CLR 2 程序集，旧运行库并行处理采用可复用工作块。动画后采样使用晚期标记与首个有效相机 pre-cull；无有效相机时使用晚期更新，诊断显示实际阶段。

KK 每个网格最多 **65,535 顶点**。新增处理会在超限前取消，保留原网格和存档中的预算；本版没有分块显示。KK 渲染使用原生四骨影响。Jiggle 自身细分仍是连续 midpoint 细分 0–2 级；FleshSqueeze preview.26 的切割 1–3 已单独验证，两个参数语义不同。

两版沿用共同的场景 V6、预设 V1 和历史 ExtendedSave 标识 `local.kks.jigglephysics`。载荷与预设可互读；游戏自身场景容器转换、不同身体/骨骼路径的自动匹配仍需分别处理。版本 1–5 的场景迁移未在本次增加。

## 安装与测试

1. 保存并退出 KK/CharaStudio。备份游戏目录里的 `BepInEx/plugins/KK_JigglePhysics/KK_JigglePhysics.dll`，再用新构建的 DLL 替换它。保留原配置和 FleshSqueeze 预设。
2. 打开 Studio，选中角色，按 Ctrl+F10 打开窗口，扫描选中角色。先启用少量身体骨骼，使用 Auto。骨骼矩阵不能由 FastRig 精确表示时，Auto 使用 PostSkin；强制 FastRig 会显示矩阵误差提示。
3. 播放动作，确认显示更新、诊断无持续异常；暂停、开关效果和重新扫描后确认恢复。
4. 启用 FleshSqueeze preview.26，先测试静态效果，再测试实时、两边细分和还原；关注原材质、接缝及输入反馈。
5. 用已有场景卡复测。保存并重开后检查丝袜是否随大腿 Jiggle，再连续换人，确认旧衣物和饰品没有残留。

回退时退出游戏，恢复安装脚本备份的 DLL；首次安装可移除本插件 DLL，保留配置和存档。不要对备份目录执行未知路径的递归删除。

## 开发检查

`build-kk.ps1` 使用 KK 实际程序集编译。`test-math.ps1` 是 .NET 4 的 Unity 数学替身回归；`test-portable.ps1` 另在实际 KK 玩家 Mono 和 KKS Unity 2019 中验证数学与数据。`test-native.ps1` 与 `-FramesOnly` 分别运行 Unity 5.6 网格/联动检查和跨帧检查；`test-game.ps1` 在独立目录执行实际 KK Studio 入口/角色扫描/显示/恢复检查。

原生与跨宿主检查依赖本 FleshSqueeze 工程及 KKS 基线源码；单独的 KK 源码包可以构建和运行替身数学测试。测试代码和 BepInEx 测试插件不进入游戏发行目录。
