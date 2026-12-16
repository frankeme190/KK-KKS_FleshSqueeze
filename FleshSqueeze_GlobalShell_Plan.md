# FleshSqueeze Global Shell 来源跟随重构

执行基线：preview.22 / Jiggle 0.11.4.4。用户于 2026-10-05 确认：所有旧、新绑定默认采用 Global Shell；仍可切换 Legacy。冲突时保留合法结果并提示，非法初始网格暂停该来源。此文档先于实现建立，实施及验证状态按证据更新。

## 备份与范围

- [x] 源码、工具、测试及当前 KKS DLL/资源/Jiggle DLL 的完整可恢复快照：`docs/evidence/global-shell/reference-preview22/`。原始两个 ZIP 均逐文件 SHA256 校验通过；另补齐 KK preview.21 运行包备份；快照建立时安装文件未改动。
- 身体投影/曲线/平滑主链不变；Jiggle 0.11.4.4 源码、协议及优化不变。
- 旧 FollowGraph 不删除；新增独立 GlobalShell 路径，UI 按来源绑定/组切换。一个实际网格被多个绑定共同驱动时统一求解；混选算法时 Global Shell 优先，并显示实际算法，不能串联两套输出。
- KK/KKS 同一可选数据扩展；缺失算法字段按 Global Shell 读取。用户选择 Legacy 则保存其选择。角色卡、坐标、场景、预设容器及原权重/细分数据保持兼容；不提前覆盖用户存档。

## 已审查的模块与边界

| 模块 | 处理 |
|---|---|
| FollowRuntime | 保留输入冻结、分目标合成、静态缓存、参考烘焙、输出与生命周期；增加算法选择、缓存键与报告 |
| FollowAttachment / FollowSurface | 保留逐逻辑顶点精确最近点、稳定对应、barycentric、身体旋转与 offset；提取软目标提供入口，不能覆盖输出 |
| FollowGraph | 仅 Legacy；不向旧图叠加矫正 |
| MeshHandle / MeshInterop | 保留蒙皮逆映射、原 Renderer/材质、工作网格、PostSkin 接口；不新增反馈采样 |
| FollowSettings / ParameterEdits | 可选求解参数、深拷贝、分组同步、撤销、校验与版本兼容 |
| UI | 在现有折叠卡片内增加算法与材料范围；旧专用参数只在 Legacy 显示 |

## 数学与数据结构

Solver Mesh 为 WeldMap 的逻辑顶点与三角形，Render Mesh 的重复接缝仍保持独立属性。输出为同逻辑组的共同位置增量，而非改写渲染拓扑；UV、硬法线、切线、子网格、颜色、骨骼与 BlendShape 由现有链保持。

`GlobalShell` 缓存逻辑映射、三角形、邻接铰链、可靠厚度对、闭合定向组件、CSR 结构、数值矩阵/预条件器、局部投影、PCG 与质量统计缓冲。初始化之后热路径不使用 LINQ、重复构造网格属性数组或 Unity API worker 调用。

总能量是所有投影的加权平方残差之和，加上合法域指示函数。每轮先计算局部目标，再统一求解 SPD 系统；任何局部投影都不能直接写最终顶点。无需第三方 native sparse/FEM 依赖。

1. **Attachment**：`c_after + R_body * (p_input - c_before)`，Follow × 强度映射软约束刚度。多个身体目标以同一系统中的位置残差合成。Fixed 不由 attachment 最终覆盖。
2. **Triangle strain**：为每个独立输入三角形建立二维 rest frame，`F = Ds inv(Dm)`；3×2 SVD 通过 2×2 对称谱分解求得，将两个奇异值投影到材料范围，重建两个三维梯度目标。限制伸缩、压缩和剪切，不退化为边长修复。软/硬范围、刚度均可配置，Rigidity 在材料区间间插值。
3. **Rest-curvature bending**：定向共享边的四顶点铰链保留独立输入的 rest 二面角；局部在当前边轴上对两侧法向进行对称旋转，产生满足 rest 曲率的投影，统一加入全局中心化四点残差。原褶皱/曲率不是零曲率，不能用位置 Laplacian 抹平。
4. **Fixed**：部分权重是位置软约束；满权重作为线性系统的 Dirichlet 自由度消元，并参与可行步长检查，不作为最后的覆盖 pass。
5. **Rigid**：高 Rigidity 连通区域和显式刚性组，统一 proper `R,t` 拟合到当前输入的形状集，组投影进入同一能量。报告剩余刚性误差，不承诺有限软刚度下绝对刚体。
6. **Thickness**：仅同组件、相向法线、范围内可靠的顶点到对侧三角形重心对应，向量长度投影为输入厚度；不跨重叠独立壳层。
7. **Volume**：仅闭合、定向、非零体积组件，体积梯度局部投影到输入体积目标，再以组件位置约束参与全局 solve。开放布片明确无 volume 约束。
8. **MaxMove**：合法域中的球约束，通过整步缩短而非逐顶点截断，避免全局结果又被各顶点分别破坏。

### Rest 与角色动画

参考拓扑/索引来自已有网格；准静态跟随的材料 rest 为**本次独立来源输入**（已包含宿主动画和原生形态），避免求解器将正常骨骼弯曲拉回绑定姿态。静态模式沿用现有只在脏时刷新行为。拓扑 CSR 结构可长期复用；刚体运动不改内在 rest metric。真实蒙皮拉伸改变三角形内在 metric 时必须更新数值系数与预条件器，否则是在用错误 rest solve；缓冲/稀疏结构仍复用，并单独记录这项成本。没有预分解或恒定矩阵的虚假声明。

### 数值安全

- 对非法输入、重复索引/零面积、非有限值给出坏面索引；不静默删面或自动修补用户模型。
- 三维曲面旋转后的法线可能与绑定法线相反；不能把全局固定法线点积当作翻面指标。每个求解线段使用起点的定向法线，三角形 cross 随步长为二次多项式；求出进入最小正面积界的**首个根**，全网格统一缩步，并留安全余量。检查整条路径，不能仅检查端点。舍入后的 float 候选再以实际起止顶点的 double 边差检查整条路径，防止理论增量与真实写回不同；旋转初始化使用相同实际端点检查。
- 局部/global 求解产生的 candidate 必须经过可行性和能量下降检查；拒绝非法候选，保留最近合法解。合法域边界相当于 barrier，不能跨越零面积后再修复。
- 大幅 proper 刚体旋转可使用可行的旋转路径生成初始猜测，再统一优化；固定和位移上限依然参与。避免 180° 合法旋转的直线插值在中途压成零面积。
- 此处保证单面局部定向/不退化；**不宣称无自相交、无身体穿透或完整连续碰撞**。这些需要额外接触能量/CCD，不以翻面数为零冒充解决。
- PCG 达不到残差时保留可行结果并报告残差/迭代，不产生 NaN 输出。输入无法合法化且无可用合法初始状态时暂停来源；不修改原网格。

## 缓存、性能与诊断

- attachment 查询仍共享当前身体 BVH/冻结结果和每接触面旋转；逻辑顶点不经图节点降采样。
- topology / fields / 参数 / 算法 / 内在 rest metric 分开计数；只有对应脏时重建。静态结果与现有同帧输出缓存共用。
- CSR + Jacobi 预条件 PCG 为初版 managed 全局解；结构不变时复用所有数组，局部三角形/铰链可 worker 并行，RHS 合成与 writeback 确定性汇总。
- 每次 solve：翻面/非法步拒绝、最小有向路径面积比、最小面积、aspect、奇异值 min/max、剪切、角度/边长/曲率误差、attachment mean/p95/max、刚性/厚度/体积残差、迭代与 cache 更新次数。
- 时间拆分 attachment、system/rest、local、global、line search/quality、writeback、total；滚动样本报告 p95/p99。不能把离线 .NET benchmark 或 Unity native host 当作游戏 FPS。
- 静态 0 重算和现有 Jiggle/PostSkin 联动优化必须维持；实时源网格密度与误差/耗时实测，超预算显示事实，不隐藏降低数学精度。

## 执行与退出条件

- [x] 1：备份与审查、用户默认/冲突决策、此计划先于实现。
- [x] 2：独立 soft attachment + strain + fixed + unified solve；Legacy 可切换，零位移/no feedback。
- [x] 3：rest-curvature bending、材料范围与强刚性区；高 Follow/Preserve 冲突残差可读。
- [x] 4：连续路径防退化/翻转保护。该项在最小路径对外可用前必须存在，不发布允许翻面再修复的中间版。
- [x] 5：rigid / thickness / eligible volume 迁移进统一系统。
- [ ] 6：完整质量和实时性能门槛仍未退出。
  - [x] cache / worker / 数值安全、阶段计时与新旧对照。
  - [x] 保存/静态/原生蒙皮/Jiggle 回归、KKS/KK 构建与数据互读。
  - [ ] 高密度来源实时预算。
  - [ ] 极端压缩默认材料优于 Legacy 的曲率表现。
- [ ] 7：完整游戏几何与帧率由用户验收；未实测不能标通过。
  - [x] preview.23 KK/KKS 可测试构建、源码 ZIP、旧包备份、自动验证报告和 A/B 步骤已交付。发行包生成与每条目散列验证通过；对应脚本的隔离目录安装/回退通过，构建不覆盖游戏目录。2026-10-05 已另按用户要求完成真实 KK/KKS 安装与旧版备份，逐文件散列通过；实际游戏 A/B 仍待验收。
  - [ ] 真实角色/Mod、完整几何质量和实时/联动性能退出验收。

必须覆盖 12 类：局部凸起布片、弯腰带、硬饰品、高 Follow/Preserve、单侧固定、大压缩、接近退化、强旋转、重复接缝、来源细分、蒙皮来源、实时姿态。每类记录合法性/有限值/贴合/strain/bending/性能及适用的新旧比较；不能人为选择全部指标必胜。指标冲突需报告取舍。

## 一手参考

- [Projective Dynamics, Bouaziz 等 2014](https://tiantianliu.cn/papers/bouaziz14projective/bouaziz14projective.pdf)：约束投影与共同 global 系统。
- [ShapeOp 约束与线性系统构建](https://shapeop.org/ShapeOpDoc.0.1.0/tutorial_add.html)：中心化形状投影和统一 least-squares。

这里实现的是准静态 PD/Shape-Up 风格优化，不加入惯性、时间积分或普通 ARAP 替代。任何后续 volumetric cage/tetrahedral 路线需另测厚实体收益，不是本版前提。

## 2026-10-05 实施证据与门槛

- core 722、KKS native 1893、KK native 1830、各实际 player Mono 138；保存 167 / 交换 179，四类 API 构建及 Jiggle 5223 回归通过。完整报告见 [Global Shell 验证](docs/GLOBAL_SHELL_VALIDATION.md)，游戏步骤见 [A/B 清单](docs/GLOBAL_SHELL_GAME_TEST.md)。
- 刚性组采用物理锚点语义：1 点允许绕点转、2 点允许绕轴转、3 个不共线点锁定刚体自由度；有限刚度仍报告非刚性残差。Follow=0 不等于 Fixed，Legacy 旧规则保留。
- phase 6 的 cache/worker/数值安全与计时已实现并自动验证，但完整性能门槛未退出：约 4225 来源顶点实际 Mono 63.9/55.6 ms，实时未满足 60 FPS；不能用 .NET 本次约 6.9 ms 代替。极端压缩默认曲率误差 1.185°→1.433°，该质量项也未满足优于 Legacy。
- phase 7 交付为 preview.23 A/B 实验包，继续保留旧路径；打包/游戏验收状态另记，不据编译通过宣称正式替换成功。

- 最终 static/Jiggle 控制变量：完整输出逐点一致，源求解与 BakeMesh 均为 0；FS 约 0.12 ms。fragmented 总管线 mean 10.561→11.419 ms，尚不据此标性能验收通过；阶段/原始帧数据完整保留。
