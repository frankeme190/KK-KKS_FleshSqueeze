param([string]$GameRoot='D:\APP\Koikatus',[string]$SourceRoot=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$taskGame=[IO.Path]::GetFullPath($GameRoot).TrimEnd('\','/')
if(Get-CimInstance Win32_Process -Filter "Name='CharaStudio.exe' OR Name='Koikatu.exe'" | Where-Object { !$_.ExecutablePath -or $_.ExecutablePath.StartsWith($taskGame+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) }){throw 'Close KK and Studio in this GameRoot before installing.'}
if(!(Test-Path -LiteralPath (Join-Path $taskGame 'Koikatu.exe')) -or !(Test-Path -LiteralPath (Join-Path $taskGame 'BepInEx\core\BepInEx.dll'))){throw 'GameRoot must contain Koikatu.exe and BepInEx/core/BepInEx.dll'}
$taskSource=Join-Path $SourceRoot 'BepInEx\plugins\FleshSqueeze'
if(!(Test-Path -LiteralPath $taskSource)){$taskSource=Join-Path $SourceRoot 'dist\KK'}
$taskDestination=Join-Path $taskGame 'BepInEx\plugins\FleshSqueeze'
$taskFiles=@('KK_FleshSqueeze.dll','FleshSqueeze.assets','System.ServiceModel.Web.dll')
if(Test-Path -LiteralPath (Join-Path $taskDestination 'KKS_FleshSqueeze.dll')){throw 'KKS files exist in this destination; use separate game directories and platform packages.'}
foreach($taskFile in $taskFiles){if(!(Test-Path -LiteralPath (Join-Path $taskSource $taskFile) -PathType Leaf)){throw "Missing package file: $taskFile"}}
$taskDuplicates=@(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx\plugins') -Recurse -Filter 'KK_FleshSqueeze.dll' -ErrorAction SilentlyContinue | Where-Object {$_.DirectoryName -ne $taskDestination})
if($taskDuplicates.Count){throw ('Another FleshSqueeze DLL exists; resolve the duplicate first: '+($taskDuplicates.FullName -join ', '))}
$taskBackup=Join-Path $taskGame ('BepInEx\FleshSqueeze-backups\'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $taskBackup -Force | Out-Null
New-Item -ItemType Directory -Path $taskDestination -Force | Out-Null
$taskRows=foreach($taskFile in $taskFiles){
    $taskTarget=Join-Path $taskDestination $taskFile
    $taskPresent=Test-Path -LiteralPath $taskTarget -PathType Leaf
    if((Test-Path -LiteralPath $taskTarget) -and !$taskPresent){throw "Destination is not a file: $taskTarget"}
    $taskPriorHash=$null
    if($taskPresent){
        Copy-Item -LiteralPath $taskTarget -Destination (Join-Path $taskBackup $taskFile)
        $taskPriorHash=(Get-FileHash -LiteralPath $taskTarget -Algorithm SHA256).Hash
        if((Get-FileHash -LiteralPath (Join-Path $taskBackup $taskFile) -Algorithm SHA256).Hash -ne $taskPriorHash){throw 'Backup hash mismatch'}
    }
    [pscustomobject]@{Name=$taskFile;Existed=$taskPresent;PriorSHA256=$taskPriorHash;InstalledSHA256=(Get-FileHash -LiteralPath (Join-Path $taskSource $taskFile) -Algorithm SHA256).Hash}
}
@{Platform='KK';GameRoot=$taskGame;Files=@($taskRows)} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskBackup 'install.json') -Encoding UTF8
try{
    foreach($taskFile in $taskFiles){Copy-Item -LiteralPath (Join-Path $taskSource $taskFile) -Destination (Join-Path $taskDestination $taskFile) -Force}
    foreach($taskRow in $taskRows){if((Get-FileHash -LiteralPath (Join-Path $taskDestination $taskRow.Name) -Algorithm SHA256).Hash -ne $taskRow.InstalledSHA256){throw 'Installed hash mismatch'}}
}catch{
    $taskInstallError=$_
    foreach($taskRow in $taskRows){
        $taskTarget=Join-Path $taskDestination $taskRow.Name
        if($taskRow.Existed){
            Copy-Item -LiteralPath (Join-Path $taskBackup $taskRow.Name) -Destination $taskTarget -Force
            if((Get-FileHash -LiteralPath $taskTarget -Algorithm SHA256).Hash -ne $taskRow.PriorSHA256){throw "Install failed and rollback verification failed; preserve backup: $taskBackup"}
        }elseif(Test-Path -LiteralPath $taskTarget -PathType Leaf){Remove-Item -LiteralPath $taskTarget}
    }
    throw $taskInstallError
}
Write-Output "Installed KK preview into $taskDestination"
Write-Output "Rollback backup: $taskBackup"
