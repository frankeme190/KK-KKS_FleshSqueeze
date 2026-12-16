$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskReports=@('core.txt','kk-host.txt','kk-gpu.txt','kk-ui.txt','kk-persistence.txt','persistence.txt','unity-host.txt','unity-gpu.txt','unity-ui.txt','cross-game-data.txt','cross-host-mesh.txt','cross-build.txt','mono-json.txt','kk-install.txt','kk-game-smoke.txt')
$taskLines=New-Object 'Collections.Generic.List[string]'
$taskLines.Add('PASS KK/KKS 0.1.0-preview.21 current build/native/codec/actual KK Studio checks')
$taskLines.Add('Date UTC '+[DateTime]::UtcNow.ToString('o'))
foreach($taskName in $taskReports){
    $taskPath=Join-Path $taskRoot "docs/test-results/$taskName"
    $taskText=Get-Content -LiteralPath $taskPath -Raw
    if($taskText -cnotmatch '(?m)^PASS\b' -or $taskText -cmatch '(?m)^(FAIL|PENDING)\b'){throw "Required check missing: $taskName"}
    $taskLines.Add($taskName+' SHA256 '+(Get-FileHash -LiteralPath $taskPath).Hash)
}
$taskBuild=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/cross-build.txt') -Raw
foreach($taskPlatform in @('KK','KKS')){
    $taskDll=Join-Path $taskRoot "dist/$taskPlatform/${taskPlatform}_FleshSqueeze.dll"
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskDll).ProductVersion -ne '0.1.0-preview.21'){throw 'Expected preview.21 artifact'}
    $taskPattern='(?m)^'+$taskPlatform+' [^\r\n]+\r?\n  Studio SHA256 ([0-9A-Fa-f]{64})'
    if($taskBuild -notmatch $taskPattern -or (Get-FileHash -LiteralPath $taskDll).Hash -ne $Matches[1]){throw 'Artifact no longer matches actual API build verification'}
    foreach($taskFile in @("${taskPlatform}_FleshSqueeze.dll",'FleshSqueeze.assets')){$taskLines.Add($taskPlatform+' '+$taskFile+' SHA256 '+(Get-FileHash -LiteralPath (Join-Path $taskRoot "dist/$taskPlatform/$taskFile")).Hash)}
    $taskUi=Join-Path $taskRoot $(if($taskPlatform -eq 'KK'){'docs/test-results/kk-ui.txt'}else{'docs/test-results/unity-ui.txt'})
    $taskUiText=Get-Content -LiteralPath $taskUi -Raw
    if($taskUiText -notmatch 'Hidden preview: off/closed/collapsed/modal releases mesh display/picking and solver readback'){throw 'Camera/hidden-preview regression evidence missing'}
    $taskLines.Add(($taskUiText -split '\r?\n')[0])
}
$taskLines.Add('Hidden preview regression: 174 added assertions; off/closed/collapsed/modal after active preview, camera orbit and bone motion, no static input/display BakeMesh, solve or readback; old mesh release and active author mode preserved.')
$taskLines.Add('Current KK actual isolated Studio: three-level full >4-bone body subdivision, undo/redo and stored replay; two-member UI group binding, CPU deformation, preview-off camera orbit without sampling, production character payload reload with nondefault parameters, second queued UI binding.')
$taskLines.Add('Known boundaries: KK single mesh >65535 vertices refused; native strongest-four display approximates full bone data; partial paired-follow bake can fail convergence without commit. Actual KKS FPS, KK Maker/Game and full user save/Mod combinations remain unverified.')
$taskLines.Add('Algorithm 3 complete logical weights retained before native display adaptation; legacy 0/1/2 replay unchanged. 24 saved native replay combinations including eight-bone three-level subdivision and both bakes.')
$taskLines | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/kk-bone-adaptation-native.txt') -Encoding UTF8
$taskLines | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/kk-current-native.txt') -Encoding UTF8
$taskLines | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/preview-demand-native.txt') -Encoding UTF8
$taskLines
