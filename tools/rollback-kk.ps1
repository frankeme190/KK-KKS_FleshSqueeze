param([Parameter(Mandatory=$true)][string]$Backup,[string]$GameRoot='D:\APP\Koikatus')
$ErrorActionPreference='Stop'
$taskGame=[IO.Path]::GetFullPath($GameRoot).TrimEnd('\','/')
if(Get-CimInstance Win32_Process -Filter "Name='CharaStudio.exe' OR Name='Koikatu.exe'" | Where-Object { !$_.ExecutablePath -or $_.ExecutablePath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) }){throw 'Close KK and Studio in this GameRoot before rollback.'}
$taskBackup=(Resolve-Path -LiteralPath $Backup).Path
$taskAllowed=Join-Path $taskGame 'BepInEx\FleshSqueeze-backups'
if(!$taskBackup.StartsWith($taskAllowed+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Backup must be inside this game FleshSqueeze-backups directory'}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskBackup 'install.json') -Raw | ConvertFrom-Json
if($taskManifest.Platform -ne 'KK' -or $taskManifest.GameRoot -ne $taskGame){throw 'Backup belongs to another game or platform'}
$taskFiles=@('KK_FleshSqueeze.dll','FleshSqueeze.assets','System.ServiceModel.Web.dll')
$taskRows=@($taskManifest.Files)
if($taskRows.Count -ne $taskFiles.Count -or @($taskRows.Name | Select-Object -Unique).Count -ne $taskFiles.Count){throw 'Backup must describe exactly the KK file set'}
$taskDestination=Join-Path $taskGame 'BepInEx\plugins\FleshSqueeze'
foreach($taskFile in $taskRows){
    if($taskFile.Name -notin $taskFiles){throw 'Unexpected backup filename'}
    $taskTarget=Join-Path $taskDestination $taskFile.Name
    if((Test-Path -LiteralPath $taskTarget) -and !(Test-Path -LiteralPath $taskTarget -PathType Leaf)){throw 'Destination is not a file'}
    if((Test-Path -LiteralPath $taskTarget -PathType Leaf) -and (Get-FileHash -LiteralPath $taskTarget -Algorithm SHA256).Hash -ne $taskFile.InstalledSHA256){throw "File changed since installation; preserve it before rollback: $taskTarget"}
    if($taskFile.Existed){
        $taskPrior=Join-Path $taskBackup $taskFile.Name
        if(!(Test-Path -LiteralPath $taskPrior -PathType Leaf) -or (Get-FileHash -LiteralPath $taskPrior -Algorithm SHA256).Hash -ne $taskFile.PriorSHA256){throw 'Backup file missing or corrupt'}
    }
}
foreach($taskFile in $taskRows){
    $taskTarget=Join-Path $taskDestination $taskFile.Name
    if($taskFile.Existed){
        Copy-Item -LiteralPath (Join-Path $taskBackup $taskFile.Name) -Destination $taskTarget -Force
        if((Get-FileHash -LiteralPath $taskTarget -Algorithm SHA256).Hash -ne $taskFile.PriorSHA256){throw 'Rollback hash mismatch'}
    }elseif(Test-Path -LiteralPath $taskTarget -PathType Leaf){Remove-Item -LiteralPath $taskTarget}
}
Write-Output 'KK rollback complete. Cards, scenes, presets and BepInEx config were preserved.'
