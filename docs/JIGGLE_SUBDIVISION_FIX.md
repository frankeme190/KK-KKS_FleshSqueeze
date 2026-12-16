# Jiggle 0.11.4.2：细分后塌陷修复

配套 FleshSqueeze 0.1.0-preview.22。FleshSqueeze DLL 和资源与上一联动包相同；本次修改 Jiggle 的 PostSkin 显示网格构建，并升级 Jiggle 版本号，不修改原 Jiggle 源工程、物理算法或双方保存格式。

## 故障与复现

用户确认：Jiggle 设置为 Auto，FleshSqueeze 细分后出现局部塌陷；关闭挤压效果仍存在，恢复细分才恢复；叠加 Jiggle 细分后扩大。

已在 Unity 2019.4.9f1 原生运行中复现与该反馈吻合的故障。Jiggle PostSkin 的私有显示 Mesh 默认使用 UInt16 索引，复制三角形时没有同步输入网格的索引宽度。FleshSqueeze 细分后的工作网格已经切换为 UInt32，但 Jiggle 再次复制到 UInt16，索引 65,536 被截断为 0。顶点位置可以仍然正确，三角形却连接到错误顶点，表现为拉丝、尖片或塌陷。更多细分会增加越界索引。

Auto 是配置模式，可以因虚拟骨架不能准确表示物理变换而实际转入 PostSkin。因此问题也会出现在界面设置为 Auto 的角色上。

修复前记录：[原生失败报告](test-results/jiggle-subdivision-before.txt)。其中正确索引 `65536` 被实际输出为 `0`，关闭挤压、仅输出零增量即可复现。

## 修复

- 在提交显示三角形之前，按最终顶点数量和输入索引格式选择 UInt32 / UInt16。
- 三角形、子网格和 UV 等属性从实际来源／Jiggle 处理网格取得，BakeMesh 只作为姿态采样，不作为拓扑来源。
- 显示顶点数与拓扑输入不一致时明确拒绝，避免提交错误索引。
- 恢复到较小拓扑、再次细分或 Auto 回退时重新选择正确索引宽度。

[Unity 2019.4 indexFormat API](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Mesh-indexFormat.html) 说明改变索引格式会清空索引缓冲；实现先设置格式，再提交子网格与三角形。

没有增加细分级数、提高顶点预算或削减骨骼权重。高密度显示所需的索引缓冲由每索引 2 字节变为 4 字节；其余处理路径保留。双方载荷仍为 FleshSqueeze schema 3 / Jiggle Scene V6，既有场景的显示网格在加载时重建。

## 验证

- 修复前：65,534 个原顶点，经 FleshSqueeze 一次局部细分变为 65,537，原生 PostSkin 三角形出现 `65536 → 0`，断言失败。
- 修复后：5,061 项联动原生断言通过，包含超过 65,535 顶点的 PostSkin + Jiggle 0／1／2 级、FastRig 高密度显示、真实非均匀缩放及物理运动触发的 Auto → PostSkin、细分拓扑恢复和再次提交。逐项比较完整三角形索引和索引格式。
- 补充每父顶点四骨、细分中点五至八骨的三次局部细分；Auto／FastRig／PostSkin、运动与非均匀骨骼缩放、Unlimited 原生蒙皮及原始 FastRig GPU 输出均纳入检查。
- 实际 KKS 程序集构建通过，原 Jiggle Blender 数学／碰撞／FastRig 回归通过。
- 本次不修改 FleshSqueeze 生产代码；其既有数学、作者工具及保存报告沿用上一发行版的证据，不声明重新运行了未执行的全套检查。

结果见 [联动原生报告](test-results/jiggle-native.txt)及 [Jiggle 构建报告](test-results/jiggle-build.txt)。用户原截图场景尚待游戏复测，不把本地夹具通过等同于实际场景验收。

## 游戏复测

1. 保存场景备份并退出 Studio，再替换包内 Jiggle DLL。已经安装 FleshSqueeze preview.22 时，其 DLL／资源无需改变；其他版本使用配套包。
2. 重开原故障场景，保留原细分、绑定和 Jiggle Auto 设置，确认身体不再出现拉丝／塌陷。
3. 临时关闭 FleshSqueeze 效果，再重新开启，两种状态都应保持正确三角形连接。
4. 依次测试 Jiggle 0／1／2 级、Auto／PostSkin／FastRig，并恢复／重新执行 FleshSqueeze 细分，观察是否残留错误面片。顶点预算仍按原设置执行。
5. 播放动作、保存重载及复制角色。若仍出现异常，记录 Jiggle 的**实际模式**、两边顶点数和当次诊断，保留原场景和日志继续定位。

本次修复发行包保留旧版 ZIP；安装时备份旧 Jiggle DLL。实际游戏安装与用户复测分别记录，不自动写入用户场景或配置。
