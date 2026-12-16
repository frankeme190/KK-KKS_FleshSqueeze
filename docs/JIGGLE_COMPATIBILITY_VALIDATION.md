# KKS JigglePhysics 联动测试版

本批交付 FleshSqueeze **0.1.0-preview.22** 与 Jiggle **0.11.4.4-fleshsqueeze**，以用户完成更新的 Jiggle 0.11.4 为基线。补丁在 `compat/KKS_JigglePhysics` 独立副本维护，原工程保持。原版源码快照与更新散列保存在 `SOURCE_SNAPSHOT.json`、`SOURCE_UPDATE.json`，发行差异见 `DELIVERY_MANIFEST.json`。保留 0.11.4.2 的 [细分塌陷修复](JIGGLE_SUBDIVISION_FIX.md)，用户已确认原场景塌陷解决；0.11.4.3 的 [第一批性能优化](JIGGLE_PERFORMANCE_VALIDATION.md)已获用户“有效”反馈，0.11.4.4 的表面融合／矩阵引用与同负载对照见 [第二批性能验证](JIGGLE_PERFORMANCE2_VALIDATION.md)。FleshSqueeze DLL 保持 preview.22。

## 实现及边界

- 两款插件通过可选的 MeshInterop v1 协作，没有新增强制安装依赖。Jiggle 原骨骼继续提供动画输入，虚拟骨架／PostSkin 提供物理姿态；FleshSqueeze 私有基础网格提供不含实时挤压的输入，输出仍写回自己的工作网格。
- 每帧顺序为：编辑暂停准备 → 所有角色物理计算 → 物理输入准备 → FleshSqueeze 求解一次 → 所有角色显示提交 → 编辑显示同步。摄像机回调保留独立运行的回退，同帧不重复求解。
- FastRig 采用实际虚拟骨架；其细分／权重平滑产生的显示权重只写进私有采样网格，完整逻辑骨骼权重和保存数据保持独立。PostSkin 使用同一套每顶点位置／法线变换；逆映射包含物理变换。
- 静态增量固定在绑定空间，物理运动不使其重新求解。PostSkin 低频输出的已显示快照仅用于拾取／预览，不作为求解输入。没有显示请求时不读取该快照。
- 工作网格内容改变后通知 Jiggle 刷新其细分缓存；拓扑提交先发布已经校验的候选输出，再进行姿态采样，失败恢复旧网格。Jiggle 在网格实例或顶点数变化时立即重建对应 Renderer。
- 绘制暂停同时暂停该角色 Jiggle；恢复时重置采样时钟，避免补算暂停期间的时间。两边目录都排除私有采样器及调试／物理代理。
- 原材质、逐材质槽与全局 MaterialPropertyBlock、形态键、阴影设置继续传递到物理代理。PostSkin 使用中性采样器修复负／非均匀缩放的重复应用。
- **未处理网格的 FastRig 保留 GPU 求解。** 活动输入含 Jiggle 细分／平滑网格或 PostSkin 时，本帧采用 CPU 姿态适配；GPU 用户偏好保留。它是保证显示映射正确的取舍，不代表已满足真实高密度场景 60 FPS。

Jiggle 当前入口仅为 **KKS Studio**。FleshSqueeze 的 Maker／游戏入口保留独立运行，本批没有把 Jiggle 扩展到这些模式。KK 没有生成新发行版或覆盖安装。

## 数据与版本

FleshSqueeze 继续使用 schema 3、Algorithm 3 和原保存 ID；物理姿态、代理骨架和私有采样器不写进其卡／场景。当前 KK/KKS 载荷双向交换的解压 JSON 逐字节一致，见 `test-results/cross-game-data.txt`。

Jiggle 保持上游 0.11.4 的 **Scene V6**。上游已经拒绝 V1–V5，本补丁没有添加这些历史物理场景的迁移，也不能把它们标记为保存兼容通过。FleshSqueeze 的既有载荷另行保留。

## 自动证据

| 检查 | 证据与实际范围 |
|---|---|
| 联动原生运行 | `test-results/jiggle-native.txt`：真实 Unity 2019.4.9f1，真实两边引擎／物理／代理／细分；Studio 身份及 BepInEx 入口使用测试适配器 |
| Blender 数学／核心 | `test-results/core.txt`：583 项、30 个 Blender 夹具 |
| 作者工具 | `test-results/unity-ui.txt`：1736 项，真实 UGUI、目录、绘制、选区、细分、保存及两种烘焙回归 |
| 原生网格／GPU | `test-results/unity-host.txt`、`unity-gpu.txt`，实际宿主检查结果单独保留 |
| 保存和跨平台载荷 | `test-results/persistence.txt`、`cross-game-data.txt`，不代替游戏原生容器互转 |
| 实际程序集构建 | `test-results/kks-build.txt`、`jiggle-build.txt`，编译不等于已安装或游戏验收 |
| 联动性能 | `test-results/jiggle-performance`：同密度改前／改后及全量位置／法线／切线对照；隔离宿主不是实际游戏 FPS |

联动夹具包含 FastRig／PostSkin 的 0–2 级 Jiggle 细分、FleshSqueeze 连续细分、负／非均匀缩放、形态键、零效果／释放、无输出反馈、暂停编辑、20／30／60 Hz 静态显示与拾取、材质覆盖、双角色实际绑定和双方数据重载。输入失败不会中断其他角色的物理／显示。局部顶点位置比较容差为 `3e-5`，它是夹具断言，不是任意角色动画的误差保证。

## 游戏复测步骤

先保留旧场景备份，关闭 KKS／Studio，再成套替换包内的两个插件目录；不要保留第二份同名 DLL。FleshSqueeze DLL 与 KKS 资源必须同目录。仅更新其中一款不能获得这批联动功能。

1. 在新 Studio 场景加入角色，按现有 Jiggle 流程扫描、启用胸／腹等测试骨骼。FleshSqueeze 绑定身体与衣服；两边诊断应显示 MeshInterop 已连接。先设明显的小幅挤压，确认原材质／皮肤显示正常。
2. 静态模式关闭 FleshSqueeze 窗口和调试视图，播放动作。挤压应保留且自然随物理运动，不按动作重新求解。再试实时模式，确认身体和来源的物理可见位置被用于挤压。
3. 分别切 Jiggle FastRig、PostSkin、Auto，并对 Jiggle 网格设 0／1／2 级细分。保持 FleshSqueeze GPU 偏好开启：原始 FastRig 走 GPU；需要适配的路径可以走 CPU，不应永久关闭偏好。
4. FleshSqueeze 对身体／来源组做 1–3 级细分、撤销／重做，并更改参数。可见物理网格应立即同步；不得残留粗网格或旧顶点索引。开启来源跟随／保形，确认叠加没有裂缝或突然回到旧形状。
5. 进入压力／保护绘制。默认暂停应同时停住当前角色物理，笔刷／热力图贴合可见表面；退出恢复。PostSkin 输出设 20／30 Hz 再检查笔刷偏移。关闭预览后转动相机检查帧率。
6. 保存并重载场景，复制角色，切换衣装再切回。两边参数、来源绑定、绘制数据及拓扑应恢复。分别执行参考姿态的形态键／基础网格烘焙；不应把瞬时物理姿态写进基础网格。
7. 依次叠加 MaterialEditor、皮肤覆盖、Pushup、Uncensor Selector，检查材质槽覆盖、原生形态键、换体重建；记录双方版本、模式、顶点数、动作、诊断和日志。

**待验收：** 上述真实 Studio 操作、复杂来源跟随／烘焙组合、录像导出、实际 Mod 组合，以及高密度 1–2 角色的平均／p95／p99、GC 和峰值内存。本批是联动测试版，RC／完整兼容关卡仍未关闭。
