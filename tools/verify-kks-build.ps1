$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'build-kks.ps1')
$taskStudio=(Get-FileHash -LiteralPath (Join-Path $taskRoot 'dist/KKS/KKS_FleshSqueeze.dll') -Algorithm SHA256).Hash
$taskVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $taskRoot 'dist/KKS/KKS_FleshSqueeze.dll')).ProductVersion
& (Join-Path $PSScriptRoot 'build-kks.ps1') -VerifyMainApi
$taskMain=(Get-FileHash -LiteralPath (Join-Path $taskRoot 'tests/bin/main-api/KKS_FleshSqueeze.dll') -Algorithm SHA256).Hash
$taskReport=@("PASS KKS Studio/Main actual assembly compilation", "Version $taskVersion", "Studio SHA256 $taskStudio", "Main SHA256 $taskMain", 'Scope this delivery is KKS only; shared data compatibility is checked separately.')
$taskReport | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/kks-build.txt') -Encoding UTF8
$taskReport
