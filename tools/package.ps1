param([switch]$KksOnly)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskVersion='0.1.0-preview.21'
$taskBuild=Join-Path $taskRoot 'dist\KKS'
$taskStamp=[DateTime]::Now.ToString('yyyyMMdd-HHmmss')
$taskPackage=Join-Path $taskRoot "dist\packages\KKS_FleshSqueeze-$taskVersion-$taskStamp"
if(Test-Path -LiteralPath $taskPackage){throw 'Package path already exists'}
$taskReports=@('core.txt','persistence.txt','unity-host.txt','unity-gpu.txt','unity-ui.txt')
$taskReports+='preview-demand-native.txt','kk-bone-adaptation-native.txt'
if($KksOnly){$taskReports+=@('kks-build.txt','follow-detail-native.txt','reliability-native.txt','author-visibility-native.txt','target-correction-native.txt','install.txt')}else{$taskReports+=@('cross-game-data.txt','cross-host-mesh.txt','cross-build.txt','mono-json.txt')}
foreach($taskReport in $taskReports){
    $taskReportText=Get-Content -LiteralPath (Join-Path $taskRoot "docs\test-results\$taskReport") -Raw
    if($taskReportText -cnotmatch '(?m)^PASS\b' -or $taskReportText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Missing passing report: $taskReport"}
}
$taskBuildReportName=if($KksOnly){'docs/test-results/kks-build.txt'}else{'docs/test-results/cross-build.txt'}
$taskBuildReport=Get-Content -LiteralPath (Join-Path $taskRoot $taskBuildReportName) -Raw
$taskPattern=if($KksOnly){'(?m)^Studio SHA256 ([0-9A-Fa-f]{64})'}else{'(?m)^KKS [^\r\n]+\r?\n  Studio SHA256 ([0-9A-Fa-f]{64})'}
if($taskBuildReport -notmatch $taskPattern){throw 'Build report lacks the KKS Studio artifact hash'}
if((Get-FileHash -LiteralPath (Join-Path $taskBuild 'KKS_FleshSqueeze.dll') -Algorithm SHA256).Hash -ne $Matches[1]){throw 'KKS artifact changed since actual assembly build verification'}
if([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $taskBuild 'KKS_FleshSqueeze.dll')).ProductVersion -ne $taskVersion){throw 'Package and DLL versions differ'}
$taskPlugin=Join-Path $taskPackage 'BepInEx\plugins\FleshSqueeze'
New-Item -ItemType Directory -Path $taskPlugin -Force | Out-Null
foreach($taskFile in @('KKS_FleshSqueeze.dll','FleshSqueeze.assets')){Copy-Item -LiteralPath (Join-Path $taskBuild $taskFile) -Destination $taskPlugin}
foreach($taskFile in @('README.md','CHANGELOG.md','FleshSqueeze_Engineering_Plan.md','FleshSqueeze_Phase2_Plan.md','FleshSqueeze_SourceFollow_Plan.md')){Copy-Item -LiteralPath (Join-Path $taskRoot $taskFile) -Destination $taskPackage}
New-Item -ItemType Directory -Path (Join-Path $taskPackage 'tools'),(Join-Path $taskPackage 'docs') -Force | Out-Null
foreach($taskFile in @('install.ps1','rollback.ps1')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskFile) -Destination (Join-Path $taskPackage 'tools')}
foreach($taskFile in @('GAME_TEST_GUIDE.md','VALIDATION.md','PHASE2_VALIDATION.md','OPTIMIZATION_VALIDATION.md','SOURCE_FOLLOW_VALIDATION.md','FUNCTIONAL_POLISH_VALIDATION.md','STATIC_SHADING_VALIDATION.md','PERFORMANCE_REBUILD_VALIDATION.md','WEIGHT_PAINT_VALIDATION.md','SCENE_STATIC_STROKE_VALIDATION.md')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs\$taskFile") -Destination (Join-Path $taskPackage 'docs')}
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\PROJECTION_PRESSURE_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\DEFAULTS_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\UI_CARDS_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\CROSS_GAME_DATA_COMPATIBILITY.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\KK_GAME_TEST_GUIDE.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'FleshSqueeze_KK_Plan.md') -Destination $taskPackage
New-Item -ItemType Directory -Path (Join-Path $taskPackage 'output\pdf') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $taskRoot 'output\pdf\FleshSqueeze_Quick_Guide_zh-CN.pdf') -Destination (Join-Path $taskPackage 'output\pdf')
New-Item -ItemType Directory -Path (Join-Path $taskPackage 'docs\test-results') -Force | Out-Null
foreach($taskFile in @('core.txt','persistence.txt','unity-host.txt','unity-gpu.txt','unity-ui.txt','unity-author-performance-before.txt','unity-author-performance-optimized.txt','unity-engine-performance.txt','unity-follow-performance.txt','weight-paint-before.txt','weight-ramp.png','unity-brush-performance-before.txt','unity-brush-performance-final-gpu.txt','unity-brush-performance-deferred-gpu.txt','unity-static-performance-before.txt','unity-static-performance-optimized.txt')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs\test-results\$taskFile") -Destination (Join-Path $taskPackage 'docs\test-results')}
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\test-results\unity-brush-performance-projection-gpu.txt') -Destination (Join-Path $taskPackage 'docs\test-results')
if(!$KksOnly){
    foreach($taskFile in @('cross-game-data.txt','cross-host-mesh.txt','cross-build.txt','mono-json.txt')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs\test-results\$taskFile") -Destination (Join-Path $taskPackage 'docs\test-results')}
}else{Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/kks-build.txt') -Destination (Join-Path $taskPackage 'docs/test-results')}
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/SOURCE_GROUP_SUBDIVISION_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/SUBDIVIDED_FOLLOW_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/follow-detail-before.txt') -Destination (Join-Path $taskPackage 'docs/test-results')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/follow-detail-native.txt') -Destination (Join-Path $taskPackage 'docs/test-results')
if($KksOnly -and (Test-Path -LiteralPath (Join-Path $taskRoot 'docs/test-results/follow-detail-install.txt'))){Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/follow-detail-install.txt') -Destination (Join-Path $taskPackage 'docs/test-results')}
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/KK_REPAIR_PAUSED.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/RELIABILITY_POLISH_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/AUTHOR_VISIBILITY_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/TARGET_CORRECTION_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/KK_BONE_ADAPTATION_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/CAMERA_PREVIEW_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/KK_CURRENT_VALIDATION.md') -Destination (Join-Path $taskPackage 'docs')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/kk-bone-adaptation-native.txt') -Destination (Join-Path $taskPackage 'docs/test-results')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/preview-demand-native.txt') -Destination (Join-Path $taskPackage 'docs/test-results')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/preview21-install.json') -Destination (Join-Path $taskPackage 'docs/test-results')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/target-correction-native.txt') -Destination (Join-Path $taskPackage 'docs/test-results')
foreach($taskFile in @('author-visibility-native.txt','author-occluded.png','author-through.png','author-cursor-through.png')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs/test-results/$taskFile") -Destination (Join-Path $taskPackage 'docs/test-results')}
foreach($taskFile in @('reliability-native.txt','reliability-follow-before.txt','reliability-follow-final.txt','install.txt')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs/test-results/$taskFile") -Destination (Join-Path $taskPackage 'docs/test-results')}
if($KksOnly -and (Test-Path -LiteralPath (Join-Path $taskRoot 'docs/test-results/reliability-install.txt'))){Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/reliability-install.txt') -Destination (Join-Path $taskPackage 'docs/test-results')}
New-Item -ItemType Directory -Path (Join-Path $taskPackage 'docs/archive') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/archive/GAME_TEST_GUIDE_preview16_history.md') -Destination (Join-Path $taskPackage 'docs/archive')
if($KksOnly){Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/kks-source-group-install.txt') -Destination (Join-Path $taskPackage 'docs/test-results')}
foreach($taskFile in @('ui-cards-default.png','ui-cards-expanded.png','ui-cards-compact.png')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs\test-results\$taskFile") -Destination (Join-Path $taskPackage 'docs\test-results')}
$taskHashes=Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName | ForEach-Object {(Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.FullName.Substring($taskPackage.Length+1).Replace('\','/')}
$taskHashes | Set-Content -LiteralPath (Join-Path $taskPackage 'SHA256SUMS.txt') -Encoding UTF8
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip=[IO.Compression.ZipFile]::Open(($taskPackage+'.zip'),[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($taskFile in (Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName)){
        $taskEntry=$taskFile.FullName.Substring($taskPackage.Length+1).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskZip,$taskFile.FullName,$taskEntry,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}finally{$taskZip.Dispose()}
Get-FileHash -LiteralPath ($taskPackage+'.zip')
Write-Output "Package: $taskPackage.zip"
