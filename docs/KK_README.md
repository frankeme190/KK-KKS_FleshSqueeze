# FleshSqueeze · KK

**0.1.0-preview.21 · Unity 5.6.2f1 · 可测试预览版。** 修复五骨以上细分不能提交，按用户选择采用原生四骨显示，完整权重保留。实际隔离 KK Studio 的身体三级细分、撤销／重做、保存载荷重建及来源组绑定通过。已有功能保持；证据和步骤见 [骨骼适配验证](docs/KK_BONE_ADAPTATION_VALIDATION.md)。

## 安装与使用

1. 保存并退出此 KK 游戏的 Koikatu 和 CharaStudio。
2. 将 `BepInEx/plugins/FleshSqueeze/` 成套文件放进 KK，或运行 `tools/install-kk.ps1 -GameRoot 'D:/APP/Koikatus'`。三件配套文件为 `KK_FleshSqueeze.dll`、Unity 5.6 的 `FleshSqueeze.assets` 和 `System.ServiceModel.Web.dll`。
3. Studio／Maker 按 **F8**。Studio 先选工作区节点，再选目标、勾选来源并确认。勾选多个来源建立一个来源组，参数共同生效，绘制字段按成员独立保存。
4. 「细分」可选目标、来源组、二者；每次 1–3 级，各网格选区保留，整批提交／撤销。「参数 → 目标矫正」只有一个 0–1 的矫正滑条，默认关闭。
5. 新目标默认静态，原版多项式、渐变 12、棱角平滑 0.5／6 次、外沿宽度显示 0.3，来源跟随开启。绘制和调参默认松手后刷新形变；实时更新可选开启。旧存档使用原设置。
6. 参数按小卡片折叠；页面空白处左键拖动滚动。退出编辑恢复原诊断显示。用游戏按钮保存卡／坐标／场景；关窗不保存。

游戏运行场景使用已保存效果并提供开关／调参，完整作者工具在 Studio／Maker。安装脚本按游戏路径保护运行进程，备份与校验成套文件，其他游戏的同名 Studio 可继续运行。退出后可用 `tools/rollback-kk.ps1 -GameRoot 'D:/APP/Koikatus' -Backup '<打印的备份路径>'` 恢复。卡、场景、预设和配置不改写。

## 相机与兼容

preview.20 清理关闭预览后遗留的显示／拾取采样和隐藏 GPU 调试读回。静态效果关闭预览、关闭或折叠窗口后，相机与角色运动不触发作者采样。绘制中的透显和笔刷功能保留。用户真实场景的帧率改善仍须复测，见 [相机验证](docs/CAMERA_PREVIEW_VALIDATION.md)。

与 KKS preview.21 共用 schema 3；新细分 Algorithm 3 的完整权重、目标矫正、来源组与独立字段等双向保存。旧版不认识新细分算法，请使用本轮配套版。两版 DLL 与资源分别安装。插件载荷兼容不包含游戏原生卡／场景容器转换，见 [数据说明](docs/CROSS_GAME_DATA_COMPATIBILITY.md)。

KK 单网格超过 **65,535 顶点**仍安全拒绝，高密度分块待实现。超过四骨的有效候选使用最强四骨近似显示，完整数据不截断，诊断页可测量当前姿态误差。精确逐帧补偿暂不加入。失配记录保留暂停／备份；部分来源保形与其他实时来源组合的烘焙可能不收敛，保留原效果并报错。

## 验证与复测

四项实际 API 构建、583 核心检查／30 Blender 夹具、KK 1535 项与 KKS 1571 项作者检查、保存及原生回放通过；实际 KK player Mono 与隔离 Studio 通过。详细证据见 [本轮验证](docs/KK_CURRENT_VALIDATION.md)。来源组、绘制、三级细分、保存、两种烘焙和三模式按 [KK 测试指引](docs/KK_GAME_TEST_GUIDE.md)复测。实际 Mod 组合、真实鼠标与 1–2 高密度角色 60 FPS 尚未完成验收。

反馈带版本、模式、目标／来源组、运行方式、顶点数、操作步骤、诊断导出和 `BepInEx/LogOutput.log` 的相关异常。`SHA256SUMS.txt` 覆盖包内所有文件。
