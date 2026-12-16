# Global Shell 来源跟随验证与交付报告

日期：2026-10-05。版本：KK / KKS `0.1.0-preview.23`。这是可供 A/B 的实验版本；实现与自动回归完成，完整成功标准尚未全部满足。高密度来源实时性能、极端压缩的默认曲率表现，以及真实角色/Mod 视觉验收仍待完成。已按用户要求安装到 KK / KKS，DLL、资源、依赖及旧版备份的散列校验通过；Jiggle 保持 0.11.4.4。安装记录为 `docs/test-results/global-shell/install-20261005-144425-79b3d481.json`，安装校验不替代实际游戏验收。

## 1. 已实现的结构与保留边界

Legacy 继续使用：Attachment → FollowGraph / 节点插值 → 逐顶点贴合 → 多次局部保形、厚度、体积修正。

Global Shell 使用：

```mermaid
flowchart LR
    B[身体最终变形快照] --> A[精确三角形 Attachment 软目标]
    S[来源独立输入] --> L[WeldMap 逻辑网格与材料 rest]
    L --> P[面应变 / 原曲率 / 刚性 / 厚度 / 闭合体积局部投影]
    A --> G[统一 CSR / PCG 全局系统]
    P --> G
    F[固定锚点与权重] --> G
    G --> C[整步可行性与能量下降检查]
    C --> R[逻辑到渲染增量 / 原蒙皮输出]
```

新路径没有 FollowGraph 节点、DQ 图插值、逐顶点 Attachment 覆盖或串联的 Local Shape Correction / 厚度 / 体积最终修补。局部投影只填写约束目标；唯一发布位置的入口是通过合法域检查的 global 更新。Legacy 逻辑保留，未删除旧算法。

保留身体求解主链、最近三角形/BVH、稳定对应、barycentric 与身体旋转、原 offset、字段、来源组、静态/实时调度、保存、原 Renderer/材质、蒙皮与 Jiggle/PostSkin 接口。`FollowAttachment` 提取共享目标计算，旧投影的数值回归仍通过。`MeshHandle` 只新增读取自有绑定增量的回退快照入口，不从输出反采样求解。

## 2. 数学约束与实现选择

每个三角形有输入 rest 的二维 frame，`F = Ds inv(Dm)`。3×2 SVD 由 2×2 Gram 谱分解实现，同时处理两个主伸缩与剪切；小奇异值用三维叉积的面积乘积求取，避免接近退化时 Gram 相减抵消。合法范围内直接保留 F，避免无意义的重分解噪声。软/硬投影范围默认为 0.90–1.10 / 0.98–1.02，Rigidity 插值范围与面内刚度。

**这些是局部投影的目标范围，并非最终每个三角形的硬应变保证。**有限软刚度、迭代和冲突会产生范围外残差，诊断报告实际 sigma。不能将投影范围冒充最终可行域。

定向共享边的四点铰链保留 rest 二面角，两侧绕当前边对称旋转到 rest 曲率，进入同一中心化位置最小二乘系统。半角代数形式与原旋转等价，省去每轮重复的 atan2/sin/cos。这里保留输入已有曲率/褶皱，目标不设为零，不采用 Laplacian 抹平。统一求解减少相邻三角形目标相互打架，但不承诺所有压缩场景都优于 Legacy。

Attachment 是 `c_after + R_body * (p_input - c_before)` 的软位置目标；每个绑定自己的 Attachment 刚度参与聚合。残差按原始各绑定目标统计，不能用聚合均值掩盖互相矛盾的目标。

Fixed 满权重在 SPD 系统中消元；部分权重为软位置锚点。锚点取当前独立输入位置，正常骨骼动画继续运行。刚性区采用同一个 proper 旋转/平移投影，含满权重锚点时在局部投影中限制其自由度，进入非中心化块；不在最终位置上额外覆盖。

- 一个点固定：绕点旋转；两个不同点：绕连接轴旋转；三个不共线点：刚体自由度锁定。
- 刚性惩罚仍是有限刚度，其他目标冲突时存在小的形变残差。默认 1024，不声称绝对硬刚体。
- Follow=0 取消该点身体目标，不代表 Fixed。旧版零跟随锁定整组的规则仅留在 Legacy。

可靠相向的同组件顶点到对侧三角形对应约束厚度。闭合、定向、非零体积组件通过最小范数体积梯度局部投影及局部 Newton/backtrack 生成 volume 目标；开放布片跳过体积。厚度、体积都只进入统一 RHS，没有后置缩放。

材料 rest 取每次独立来源输入，保留宿主动画/原生形态。纯刚体运动的内在 metric 不变；真实蒙皮拉伸改变 metric 时更新数值矩阵和 Jacobi 预条件器。拓扑 CSR 与全部工作数组复用。初版采用 managed PCG，没有第三方重型依赖，也**没有声称预分解**。

## 3. 翻面与退化防护

输入重复索引、零面积或非有限值报告坏面索引并暂停；不删面、不修补用户原网格。对每个候选直线步，三角形 cross 是步长的二次多项式；沿起点定向法线求进入最小正面积界的首个根，统一限步并留余量。检查整个区间，包含“端点合法但中途塌陷”的情形。最终 float 候选再次检查面积、固定锚点、有限值及整体 MaxMove；另用舍入后的实际起止顶点、double 边差重新检查整条路径，并据此统计有向面积比，不能以理论 PCG 增量替代实际写回。旋转初始化也检查实际每段起止点；未通过不能写回。

大 proper 旋转用经过逐段验证的旋转路径初始化，随后仍统一求解。三维曲面正常旋转 180° 可以使世界法线反向；不能以世界静止法线的点积判断翻面。报告的 flipped count 是实际接受更新路径的局部有向面积破坏；另在固定平面失败夹具用独立的最终面法线检查。

这里的保证是三角形接受路径不跨越局部定向面积零界，**不是无自相交、无身体穿透或绝对全球无交叉**。原生蒙皮/外部插件给出的坏输入本身也不由来源求解器修复。极端目标被拒绝时保留合法折衷结果，并显示限步/残差/坏面提示。

冻结局部目标后的 global 二次能量使用下降检查；非凸 local-global 求解不声称得到全局最小值或所有几何的唯一解。

## 4. 数据、缓存与交互

所有缺失新算法字段的旧绑定、新绑定默认 Global Shell；用户手动选择 Legacy 后保存其选择。同一实际来源网格被多个绑定驱动时只使用一套 solver；混选时 Global Shell 优先，诊断明确提示。来源组共享算法/系数，独立绘制字段保持。

继续 schema 3，添加 Follow 的可选 Algorithm / Shell 参数，深拷贝、撤销、校验、摘要和静态 intent 都包含它们。未提前写入角色卡或场景。KK/KKS 双向交换逐字节比较解压后 JSON，包括新算法配置与旧压力/拓扑/烘焙。

静态的骨骼运动复用绑定增量；拓扑/字段/参数变化才使意图变脏。纯静态快速路径不执行 Shell，也不复制回退快照。有限迭代的意图变化从独立输入重新求解；完全相同意图复用结果，避免 A/B、CPU/GPU 或重新加载继续积累上一姿态的迭代结果。

局部约束、顶点 RHS 汇总、路径检查和质量检查使用最多 8 个持久 worker；顺序归约使 worker 数不改变结果。CSR、PCG、百分位 quickselect、投影及回退缓冲复用；.NET 热路径分配检查及两种实际 player Mono 比较中 GlobalShell Gen0=0 通过。此结论只针对测量的 warmed solver，不代表整个游戏零 GC。

## 5. 自动验证结果

| 检查 | 结果与边界 |
|---|---|
| Core / Blender 数值基准 | PASS 722 assertions；30 原版探针最大误差约 4.66e-10 |
| KKS Unity 2019.4.9f1 作者/运行链 | PASS 1893；含新的 Shell 数学、真实 BVH、非均匀/负缩放蒙皮、原生形态/UV/切线、完整来源细分 1/2/3、字段/烘焙/保存回归 |
| KK Unity 5.6.2f1 作者/运行链 | PASS 1830；同套新路径，保留原生四骨显示适配 |
| 实际 KKS / KK player Mono | 各 PASS 138 Shell 数学断言；使用各游戏 shipped Mono DLL，与 Editor/.NET 分开 |
| 保存 | 各宿主持久化 PASS 167；双向读取各 PASS 179，JSON 完全一致，压缩流可以不同 |
| KK 旧 Mono JSON | PASS：实际 player gzip/nullable/signed-zero/首次 worker 加载 |
| Studio 与 Main API | 两平台共四次实际 API compile PASS；文件与产品版本均 preview.23 |
| Jiggle 联动 | PASS 5223；实际 native 物理/FastRig/PostSkin/额外细分与 FleshSqueeze CPU/GPU 链，宿主身份为测试 adapter |
| 游戏角色/Mod 视觉、FPS | 待用户 A/B；自动 host 不能冒充实际 Studio 验收 |

十二类场景分别有夹具：局部凸起、弯腰带、硬区、高 Follow/Preserve 冲突、单侧与 1/2/3 锚点固定、大压缩、接近退化、180° proper 旋转、重复接缝、来源 1/2/3 细分、原生蒙皮/形态、40 个变化姿态。另检查连续路径内部退化、多个不同刚度目标、完整意图缓存、历史独立、worker 一致性、厚度/闭合体积，以及原输入坏面暂停。几何合法性通过；所有质量比较并非全部胜过 Legacy，见下节。

## 6. 新旧实测与未达标项

以下实际 KKS player Mono，纯数组 + CPU BVH + solver，4 worker、默认 6 次 local-global / 32 次 PCG、12 warmup + 每项 40 个变化目标。单位是世界模型距离，不把它们标成游戏厘米；排除渲染、输入 BakeMesh 和 writeback，游戏总成本还会增加。

| 场景 | 路径 | 顶点 | mean / p95 / p99 ms | 贴合 mean | 曲率均值 ° | 平面反向面 | Gen0 |
|---|---|---:|---|---:|---:|---:|---:|
| bump | Legacy | 231 | 2.892 / 4.611 / 4.980 | 9.79388e-06 | 2.001 | 0 | 0 |
| bump | GlobalShell | 231 | 5.412 / 7.305 / 7.519 | 5.91755e-05 | 1.892 | 0 | 0 |
| fold-compression | Legacy | 231 | 2.888 / 4.817 / 5.580 | 7.28303e-05 | 1.185 | 0 | 0 |
| fold-compression | GlobalShell | 231 | 5.644 / 7.632 / 8.012 | 0.000510834 | 1.433 | 0 | 0 |
| rigid-ornament | Legacy | 231 | 2.304 / 4.201 / 4.335 | 0.0141946 | 0.000 | 0 | 0 |
| rigid-ornament | GlobalShell | 231 | 4.196 / 6.003 / 6.475 | 0.0139762 | 0.000 | 0 | 0 |
| belt | Legacy | 231 | 2.890 / 4.594 / 4.818 | 1.90779e-05 | 1.225 | 0 | 0 |
| belt | GlobalShell | 231 | 5.660 / 7.786 / 8.080 | 7.81443e-05 | 1.194 | 0 | 0 |
| near-flip | Legacy | 231 | 2.510 / 4.268 / 4.402 | 0.00110752 | 1.267 | 398 | 0 |
| near-flip | GlobalShell | 231 | 5.976 / 7.961 / 8.383 | 0.0608084 | 0.011 | 0 | 0 |
| dense-30 | Legacy | 961 | 8.111 / 9.774 / 10.560 | 2.80417e-06 | 1.022 | 0 | 1 |
| dense-30 | GlobalShell | 961 | 16.442 / 18.087 / 18.403 | 4.46534e-06 | 1.018 | 0 | 0 |
| dense-64 | Legacy | 4225 | 17.602 / 19.357 / 19.727 | 1.48255e-06 | 0.479 | 0 | 1 |
| dense-64 | GlobalShell | 4225 | 63.864 / 66.108 / 66.859 | 3.03304e-07 | 0.478 | 0 | 0 |

KK 同 shipped Mono 的密度结果：

| 场景 | 路径 | 顶点 | mean / p95 / p99 ms | 贴合 mean | 曲率均值 ° | 平面反向面 | Gen0 |
|---|---|---:|---|---:|---:|---:|---:|
| dense-30 | Legacy | 961 | 9.000 / 7.991 / 119.049 | 2.80417e-06 | 1.022 | 0 | 1 |
| dense-30 | GlobalShell | 961 | 14.242 / 16.162 / 16.203 | 4.46533e-06 | 1.018 | 0 | 0 |
| dense-64 | Legacy | 4225 | 14.581 / 16.132 / 16.181 | 1.48255e-06 | 0.479 | 0 | 1 |
| dense-64 | GlobalShell | 4225 | 55.605 / 59.634 / 63.990 | 3.03308e-07 | 0.478 | 0 | 0 |

结论按证据区分：

- 固定平面折返夹具 Legacy 有 398 反向面，Global Shell 为 0；新解明确留下约 0.0608 世界单位的平均贴合残差。防翻面不能冒充已经贴合。
- 默认局部凸起/腰带的曲率与边长指标改善；高刚性区 sigma 在硬区目标范围内，但 Legacy 的绝对刚体边长误差更小。新解的软刚度保留约 0.385% 最大边长残差，未声称所有保形指标必胜。
- 大压缩夹具默认曲率平均误差 1.185° → 1.433°，**这一条尚未优于 Legacy**。禁用/启用 rest bending 的对照证明该项约束有作用，但不等于默认材料已经调优。高曲率刚度试验也不能保证同时保形、贴合和更快。
- 961 来源顶点已经接近单帧 16.67 ms 的完整预算；4225 来源顶点约 63.9 ms（KKS）/55.6 ms（KK），**高密度实时未达到可接受的 60 FPS 预算**。不要用 .NET 本次约 6.9 ms 替代 shipped Mono 的事实。默认静态工作流没有每帧 Shell 开销，但参数刷新仍承担这次 solve。
- 报告各阶段、p95/p99、Gen0 和 managed 峰值；后续优先考虑更好的全局预条件/求解与受验证的并行或 GPU 路径，不能以降低输入/约束精度或隐式降频冒充优化。

原始 CSV 保留完整 spectrum、shear、area ratio、local/global/attachment/assembly/system/safety、managed 峰值。运行时另记录 writeback 和滚动 p95/p99。managed_peak_bytes 是测量时托管堆峰值，不是 OS/GPU 峰值。

Jiggle 68015 顶点/13231 影响顶点、静态 FS 联动另测同一构建中 Legacy / Global Shell 各 36 warmup + 600 帧 ×3：静态求解、输入 BakeMesh、显示 BakeMesh 均必须为 0，完整位置/法线/切线和切线手性比较。最终结果见 `docs/test-results/jiggle-performance/global-shell-control-comparison.txt`；早期独立时段对照与并行负载记录保留，不据此宣称加速或性能不退化。两次完整测量的时钟/调度差异须与源码及阶段证据一起解释，不能只给总帧率。


同一构建、同一输入/骨骼时序的静态联动控制变量结果：

| 场景 | Legacy mean / p95 / p99 ms | Global Shell mean / p95 / p99 ms | FS 自身 mean ms（旧 → 新） |
|---|---|---|---|
| unprocessed | 10.672 / 11.230 / 11.975 | 10.810 / 11.303 / 12.069 | 0.125 → 0.117 |
| weight-smoothed | 13.034 / 13.562 / 14.617 | 13.036 / 13.432 / 13.714 | 0.125 → 0.117 |
| fragmented | 10.561 / 11.120 / 11.358 | 11.419 / 12.599 / 13.165 | 0.117 → 0.133 |

三项全部位置、法线、切线最大误差为 0，静态求解和两类 BakeMesh 都为 0；FS 自身维持约 0.12 ms。总管线并非严格相同：分散影响项这轮增约 8.1%，上传/表面阶段也变动；Jiggle 源码未变，但计时差异不能当作通过性能验收。保留当前数据和较早同构建对照（此前该项约 +3.3%）供判断波动与潜在退化，不宣称新方案为静态联动加速。实际游戏性能和高密度实时仍待验收。

## 7. 修改文件与旧逻辑状态

相对实施前完整源码备份，实际新增：

- `src/Core/ShellSettings.cs`
- `src/Geometry/GlobalShell.cs`
- `src/Geometry/GlobalShellSafety.cs`
- `src/Geometry/GlobalShellSolve.cs`
- `src/Geometry/ShellJobs.cs`
- `src/Geometry/ShellLinearSystem.cs`
- `src/Geometry/ShellMath.cs`
- `tests/GlobalShellTests.cs`
- `tests/ShellComparison.cs`
- `tests/mono/ShellHost.cs`
- `tests/mono/ShellMonoHost.cs`
- `tools/UnityGlobalShellTests.cs`
- `tools/test-shell-player.ps1`
- `tools/package-global-shell.ps1`
- `tools/test-global-shell-package.ps1`

相对同一备份实际修改：

- `src/AssemblyInfo.cs`
- `src/Core/DataIdentity.cs`
- `src/Core/DocumentCopy.cs`
- `src/Core/FollowSettings.cs`
- `src/Geometry/FollowAttachment.cs`
- `src/Runtime/FollowRuntime.cs`
- `src/Runtime/MeshHandle.cs`
- `src/Runtime/StaticEvaluation.cs`
- `src/UI/EditorTabs.cs`
- `tests/FleshSqueeze.Tests.csproj`
- `tests/Program.cs`
- `tests/kks/Program.cs`
- `tools/UnityFunctionalTests.cs`
- `tools/UnityGroupTests.cs`
- `tools/UnityUiTests.cs`
- `tools/compile-kk-ui-tests.ps1`
- `tools/kk-native-host.ps1`
- `tools/native-host.ps1`
- `tools/ui-host.ps1`
- `tools/test-jiggle-performance.ps1`（增加同一构建内 Legacy / Global Shell 控制变量）
- `tests/native/JigglePerformanceChecks.cs`（只修改测试选择入口，未改变 Jiggle 运行代码）

兼容工程、原 Jiggle 源工程、身体曲线/核心/Compute shader 未为本重构更改。源文件清单按源码备份字节比较生成，未将之前已存在的工作误算成本次修改。

## 8. 备份、交付与游戏测试

备份：`docs/evidence/global-shell/reference-preview22/`，旧源码 ZIP、KKS preview.22 + Jiggle 0.11.4.4 原安装运行包、KK preview.21 运行包，各有 SHA256；游戏目录没有被本次构建覆盖。新双平台发行测试包与源码快照由 `tools/package-global-shell.ps1` 产生并验证条目散列。Jiggle 不需要更新，沿用已安装的 0.11.4.4。实际发行目录的独立安装/回退脚本已在隔离标记目录验证：原文件恢复、新增文件移除、DLL/资源/依赖逐文件匹配、UserData 保留；没有将标记目录测试冒充游戏运行。源码/发行 ZIP 每条目 SHA256、CRC 和当前生产源码字节一致性另行验证，排除生成目录与研究快照。

具体测试步骤见 `docs/GLOBAL_SHELL_GAME_TEST.md`。新方案稳定前保留 Legacy；当前只是试验版本，不删除旧算法、不把未达标项标为通过、不宣称已经正式替换。

## 9. 仍存在的限制与后续方向

非凸 local-global、近似 hinge 投影和有限 PCG 存在局部极小值/残差；极端压缩是需要优先改进的默认材料失败项。软 strain/rigid 目标不构成最终硬应变边界，厚度为稀疏可靠采样，开放/非定向组件无 volume，自碰撞和身体接触障碍未加入。密度和离散权重会影响软约束平衡，来源细分后的材料表现仍需真实衣物验收。

厚实体/闭合饰品若 shell + thickness/volume 在实测仍不足，值得另研究 volumetric cage / tetrahedral，但必须覆盖嵌入、碰撞、渲染属性与蒙皮传递的成本。对开放衣片优先完善当前壳约束和全局求解，完整 IPC/FEM 不作为本版依赖。

## 10. 可重复命令

```powershell
./tools/test.ps1
./tools/test-cross-build.ps1
./tools/test-cross-game-data.ps1
./tools/test-mono-json.ps1
./tools/test-shell-player.ps1
./tools/ui-host.ps1 -SkipPerformance
./tools/kk-native-host.ps1 -Ui
./tools/test-jiggle-native.ps1
./tools/test-jiggle-performance.ps1 -Label global-shell-control-legacy -Prepared -LegacyFollow
./tools/test-jiggle-performance.ps1 -Label global-shell-control-new -Prepared
python tools/compare-jiggle-performance.py --before global-shell-control-legacy --after global-shell-control-new --output global-shell-control-comparison.txt --scenarios unprocessed weight-smoothed fragmented
./tools/package-global-shell.ps1
```

native Editor 同项目一次只运行一个；性能测量须避免其他基准并行干扰。保存报告与 payload 比较不代替真实游戏卡/坐标/场景容器的人工往返。
