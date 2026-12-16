param([string]$GameRoot='D:/APP/Koikatus',[Parameter(Mandatory)][string]$PackageRoot)
$ErrorActionPreference='Stop'
$taskGame=(Resolve-Path -LiteralPath $GameRoot).Path.TrimEnd('\','/')
$taskPackage=(Resolve-Path -LiteralPath $PackageRoot).Path.TrimEnd('\','/')
$taskRelative='BepInEx/plugins/KK_JigglePhysics/KK_JigglePhysics.dll'
$taskSource=Join-Path $taskPackage $taskRelative
$taskDestination=[IO.Path]::GetFullPath((Join-Path $taskGame $taskRelative))
$taskManifest=Get-Content -LiteralPath (Join-Path $taskPackage 'DELIVERY_MANIFEST.json') -Raw | ConvertFrom-Json
if($taskManifest.Version -ne '0.11.4.5-kk-preview.1' -or (Get-FileHash -LiteralPath $taskSource).Hash -ne $taskManifest.DllSHA256){throw 'Package DLL version/hash does not match delivery manifest'}
if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskSource).ProductVersion -ne $taskManifest.Version){throw 'Package product version mismatch'}
foreach($taskRequired in @('CharaStudio.exe','BepInEx/core/BepInEx.dll','BepInEx/plugins/KKAPI.dll','BepInEx/plugins/KK_BepisPlugins/ExtensibleSaveFormat.dll')){
    if(!(Test-Path -LiteralPath (Join-Path $taskGame $taskRequired))){throw ('Missing KK prerequisite: '+$taskRequired)}
}
if(Get-CimInstance Win32_Process | Where-Object {$_.ExecutablePath -and $_.ExecutablePath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -and $_.Name -in @('CharaStudio.exe','Koikatu.exe','Koikatsu Party.exe')}){throw 'Save and exit the KK game/Studio before installing'}
$taskDuplicates=@(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx/plugins') -Recurse -File -Filter 'KK_JigglePhysics.dll' | Where-Object {$_.FullName -ne $taskDestination})
if($taskDuplicates.Count){throw ('Existing KK Jiggle DLL in another folder; keep one installation: '+($taskDuplicates.FullName -join ', '))}
$taskBackup=Join-Path $taskGame ('BepInEx/JigglePhysics-backups/'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $taskBackup,(Split-Path $taskDestination -Parent) -Force | Out-Null
$taskBefore=$null
if(Test-Path -LiteralPath $taskDestination){
    $taskBefore=(Get-FileHash -LiteralPath $taskDestination).Hash
    Copy-Item -LiteralPath $taskDestination -Destination (Join-Path $taskBackup 'KK_JigglePhysics.dll')
    if((Get-FileHash -LiteralPath (Join-Path $taskBackup 'KK_JigglePhysics.dll')).Hash -ne $taskBefore){throw 'Backup verification failed; destination untouched'}
}
try{
    Copy-Item -LiteralPath $taskSource -Destination $taskDestination -Force
    if((Get-FileHash -LiteralPath $taskDestination).Hash -ne $taskManifest.DllSHA256){throw 'Installed hash mismatch'}
}catch{
    if($taskBefore){Copy-Item -LiteralPath (Join-Path $taskBackup 'KK_JigglePhysics.dll') -Destination $taskDestination -Force}
    elseif(Test-Path -LiteralPath $taskDestination){Remove-Item -LiteralPath $taskDestination}
    throw
}
$taskReceipt=[ordered]@{Status='PASS';Version=$taskManifest.Version;GameRoot=$taskGame;InstalledDll=$taskDestination;SHA256=$taskManifest.DllSHA256;PreviousSHA256=$taskBefore;Backup=$taskBackup;InstalledAt=[DateTime]::UtcNow.ToString('o')}
$taskReceipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskBackup 'install.json') -Encoding UTF8
$taskReceipt | ConvertTo-Json
