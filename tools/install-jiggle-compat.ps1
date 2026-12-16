param([string]$GameRoot='D:/APP/KoikatuSunshine', [string]$Report)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskGame=[IO.Path]::GetFullPath($GameRoot).TrimEnd('\','/')
$taskPrefix=$taskGame+[IO.Path]::DirectorySeparatorChar
$taskSource=Join-Path $taskRoot 'compat/KKS_JigglePhysics/bin/KKS_JigglePhysics.dll'
$taskDestination=Join-Path $taskGame 'BepInEx/plugins/KKS_JigglePhysics/KKS_JigglePhysics.dll'
$taskFlesh=Join-Path $taskGame 'BepInEx/plugins/FleshSqueeze/KKS_FleshSqueeze.dll'
$taskAssets=Join-Path $taskGame 'BepInEx/plugins/FleshSqueeze/FleshSqueeze.assets'
$taskManifest=Get-Content -LiteralPath (Join-Path $taskRoot 'compat/KKS_JigglePhysics/DELIVERY_MANIFEST.json') -Raw | ConvertFrom-Json
if(!$Report){$Report=Join-Path $taskRoot 'docs/test-results/jiggle-performance2-install.json'}
if($taskManifest.CompatibilityVersion -ne '0.11.4.4-fleshsqueeze' -or (Get-FileHash -LiteralPath $taskSource).Hash -ne $taskManifest.JiggleSHA256){throw 'Unverified Jiggle build'}
$taskBuild=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/jiggle-build.txt') -Raw
if($taskBuild -notmatch '(?m)^DLL SHA256 ([0-9A-Fa-f]{64})' -or $Matches[1] -ne $taskManifest.JiggleSHA256){throw 'Jiggle build report hash mismatch'}
if((Get-FileHash -LiteralPath $taskFlesh).Hash -ne $taskManifest.FleshSqueezeSHA256){throw 'Installed FleshSqueeze does not match the verified pair'}
$taskAssetHash=(Get-FileHash -LiteralPath $taskAssets).Hash
if($taskAssetHash -ne (Get-FileHash -LiteralPath (Join-Path $taskRoot 'dist/KKS/FleshSqueeze.assets')).Hash){throw 'Installed FleshSqueeze resources do not match the verified pair'}
function Assert-GameClosed {
    foreach($taskProcess in @(Get-CimInstance Win32_Process | Where-Object {$_.Name -in @('CharaStudio.exe','KoikatsuSunshine.exe','KoikatsuSunshine_VR.exe')})){
        if(!$taskProcess.ExecutablePath){throw 'Cannot verify the game process path; installation stopped'}
        if([IO.Path]::GetFullPath($taskProcess.ExecutablePath).StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){throw ('Save and close KKS before installing: '+$taskProcess.ExecutablePath)}
    }
}
Assert-GameClosed
$taskBefore=(Get-FileHash -LiteralPath $taskDestination).Hash
$taskPriorVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($taskDestination).ProductVersion
$taskBackup=Join-Path $taskGame ('BepInEx/FleshSqueeze-Jiggle-backups/'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
if(![IO.Path]::GetFullPath($taskBackup).StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Backup path escaped the target game'}
New-Item -ItemType Directory -Path $taskBackup | Out-Null
$taskBackupDll=Join-Path $taskBackup 'KKS_JigglePhysics.dll'
Copy-Item -LiteralPath $taskDestination -Destination $taskBackupDll
if((Get-FileHash -LiteralPath $taskBackupDll).Hash -ne $taskBefore){throw 'Backup verification failed'}
Assert-GameClosed
try{
    Copy-Item -LiteralPath $taskSource -Destination $taskDestination -Force
    if((Get-FileHash -LiteralPath $taskDestination).Hash -ne $taskManifest.JiggleSHA256){throw 'Installed DLL hash mismatch'}
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskDestination).ProductVersion -ne $taskManifest.CompatibilityVersion){throw 'Installed DLL version mismatch'}
    if((Get-FileHash -LiteralPath $taskFlesh).Hash -ne $taskManifest.FleshSqueezeSHA256 -or (Get-FileHash -LiteralPath $taskAssets).Hash -ne $taskAssetHash){throw 'FleshSqueeze pair changed during installation'}
}catch{
    Copy-Item -LiteralPath $taskBackupDll -Destination $taskDestination -Force
    if((Get-FileHash -LiteralPath $taskDestination).Hash -ne $taskBefore){throw 'Installation and rollback verification failed'}
    throw
}
@{Status='PASS';GameRoot=$taskGame;Version=$taskManifest.CompatibilityVersion;InstalledDll=$taskDestination;SHA256=$taskManifest.JiggleSHA256;
    Backup=$taskBackupDll;PriorVersion=$taskPriorVersion;PriorSHA256=$taskBefore;FleshSqueezeSHA256=$taskManifest.FleshSqueezeSHA256;AssetsSHA256=$taskAssetHash;CreatedUTC=[DateTime]::UtcNow.ToString('o')} |
    ConvertTo-Json | Set-Content -LiteralPath $Report -Encoding UTF8
Get-Content -LiteralPath $Report
