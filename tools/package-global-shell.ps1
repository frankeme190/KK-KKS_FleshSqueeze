param([string]$OutputRoot)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskVersion='0.1.0-preview.23'
if(!$OutputRoot){$OutputRoot=Join-Path $taskRoot 'dist/packages'}
$taskOutput=[IO.Path]::GetFullPath($OutputRoot)
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-TaskRelative([string]$Path,[string]$Base){
    $taskPrefix=[IO.Path]::GetFullPath($Base).TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar
    $taskFull=[IO.Path]::GetFullPath($Path)
    if(!$taskFull.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){throw "Path is outside source directory: $taskFull"}
    return $taskFull.Substring($taskPrefix.Length).Replace('\','/')
}
function Copy-TaskFile([string]$Relative,[string]$Destination){
    $taskInput=Join-Path $taskRoot $Relative
    if(!(Test-Path -LiteralPath $taskInput -PathType Leaf)){throw "Missing package input: $Relative"}
    $taskTarget=Join-Path $Destination $Relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $taskTarget) -Force | Out-Null
    Copy-Item -LiteralPath $taskInput -Destination $taskTarget
}
function Get-TaskRows([IO.FileInfo[]]$Files,[string]$Base){
    foreach($taskFile in $Files){
        [pscustomobject]@{Path=(Get-TaskRelative $taskFile.FullName $Base);Bytes=$taskFile.Length;SHA256=(Get-FileHash -LiteralPath $taskFile.FullName -Algorithm SHA256).Hash}
    }
}
function New-TaskZip([string]$Path,[string]$Base,[IO.FileInfo[]]$Files){
    if(Test-Path -LiteralPath $Path){throw "Archive already exists: $Path"}
    $taskZip=[IO.Compression.ZipFile]::Open($Path,[IO.Compression.ZipArchiveMode]::Create)
    try{
        foreach($taskFile in $Files){
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskZip,$taskFile.FullName,(Get-TaskRelative $taskFile.FullName $Base),[IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }finally{$taskZip.Dispose()}
}
function Test-TaskZip([string]$Path,[object[]]$Rows){
    $taskExpected=@{};foreach($taskRow in $Rows){$taskExpected[$taskRow.Path]=$taskRow}
    $taskZip=[IO.Compression.ZipFile]::OpenRead($Path)
    $taskSeen=@{}
    try{
        if($taskZip.Entries.Count -ne $Rows.Count){throw 'Archive entry count differs'}
        foreach($taskEntry in $taskZip.Entries){
            $taskRow=$taskExpected[$taskEntry.FullName]
            if(!$taskRow -or $taskSeen.ContainsKey($taskEntry.FullName)){throw "Unexpected or duplicate archive entry: $($taskEntry.FullName)"}
            $taskSeen[$taskEntry.FullName]=$true
            $taskStream=$taskEntry.Open();$taskHasher=[Security.Cryptography.SHA256]::Create()
            try{$taskHash=[BitConverter]::ToString($taskHasher.ComputeHash($taskStream)).Replace('-','')}finally{$taskStream.Dispose();$taskHasher.Dispose()}
            if($taskEntry.Length -ne $taskRow.Bytes -or $taskHash -ne $taskRow.SHA256){throw "Archive entry verification failed: $($taskEntry.FullName)"}
        }
    }finally{$taskZip.Dispose()}
}

$taskReports=@(
    'core.txt','unity-ui.txt','kk-ui.txt','persistence.txt','kk-persistence.txt','cross-game-data.txt','cross-build.txt','mono-json.txt','jiggle-native.txt',
    'global-shell/player-KKS/player.txt','global-shell/player-KK/player.txt','global-shell/native-KKS.txt','global-shell/native-KK.txt',
    'jiggle-performance/global-shell-control-legacy/performance.txt','jiggle-performance/global-shell-control-new/performance.txt','jiggle-performance/global-shell-control-comparison.txt'
)
$taskSourceFiles=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -Recurse -Filter '*.cs' -File | Sort-Object FullName)
$taskLatestSource=($taskSourceFiles | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
foreach($taskReport in $taskReports){
    $taskReportPath=Join-Path $taskRoot "docs/test-results/$taskReport"
    $taskText=Get-Content -LiteralPath $taskReportPath -Raw
    if($taskText -cnotmatch '(?m)^PASS\b' -or $taskText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Passing check is missing: $taskReport"}
    if((Get-Item -LiteralPath $taskReportPath).LastWriteTimeUtc -lt $taskLatestSource){throw "Check predates production source changes: $taskReport"}
}
$taskCrossBuild=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/cross-build.txt') -Raw
foreach($taskPlatform in @('KK','KKS')){
    $taskDll=Join-Path $taskRoot "dist/$taskPlatform/${taskPlatform}_FleshSqueeze.dll"
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskDll).ProductVersion -ne $taskVersion){throw "$taskPlatform product version differs"}
    if($taskCrossBuild -notmatch ("(?m)^"+$taskPlatform+" "+[regex]::Escape($taskVersion)+"[^\r\n]*\r?\n  Studio SHA256 ([0-9A-Fa-f]{64})")){throw "$taskPlatform compile proof is missing"}
    if((Get-FileHash -LiteralPath $taskDll -Algorithm SHA256).Hash -ne $Matches[1]){throw "$taskPlatform artifact changed since compile verification"}
}
$taskStamp=[DateTime]::Now.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
$taskPackage=Join-Path $taskOutput "FleshSqueeze-$taskVersion-GlobalShell-KK-KKS-$taskStamp"
if(Test-Path -LiteralPath $taskPackage){throw 'Package path already exists'}
New-Item -ItemType Directory -Path $taskPackage -Force | Out-Null
foreach($taskPlatform in @('KK','KKS')){
    $taskPlatformRoot=Join-Path $taskPackage $taskPlatform
    $taskPlugin=Join-Path $taskPlatformRoot 'BepInEx/plugins/FleshSqueeze'
    New-Item -ItemType Directory -Path $taskPlugin,(Join-Path $taskPlatformRoot 'tools') -Force | Out-Null
    $taskPluginFiles=@("${taskPlatform}_FleshSqueeze.dll",'FleshSqueeze.assets')
    if($taskPlatform -eq 'KK'){$taskPluginFiles+='System.ServiceModel.Web.dll'}
    foreach($taskFile in $taskPluginFiles){Copy-Item -LiteralPath (Join-Path $taskRoot "dist/$taskPlatform/$taskFile") -Destination $taskPlugin}
    $taskInstall=if($taskPlatform -eq 'KK'){'install-kk.ps1'}else{'install.ps1'}
    $taskRollback=if($taskPlatform -eq 'KK'){'rollback-kk.ps1'}else{'rollback.ps1'}
    foreach($taskFile in @($taskInstall,$taskRollback)){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskFile) -Destination (Join-Path $taskPlatformRoot 'tools')}
    @"
# $taskPlatform FleshSqueeze $taskVersion

Global Shell 实验版，完整质量和实时性能验收仍未完成，见上一级 docs/GLOBAL_SHELL_VALIDATION.md。
只将本目录的 BepInEx 合并到对应 $taskPlatform 游戏。退出游戏后也可执行 tools/$taskInstall -GameRoot <游戏根目录>；脚本先备份旧文件并校验更新。
脚本输出的备份路径可交给 tools/$taskRollback -Backup <备份路径> -GameRoot <游戏根目录>。
不要混用 KK/KKS DLL 或资源。本包不更新 Jiggle；KKS 继续使用原 0.11.4.4。
"@ | Set-Content -LiteralPath (Join-Path $taskPlatformRoot 'README.md') -Encoding UTF8
}
& (Join-Path $PSScriptRoot 'test-global-shell-package.ps1') -PackageRoot $taskPackage
$taskDocs=@('CHANGELOG.md','FleshSqueeze_Engineering_Plan.md','FleshSqueeze_GlobalShell_Plan.md','docs/GLOBAL_SHELL_VALIDATION.md','docs/GLOBAL_SHELL_GAME_TEST.md','docs/CROSS_GAME_DATA_COMPATIBILITY.md')
foreach($taskDoc in $taskDocs){Copy-TaskFile $taskDoc $taskPackage}
foreach($taskReport in $taskReports){Copy-TaskFile "docs/test-results/$taskReport" $taskPackage}
foreach($taskRelative in @('global-shell/player-KKS/shell-comparison.csv','global-shell/player-KK/shell-comparison.csv','global-shell/dotnet/shell-comparison.csv')){Copy-TaskFile "docs/test-results/$taskRelative" $taskPackage}
Copy-TaskFile 'docs/test-results/global-shell/scope-and-install.json' $taskPackage
Copy-TaskFile 'docs/test-results/global-shell/package-install-fixture.txt' $taskPackage
foreach($taskLabel in @('global-shell-control-legacy','global-shell-control-new')){
    foreach($taskCase in @('unprocessed','weight-smoothed','fragmented')){Copy-TaskFile "docs/test-results/jiggle-performance/$taskLabel/$taskCase-frames.csv" $taskPackage}
}
@'
# FleshSqueeze preview.23 · Global Shell A/B 测试包

按游戏版本选择 KK/ 或 KKS/，只安装其中一个目录的文件；两版共享数据协议。构建与本包生成不会修改游戏目录。

新旧绑定默认 Global Shell，可在来源跟随页切回 Legacy。同一实际来源的多个绑定应切换到同一算法。旧 FollowGraph 保留，身体勒肉主链和 Jiggle 源码未改变。

本版加入统一全局壳约束、面应变、原曲率、固定/刚性锚点、可靠厚度和闭合体积约束，以及连续路径防退化检查。默认静态复用已有优化；新算法不是布料动力学。

**未达标：极端压缩的默认曲率、约 4000 来源顶点的实时性能；真实游戏/Mod A/B 待验收。本包不是正式替换完成。**

先阅读 docs/GLOBAL_SHELL_VALIDATION.md 与 docs/GLOBAL_SHELL_GAME_TEST.md。source/ 包含当前源码、测试和工具快照；manifest.json 与 SHA256SUMS.txt 记录打包内容和检查证据。

安装脚本会保存对应游戏旧文件并输出回退路径。原实施前源码及运行包另保存在项目 docs/evidence/global-shell/reference-preview22/，不混入发行包；不要覆盖原卡/场景副本。

KKS 联动沿用 Jiggle 0.11.4.4，本包不包含 Jiggle 更新。数值报告中的 solver 时间不等于实际游戏 FPS。
'@ | Set-Content -LiteralPath (Join-Path $taskPackage 'README.md') -Encoding UTF8

# Explicit source allowlist excludes generated Unity projects, binaries and local evidence.
$taskSnapshotFiles=@($taskSourceFiles)
foreach($taskDirectory in @('assets','tools')){
    $taskSnapshotFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -Recurse -File | Where-Object {$_.Extension -in @('.cs','.csproj','.ps1','.py','.shader','.compute','.hlsl','.md')})
}
$taskSnapshotFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'tests') -File | Where-Object {$_.Extension -in @('.cs','.csproj')})
foreach($taskDirectory in @('tests/fixtures','tests/kks','tests/mono','tests/native','compat/KKS_JigglePhysics/src','compat/KKS_JigglePhysics/tests')){
    $taskSnapshotFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -Recurse -File | Where-Object {$_.Extension -in @('.cs','.json','.py')})
}
$taskSnapshotFiles+=@(Get-ChildItem -LiteralPath $taskRoot -File | Where-Object {$_.Extension -eq '.md' -or $_.Name -in @('LICENSE','.gitignore')})
$taskSnapshotFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'docs') -File | Where-Object {$_.Extension -eq '.md'})
$taskSnapshotFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'compat/KKS_JigglePhysics') -File | Where-Object {$_.Extension -in @('.md','.ps1','.py') -or $_.Name -eq 'LICENSE'})
$taskSnapshotFiles=@($taskSnapshotFiles | Where-Object {$_.FullName -notmatch '(?i)[\\/](bin|obj|Library|Temp|\.git)[\\/]'} | Sort-Object FullName -Unique)
$taskSourceRows=@(Get-TaskRows $taskSnapshotFiles $taskRoot)
$taskSourceDirectory=Join-Path $taskPackage 'source'
New-Item -ItemType Directory -Path $taskSourceDirectory -Force | Out-Null
$taskSourceArchive=Join-Path $taskSourceDirectory "FleshSqueeze-$taskVersion-source.zip"
New-TaskZip $taskSourceArchive $taskRoot $taskSnapshotFiles
Test-TaskZip $taskSourceArchive $taskSourceRows
$taskSourceRows | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskSourceDirectory 'manifest.json') -Encoding UTF8

$taskBeforeManifest=@(Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName)
$taskPackageRows=@(Get-TaskRows $taskBeforeManifest $taskPackage)
@{Version=$taskVersion;CreatedUtc=[DateTime]::UtcNow.ToString('o');Kind='experimental-ab';GameInstalled=$false;FullAcceptance='pending';Pending=@('extreme compression default curvature','high-density realtime budget','actual game/mod A/B');SourceArchiveSHA256=(Get-FileHash -LiteralPath $taskSourceArchive -Algorithm SHA256).Hash;Files=$taskPackageRows} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskPackage 'manifest.json') -Encoding UTF8
$taskPackageRows+=@(Get-TaskRows @((Get-Item -LiteralPath (Join-Path $taskPackage 'manifest.json'))) $taskPackage)
$taskPackageRows | ForEach-Object {$_.SHA256+'  '+$_.Path} | Set-Content -LiteralPath (Join-Path $taskPackage 'SHA256SUMS.txt') -Encoding UTF8
$taskAllFiles=@(Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName)
$taskAllRows=@(Get-TaskRows $taskAllFiles $taskPackage)
$taskArchive=$taskPackage+'.zip'
New-TaskZip $taskArchive $taskPackage $taskAllFiles
Test-TaskZip $taskArchive $taskAllRows
$taskPackageHash=(Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash
$taskResult=@{Version=$taskVersion;Archive=$taskArchive;SHA256=$taskPackageHash;Bytes=(Get-Item -LiteralPath $taskArchive).Length;Entries=$taskAllRows.Count;SourceArchive=$taskSourceArchive;SourceSHA256=(Get-FileHash -LiteralPath $taskSourceArchive -Algorithm SHA256).Hash;SourceEntries=$taskSourceRows.Count;FullAcceptance='pending';Installed=$false}
$taskResult | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/global-shell/package.json') -Encoding UTF8
"PASS preview.23 KK/KKS DLL/version/check freshness; source and package archives every entry SHA256/length, exact entry sets verified. No game installation. Full quality/performance acceptance pending." | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/global-shell/package.txt') -Encoding UTF8
$taskResult | ConvertTo-Json -Depth 4
