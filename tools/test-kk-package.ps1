param([string]$Package,[string]$ReportPath)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$ReportPath){$ReportPath=Join-Path $taskRoot 'docs\test-results\kk-package.txt'}
if(!$Package){$Package=(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'dist\packages') -Filter 'KK_FleshSqueeze-*.zip' -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName}
if(!$Package){throw 'No KK package was supplied or found'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip=[IO.Compression.ZipFile]::OpenRead($Package)
try{
    if(@($taskZip.Entries | Where-Object {$_.FullName.EndsWith('/')}).Count){throw 'KK ZIP contains unexpected directory entries'}
    $taskFiles=@($taskZip.Entries | Where-Object {!$_.FullName.EndsWith('/')})
    $taskExpected=@('BepInEx/plugins/FleshSqueeze/KK_FleshSqueeze.dll','BepInEx/plugins/FleshSqueeze/FleshSqueeze.assets','BepInEx/plugins/FleshSqueeze/System.ServiceModel.Web.dll','README.md','CHANGELOG.md','FleshSqueeze_Engineering_Plan.md','FleshSqueeze_KK_Plan.md','tools/install-kk.ps1','tools/rollback-kk.ps1','docs/KK_GAME_TEST_GUIDE.md','docs/CROSS_GAME_DATA_COMPATIBILITY.md','SHA256SUMS.txt')
    $taskExpected+=@('docs/KK_CURRENT_VALIDATION.md','docs/CAMERA_PREVIEW_VALIDATION.md','docs/KK_BONE_ADAPTATION_VALIDATION.md')
    $taskExpected+='docs/test-results/preview21-install.json'
    $taskExpected+=@('core.txt','kk-host.txt','kk-gpu.txt','kk-ui.txt','kk-persistence.txt','cross-game-data.txt','cross-host-mesh.txt','cross-build.txt','mono-json.txt','kk-install.txt','kk-game-smoke.txt','kk-current-native.txt','preview-demand-native.txt','kk-bone-adaptation-native.txt') | ForEach-Object {'docs/test-results/'+$_}
    if($taskFiles.Count -ne $taskExpected.Count -or @($taskFiles.FullName | Select-Object -Unique).Count -ne $taskExpected.Count -or @($taskFiles | Where-Object {$_.FullName -cnotin $taskExpected}).Count){throw 'KK ZIP does not match the release whitelist'}
    $taskManifestEntry=$taskZip.GetEntry('SHA256SUMS.txt')
    $taskReader=New-Object IO.StreamReader($taskManifestEntry.Open())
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
    $taskMessage='PASS KK ZIP whitelist, no duplicate entries, complete SHA256 manifest and all entry hashes: '+$Package
    Set-Content -LiteralPath $ReportPath -Value $taskMessage
    Write-Output $taskMessage
}finally{$taskZip.Dispose()}
