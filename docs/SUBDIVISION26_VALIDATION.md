# preview.26：细分与目录性能验证

本批按用户确认将新操作改为 **切割次数 1／2／3**（选区三角面 4／9／16 倍），修复候选分析和目录扫描的可复现慢点，并补测“确认提交后失败／卡死”的风险。KK/KKS 独立构建；未修改 Jiggle 源码，Jiggle KK 继续暂停。构建和打包阶段未覆盖游戏；用户随后授权一并安装，已完成，记录见第 7 节。实际原场景卡死是否解决仍需用户复测。

## 1. 面数差异与新语义

FS 使用自己的 Subdivision，并未调用 Jiggle。ShapeEditor 的逐轮中点细分也是每面四分；旧 FS 的“连续 1／2／3 轮”得到 4／16／64 倍。用户截图中二轮为 `6,679 + 8,937×16 + 261 = 149,932`，三轮为 `6,679 + 8,937×64 + 609 = 579,256`。额外面数主要来自参数含义，边界修补另计。

新单次切割将每边分成 2／3／4 段，在每个选中三角形的重心坐标中生成 4／9／16 个子三角形。共享边和有效焊接接缝同步分段；邻面的边界修补保持一致，不把邻面加入选区。原顶点位置和编号不变；三父顶点插值覆盖字段、全骨骼影响、所有 UV、颜色、切线、多帧 BlendShape、焊接身份和恢复。继续提交会叠加新切割。

Blender 截图 `7,038→112,608` 为选区 16 倍；Blender “面”可以是四边形，Unity 报告三角面。比较总面数需先统一三角化及相同选区。本批没有使用原角色网格在 Blender 中重新操作，不能承诺与截图总面数逐项相同。

新记录 Algorithm=4、Cuts=1／2／3，schema 保持 3。旧算法 0–3 的语义、索引、权重合并顺序和回放签名保持。旧存档能在新版读取；包含新切割的存档需使用两套 preview.26，旧版不支持 Algorithm 4。

## 2. 查明的慢点与改动

1. **边键哈希冲突。** 原 Int64 哈希对边端点编号异或，65,536 条 `(a,a+1)` 边集中到不超过 20 种哈希。混合哈希后超过 65,000 种；相同的键、遍历／输出顺序保持。隔离旧三级候选的邻接／Surface 准备从约 19.4 秒降到 0.293 秒；这两个阶段来自分解诊断，完整端到端基准如下。
2. **重复接缝和空间索引。** 已有 WeldGroups 的细分／回放复用映射；BVH 第二份复制已构建结构，但保留独立 refit 数据；邻接、法线 incident 和 WeldMap 用计数分配代替逐顶点 List。
3. **签名和撤销准备占主线程。** 原生 Mesh 属性仍在主线程读取；其不可变字节快照的 SHA256 在 worker 中执行，格式保持。撤销差量和保存载荷在候选阶段准备，提交不重新序列化 after 快照。
4. **历史预算失败过晚。** 隔离旧三级候选超过默认 256 MiB 时，原流程在提交阶段失败。现在候选阶段检查完整必要历史大小，超预算拒绝、保持原网格，提交仍复查预算和文档／网格版本。不会自动降级、缩选区或提高用户预算。游戏日志没有该次 FS 异常堆栈，不能断言用户实际卡死就是这一原因。
5. **目录遍历骨骼与空节点。** 原生收集 Renderer，之后对元数据分段处理，缓存父链所有者和辅助对象分类。保持工作区范围、可见性、隐藏绑定解析、组件序号、旧目录原子替换和事件驱动更新。

## 3. 隔离候选与目录对照

Unity 2019.4.9f1 的同一 128×61 网格夹具：7,998 顶点／15,616 三角面，选中 8,937 面；含 UV、法线、切线、颜色、四骨权重、两帧原生形态及保护字段。基线为本批修改前保存的 **preview.25 源码**，不是对用户实际游戏 preview.24 卡死过程的录像复现。旧输出与新版保留旧算法的输出签名完全相同。

| 相同旧递归轮数 | 输出顶点／三角面 | 旧候选总时间 | 新候选总时间 | 旧／新主线程累计 | 旧／新最长切片 |
|---|---:|---:|---:|---:|---:|
| 1 | 21,566／42,555 | 2.933 s | 1.668 s | 678／155 ms | 501／34 ms |
| 2 | 75,513／150,055 | 9.369 s | 4.725 s | 2,497／351 ms | 1,548／50 ms |
| 3 | 290,651／579,543 | 68.579 s | 17.768 s | 12,568／1,204 ms | 8,654／199 ms |

相同三级结果候选总时间减少约 74.1%，主线程累计约 90.4%，最长切片约 97.7%。这是不改变该输出密度的优化。

| 新切割次数 | 输出顶点／三角面 | 候选总时间 | 最长主线程切片 |
|---|---:|---:|---:|
| 1 | 21,566／42,555 | 1.442 s | 22 ms |
| 2 | 44,071／87,368 | 2.619 s | 29 ms |
| 3 | 75,513／150,055 | 4.364 s | 49 ms |

新三次切割的密度降低和上表的实现提速是两项不同改进。以上新旧对照运行的历史预算为 1,024 MiB，以便对旧三级成功提交作检测；不会更改生产默认 256 MiB。候选总时间包括异步轮询／等待；不是持续运行 FPS，也不是 p95/p99。

目录夹具有 10,000 个空／骨骼节点和 300 个有效 Renderer，进行 6 次同范围刷新。热扫描 5 次均值 **194.702→5.590 ms**；新版首次冷扫描 15.473 ms，最长切片 4.289 ms。原生 GetComponentsInChildren 的单次调用无法被时间片抢占，巨大单根目录仍可能有尖峰；当前范围选择与过滤保持。

原始 CSV、每阶段和慢切片：[基线](test-results/subdivision26/baseline25/performance.csv)、[最终对照](test-results/subdivision26/candidate26-final-async/performance.csv)、[阶段计时](test-results/subdivision26/candidate26-final-async/phases.csv)、[比较结果](test-results/subdivision26/comparison.json)。

## 4. 默认预算下的真实原生提交

另一轮同夹具采用 **生产默认 256 MiB**，新切割 1／2／3 分别消耗约 25.8／45.1／72.8 MiB 必要撤销记录，均准备、提交、实际 CPU 身体求解、撤销及重做成功，最终签名严格一致。

| 新切割次数 | 候选 | 提交 | 首次实际求解 | 撤销 | 重做 |
|---|---:|---:|---:|---:|---:|
| 1 | 1.607 s | 92.7 ms | 157.4 ms | 19.9 ms | 39.3 ms |
| 2 | 2.675 s | 126.6 ms | 292.8 ms | 17.5 ms | 72.2 ms |
| 3 | 4.355 s | 206.7 ms | 531.8 ms | 16.6 ms | 117.8 ms |

三次切割提交加首次求解约 **0.74 秒**，仍会明显停顿。原生 Mesh 创建／写入和首次身体求解保持完整精度，尚未做到无停顿；有更复杂形态、字段、来源跟随和 Jiggle 时不以本夹具数字作上限。小预算失败、取消、输入替换、字段变化、提交时预算降低及整批回滚均另有测试。

证据：[默认预算测试](test-results/subdivision26/candidate26-default-history/performance.txt)、[时序](test-results/subdivision26/candidate26-default-history/performance.csv)、[逐操作预算](test-results/subdivision26/candidate26-default-history/phases.csv)。

## 5. 功能验证

| 检查 | 结果／证据 |
|---|---|
| 核心与 30 个 Blender 数值探针 | PASS 107,979 断言；[core.txt](test-results/core.txt) |
| KKS 原生 UGUI／目录／作者工具 | PASS 2,491；[unity-ui.txt](test-results/unity-ui.txt) |
| KK Unity 5.6 原生 UGUI／目录／作者工具 | PASS 2,291；[kk-ui.txt](test-results/kk-ui.txt) |
| 新切割 1／2／3、边界所有组合 | 正面积、总面积、无 T 接点、索引、选区、字段、接缝正反方向、恢复及取消；核心检查覆盖 |
| 三网格批量新／旧细分 | 八骨完整数据／KK 四骨显示、UV、颜色、切线、多帧形态、字段、保存重建、整批撤销／重做和恢复；两版作者工具覆盖 |
| KK/KKS 保存载荷往返 | 当前 schema 3、Cuts 和全部旧数据；解压 JSON 原字节 SHA256 双向返回一致；[cross-game-data.txt](test-results/cross-game-data.txt) |
| 原生跨宿主操作回放 | 6 旧＋6 新夹具，48 写入／读取组合，逐操作 Input／Output 签名一致；[cross-host-mesh.txt](test-results/cross-host-mesh.txt) |
| 实际旧 Mono JSON／FSQ | 第一使用 worker 解码、空值／负零精确保留；[mono-json.txt](test-results/mono-json.txt) |
| 实际游戏 Studio／Main API 构建 | 两版 preview.26；[cross-build.txt](test-results/cross-build.txt) |
| Jiggle Auto／FastRig／PostSkin 新细分联动 | PASS 6,227 原生断言，含新切割、静态输出／动画、材质、细分交接和旧联动回归；[jiggle-native.txt](test-results/jiggle-native.txt) |
| 发行包散列与隔离安装／回滚 | PASS：版本／构建／报告检查、ZIP 及独立源码清单逐项 SHA256、两版隔离安装／回滚；[package.txt](test-results/subdivision26/package.txt)、[安装夹具](test-results/subdivision26/package-install-fixture.txt)。随后授权的实际安装另见第 7 节 |
| 用户原场景／实际鼠标／卡死复测 | 待验收，步骤见 [复测清单](SUBDIVISION26_GAME_TEST.md) |

测试曾因 UV 插值要求逐位相等失败；检查改为绝对误差 <1e-6 后通过，生产插值未因该失败改动。旧中点路径仍逐位保持签名，新重心路径按原生完整数据的确定性签名验证。

## 6. 改动文件与保留范围

- `Geometry/CutSubdivision.cs`、`Subdivision.cs`、`AuthorGeometry.cs`：新切割、三父映射、边界、焊接、选区及恢复。
- `Geometry/EdgeKeyComparer.cs`、`Surface.cs`、`NormalBuffer.cs`：边表哈希、邻接和 incident 分配。
- `Runtime/MeshData.cs`、`MeshHandle.cs`、`UnityMeshApi.cs`：完整属性、签名快照、旧／新回放、缓存空间索引及准备计时。
- `Editing/MeshEditor.cs`：后台候选／差量、精确预算、事务提交与失效保护。
- `Core/Records.cs`、`Runtime/Engine.cs`：Cuts 元数据校验及 recipe 比较。
- `Runtime/SceneWalk.cs`、`Catalog.cs`：Renderer 目录与分类缓存。
- `UI/EditorTabs.cs`、`EditorSubdivision.cs`、`EditorWindow.cs`、`AssemblyInfo.cs`：切割次数、密度说明及版本。

相对 preview.25 共 18 个生产文件新增／修改。身体曲线、求解、FollowGraph、Global Shell 数学内核逐字节保持；公共几何邻接哈希变化另以旧签名和 Blender 探针回归验证。42 个 Jiggle 源码／shader／compute 文件散列保持，构建／打包阶段 6 个实际安装 DLL／资源／依赖散列保持。[安装前范围证明](test-results/subdivision26/scope.txt)、[安装前完整散列](test-results/subdivision26/scope.json)。

限制：KK 仍拒绝超过 65,535 顶点，未增加分块网格；异步保存验证仍占总体候选时间，native 属性读取不能移到 worker。重载旧高密度存档保留真实拓扑，不会自动变成低密度新切割。新版本的真实游戏冻结、复杂来源 Global Shell 品质／成本及持续帧率不由隔离测试代替验收。

## 7. 用户授权的实际安装追加

2026-10-05 19:38，用户要求“一并安装”。已确认 KK/KKS 游戏及 Studio 关闭，将已核验发行包中的 KK/KKS FleshSqueeze preview.26 和 KKS Jiggle 0.11.4.5 安装到对应游戏，六个文件逐项 SHA256 相符、旧文件备份散列相符。资源和 KK 依赖与旧文件相同，三个插件 DLL 更新；没有修改卡／场景或 Jiggle KK。

安装器先在可丢弃 marker 游戏目录验证；实际步骤：[安装记录与六文件备份路径](test-results/subdivision26/install-20261005-193845-1a9505a0.json)。原实际版本为两版 FS preview.24 和 Jiggle 0.11.4.4。上述构建、打包及安装前 scope 报告保留历史含义，不改写成已验证游戏效果；实际启动／视觉／卡死复测仍待验收。
