# Jiggle KK 0.11.4.5-kk-preview.1 验证

2026-10-05 完成 KK Studio 预览版构建和运行检查。独立代码在 `compat/KK_JigglePhysics`，以 KKS Jiggle 0.11.4.5-fleshsqueeze 为基线。KKS/FS 原源码及已安装文件有独立散列保护记录。

## 实现与平台边界

- 使用 KK 实际 Unity 5.6.2f1、CLR 2.0、BepInEx 5.4.22、KKAPI 1.42.1.1 与 ExtendedSave 程序集。独立插件 GUID `local.kk.jigglephysics`、配置和预设目录。
- 用晚期更新标记与首个有效 Game 相机 pre-cull 驱动；多相机只推进一次，提前手动渲染和 FS 辅助相机不触发提前采样，无有效相机也可推进。Unity 5.6 没有 KKS PlayerLoop 接口；无相机阶段不能宣称与 KKS 完全相同。
- 旧 CLR 缺失 TPL/Stopwatch.Restart、字符串和四元数接口由薄适配替代。复用工作块、异常等待/排空和串行/并行等值已测试；四元数微小非零值归一化对齐 Unity 2019 的阈值语义。
- 保留 PostSkin 融合表面处理、位置按需发布、输入隔离、缓存和已有数学，不降低角色顶点密度、物理频率或精度。
- 单 Mesh 有效上限 65,535。保留存档预算，候选超限前停止。KK 没有 UInt32 索引及较新的逐材质槽 PropertyBlock/动态遮挡接口，保留该宿主可用的原材质、全局 PropertyBlock、法线、切线、UV、骨骼和形态属性。
- KK 原生玩家在新建 SMR 上重复调用 `updateWhenOffscreen=false` 会崩溃，实机堆栈指向该 setter。初始化现在只在布尔状态变化时写入，并在挂接网格前设置骨骼/根与显式边界；false 保持和 true 变化均有实机回归。未修改 KKS 对应实现。

`JiggleRendererBinding/CharacterBinding/FrameDriver/Runtime` 处理帧与渲染边界；`JiggleMeshCompat/MeshProcessor` 处理索引预算；`JiggleLegacyMath/Runtime/Renderer` 处理老 API。插件入口、界面宿主名和预设目录分别移植。物理、碰撞、风、拓扑、权重平滑等主体保持 KKS 基线，完整差异与源码散列随交付清单提供。

## 通过的检查

| 检查 | 证据与范围 |
|---|---|
| 实际 KK 程序集编译 | `build.json`：CLR v2.0.50727、mscorlib 2.0/System.Core 3.5，正确插件身份/KK 引用 |
| Unity 5.6 网格/联动 | `native.txt`：9,422 项；Auto/FastRig/PostSkin、重复细分、FS 切割 1/2/3、骨骼/形态/材质、静态/实时、暂停、采样隔离和释放 |
| Unity 5.6 真正帧推进 | `frames.txt`：209 项；真实 LateUpdate、两相机、手动早渲染、无相机/仅辅助相机、重装、真实 Jiggle/静态 FS 输出与 Begin/EndRender |
| Blender 数值 | .NET4 数学替身与实际 KK 玩家 Mono 2.0 均通过 20/30/60 Hz 每种 240 帧及 FastRig/碰撞/可见性回归；替身不是 Unity 原生数学实现 |
| 共同数据 | `portable/result.txt`：KKS Unity 2019→KK 玩家 Mono→KKS→KK；607/606/606/606 项公共字段、浮点、UTF-8、预设文件、缺失字段及错误输入检查 |
| 实际 KK Studio | `game.txt`：完整 DLL/BepInEx 入口、KK 选中角色与身体扫描、真实骨骼和身体渲染、V6 捕获/恢复、原网格清理；独立 UserData/配置，仅基础依赖 |

实际 Studio 身体为 8,302 顶点、100 骨骼。该角色的 Auto 使用 PostSkin，强制 FastRig 会提示无法精确表达身体矩阵；可表达的 FastRig 几何在原生合成网格及跨帧测试中已验证。没有以该小场景推算 7 万顶点、用户真实场景 FPS 或声称 60 FPS 验收通过。

旧编辑器批处理在大批网格/GPU测试后继续帧测试出现停滞，最终拆为独立进程，加入帧超时监控。失败与暂停记录保留，未改写为通过。测试入口替身只用于合成原生网格检查；另有实际 Studio 启动，二者分别列证。

## 保存与仍待验收

沿用场景 V6、预设 V1、历史 ExtendedSave ID `local.kks.jigglephysics`。双向兼容指数据载荷；KK/KKS 原生场景文件不能直接互换。模型与骨骼路径不同需重新适配，旧 V1–V5 数据迁移未增加。

实际 Studio 的捕获/恢复测试直接使用生产运行时和真实对象身份。用户通过菜单保存/重开场景、导入、复制、高密度模型、MaterialEditor/Pushup/其他物理与录像插件组合仍是待验收项。KK Maker/主游戏和超过单网格上限的分块显示不属于本版。

操作步骤见 `compat/KK_JigglePhysics/README.md`。用户已授权本轮安装；打包、隔离安装/回退检查与实际安装分别记录在 `package.json`、`install-fixture.json` 和 `install.json`，只安装 KK Jiggle DLL。

已完成实际安装：`D:/APP/Koikatus/BepInEx/plugins/KK_JigglePhysics/KK_JigglePhysics.dll`，散列 `96FE9E36F79C6A37EABA63971A84C6B73BB9B98761D02A950BC02B6E62BC8281`。首次安装，无旧 KK Jiggle DLL被覆盖。用户提供的 FS 参数预设位于包内 `BepInEx/config/FleshSqueeze/preset.params.json`，326 字节，散列 `DD0AB3793F7F52B0CBD5F1158215BCAE6621921D9D52F7691607078DA7385C93`，按原始字节复制。现有 KKS/FS 的 127 个受保护文件散列保持。
