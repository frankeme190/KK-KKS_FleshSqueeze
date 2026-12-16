$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskFixture=Join-Path $taskRoot ('tests\bin\kk-install-'+[Guid]::NewGuid().ToString('N'))
$taskGame=Join-Path $taskFixture 'game'
$taskSourceRoot=Join-Path $taskFixture 'source'
$taskSource=Join-Path $taskSourceRoot 'dist\KK'
$taskPlugin=Join-Path $taskGame 'BepInEx\plugins\FleshSqueeze'
$taskFiles=@('KK_FleshSqueeze.dll','FleshSqueeze.assets','System.ServiceModel.Web.dll')
New-Item -ItemType Directory -Path $taskSource,$taskPlugin,(Join-Path $taskGame 'BepInEx\core'),(Join-Path $taskGame 'BepInEx\config'),(Join-Path $taskGame 'UserData\chara'),(Join-Path $taskGame 'UserData\studio\scene') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $taskGame 'Koikatu.exe') -Value 'Disposable fixture; not an executable'
Set-Content -LiteralPath (Join-Path $taskGame 'BepInEx\core\BepInEx.dll') -Value 'Disposable fixture; not an assembly'
$taskUnrelated=@('BepInEx\config\fleshsqueeze.kk.cfg','UserData\chara\fixture.png','UserData\studio\scene\fixture.png','BepInEx\plugins\FleshSqueeze\keep.fsq')
foreach($taskFile in $taskUnrelated){Set-Content -LiteralPath (Join-Path $taskGame $taskFile) -Value ('Untouched fixture: '+$taskFile)}
$taskUntouched=@{}
foreach($taskFile in $taskUnrelated){$taskUntouched[$taskFile]=(Get-FileHash -LiteralPath (Join-Path $taskGame $taskFile)).Hash}
$taskOld=@{}
foreach($taskFile in $taskFiles){
    Set-Content -LiteralPath (Join-Path $taskSource $taskFile) -Value ('new paired fixture: '+$taskFile)
    Set-Content -LiteralPath (Join-Path $taskPlugin $taskFile) -Value ('prior paired fixture: '+$taskFile)
    $taskOld[$taskFile]=(Get-FileHash -LiteralPath (Join-Path $taskPlugin $taskFile)).Hash
}
& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot
$taskBackup=(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\FleshSqueeze-backups') -Directory | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
foreach($taskFile in $taskFiles){if((Get-FileHash -LiteralPath (Join-Path $taskPlugin $taskFile)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $taskSource $taskFile)).Hash){throw 'Install hash differs'}}
& (Join-Path $PSScriptRoot 'rollback-kk.ps1') -GameRoot $taskGame -Backup $taskBackup
foreach($taskFile in $taskFiles){if((Get-FileHash -LiteralPath (Join-Path $taskPlugin $taskFile)).Hash -ne $taskOld[$taskFile]){throw 'Prior paired file not restored'}}

# Inject one copy failure inside this disposable test process, after DLL replacement.
$global:taskFleshSqueezeKKInstallFault=@{Enabled=$true;Destination=(Join-Path $taskPlugin 'FleshSqueeze.assets')}
function Copy-Item {
    [CmdletBinding()]param([string]$LiteralPath,[string]$Destination,[switch]$Force)
    if($global:taskFleshSqueezeKKInstallFault.Enabled -and $Destination -eq $global:taskFleshSqueezeKKInstallFault.Destination){$global:taskFleshSqueezeKKInstallFault.Enabled=$false;throw 'Injected disposable copy failure'}
    Microsoft.PowerShell.Management\Copy-Item @PSBoundParameters
}
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot}catch{$taskRejected=$true}
if(!$taskRejected -or $global:taskFleshSqueezeKKInstallFault.Enabled){throw 'Partial-copy failure was not exercised'}
foreach($taskFile in $taskFiles){if((Get-FileHash -LiteralPath (Join-Path $taskPlugin $taskFile)).Hash -ne $taskOld[$taskFile]){throw 'Failed install did not restore complete prior set'}}

# Remove only the exact three files in the freshly-created disposable fixture.
foreach($taskFile in $taskFiles){Remove-Item -LiteralPath (Join-Path $taskPlugin $taskFile)}
& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot
$taskBackup=(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\FleshSqueeze-backups') -Directory | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
Set-Content -LiteralPath (Join-Path $taskPlugin 'KK_FleshSqueeze.dll') -Value 'later unrelated change'
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'rollback-kk.ps1') -GameRoot $taskGame -Backup $taskBackup}catch{$taskRejected=$true}
if(!$taskRejected){throw 'Rollback should reject later file changes'}
Copy-Item -LiteralPath (Join-Path $taskSource 'KK_FleshSqueeze.dll') -Destination (Join-Path $taskPlugin 'KK_FleshSqueeze.dll') -Force
& (Join-Path $PSScriptRoot 'rollback-kk.ps1') -GameRoot $taskGame -Backup $taskBackup
foreach($taskFile in $taskFiles){if(Test-Path -LiteralPath (Join-Path $taskPlugin $taskFile)){throw 'Fresh-install rollback left paired files'}}

Set-Content -LiteralPath (Join-Path $taskPlugin 'KKS_FleshSqueeze.dll') -Value 'wrong platform fixture'
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot}catch{$taskRejected=$true}
if(!$taskRejected){throw 'KKS destination should be rejected'}
Remove-Item -LiteralPath (Join-Path $taskPlugin 'KKS_FleshSqueeze.dll')
$taskDuplicate=Join-Path $taskGame 'BepInEx\plugins\another'
New-Item -ItemType Directory -Path $taskDuplicate -Force | Out-Null
Set-Content -LiteralPath (Join-Path $taskDuplicate 'KK_FleshSqueeze.dll') -Value 'duplicate fixture'
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot}catch{$taskRejected=$true}
if(!$taskRejected){throw 'Duplicate KK DLL should be rejected'}
Remove-Item -LiteralPath (Join-Path $taskDuplicate 'KK_FleshSqueeze.dll')
# Mock a running KK process; the production guard must reject before writes.
$global:taskFleshSqueezeKKProcessPath=Join-Path $taskGame 'CharaStudio.exe'
function Get-CimInstance {
    [CmdletBinding()]param([string]$ClassName,[string]$Filter)
    [pscustomobject]@{Name='CharaStudio.exe';ProcessId=-1;ExecutablePath=$global:taskFleshSqueezeKKProcessPath}
}
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot}catch{$taskRejected=$_.Exception.Message -like 'Close KK*'}
if(!$taskRejected){throw 'Running-game guard was not exercised'}
$taskRejected=$false
try{& (Join-Path $PSScriptRoot 'rollback-kk.ps1') -GameRoot $taskGame -Backup $taskBackup}catch{$taskRejected=$_.Exception.Message -like 'Close KK*'}
if(!$taskRejected){throw 'Running-game rollback guard was not exercised'}
$global:taskFleshSqueezeKKProcessPath=Join-Path $taskFixture 'another-game\CharaStudio.exe'
& (Join-Path $PSScriptRoot 'install-kk.ps1') -GameRoot $taskGame -SourceRoot $taskSourceRoot
$taskBackup=(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\FleshSqueeze-backups') -Directory | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
& (Join-Path $PSScriptRoot 'rollback-kk.ps1') -GameRoot $taskGame -Backup $taskBackup
foreach($taskFile in $taskFiles){if(Test-Path -LiteralPath (Join-Path $taskPlugin $taskFile)){throw 'Other-game process test rollback left paired files'}}
foreach($taskFile in $taskUnrelated){if((Get-FileHash -LiteralPath (Join-Path $taskGame $taskFile)).Hash -ne $taskUntouched[$taskFile]){throw 'An unrelated card, scene, preset or config changed'}}
$taskMessage='PASS KK disposable install: paired replace/hashes, prior restore, injected partial-copy rollback, fresh rollback, changed-file refusal, platform/duplicate refusal, GameRoot-scoped install/rollback guards, other-game CharaStudio allowed, cards/scenes/presets/config preserved; no real game files touched.'
Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\kk-install.txt') -Value $taskMessage
Write-Output $taskMessage
Remove-Variable -Name taskFleshSqueezeKKInstallFault -Scope Global
Remove-Variable -Name taskFleshSqueezeKKProcessPath -Scope Global
