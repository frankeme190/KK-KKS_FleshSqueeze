param([Parameter(Mandatory=$true)][string]$PackageRoot,[string]$ReportPath)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskPackage=(Resolve-Path -LiteralPath $PackageRoot).Path
$taskFixture=Join-Path $taskRoot ('tests/bin/global-shell-package-fixture-'+[Guid]::NewGuid().ToString('N'))
foreach($taskPlatform in @('KKS','KK')){
    $taskGame=Join-Path $taskFixture $taskPlatform
    $taskPlugin=Join-Path $taskGame 'BepInEx/plugins/FleshSqueeze'
    New-Item -ItemType Directory -Path $taskPlugin,(Join-Path $taskGame 'BepInEx/core'),(Join-Path $taskGame 'UserData') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $taskGame 'BepInEx/core/BepInEx.dll') -Value 'isolated test marker'
    if($taskPlatform -eq 'KK'){Set-Content -LiteralPath (Join-Path $taskGame 'Koikatu.exe') -Value 'not executable; test marker'}
    $taskOldDll=Join-Path $taskPlugin ($taskPlatform+'_FleshSqueeze.dll')
    Set-Content -LiteralPath $taskOldDll -Value ('old-'+$taskPlatform)
    $taskOldHash=(Get-FileHash -LiteralPath $taskOldDll -Algorithm SHA256).Hash
    $taskSentinel=Join-Path $taskGame 'UserData/card-sentinel.txt'
    Set-Content -LiteralPath $taskSentinel -Value 'preserve saved user data'
    $taskSentinelHash=(Get-FileHash -LiteralPath $taskSentinel -Algorithm SHA256).Hash
    $taskPlatformRoot=Join-Path $taskPackage $taskPlatform
    $taskInstall=if($taskPlatform -eq 'KK'){'install-kk.ps1'}else{'install.ps1'}
    $taskRollback=if($taskPlatform -eq 'KK'){'rollback-kk.ps1'}else{'rollback.ps1'}
    & (Join-Path $taskPlatformRoot "tools/$taskInstall") -GameRoot $taskGame | Out-Null
    $taskFiles=@(($taskPlatform+'_FleshSqueeze.dll'),'FleshSqueeze.assets')
    if($taskPlatform -eq 'KK'){$taskFiles+='System.ServiceModel.Web.dll'}
    foreach($taskFile in $taskFiles){
        $taskExpected=(Get-FileHash -LiteralPath (Join-Path $taskPlatformRoot "BepInEx/plugins/FleshSqueeze/$taskFile") -Algorithm SHA256).Hash
        if((Get-FileHash -LiteralPath (Join-Path $taskPlugin $taskFile) -Algorithm SHA256).Hash -ne $taskExpected){throw "Installed fixture hash differs: $taskPlatform/$taskFile"}
    }
    $taskBackup=(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx/FleshSqueeze-backups') -Directory | Select-Object -First 1).FullName
    & (Join-Path $taskPlatformRoot "tools/$taskRollback") -Backup $taskBackup -GameRoot $taskGame | Out-Null
    if((Get-FileHash -LiteralPath $taskOldDll -Algorithm SHA256).Hash -ne $taskOldHash){throw 'Rollback fixture differs'}
    foreach($taskFile in $taskFiles | Where-Object {$_ -ne ($taskPlatform+'_FleshSqueeze.dll')}){
        if(Test-Path -LiteralPath (Join-Path $taskPlugin $taskFile)){throw "Previously missing file was not removed: $taskFile"}
    }
    if((Get-FileHash -LiteralPath $taskSentinel -Algorithm SHA256).Hash -ne $taskSentinelHash){throw 'User data changed'}
}
$taskReport='PASS actual packaged standalone KK/KKS install and rollback in isolated marker directories; exact DLL/assets/dependency hashes, old file restore, removal of newly added files and user data preservation. No real game directory changed.'
if(!$ReportPath){$ReportPath=Join-Path $taskRoot 'docs/test-results/global-shell/package-install-fixture.txt'}
$taskReport | Set-Content -LiteralPath $ReportPath -Encoding UTF8
Write-Output $taskReport
