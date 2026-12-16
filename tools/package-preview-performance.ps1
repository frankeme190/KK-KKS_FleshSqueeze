param([string]$OutputRoot)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$OutputRoot){$OutputRoot=Join-Path $taskRoot 'dist/packages'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskVersion='0.1.0-preview.25'
$taskJiggleVersion='0.11.4.5-fleshsqueeze'
$taskReportRoot=Join-Path $taskRoot 'docs/test-results/optimization25'
$taskSources=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -Recurse -File -Filter '*.cs')
$taskRuntimeSources=$taskSources+@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'compat/KKS_JigglePhysics/src') -Recurse -File -Filter '*.cs')
$taskLatest=($taskRuntimeSources | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
$taskReports=@('core.txt','unity-ui.txt','kk-ui.txt','persistence.txt','kk-persistence.txt','cross-game-data.txt','cross-build.txt','cross-host-mesh.txt','mono-json.txt','jiggle-build.txt','jiggle-native.txt','optimization25/preview/candidate25/performance.txt','optimization25/comparison.txt','optimization25/scope.txt')
foreach($taskPlatform in @('KK','KKS')){$taskReports+="optimization25/player-candidate25-$taskPlatform/player.txt"}
foreach($taskName in $taskReports){
    $taskFile=Join-Path $taskRoot "docs/test-results/$taskName"
    $taskText=Get-Content -LiteralPath $taskFile -Raw
    if($taskText -cnotmatch '(?m)^PASS\b' -or $taskText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Passing report missing: $taskName"}
    if($taskName -notlike 'optimization25/*' -and (Get-Item -LiteralPath $taskFile).LastWriteTimeUtc -lt $taskLatest){throw "Report predates implementation: $taskName"}
}
foreach($taskFolder in @('preview/candidate25','player-candidate25-KK','player-candidate25-KKS')){
    $taskInputs=Get-Content -LiteralPath (Join-Path $taskReportRoot "$taskFolder/sources.json") -Raw | ConvertFrom-Json
    foreach($taskInput in $taskInputs){
        $taskInputPath=if($taskInput.Source){$taskInput.Source}else{$taskInput.Path}
        if((Get-FileHash -LiteralPath $taskInputPath).Hash -ne $taskInput.SHA256){throw "Benchmark input changed: $taskInputPath"}
    }
}
$taskCrossBuild=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/cross-build.txt') -Raw
foreach($taskPlatform in @('KK','KKS')){
    $taskDll=Join-Path $taskRoot "dist/$taskPlatform/${taskPlatform}_FleshSqueeze.dll"
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskDll).ProductVersion -ne $taskVersion){throw "$taskPlatform version mismatch"}
    if($taskCrossBuild -notmatch ("(?m)^"+$taskPlatform+" "+[regex]::Escape($taskVersion)+"[^\r\n]*\r?\n  Studio SHA256 ([0-9A-Fa-f]{64})")){throw "$taskPlatform build proof missing"}
    if((Get-FileHash -LiteralPath $taskDll).Hash -ne $Matches[1]){throw "$taskPlatform build artifact changed"}
}
$taskJiggle=Join-Path $taskRoot 'compat/KKS_JigglePhysics/bin/KKS_JigglePhysics.dll'
$taskJiggleProof=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/jiggle-build.txt') -Raw
if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskJiggle).ProductVersion -ne $taskJiggleVersion -or $taskJiggleProof -notmatch '(?m)^DLL SHA256 ([0-9A-Fa-f]{64})'){throw 'Expected verified Jiggle version missing'}
if((Get-FileHash -LiteralPath $taskJiggle).Hash -ne $Matches[1]){throw 'Jiggle build artifact changed'}
function Get-PackageRows([IO.FileInfo[]]$taskFiles,[string]$taskBase){
    $taskPrefix=[IO.Path]::GetFullPath($taskBase).TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar
    foreach($taskFile in $taskFiles){
        if(!$taskFile.FullName.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Package input outside expected directory'}
        [pscustomobject]@{Path=$taskFile.FullName.Substring($taskPrefix.Length).Replace('\','/');Bytes=$taskFile.Length;SHA256=(Get-FileHash -LiteralPath $taskFile.FullName).Hash}
    }
}
function Write-CheckedArchive([string]$taskArchive,[string]$taskBase,[IO.FileInfo[]]$taskFiles){
    if(Test-Path -LiteralPath $taskArchive){throw 'Archive already exists'}
    $taskRows=@(Get-PackageRows $taskFiles $taskBase)
    $taskZip=[IO.Compression.ZipFile]::Open($taskArchive,[IO.Compression.ZipArchiveMode]::Create)
    try{for($taskIndex=0;$taskIndex -lt $taskFiles.Count;$taskIndex++){
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskZip,$taskFiles[$taskIndex].FullName,$taskRows[$taskIndex].Path,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }}finally{$taskZip.Dispose()}
    $taskExpected=@{}; foreach($taskRow in $taskRows){$taskExpected[$taskRow.Path]=$taskRow}
    $taskSeen=@{};$taskZip=[IO.Compression.ZipFile]::OpenRead($taskArchive)
    try{
        if($taskZip.Entries.Count -ne $taskRows.Count){throw 'Archive count differs'}
        foreach($taskEntry in $taskZip.Entries){
            $taskRow=$taskExpected[$taskEntry.FullName]
            if(!$taskRow -or $taskSeen.ContainsKey($taskEntry.FullName)){throw 'Unexpected/duplicate archive entry'}
            $taskSeen[$taskEntry.FullName]=$true
            $taskStream=$taskEntry.Open();$taskHasher=[Security.Cryptography.SHA256]::Create()
            try{$taskHash=[BitConverter]::ToString($taskHasher.ComputeHash($taskStream)).Replace('-','')}finally{$taskStream.Dispose();$taskHasher.Dispose()}
            if($taskEntry.Length -ne $taskRow.Bytes -or $taskHash -ne $taskRow.SHA256){throw "Archive hash differs: $($taskEntry.FullName)"}
        }
    }finally{$taskZip.Dispose()}
    return $taskRows
}
function Copy-PackageFile([string]$taskRelative,[string]$taskDestination){
    $taskTarget=Join-Path $taskDestination $taskRelative
    New-Item -ItemType Directory -Path (Split-Path -Parent $taskTarget) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $taskRoot $taskRelative) -Destination $taskTarget
}
$taskStamp=[DateTime]::Now.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
$taskPackage=Join-Path ([IO.Path]::GetFullPath($OutputRoot)) "FleshSqueeze-$taskVersion-Optimization-KK-KKS-Jiggle-0.11.4.5-$taskStamp"
New-Item -ItemType Directory -Path $taskPackage -Force | Out-Null
foreach($taskPlatform in @('KK','KKS')){
    $taskPlatformRoot=Join-Path $taskPackage $taskPlatform
    $taskPlugin=Join-Path $taskPlatformRoot 'BepInEx/plugins/FleshSqueeze'
    New-Item -ItemType Directory -Path $taskPlugin,(Join-Path $taskPlatformRoot 'tools') -Force | Out-Null
    $taskFiles=@("${taskPlatform}_FleshSqueeze.dll",'FleshSqueeze.assets')
    if($taskPlatform -eq 'KK'){$taskFiles+='System.ServiceModel.Web.dll'}
    foreach($taskFile in $taskFiles){Copy-Item -LiteralPath (Join-Path $taskRoot "dist/$taskPlatform/$taskFile") -Destination $taskPlugin}
    $taskInstall=if($taskPlatform -eq 'KK'){'install-kk.ps1'}else{'install.ps1'}
    $taskRollback=if($taskPlatform -eq 'KK'){'rollback-kk.ps1'}else{'rollback.ps1'}
    foreach($taskFile in @($taskInstall,$taskRollback)){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskFile) -Destination (Join-Path $taskPlatformRoot 'tools')}
    @"
# $taskPlatform FleshSqueeze $taskVersion

退出对应游戏，将本目录 BepInEx 合并到游戏目录。不要混用两版 DLL 和 Unity 资源。
tools/$taskInstall 只安装 FleshSqueeze 并备份旧文件；tools/$taskRollback 使用其输出的备份路径回退。
KKS 目录还包含 Jiggle $taskJiggleVersion，需通过合并 BepInEx 安装；FleshSqueeze 安装脚本不安装 Jiggle。
本包构建/测试不改游戏目录，实际角色视觉与 FPS 待复测，参阅 ../docs/OPTIMIZATION25_GAME_TEST.md。
"@ | Set-Content -LiteralPath (Join-Path $taskPlatformRoot 'README.md') -Encoding UTF8
}
$taskJiggleDestination=Join-Path $taskPackage 'KKS/BepInEx/plugins/KKS_JigglePhysics'
New-Item -ItemType Directory -Path $taskJiggleDestination -Force | Out-Null
Copy-Item -LiteralPath $taskJiggle -Destination $taskJiggleDestination
& (Join-Path $PSScriptRoot 'test-global-shell-package.ps1') -PackageRoot $taskPackage -ReportPath (Join-Path $taskReportRoot 'package-install-fixture.txt') | Out-Null
foreach($taskDoc in @('CHANGELOG.md','FleshSqueeze_Engineering_Plan.md','docs/OPTIMIZATION25_PLAN.md','docs/OPTIMIZATION25_VALIDATION.md','docs/OPTIMIZATION25_GAME_TEST.md','docs/GLOBAL_SHELL_VALIDATION.md','docs/GLOBAL_SHELL_GAME_TEST.md','docs/CROSS_GAME_DATA_COMPATIBILITY.md')){Copy-PackageFile $taskDoc $taskPackage}
foreach($taskName in $taskReports){Copy-PackageFile "docs/test-results/$taskName" $taskPackage}
foreach($taskFile in @('package-install-fixture.txt','comparison.json','scope.json','density.csv')){Copy-PackageFile "docs/test-results/optimization25/$taskFile" $taskPackage}
foreach($taskLabel in @('reference24','candidate25')){
    foreach($taskFolder in @("preview/$taskLabel","player-$taskLabel-KK","player-$taskLabel-KKS")){
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskReportRoot $taskFolder) -File | Where-Object {$_.Extension -eq '.csv' -or $_.Name -in @('performance.txt','player.txt','sources.json')}){
            Copy-PackageFile "docs/test-results/optimization25/$taskFolder/$($taskFile.Name)" $taskPackage
        }
    }
}
@'
# FleshSqueeze preview.25 · 性能与材料归属改进

按游戏选择 KK/ 或 KKS/，合并其中 BepInEx 到对应游戏；KKS 包含 Jiggle 0.11.4.5，KK 不包含 Jiggle。
普通 Jiggle 预览按需获取位置，作者工具保留完整采样；零跟随查询和零刚度投影跳过无效工作。
Global Shell 默认按面积计权，同一来源共享算法及保形材料，界面显示影响范围，挂接和绘制字段独立。
身体与 Jiggle 物理数学保持；两版仍使用共同 schema 3，新增可选材料元数据，旧插件重存可能丢失新增字段。
请用配套两版进行往返；复测步骤见 docs/OPTIMIZATION25_GAME_TEST.md，进步及限制见 docs/OPTIMIZATION25_VALIDATION.md。
新 Global Shell 仍待真实场景质量与实时验收；历史未完成项见 docs/GLOBAL_SHELL_VALIDATION.md。
构建/打包不覆盖游戏。FleshSqueeze 安装脚本只安装 FleshSqueeze；若同时更新 Jiggle，使用对应 KKS/BepInEx 合并安装。
源码位于 source/，每项散列在 manifest.json 和 SHA256SUMS.txt。原版对照网格二进制是本地证据，不放入运行包。
'@ | Set-Content -LiteralPath (Join-Path $taskPackage 'README.md') -Encoding UTF8
$taskSourceFiles=@($taskSources)
foreach($taskFolder in @('assets','tools','tests/fixtures','tests/kks','tests/mono','tests/native','compat/KKS_JigglePhysics/src','compat/KKS_JigglePhysics/tests')){
    $taskSourceFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskFolder) -Recurse -File | Where-Object {$_.Extension -in @('.cs','.csproj','.ps1','.py','.shader','.compute','.hlsl','.md','.json')})
}
foreach($taskFolder in @('tests','docs','compat/KKS_JigglePhysics','.')){
    $taskSourceFiles+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskFolder) -File | Where-Object {$_.Extension -in @('.cs','.csproj','.md','.ps1','.py') -or $_.Name -in @('LICENSE','.gitignore')})
}
$taskSourceFiles=@($taskSourceFiles | Where-Object {$_.FullName -notmatch '(?i)[\\/](bin|obj|Library|Temp|\.git)[\\/]'} | Sort-Object FullName -Unique)
$taskSourceDirectory=Join-Path $taskPackage 'source'
New-Item -ItemType Directory -Path $taskSourceDirectory -Force | Out-Null
$taskSourceArchive=Join-Path $taskSourceDirectory "FleshSqueeze-$taskVersion-source.zip"
$taskSourceRows=@(Write-CheckedArchive $taskSourceArchive $taskRoot $taskSourceFiles)
$taskSourceRows | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskSourceDirectory 'manifest.json') -Encoding UTF8
$taskRows=@(Get-PackageRows @(Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName) $taskPackage)
@{Version=$taskVersion;JiggleVersion=$taskJiggleVersion;CreatedUtc=[DateTime]::UtcNow.ToString('o');Installed=$false;GameAcceptance='pending';Files=$taskRows} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskPackage 'manifest.json') -Encoding UTF8
$taskRows+=@(Get-PackageRows @((Get-Item -LiteralPath (Join-Path $taskPackage 'manifest.json'))) $taskPackage)
$taskRows | ForEach-Object {$_.SHA256+'  '+$_.Path} | Set-Content -LiteralPath (Join-Path $taskPackage 'SHA256SUMS.txt') -Encoding UTF8
$taskArchive=$taskPackage+'.zip'
$taskFinalRows=@(Write-CheckedArchive $taskArchive $taskPackage @(Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName))
$taskResult=@{Version=$taskVersion;JiggleVersion=$taskJiggleVersion;Archive=$taskArchive;SHA256=(Get-FileHash -LiteralPath $taskArchive).Hash;Bytes=(Get-Item -LiteralPath $taskArchive).Length;Entries=$taskFinalRows.Count;SourceSHA256=(Get-FileHash -LiteralPath $taskSourceArchive).Hash;Installed=$false}
$taskResult | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskReportRoot 'package.json') -Encoding UTF8
'PASS KK/KKS preview.25 + KKS Jiggle 0.11.4.5; version/build/report freshness, source/package exact SHA256 entry sets and isolated installation/rollback verified. No game installation.' | Set-Content -LiteralPath (Join-Path $taskReportRoot 'package.txt') -Encoding UTF8
$taskResult | ConvertTo-Json -Depth 4
