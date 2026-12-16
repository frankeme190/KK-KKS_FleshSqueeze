param([string]$GameRoot='D:\APP\KoikatuSunshine',[string]$SourceRoot=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$taskGame=[IO.Path]::GetFullPath($GameRoot).TrimEnd([char[]]@([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar))
if(Get-CimInstance Win32_Process -Filter "Name='CharaStudio.exe' OR Name='KoikatsuSunshine.exe'" | Where-Object { !$_.ExecutablePath -or $_.ExecutablePath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) }){throw 'Close KKS and Studio in this GameRoot before installing.'}
if(!(Test-Path -LiteralPath (Join-Path $taskGame 'BepInEx\core\BepInEx.dll'))){throw 'GameRoot must contain BepInEx/core/BepInEx.dll'}
$taskSource=Join-Path $SourceRoot 'BepInEx\plugins\FleshSqueeze'
if(!(Test-Path -LiteralPath $taskSource)){$taskSource=Join-Path $SourceRoot 'dist\KKS'}
$taskDestination=Join-Path $taskGame 'BepInEx\plugins\FleshSqueeze'
$taskFiles=@('KKS_FleshSqueeze.dll','FleshSqueeze.assets')
foreach($taskFile in $taskFiles){if(!(Test-Path -LiteralPath (Join-Path $taskSource $taskFile))){throw "Missing package file: $taskFile"}}
$taskDuplicates=@(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\plugins') -Recurse -Filter 'KKS_FleshSqueeze.dll' -ErrorAction SilentlyContinue | Where-Object {$_.DirectoryName -ne $taskDestination})
if($taskDuplicates.Count){throw ('Another FleshSqueeze DLL exists; resolve the duplicate first: '+($taskDuplicates.FullName -join ', '))}
$taskBackup=Join-Path $taskGame ('BepInEx\FleshSqueeze-backups\'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $taskBackup -Force | Out-Null
New-Item -ItemType Directory -Path $taskDestination -Force | Out-Null
$taskRows=foreach($taskFile in $taskFiles){
    $taskTarget=Join-Path $taskDestination $taskFile
    $taskPresent=Test-Path -LiteralPath $taskTarget
    if($taskPresent){Copy-Item -LiteralPath $taskTarget -Destination (Join-Path $taskBackup $taskFile)}
    [pscustomobject]@{Name=$taskFile;Existed=$taskPresent;InstalledSHA256=(Get-FileHash -LiteralPath (Join-Path $taskSource $taskFile) -Algorithm SHA256).Hash}
}
@{GameRoot=$taskGame;Files=@($taskRows)} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskBackup 'install.json') -Encoding UTF8
try{
    foreach($taskFile in $taskFiles){Copy-Item -LiteralPath (Join-Path $taskSource $taskFile) -Destination (Join-Path $taskDestination $taskFile) -Force}
    foreach($taskRow in $taskRows){if((Get-FileHash -LiteralPath (Join-Path $taskDestination $taskRow.Name)).Hash -ne $taskRow.InstalledSHA256){throw 'Installed hash mismatch'}}
}catch{
    foreach($taskRow in $taskRows){$taskTarget=Join-Path $taskDestination $taskRow.Name;if($taskRow.Existed){Copy-Item -LiteralPath (Join-Path $taskBackup $taskRow.Name) -Destination $taskTarget -Force}else{if(Test-Path -LiteralPath $taskTarget){Remove-Item -LiteralPath $taskTarget}}}
    throw
}
Write-Output "Installed preview into $taskDestination"
Write-Output "Rollback backup: $taskBackup"
