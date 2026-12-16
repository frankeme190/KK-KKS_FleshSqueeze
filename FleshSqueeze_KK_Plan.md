# FleshSqueeze KK 迁移与兼容计划

## 当前修复：2026-10-04 · preview.21 骨骼适配

用户确认继续流畅方案：先解除超过四骨的细分阻断，使用原生四骨显示，保留完整权重并提示近似误差。精确逐帧补偿暂不实施。

- [x] 完整逻辑权重与实际渲染权重分离；克隆、历史、恢复及烘焙不丢完整数据。
- [x] Algorithm 3 确定完整权重回放；旧 0／1／2 保留原路径，两版新八骨三级细分／两种烘焙 24 组合严格签名通过。
- [x] 四项实际 API 构建；KK 原生 5／6／8 骨与各蒙皮质量；KKS 三网格整批细分／保存重建自动检查。
- [x] KK UGUI／整批作者工具回归 1673 项及 KKS 1736 项；隔离实际 Studio 身体细分、撤销、保存恢复。
- [x] 两版成套包、白名单／散列校验与安装、旧 preview.20 备份散列；见 `preview21-install.json`。
- [ ] 用户原场景细分、动画、Mod 及性能复测。

详见 [骨骼适配验证](docs/KK_BONE_ADAPTATION_VALIDATION.md)。单网格 65,535 顶点限制保持；下方 preview.20 及首次迁移描述作为历史证据保留，不代表当前仍拒绝有效五骨以上候选。

## 当前执行：2026-10-04 · KK / KKS preview.20

用户恢复 KK 开发，并反馈此前绑定问题实际复测正常；历史异常记录不删除，也不再作为当前阻断项。KK 从 preview.1 跳到当前共同功能号，同步 KKS preview.19 的来源组、批量细分、细节跟随、软硬约束、透显与矫正。preview.20 同时修复用户补充的 KKS 非绘制／调试关闭时相机转动问题：清理遗留显示／拾取采样和隐藏 GPU 调试读回。保存 schema 3 与原数学保持。

- [x] 实际 KK Studio/Main 和 KKS Studio/Main 四项构建，旧 CLR 委托适配。
- [x] Unity 5.6 独立原生 Mesh、GPU／资源，1535 项 UGUI／作者工具；Unity 2019 回归 1571 项。
- [x] 共同核心 583 项／30 Blender 夹具，各版保存 161 项，每次跨版读取 172 项。两方向解压 JSON 字节严格一致；压缩算法差异不作为数据失配。
- [x] 三级细分及两种烘焙 12 个原生严格回放组合；实际 KK player Mono 首次后台解码、null 和 signed-zero 检查。
- [x] 隔离实际 KK Studio：新角色首次双成员来源组绑定、CPU 身体形变、隐藏预览相机转动不采样、生产角色载荷重载和第二次 UI 绑定。
- [x] 可丢弃安装／失败回滚、目标游戏路径进程保护；其他游戏 Studio 允许独立安装。
- [x] 本轮两版 ZIP 白名单／全文件散列校验、成套实际安装与备份散列记录；当前文件见 `preview20-install.json`。
- [ ] 用户实际 KKS 场景的相机帧率复测，以及 KK 三模式、复杂模型／Mod 组合和真实性能验收。

当前证据与范围见 [KK 更新验证](docs/KK_CURRENT_VALIDATION.md)及 [相机修复验证](docs/CAMERA_PREVIEW_VALIDATION.md)。下面 preview.1 / preview.14 的内容保留为首次迁移历史；不代表 preview.20 的当前断言数量或验收结果。

> 2026-10-03 · 执行阶段 · 目标：KK `0.1.0-preview.1`、配套 KKS `0.1.0-preview.14`  
> 用户要求：先用 Unity 5.6 迁移原工程；KK/KKS 数据相互正确读取。  
> 本计划补充 [主工程计划书](FleshSqueeze_Engineering_Plan.md)，不撤销 KKS 功能或未完成的游戏验收。

## 1. 迁移原则

- 保留 `src/` 共同数学、几何、编辑事务和保存协议，宿主接入及旧 API 差异在边界适配。
- 保留 Unity 2019 KKS 宿主；独立建立 Unity **5.6.2f1** 工程 `tests/FleshSqueezeKKHost`。不在原项目中直接降级或覆盖已安装 KKS。
- 使用真实 KK Studio 和主程序程序集分别编译；使用 Unity 5.6 重新构建 KK 资源，不直接复用 Unity 2019 AssetBundle。
- 保持原曲线、静态默认、压力裁剪、法线、来源跟随、选择／笔刷和成对烘焙语义。不能以删除功能或截断属性换取编译通过。
- 格式读取成功、实际网格可恢复和游戏容器可打开是不同关卡，分别记录。

## 2. 实施顺序

| 阶段 | 内容 | 退出条件 |
|---|---|---|
| K0 | Editor、许可证、KK 路径与程序集核查；独立 5.6 宿主 | 工程实际导入／编译，记录 Editor、API 与设备 |
| K1 | KK 接入、UGUI 和 Mesh API 适配 | KK Studio/Main 独立编译；KKS 回归构建 |
| K2 | 原生功能与资源 | 5.6 原生 Mesh、蒙皮、形态、事务、UGUI、数学/GPU 检查；资源实际加载 |
| K3 | 共同协议与身份映射 | 双平台保存载荷两方向往返；旧标识/schema，失配保留和无损写回 |
| K4 | 预览交付 | ZIP 白名单/散列、可丢弃安装与回滚验证、具体用户步骤 |
| K5 | 实际游戏及正式完善 | 三模式、兼容、真实性能、高密度能力一致性和阻断反馈关闭 |

当前已确认：激活后的 Unity 5.6.2f1 工程导入与原生执行成功；KK 与 KKS 的 Studio/Main 实际 API 均编译通过。两版最终 UGUI／作者检查各 703 项通过，KK 原生 Mesh／蒙皮及 30 数学夹具的 CPU/GPU 回归通过；共同核心 491 项通过。两版保存各 147 项、每交换读取 155 项及实际旧 Mono 的空值／负零位元检查通过，返回载荷字节一致。曲面三级细分、字段及两种烘焙的跨宿主实际回放全部保持严格输入／输出 SHA 签名。两版实际 ZIP 的白名单与完整 SHA256 校验通过，K0–K4 自动关卡通过；K5 游戏验收仍待完成。

### 2.1 已确认的旧版本适配

- Unity 5.6 隐藏且禁用的输入 `SkinnedMeshRenderer` 不设置 `updateWhenOffscreen=true`，避开该组合在旧引擎的原生崩溃。仍主动调用 `BakeMesh` 获取独立非反馈输入；隐藏采样、120 次无反馈、零增量、销毁恢复均有 KK 原生检查。KKS 保留原设置，不能以删除采样代替适配。
- KK 的 Mono JSON 将部分显式 `null` 解成空字符串／数组。读取边界保留可选空值及数组中的空项，真实空字符串／空数组仍保留，必需字段为 `null` 仍拒绝。实际 Unity 5.6 `mono.exe` 用 KK 游戏 Managed 程序集验证；独立 Mono 不提供 Unity 的原生 gzip 入口，gzip 场景恢复由 703 项原生 UGUI 检查覆盖。
- 同一保存的法线／切线增量通过 KK 局部 `UnityMeshApi.Normalize` 按 KKS 既有规范化语义回放，保证最终原生 Mesh 的严格签名；两引擎从头计算的着色浮点微差独立记录。保存还保留烘焙位移／法线／切线与成对来源位移的负零位元，schema 3 使用可选稀疏记录，原数学保持。旧记录已经丢失的符号位不自动猜补。
- KK 包仅新增实际需要的 `System.ServiceModel.Web.dll`。已执行 JSON 路径没有加载 `System.ServiceModel.dll` 或 `System.Configuration.dll`，不因猜测追加依赖。KKS 读取路径与资源版本保留。

## 3. 旧 Unity 的明确限制

首个 KK 预览版采用单网格输出，不实现分块。超过 **65,535 顶点**的候选须在提交前拒绝；超过四个有效骨骼影响的细分结果须拒绝，不能截断后继续。候选失败不替换旧网格、不提交字段或选区、不追加半条事务。限制覆盖作者提交与保存回放，导入意图保留并诊断。

高密度身体和跨平台复杂细分仍是正式范围。后续分块须保留原 Renderer／材质行为、完整属性、虚拟接缝、拾取／绘制索引、BlendShape、输入隔离和保存身份；实现前不得把 KK 预览版标为完整功能等价。

## 4. 双平台数据合同

详见 [数据兼容说明](docs/CROSS_GAME_DATA_COMPATIBILITY.md)。共同记录包含稳定 ID、参数、字段、共享引用、焊接配置、细分回放和烘焙证据；宿主对象／衣装上下文由各平台边界解析。

自动测试至少覆盖：

1. KKS 写→KK 读／写→KKS 读，以及反方向；逐字段、数组、映射及操作记录比较。
2. schema 1/2/3 及旧 KKS 保存标识读取，迁移前载荷保留；缺失可选字段仍采用历史含义。
3. 角色／坐标／Studio 的正确归属，导入／复制 ID 重映射不改变字段关联。
4. 不同网格层级、拓扑、坐标槽或 KK 能力不足时保留暂停；未恢复记录继续写回，不丢细分／烘焙。
5. 压力用途、静态模式、新默认与已有参数原样往返；临时选区与姿态缓存不持久化。

单凭序列化往返不能证明实际换游戏后视觉等价。用户须用两游戏都存在的相同 Mod／模型验证；不同版本衣服、身体或游戏原生卡／场景容器，需要其本身的转换／正确映射。

## 5. 验证与交付

| 证据文件 | 覆盖 | 当前状态 |
|---|---|---|
| `docs/test-results/kk-persistence.txt` | KK 保存基础与归属 | 自动通过：147 项；实际 Studio 与 Main 引用分别验证 |
| `docs/test-results/cross-game-data.txt` | 两版载荷双向往返、异常嵌套备份保留 | 自动通过：各版 147 项、各交换读取 155 项，返回载荷字节一致 |
| `docs/test-results/mono-json.txt` | 实际 Unity 5.6 Mono JSON、严格空值与负零位元 | 自动通过；实际加载程序集路径已记录 |
| `docs/test-results/kk-host.txt` | Unity 5.6 原生 Mesh／运行链 | 原生自检通过；跨宿主实际回放另有严格签名报告 |
| `docs/test-results/kk-gpu.txt` | 数学夹具、GPU／CPU、资源 | 自动通过：30 夹具、24 指数、54 裁剪、876 跟随查询 |
| `docs/test-results/kk-ui.txt` | Unity 5.6 UGUI／作者工具 | 最终自动通过：703 项；KKS 同样 703 项通过，实际游戏鼠标另验收 |
| `docs/test-results/cross-host-mesh.txt` | 两引擎基础／细分／字段／烘焙原生 Mesh 严格签名一致 | 自动通过：12 个实际回放组合，算法 0／1／2，三级及两种烘焙 |
| `docs/test-results/cross-build.txt` | 两版 Studio/Main 实际 API 构建与 DLL 散列 | 自动通过；交付包 DLL 须匹配最后一次构建报告 |
| `docs/test-results/kk-package.txt` | KK 实际 ZIP 白名单、SHA256 清单 | 自动通过；重复／额外条目拒绝，全 entry 散列验证 |
| `docs/test-results/package.txt` | 配套 KKS 实际 ZIP 白名单、SHA256 清单 | 自动通过；重复／额外条目拒绝，全 entry 散列验证 |
| `docs/test-results/kk-package-checks.txt` | 隔离合成 ZIP、内容篡改与额外目录拒绝 | 自动通过；不代替实际交付 ZIP |
| `docs/test-results/kk-install.txt` | 可丢弃成套安装、回滚与拒绝 | 自动通过；未安装真实游戏 |

- [x] K0 独立 Unity 5.6 迁移／原生执行和资源构建、加载证据完整。
- [x] K1 KK 两宿主 API 构建及 KKS 回归，实际程序集与散列报告。
- [x] K2 原生功能／GPU／资源、最终两版 703 项 UGUI 与已存操作严格回放通过。
- [x] K3 双平台载荷、旧标识／格式、异常备份保留及实际旧 Mono 自动验证。
- [x] K4 两版实际 ZIP 完整验证及可丢弃成套安装／失败回滚；已按用户授权安装两版，版本、SHA256 与原文件备份核对通过，见 `docs/test-results/game-install.json`。游戏启动和运行验收仍属 K5。
- [ ] K5 用户 Studio／Maker／Game、卡／坐标／场景及插件组合验证。
- [ ] KK 高密度输出完整实现、真实性能与正式验收。

开发交付使用独立 `dist/KK` 和 `dist/KKS`，包内附本计划、当前证据和 [游戏测试指引](docs/KK_GAME_TEST_GUIDE.md)。打包除本平台报告外，还要求 `cross-host-mesh.txt` 严格一致报告、`mono-json.txt` 及 `cross-build.txt` 通过，缺失／失败时不生成可交付包；包内 DLL 散列必须匹配最终构建报告。构建／打包不安装。KK 安装脚本保护 `Koikatu`／`CharaStudio` 进程，备份原成套文件，校验失败恢复；不修改卡、场景、预设或配置。
