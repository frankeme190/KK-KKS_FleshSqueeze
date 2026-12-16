param([string]$Package,[string]$ReportPath,[switch]$KksOnly)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$ReportPath){$ReportPath=Join-Path $taskRoot 'docs\test-results\package.txt'}
if(!$Package){$Package=(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'dist\packages') -Filter 'KKS_FleshSqueeze-*.zip' -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip=[IO.Compression.ZipFile]::OpenRead($Package)
try{
    if(@($taskZip.Entries | Where-Object {$_.FullName.EndsWith('/')}).Count){throw 'ZIP contains unexpected directory entries'}
    $taskFiles=@($taskZip.Entries | Where-Object {!$_.FullName.EndsWith('/')})
    $taskExpected=@('BepInEx/plugins/FleshSqueeze/KKS_FleshSqueeze.dll','BepInEx/plugins/FleshSqueeze/FleshSqueeze.assets','README.md','CHANGELOG.md','FleshSqueeze_Engineering_Plan.md','FleshSqueeze_Phase2_Plan.md','tools/install.ps1','tools/rollback.ps1','docs/GAME_TEST_GUIDE.md','docs/VALIDATION.md','docs/PHASE2_VALIDATION.md','docs/OPTIMIZATION_VALIDATION.md','SHA256SUMS.txt')
    $taskExpected+=@('FleshSqueeze_SourceFollow_Plan.md','docs/SOURCE_FOLLOW_VALIDATION.md','docs/FUNCTIONAL_POLISH_VALIDATION.md','docs/STATIC_SHADING_VALIDATION.md','docs/PERFORMANCE_REBUILD_VALIDATION.md','docs/WEIGHT_PAINT_VALIDATION.md','docs/SCENE_STATIC_STROKE_VALIDATION.md')
    $taskExpected+=@('docs/PROJECTION_PRESSURE_VALIDATION.md','docs/test-results/unity-brush-performance-projection-gpu.txt')
    $taskExpected+='docs/DEFAULTS_VALIDATION.md'
    $taskExpected+='docs/UI_CARDS_VALIDATION.md'
    $taskExpected+='output/pdf/FleshSqueeze_Quick_Guide_zh-CN.pdf'
    $taskExpected+=@('FleshSqueeze_KK_Plan.md','docs/CROSS_GAME_DATA_COMPATIBILITY.md','docs/KK_GAME_TEST_GUIDE.md','docs/test-results/cross-game-data.txt','docs/test-results/cross-host-mesh.txt','docs/test-results/cross-build.txt','docs/test-results/mono-json.txt')
    if($KksOnly){
        $taskExpected=@($taskExpected | Where-Object {$_ -notin @('docs/test-results/cross-game-data.txt','docs/test-results/cross-host-mesh.txt','docs/test-results/cross-build.txt','docs/test-results/mono-json.txt')})
        $taskExpected+=@('docs/test-results/kks-build.txt','docs/test-results/kks-source-group-install.txt')
        if(Test-Path -LiteralPath (Join-Path $taskRoot 'docs/test-results/follow-detail-install.txt')){$taskExpected+='docs/test-results/follow-detail-install.txt'}
        if(Test-Path -LiteralPath (Join-Path $taskRoot 'docs/test-results/reliability-install.txt')){$taskExpected+='docs/test-results/reliability-install.txt'}
    }
    $taskExpected+=@('docs/SOURCE_GROUP_SUBDIVISION_VALIDATION.md','docs/SUBDIVIDED_FOLLOW_VALIDATION.md','docs/KK_REPAIR_PAUSED.md','docs/test-results/follow-detail-before.txt','docs/test-results/follow-detail-native.txt')
    $taskExpected+=@('docs/RELIABILITY_POLISH_VALIDATION.md','docs/archive/GAME_TEST_GUIDE_preview16_history.md')
    $taskExpected+='docs/AUTHOR_VISIBILITY_VALIDATION.md'
    $taskExpected+=@('docs/TARGET_CORRECTION_VALIDATION.md','docs/test-results/target-correction-native.txt')
    $taskExpected+=@('docs/KK_BONE_ADAPTATION_VALIDATION.md','docs/CAMERA_PREVIEW_VALIDATION.md','docs/KK_CURRENT_VALIDATION.md','docs/test-results/preview-demand-native.txt','docs/test-results/kk-bone-adaptation-native.txt')
    $taskExpected+='docs/test-results/preview21-install.json'
    $taskExpected+=@('author-visibility-native.txt','author-occluded.png','author-through.png','author-cursor-through.png') | ForEach-Object {'docs/test-results/'+$_}
    $taskExpected+=@('reliability-native.txt','reliability-follow-before.txt','reliability-follow-final.txt','install.txt') | ForEach-Object {'docs/test-results/'+$_}
    $taskExpected+=@('ui-cards-default.png','ui-cards-expanded.png','ui-cards-compact.png') | ForEach-Object {'docs/test-results/'+$_}
    $taskExpected+=@('core.txt','persistence.txt','unity-host.txt','unity-gpu.txt','unity-ui.txt','unity-author-performance-before.txt','unity-author-performance-optimized.txt','unity-engine-performance.txt','unity-follow-performance.txt','weight-paint-before.txt','weight-ramp.png','unity-brush-performance-before.txt','unity-brush-performance-final-gpu.txt','unity-brush-performance-deferred-gpu.txt','unity-static-performance-before.txt','unity-static-performance-optimized.txt') | ForEach-Object {'docs/test-results/'+$_}
    if($taskFiles.Count -ne $taskExpected.Count -or @($taskFiles.FullName | Select-Object -Unique).Count -ne $taskExpected.Count -or @($taskFiles | Where-Object {$_.FullName -cnotin $taskExpected}).Count){throw 'ZIP does not match the release whitelist'}
    $taskReader=New-Object IO.StreamReader($taskZip.GetEntry('SHA256SUMS.txt').Open())
    try{$taskLines=@($taskReader.ReadToEnd() -split '\r?\n' | Where-Object {$_})}finally{$taskReader.Dispose()}
    $taskManifest=@{}
    foreach($taskLine in $taskLines){
        if($taskLine -notmatch '^([0-9A-Fa-f]{64})  (.+)$'){throw 'Invalid SHA256 manifest line'}
        $taskName=$Matches[2]
        if($taskName -ceq 'SHA256SUMS.txt' -or $taskManifest.ContainsKey($taskName) -or $taskName -cnotin $taskExpected){throw 'Unexpected or repeated manifest entry'}
        $taskManifest[$taskName]=$Matches[1]
    }
    if($taskManifest.Count -ne $taskExpected.Count-1){throw 'SHA256 manifest is incomplete'}
    foreach($taskEntry in $taskFiles){
        if($taskEntry.FullName -ceq 'SHA256SUMS.txt'){continue}
        $taskStream=$taskEntry.Open();$taskHasher=[Security.Cryptography.SHA256]::Create()
        try{$taskHash=([BitConverter]::ToString($taskHasher.ComputeHash($taskStream))).Replace('-','')}finally{$taskStream.Dispose();$taskHasher.Dispose()}
        if($taskHash -ne $taskManifest[$taskEntry.FullName]){throw "ZIP manifest hash mismatch: $($taskEntry.FullName)"}
    }
    $taskMessage='PASS ZIP whitelist, no duplicate entries, complete SHA256 manifest and all entry hashes: '+$Package
    Set-Content -LiteralPath $ReportPath -Value $taskMessage
    Write-Output $taskMessage
}finally{$taskZip.Dispose()}
