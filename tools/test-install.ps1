$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskGame=Join-Path $taskRoot ('tests\bin\install-'+[Guid]::NewGuid().ToString('N'))
$taskPlugin=Join-Path $taskGame 'BepInEx\plugins\FleshSqueeze'
New-Item -ItemType Directory -Path $taskPlugin,(Join-Path $taskGame 'BepInEx\core') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $taskGame 'BepInEx\core\BepInEx.dll') -Value 'Disposable install fixture; not an assembly'
$taskDll=Join-Path $taskPlugin 'KKS_FleshSqueeze.dll'
$taskAsset=Join-Path $taskPlugin 'FleshSqueeze.assets'
Set-Content -LiteralPath $taskDll -Value 'prior version'
Set-Content -LiteralPath $taskAsset -Value 'prior asset'
$taskPrior=(Get-FileHash -LiteralPath $taskDll).Hash
& (Join-Path $PSScriptRoot 'install.ps1') -GameRoot ($taskGame+[IO.Path]::DirectorySeparatorChar)
$taskBackup=(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\FleshSqueeze-backups') -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
if((Get-FileHash -LiteralPath $taskDll).Hash -ne (Get-FileHash -LiteralPath (Join-Path $taskRoot 'dist\KKS\KKS_FleshSqueeze.dll')).Hash){throw 'Install hash differs'}
& (Join-Path $PSScriptRoot 'rollback.ps1') -GameRoot $taskGame -Backup $taskBackup
if((Get-FileHash -LiteralPath $taskDll).Hash -ne $taskPrior){throw 'Rollback did not restore prior version'}
# These exact two fixture files are inside a freshly-created disposable test directory.
Remove-Item -LiteralPath $taskDll,$taskAsset
& (Join-Path $PSScriptRoot 'install.ps1') -GameRoot $taskGame
$taskBackup=(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\FleshSqueeze-backups') -Directory | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
Set-Content -LiteralPath $taskDll -Value 'later unrelated change'
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'rollback.ps1') -GameRoot $taskGame -Backup $taskBackup}catch{$taskRejected=$true}
if(!$taskRejected){throw 'Rollback should reject later file changes'}
Copy-Item -LiteralPath (Join-Path $taskRoot 'dist\KKS\KKS_FleshSqueeze.dll') -Destination $taskDll -Force
& (Join-Path $PSScriptRoot 'rollback.ps1') -GameRoot $taskGame -Backup $taskBackup
if((Test-Path -LiteralPath $taskDll) -or (Test-Path -LiteralPath $taskAsset)){throw 'Fresh-install rollback left plugin files'}
$taskEvidence='PASS disposable install: replace, hash, prior-version rollback, fresh-install rollback, changed-file refusal; no real game files touched.'
Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/install.txt') -Value $taskEvidence -Encoding UTF8
Write-Output $taskEvidence
