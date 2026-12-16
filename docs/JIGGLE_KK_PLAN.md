# Jiggle KK 移植执行计划

2026-10-05 用户要求制作 Jiggle KK 版。按现有 KKS Jiggle 同等宿主范围，交付 **KK CharaStudio**；Maker/主游戏扩展不纳入本次移植。基线为本项目已验证的 KKS Jiggle 0.11.4.5-fleshsqueeze，保留与 FleshSqueeze 的协议 1 联动及按需位置预览。构建/打包与安装分离，未请求安装时不改游戏目录。

采用独立 `compat/KK_JigglePhysics` 源码快照及差异清单，避免覆盖 KKS 原源码、构建或安装文件。纯物理/碰撞/数学模块按散列与数值对照保持；KK 平台适配集中处理旧运行库和渲染边界。

## 实施关卡

- [x] 保存基线版本、源码散列，核查 KK Unity 5.6.2f1 / BepInEx / KKAPI / ExtendedSave 实际程序集。
- [x] 独立 `KK_JigglePhysics.dll`、插件 GUID/配置目录、正确 KK API 引用及可重复构建。
- [x] 替换不可用 PlayerLoop 接入，验证每帧只更新一次、动画后采样、渲染/离屏/多相机与退出清理；诊断显示真实采样阶段，不伪装 KKS 时序。
- [x] 旧 Mono 缺失 API 和 Unity Mesh/Renderer 边界；FastRig、Auto、PostSkin、原材质、法线/切线与隐藏采样正确。实机发现并修复新建蒙皮 Renderer 重复设置 offscreen=false 的原生崩溃。
- [x] 细分、骨骼平滑和形态属性保留；Unity 5.6 单 Mesh 上限 65535，超过限制保留输入并提示，不构建溢出网格。分块渲染不在本次范围。
- [x] 现有 V6 JSON/预设保持共同格式与历史保存标识，验证双向读取与字段保留。KKS 原生→KK 玩家 Mono→KKS 原生→KK 玩家 Mono 精确往返；游戏自身容器互转不由插件完成。
- [x] 实际 Unity 5.6 原生物理/蒙皮/细分/渲染/生命周期测试；单独运行及 KK FleshSqueeze 联动、两边细分、恢复和暂停。网格/联动 9,422 项，真实帧/渲染回调 209 项。
- [x] 实际旧 Mono 数学/JSON 检查、KKS 基线对照；实际隔离 KK Studio 插件入口、角色扫描、Auto/PostSkin、状态恢复和清理通过。测试身体 8,302 顶点，不代表高密度性能验收。
- [x] 发行包与隔离安装/回退校验；按用户本轮“一并安装”已安装到 `D:/APP/Koikatus/BepInEx/plugins/KK_JigglePhysics` 并核验散列。用户指定的 FS 参数预设原样加入包内，原配置不改写。
- [ ] 用户场景容器保存/重开、导入复制、高密度 Mod、录像与多插件组合验收。

## 完成标准

编译成功不等于 KK 可用。必须保留原生运行证据与明确的游戏复测步骤，异常时不覆盖原网格或用户数据。实际 Studio 骨骼选择/窗口、保存/导入/复制回调、动作与 Mod 组合由用户最后验收。KKS 二进制与安装文件保持，KK 版本独立标注为预览。

## 本轮证据

源码、实现差异及测试范围见 [JIGGLE_KK_VALIDATION.md](JIGGLE_KK_VALIDATION.md)，原始报告在 `docs/test-results/jiggle-kk`。保留此前暂停、测试脚本读取错误、原生崩溃与旧编辑器合并测试停滞的记录；最终检查采用独立网格测试和真实帧测试。接口适配不改变物理/碰撞算法与采样频率。

## 0.11.4.6 衣物绑定修复

- [x] 将 KKS 的就绪判定、晚到 Renderer 补绑、挂起配置保存及代理所有权同步到 KK。换人兼容 `OCIChar.ChangeChara` 和 KK 的 `ChaControl.Reload`，沿用 KK 的 V6 保存标识、蒙皮初始化顺序及帧驱动。
- [x] 使用 KK 实际程序集构建 0.11.4.6，验证 Blender 轨迹、就绪判定和 V6／预设 V1 数据互读。
- [ ] 在 Unity 5.6 中运行新增的晚到衣物、同路径替换和代理清理用例。原生夹具已编译，编辑器因许可证未启动测试。记录见 [native.txt](test-results/jiggle-kk/rig-lifecycle-0.11.4.6/native.txt)。
- [ ] 在用户原场景中复测丝袜读档和连续换人。
