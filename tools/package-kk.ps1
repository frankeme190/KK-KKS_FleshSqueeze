$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskVersion='0.1.0-preview.21'
$taskBuild=Join-Path $taskRoot 'dist\KK'
$taskReports=@('core.txt','kk-host.txt','kk-gpu.txt','kk-ui.txt','kk-persistence.txt','cross-game-data.txt','cross-host-mesh.txt','cross-build.txt','mono-json.txt','kk-install.txt','kk-game-smoke.txt','kk-current-native.txt','preview-demand-native.txt','kk-bone-adaptation-native.txt')
foreach($taskReport in $taskReports){
    $taskReportPath=Join-Path $taskRoot "docs\test-results\$taskReport"
    if(!(Test-Path -LiteralPath $taskReportPath -PathType Leaf)){throw "Missing passing report: $taskReport"}
    $taskReportText=Get-Content -LiteralPath $taskReportPath -Raw
    if($taskReportText -cnotmatch '(?m)^PASS\b' -or $taskReportText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Missing passing report: $taskReport"}
}
foreach($taskFile in @('KK_FleshSqueeze.dll','FleshSqueeze.assets','System.ServiceModel.Web.dll')){if(!(Test-Path -LiteralPath (Join-Path $taskBuild $taskFile) -PathType Leaf)){throw "Missing KK artifact: $taskFile"}}
$taskCrossBuild=Get-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\cross-build.txt') -Raw
if($taskCrossBuild -notmatch '(?m)^KK [^\r\n]+\r?\n  Studio SHA256 ([0-9A-Fa-f]{64})'){throw 'Cross-build report lacks the KK Studio artifact hash'}
if((Get-FileHash -LiteralPath (Join-Path $taskBuild 'KK_FleshSqueeze.dll') -Algorithm SHA256).Hash -ne $Matches[1]){throw 'KK artifact changed since cross-build verification'}
if([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $taskBuild 'KK_FleshSqueeze.dll')).ProductVersion -ne $taskVersion){throw 'Package and DLL versions differ'}
$taskStamp=[DateTime]::Now.ToString('yyyyMMdd-HHmmss')
$taskPackage=Join-Path $taskRoot "dist\packages\KK_FleshSqueeze-$taskVersion-$taskStamp"
if(Test-Path -LiteralPath $taskPackage){throw 'Package path already exists'}
$taskPlugin=Join-Path $taskPackage 'BepInEx\plugins\FleshSqueeze'
New-Item -ItemType Directory -Path $taskPlugin,(Join-Path $taskPackage 'tools'),(Join-Path $taskPackage 'docs\test-results') -Force | Out-Null
foreach($taskFile in @('KK_FleshSqueeze.dll','FleshSqueeze.assets','System.ServiceModel.Web.dll')){Copy-Item -LiteralPath (Join-Path $taskBuild $taskFile) -Destination $taskPlugin}
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\KK_README.md') -Destination (Join-Path $taskPackage 'README.md')
foreach($taskFile in @('CHANGELOG.md','FleshSqueeze_Engineering_Plan.md','FleshSqueeze_KK_Plan.md')){Copy-Item -LiteralPath (Join-Path $taskRoot $taskFile) -Destination $taskPackage}
foreach($taskFile in @('install-kk.ps1','rollback-kk.ps1')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskFile) -Destination (Join-Path $taskPackage 'tools')}
foreach($taskFile in @('KK_GAME_TEST_GUIDE.md','CROSS_GAME_DATA_COMPATIBILITY.md','KK_CURRENT_VALIDATION.md','CAMERA_PREVIEW_VALIDATION.md','KK_BONE_ADAPTATION_VALIDATION.md')){Copy-Item -LiteralPath (Join-Path $taskRoot "docs\$taskFile") -Destination (Join-Path $taskPackage 'docs')}
foreach($taskFile in $taskReports){Copy-Item -LiteralPath (Join-Path $taskRoot "docs\test-results\$taskFile") -Destination (Join-Path $taskPackage 'docs\test-results')}
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/test-results/preview21-install.json') -Destination (Join-Path $taskPackage 'docs/test-results')
$taskHashes=Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName | ForEach-Object {(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash+'  '+$_.FullName.Substring($taskPackage.Length+1).Replace('\','/')}
$taskHashes | Set-Content -LiteralPath (Join-Path $taskPackage 'SHA256SUMS.txt') -Encoding UTF8
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip=[IO.Compression.ZipFile]::Open(($taskPackage+'.zip'),[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($taskFile in (Get-ChildItem -LiteralPath $taskPackage -Recurse -File | Sort-Object FullName)){
        $taskEntry=$taskFile.FullName.Substring($taskPackage.Length+1).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskZip,$taskFile.FullName,$taskEntry,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}finally{$taskZip.Dispose()}
Get-FileHash -LiteralPath ($taskPackage+'.zip') -Algorithm SHA256
Write-Output "Package: $taskPackage.zip"
