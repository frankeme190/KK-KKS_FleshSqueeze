# FleshSqueeze 0.1.0-preview.3 · 实现与验证报告

当前完整报告见 [第二阶段验证](PHASE2_VALIDATION.md)。核心 279 项、KKS 保存 43 项、原生 UI／作者 91 项检查通过；Studio/Main 编译和重复构建通过。作者工具、虚拟焊接、多级细分、schema 2 与多来源合成已交付测试版。

真实游戏输入、三模式回调、四插件组合和 60 FPS 尚未验收；隔离 W1/W2 仍超过整帧预算，当前不是 RC。先执行 [第二阶段游戏步骤](GAME_TEST_GUIDE.md)。

---

以下为 preview.2 的历史报告，数字和已知边界仅对应该版本；现状以上方第二阶段报告为准。

# FleshSqueeze 0.1.0-preview.2 · 实现与验证报告

日期：2026-10-02。首版仅 KKS。状态：**可构建、可安装的用户测试版；正式游戏验收未完成。**

## 已实现的代码路径

preview.2 根据用户报告的开窗卡顿重做 UGUI。保留全部作者标签页和原操作逻辑，目录改为事件／手动触发，分帧发布；普通选择预览直接绘制 Renderer，绘制会话继续使用原热力图。GUID、schema、数学和网格输出语义未变。

新增隔离 **Unity 2019.4.9f1 Play Mode** 证据（`test-results/unity-ui.txt`）：

- 43 项断言：分帧扫描、非激活对象、自有辅助树排除、字典解析、取消旧候选、删除对象、请求合并；虚拟行复用、数值校验、中文字体、翻译排除标记、最小布局、点击遮挡、EventSystem 重用、拖动占用与关闭焦点释放。
- 5000 个节点／300 个网格：31 次分片，总 CPU 35.914 ms，峰值分片 3.193 ms；2 ms 是软预算，含发布的实际峰值如实记录。
- 10,000 次空闲目录 Tick：0.053 ms，扫描次数与目录版本不变。
- 10,000 个网格列表条目仅创建 7 个行对象；1000 次空闲 View Tick 为 1.283 ms，没有重复绑定行。此计时不含游戏、UGUI 绘制、字体首次上传或 GPU 渲染，不代表游戏帧率。
- 静态和蒙皮选择高亮做了实际渲染像素比较：显示改变，清除恢复，原 Mesh／Material 引用保持。
- 截图为真实 UGUI、隔离样本数据：[参数界面](test-results/ui-workspace.png)、[绘制界面](test-results/ui-paint.png)、[来源选择](test-results/ui-source-picker.png)、[小窗口](test-results/ui-compact.png)。不是游戏内验收截图。

目录测试仅对 KKS 身份提供者使用测试桩；`Catalog`／`SceneWalk`／UGUI 为产品源码，遍历、网格计数和渲染使用真实 Unity。KKS 真实生命周期和宿主相机输入仍由游戏测试确认。

| 需求 | 实现位置 | 目前证据 |
|---|---|---|
| R01–R04 / 三模式 | `Integration/KKS`、独立／精简浮窗 | Studio 与游戏主程序引用分别编译通过；实际模式切换待用户 |
| R05–R10 / 多网格、多来源、显隐、上限 | `Runtime/Catalog`、`Engine` | 发现／绑定／变体／独立采样／求解代码接入；游戏显隐与多角色待用户 |
| 原版数学 | `Core`、`Geometry`、`Backends` | 30 个实际 Blender 节点 fixture、并行一致、几何测试 |
| R11–R14 / 绘制与调试 | `Editing/PaintSession`、`UI/Overlay` | 镜像／字段／几何算法测试；3D 鼠标交互与暂停待用户 |
| R15–R17 / 细分与恢复 | `Geometry/Subdivision`、`Runtime/MeshData`、`Editing/MeshEditor` | 纯几何映射及原生全属性细分检查；真实角色反向恢复待用户 |
| R18–R21 / 运行与两种烘焙 | `MeshHandle`、`MeshEditor` | 原生采样、无反馈、零增量、形态及静态输出通过；完整部分烘焙组合待用户 |
| R22–R27 / 存档与重投影 | `Core/Records`、`Persistence/Store`、控制器 | 托管保存往返、隔离、重复载入、备份和参数预设通过；宿主卡／场景回调待用户 |
| R28–R30 / 兼容与性能 | 原 Renderer 输出、诊断、原生基准 | 原生数据链及成本测量；四插件组合与 W1/W2 待用户 |
| R31–R36 / UI | `UI/EditorWindow`、`PauseHooks` | 已实现入口、布局、工具、焦点避让和状态提示；游戏可用性待用户 |

所有 `[ ]` 正式关卡保留其原退出条件；“代码已接入”不自动勾选“游戏已通过”。KK、Timeline、同拓扑形状转移未实现，按已定范围延期。

## 自动检查

| 检查 | 结果 | 原始报告 |
|---|---|---|
| KKS 环境 | Studio 与主程序均 Unity 2019.4.9f1；依赖版本与散列已记录 | `test-results/environment.json` |
| 核心 | 230 项断言；30 Blender 对照、6 线程与单线程逐点一致 | `test-results/core.txt` |
| CPU 对原 Blender 最大位置误差 | `4.79992657e-10`，阈值 `2e-7` | 同上 |
| 保存 | 37 项断言；使用实际 KKS 依赖，未调用 Unity native | `test-results/persistence.txt` |
| Studio / Main API 编译 | 均通过，C# 7.3，游戏 .NET/Unity 引用 | `test-results/build-studio.txt`、`build-main.txt` |
| 重复构建 | 同源码、同引用二次构建 SHA256 一致 | `test-results/deterministic.txt` |
| Unity 原生 | 全属性细分、8 UV、5 骨骼影响、多帧形态、120 次无反馈、零增量、静态形态、销毁恢复 | `test-results/unity-host.txt` |
| GPU 与包加载 | 29 GPU fixture + 1 CPU 精度回退；最大位移差 `4.42378223e-9`；重新加载实际资源包通过 | `test-results/unity-gpu.txt` |
| GPU 输出 | Bone1/2/4/Auto、正负非均匀缩放、逆蒙皮、法线与切线同 CPU 对照通过 | 同上 |
| 安装／回退 | 可丢弃目录内验证旧版备份、散列、旧版恢复、首次安装恢复、后续修改拒绝覆盖 | `test-results/install.txt` |

新增探针包括曲面、平滑、FACE 压力筛选、稀疏和非均匀权重、缺失／反向保护、退化投影、缩放、远来源、指数边界、零深度／外鼓和极窄宽度。样本不是所有可能模型的穷举。

原生检查运行在隔离 Unity Editor 2019.4.9f1，使用优化 Roslyn 编译的真实运行代码子集；不会把 Editor 源码解释运行的耗时混作发行 DLL 耗时。用户主游戏未在此自动启动。

## 隔离性能基准

本机 Ryzen 9 9950X3D / RTX 5080，D3D11。40,401 目标顶点、4,141 来源顶点、4 根动画骨骼、6 CPU worker；16 帧预热 + 32 帧测量。计入输入 BakeMesh、变换、查询、平滑、输出、GPU 上传／同帧读回。

| 后端 | 输入平均 ms | 求解平均 ms | 输出平均 ms | 总平均 ms | 峰值 ms | 测量段 GC0 |
|---|---:|---:|---:|---:|---:|---:|
| CPU | 12.208 | 14.626 | 10.848 | 37.682 | 39.487 | 0 |
| GPU | 1.605 | 4.168 | 6.388 | 12.161 | 12.931 | 0 |

原始数据：`test-results/unity-native-performance.txt`、`unity-gpu-performance.txt`。未包括角色动画本身、其他插件、网格列表刷新、编辑 UI／调试和场景渲染。单目标基准已占据较多帧预算，**未达到 1–2 个高密度角色 60 FPS 的正式验收**；需要真实场景基线、插件增量、p95/p99 和多来源测量后继续优化。CPU 回退优先保证数学，不能承诺实时帧率。

## 实测中发现并修复

- 旧 Unity 的 BakeMesh 非均匀缩放法线转换与借用 NativeArray 所有权。
- 多骨骼 skin quality 权重截断／归一化、逆线性矩阵和零增量输出。
- FXC 对局部数组栈遍历优化编译失败：改用前序 escape BVH，而非禁用优化。
- 测试工程未启用 AssetBundle 模块、旧构建缓存残留：官方 API 启用模块、强制重建并加载校验。
- GPU 多项式小指数边界误差：逐来源精度回退并在诊断中显示。
- 静态 MeshRenderer 不原生渲染 BlendShape：插件输入显式求值自有烘焙形态。
- 重复载入、恢复备份跨目标污染、复制所有者／恢复数据映射和保存状态误判。

## 尚待游戏内证据与已知边界

1. Studio/Maker/Game 生命周期的真实触发顺序、UI 可读性、暂停及快捷键隔离。
2. 与 Pushup、Uncensor Selector、MaterialEditor、皮肤覆盖插件单独／组合实测；不能把原 Renderer 保留当作兼容已通过。
3. 部分烘焙含总上限与剩余来源的真实模型视觉误差、细分后皮肤／全部原生形态和卡往返。
4. 路径／拓扑失配保留并暂停。恢复共同拓扑后其他坐标依赖可能暂停；完整备份保留，禁止静默删记录。
5. 小指数多项式来源由 CPU 求解；GPU 失败后诊断显示回退。当前后端每来源读回，来源增多会增加同步成本。
6. 编辑区保存状态只确认扩展数据已交给宿主；文件落盘是否完成由宿主负责。预设不代表卡／场景已保存。

下一轮按照 [游戏测试步骤](GAME_TEST_GUIDE.md) A 节先验证单角色核心。正式版必须完成需求验收与反馈修复后另行标记，当前包不充当正式版。
