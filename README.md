# KK-KKS_FleshSqueeze

FleshSqueeze 为 KK 和 KKS 提供局部网格细分、挤压、来源跟随与权重绘制。当前源码为 **0.1.0-preview.27**。本次更新涉及角色与场景存档、解绑再绑定、细分历史校验、Maker 输入及绘制工具。真实游戏复测和 KK 原生验证仍待完成，详见[验证清单](docs/PREVIEW27_VALIDATION.md)。

## 开发与构建

Windows 下使用 PowerShell 和 .NET 10 SDK。准备对应游戏、Studio、BepInEx 及脚本中引用的插件程序集。请按本机目录调整 GameRoot。纯核心测试可独立运行。

```powershell
./tools/test.ps1
./tools/build-kk.ps1 -GameRoot 'D:\APP\Koikatus'
./tools/build-kks.ps1 -GameRoot 'D:\APP\KoikatuSunshine'
```

构建使用 Visual Studio 2022 Community 的 Roslyn。插件源码位于 src，着色器位于 assets，Jiggle 兼容工程位于 compat。游戏程序集及预编译资源需自行准备。

## 测试与打包

- 在默认游戏路径下可运行 tools/test-cross-build.ps1 和 tools/test-cross-game-data.ps1 检查两版构建与载荷往返。测试结果写入 docs/test-results，Git 忽略生成文件。
- KK 使用 Unity 5.6.2f1，KKS 使用 Unity 2019.4.9f1。DLL 编译后还需对应版本的资源包。原生测试入口为 tools/kk-native-host.ps1 和 tools/native-host.ps1 -Gpu。KKS 需先准备 tests/FleshSqueezeNativeHost 空项目并运行 tools/prepare-native-host.ps1。
- 在 dist/KK 和 dist/KKS 备齐各自的 DLL 与 FleshSqueeze.assets 后，运行 tools/package.ps1 生成双版本 ZIP。KK 还需构建时复制的 System.ServiceModel.Web.dll。此步骤不安装插件。运行 tools/test-package.ps1 可检查压缩包。
- [存档兼容](docs/CROSS_GAME_DATA_COMPATIBILITY.md) · [开发计划](docs/JIGGLE_FS_LIFECYCLE_PLAN_20261213.md) · [技术决策](docs/decisions) · [更新记录](CHANGELOG.md)
- [历史工程文档与旧版本打包脚本](https://github.com/frankeme190/KK-KKS_FleshSqueeze/tree/739255fd526191217a516986630191b47083f215)
