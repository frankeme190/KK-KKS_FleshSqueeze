> preview.20 历史验证；当前 preview.21 骨骼适配见 [新报告](KK_BONE_ADAPTATION_VALIDATION.md)。

# KK / KKS preview.20 更新验证

日期：2026-10-04。用户恢复 KK 工作并确认此前绑定问题复测正常。此次 KK 同步当前 KKS 功能，两版加入隐藏预览请求释放。独立 Unity 5.6 / Unity 2019 工程、资源和安装保留，schema 3 与原数学保持。

## 当前证据

| 检查 | 结果 |
|---|---|
| 实际 KK/KKS Studio 与 Main API | 四项构建通过，见 `test-results/cross-build.txt` |
| 数学／几何核心 | 583 断言、30 Blender 夹具通过 |
| KK 原生 Mesh / GPU / AssetBundle | 5.6.2f1 原生加载、蒙皮、形态、零位移、120 次无反馈；独立资源构建与加载通过 |
| UGUI／作者工具 | KK 1535、KKS 1571 断言通过；两引擎能力差异对应检查数量不同 |
| 保存及跨版交换 | 各版 161、交换读取 172 断言；解压 JSON 字节严格一致 |
| 已存细分／烘焙原生回放 | 12 组合，全部输入／输出 Mesh 签名严格一致 |
| 实际 KK player Mono | 首次后台复杂载荷解码、原生 gzip、null、signed-zero 位元通过 |
| 实际隔离 KK Studio | 新角色双成员 UI 绑定、CPU 身体形变、预览关闭相机转动不采样、生产角色载荷重载、再次 UI 绑定通过 |
| 可丢弃安装／回滚 | 成套散列、部分失败恢复、修改拒绝、跨游戏进程隔离及无关存档保持通过 |
| 实际安装 | KK 与 KKS preview.20 已成套安装，散列逐文件匹配构建产物；安装前和安装后的记录分别位于 `preview20-before-install.json` 与 `preview20-install.json` |
| 发行包 | 两版 ZIP 白名单、无重复条目、完整 SHA256 清单及逐文件散列校验通过；结果分别为 `kk-package.txt` / `package.txt` |

KK preview.1 备份：`D:/APP/Koikatus/BepInEx/FleshSqueeze-backups/20261004-152447-4286ccbe`。KKS preview.19 备份：`D:/APP/KoikatuSunshine/BepInEx/FleshSqueeze-backups/20261004-152447-f2f9b1ee`。两套均保留成套文件与 `install.json`；退出对应游戏后可运行包内回滚脚本。

主要命令：`test.ps1`、`test-cross-build.ps1`、`kk-native-host.ps1`、`kk-native-host.ps1 -Ui`、`ui-host.ps1 -SkipPerformance`、`native-host.ps1 -Gpu -SkipPerformance`、`test-cross-game-data.ps1`、`test-cross-host-mesh.ps1 -SkipHosts`、`test-mono-json.ps1`、`test-kk-game.ps1`、`test-kk-install.ps1`。实际 Studio 测试位于独立 `tests/bin/kk-game-smoke-*`，角色卡复制后生成新夹具，宿主资产仅以目录联接读取；测试没有覆盖用户的卡／场景。`kk-game-smoke.txt` 为当前实际运行证据。

## 功能与边界

来源组统一参数并保留成员独立字段；目标／来源组／二者同次选择及 1–3 级批量细分、整批撤销与回放完成。实际细分后的来源顶点使用自身接触，软硬约束策略、编辑透显／笔刷置顶和目标矫正 CPU/GPU 保留。零矫正、原版曲线、平滑、总位移上限、焊接及参考姿态烘焙语义保持。

旧 CLR 不提供五参数 `Action`，改用具名委托，不修改恢复算法。两运行库压缩器产生的 deflate 字节不同，交换检查比较解压 JSON 原始字节；没有放宽数值或忽略新增字段。

KK 的单网格 **65,535 顶点／四骨影响**限制保留，超过能力的候选安全拒绝，保存意图仍读取并保留暂停，不截断数据。完整高密度分块未实现。部分来源保形与剩余实时来源的组合烘焙可能不收敛，保持原效果并报错；本轮没有改变误差门槛。

真实鼠标、用户 KKS 相机帧率、KK Maker／Game、卡／坐标／场景 UI 往返、四插件组合和高密度 60 FPS 仍待用户验收。实际隔离 Studio 的生产角色载荷检查不等同于全部宿主保存回调已通过。
