param([Parameter(Mandatory=$true)][string]$Backup,[string]$GameRoot='D:\APP\KoikatuSunshine')
$ErrorActionPreference='Stop'
$taskGame=[IO.Path]::GetFullPath($GameRoot).TrimEnd([char[]]@([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar))
if(Get-CimInstance Win32_Process -Filter "Name='CharaStudio.exe' OR Name='KoikatsuSunshine.exe'" | Where-Object { !$_.ExecutablePath -or $_.ExecutablePath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) }){throw 'Close KKS and Studio in this GameRoot before rollback.'}
$taskBackup=(Resolve-Path -LiteralPath $Backup).Path
$taskAllowed=Join-Path $taskGame 'BepInEx\FleshSqueeze-backups'
if(!$taskBackup.StartsWith($taskAllowed+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Backup must be inside this game FleshSqueeze-backups directory'}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskBackup 'install.json') -Raw | ConvertFrom-Json
if($taskManifest.GameRoot -ne $taskGame){throw 'Backup belongs to another game directory'}
$taskDestination=Join-Path $taskGame 'BepInEx\plugins\FleshSqueeze'
foreach($taskFile in $taskManifest.Files){
    if($taskFile.Name -notin @('KKS_FleshSqueeze.dll','FleshSqueeze.assets')){throw 'Unexpected backup filename'}
    $taskTarget=Join-Path $taskDestination $taskFile.Name
    if((Test-Path -LiteralPath $taskTarget) -and (Get-FileHash -LiteralPath $taskTarget).Hash -ne $taskFile.InstalledSHA256){throw "File changed since installation; preserve it before rollback: $taskTarget"}
    if($taskFile.Existed -and !(Test-Path -LiteralPath (Join-Path $taskBackup $taskFile.Name))){throw 'Backup file missing'}
}
foreach($taskFile in $taskManifest.Files){
    $taskTarget=Join-Path $taskDestination $taskFile.Name
    if($taskFile.Existed){Copy-Item -LiteralPath (Join-Path $taskBackup $taskFile.Name) -Destination $taskTarget -Force}
    elseif(Test-Path -LiteralPath $taskTarget){Remove-Item -LiteralPath $taskTarget}
}
Write-Output 'Rollback complete. Cards, scenes, presets and BepInEx config were preserved.'
