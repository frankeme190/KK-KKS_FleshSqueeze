$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskCompat=Join-Path $taskRoot 'compat/KKS_JigglePhysics'
$taskVersion='0.1.0-preview.22'
$taskFlesh=Join-Path $taskRoot 'dist/KKS/KKS_FleshSqueeze.dll'
$taskJiggle=Join-Path $taskCompat 'bin/KKS_JigglePhysics.dll'
$taskReports=@('core.txt','persistence.txt','cross-game-data.txt','unity-host.txt','unity-gpu.txt','unity-ui.txt','kks-build.txt','jiggle-build.txt','jiggle-native.txt')
foreach($taskName in $taskReports){
    $taskText=Get-Content -LiteralPath (Join-Path $taskRoot "docs/test-results/$taskName") -Raw
    if($taskText -cnotmatch '(?m)^PASS\b' -or $taskText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Missing passing report: $taskName"}
}
foreach($taskArtifact in @(@($taskFlesh,'kks-build.txt','Studio SHA256'),@($taskJiggle,'jiggle-build.txt','DLL SHA256'))){
    $taskText=Get-Content -LiteralPath (Join-Path $taskRoot ('docs/test-results/'+$taskArtifact[1])) -Raw
    if($taskText -notmatch ('(?m)^'+[Regex]::Escape($taskArtifact[2])+' ([0-9A-Fa-f]{64})')){throw 'Build report is missing artifact hash'}
    if((Get-FileHash -LiteralPath $taskArtifact[0]).Hash -ne $Matches[1]){throw 'Artifact changed since verified build'}
}
if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskFlesh).ProductVersion -ne $taskVersion){throw 'FleshSqueeze version mismatch'}
if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskJiggle).ProductVersion -ne '0.11.4.4-fleshsqueeze'){throw 'Jiggle version mismatch'}
$taskPerformance=@('before/performance.txt','after/performance.txt','comparison.txt','surface-pass-before/performance.txt','surface-pass-after/performance.txt','surface-pass-comparison.txt')
foreach($taskName in $taskPerformance){
    $taskText=Get-Content -LiteralPath (Join-Path $taskRoot "docs/test-results/jiggle-performance/$taskName") -Raw
    if($taskText -cnotmatch '(?m)^PASS\b' -or $taskText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Missing passing performance report: $taskName"}
}
$taskSource='D:/blender插件/jiggle_physics/kks_plugin'
$taskBase=@(Get-ChildItem -LiteralPath (Join-Path $taskSource 'src') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object {@{File=$_.Name;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash}})
$taskPatches=@(Get-ChildItem -LiteralPath (Join-Path $taskCompat 'src') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object {
    $taskHash=(Get-FileHash -LiteralPath $_.FullName).Hash
    $taskFileName=$_.Name
    $taskPrior=@($taskBase | Where-Object {$_.File -eq $taskFileName})
    if($taskPrior.Count -eq 0 -or $taskPrior[0].SHA256 -ne $taskHash){@{File=$taskFileName;SHA256=$taskHash;BaseSHA256=if($taskPrior.Count){$taskPrior[0].SHA256}else{$null}}}
})
@{Source=$taskSource;SourceVersion='0.11.4';CompatibilityVersion='0.11.4.4-fleshsqueeze';CreatedUTC=[DateTime]::UtcNow.ToString('o');BaseFiles=$taskBase;PatchedFiles=$taskPatches;FleshSqueezeSHA256=(Get-FileHash -LiteralPath $taskFlesh).Hash;JiggleSHA256=(Get-FileHash -LiteralPath $taskJiggle).Hash} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskCompat 'DELIVERY_MANIFEST.json') -Encoding UTF8
$taskPackage=Join-Path $taskRoot ("dist/packages/KKS_FleshSqueeze-$taskVersion-Jiggle-0.11.4.4-"+(Get-Date -Format 'yyyyMMdd-HHmmss'))
if(Test-Path -LiteralPath $taskPackage){throw 'Package path already exists'}
$taskFiles=@{}
$taskFiles['BepInEx/plugins/FleshSqueeze/KKS_FleshSqueeze.dll']=$taskFlesh
$taskFiles['BepInEx/plugins/FleshSqueeze/FleshSqueeze.assets']=Join-Path $taskRoot 'dist/KKS/FleshSqueeze.assets'
$taskFiles['BepInEx/plugins/KKS_JigglePhysics/KKS_JigglePhysics.dll']=$taskJiggle
$taskFiles['docs/JIGGLE_COMPATIBILITY_VALIDATION.md']=Join-Path $taskRoot 'docs/JIGGLE_COMPATIBILITY_VALIDATION.md'
$taskFiles['docs/JIGGLE_SUBDIVISION_FIX.md']=Join-Path $taskRoot 'docs/JIGGLE_SUBDIVISION_FIX.md'
$taskFiles['docs/JIGGLE_PERFORMANCE_VALIDATION.md']=Join-Path $taskRoot 'docs/JIGGLE_PERFORMANCE_VALIDATION.md'
$taskFiles['docs/JIGGLE_PERFORMANCE2_VALIDATION.md']=Join-Path $taskRoot 'docs/JIGGLE_PERFORMANCE2_VALIDATION.md'
foreach($taskName in $taskPerformance){$taskFiles["docs/test-results/jiggle-performance/$taskName"]=Join-Path $taskRoot "docs/test-results/jiggle-performance/$taskName"}
$taskInstall=Join-Path $taskRoot 'docs/test-results/jiggle-performance2-install.json'
if(Test-Path -LiteralPath $taskInstall){
    $taskReceipt=Get-Content -LiteralPath $taskInstall -Raw | ConvertFrom-Json
    if($taskReceipt.Status -ne 'PASS' -or $taskReceipt.Version -ne '0.11.4.4-fleshsqueeze' -or $taskReceipt.SHA256 -ne (Get-FileHash -LiteralPath $taskJiggle).Hash){throw 'Installed artifact receipt mismatch'}
    $taskFiles['docs/test-results/jiggle-performance2-install.json']=$taskInstall
}
$taskFiles['docs/test-results/jiggle-subdivision-before.txt']=Join-Path $taskRoot 'docs/test-results/jiggle-subdivision-before.txt'
$taskFiles['docs/jiggle-source-manifest.json']=Join-Path $taskCompat 'DELIVERY_MANIFEST.json'
foreach($taskName in $taskReports){$taskFiles["docs/test-results/$taskName"]=Join-Path $taskRoot "docs/test-results/$taskName"}
foreach($taskName in $taskFiles.Keys){
    $taskDestination=Join-Path $taskPackage $taskName
    New-Item -ItemType Directory -Path (Split-Path -Parent $taskDestination) -Force | Out-Null
    Copy-Item -LiteralPath $taskFiles[$taskName] -Destination $taskDestination
}
@'
# KKS FleshSqueeze / Jiggle 联动测试版

包含 FleshSqueeze 0.1.0-preview.22、KKS 资源和 Jiggle 0.11.4.4-fleshsqueeze，需成套使用。FleshSqueeze DLL 与上一联动包一致；本次融合完整属性的 PostSkin 表面准备与形变，改善工作块分配并减少矩阵复制。精度、频率、网格密度和保存格式保持，详见 [本批性能验证与复测](docs/JIGGLE_PERFORMANCE2_VALIDATION.md)。第一批 0.11.4.3 已获用户“有效”反馈，本批实际游戏帧率另行验收。

1. 保存并退出 KKS / CharaStudio。
2. 备份游戏里的 `BepInEx/plugins/FleshSqueeze` 与 `BepInEx/plugins/KKS_JigglePhysics`。
3. 将包内 `BepInEx` 合并到游戏目录，替换两款 DLL 和 FleshSqueeze 资源；不要保留第二份同名 DLL。
4. 按 [联动复测步骤](docs/JIGGLE_COMPATIBILITY_VALIDATION.md) 开始新场景测试。

FleshSqueeze 数据协议仍为 schema 3。Jiggle 沿用上游 Scene V6；旧 V1–V5 迁移未添加。真实游戏组合及高密度性能仍待验收，本包不是 RC。解压不会自动安装，包不含 KK 版本、游戏依赖或用户存档。

若需退回，请关闭游戏，再同时恢复备份的两款插件目录。
'@ | Set-Content -LiteralPath (Join-Path $taskPackage 'START_HERE.md') -Encoding UTF8
function Write-Hashes([string]$Directory){
    @(Get-ChildItem -LiteralPath $Directory -Recurse -File | Sort-Object FullName | ForEach-Object {(Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.FullName.Substring($Directory.Length+1).Replace('\','/')}) | Set-Content -LiteralPath (Join-Path $Directory 'SHA256SUMS.txt') -Encoding UTF8
}
Write-Hashes $taskPackage
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($taskPackage,$taskPackage+'.zip',[IO.Compression.CompressionLevel]::Optimal,$false)
$taskExpected=@($taskFiles.Keys)+@('START_HERE.md','SHA256SUMS.txt')
& (Join-Path $PSScriptRoot 'test-jiggle-package.ps1') -Package ($taskPackage+'.zip') -Expected $taskExpected
$taskSourcePackage=$taskPackage+'-source'
New-Item -ItemType Directory -Path $taskSourcePackage | Out-Null
foreach($taskPart in @('src','tests')){Copy-Item -LiteralPath (Join-Path $taskCompat $taskPart) -Destination $taskSourcePackage -Recurse}
foreach($taskName in @('README.md','build-kks.ps1','test-math.ps1','SOURCE_SNAPSHOT.json','SOURCE_UPDATE.json','DELIVERY_MANIFEST.json')){Copy-Item -LiteralPath (Join-Path $taskCompat $taskName) -Destination $taskSourcePackage}
Write-Hashes $taskSourcePackage
[IO.Compression.ZipFile]::CreateFromDirectory($taskSourcePackage,$taskSourcePackage+'.zip',[IO.Compression.CompressionLevel]::Optimal,$false)
$taskLines=@('PASS paired KKS compatibility package; game files unchanged',('Package '+$taskPackage+'.zip'),('SHA256 '+(Get-FileHash -LiteralPath ($taskPackage+'.zip')).Hash),('Source '+$taskSourcePackage+'.zip'),('SourceSHA256 '+(Get-FileHash -LiteralPath ($taskSourcePackage+'.zip')).Hash))
$taskLines | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/jiggle-package.txt') -Encoding UTF8
$taskLines
