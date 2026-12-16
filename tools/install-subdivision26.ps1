param([Parameter(Mandatory=$true)][string]$PackageRoot,[string]$KksGameRoot='D:/APP/KoikatuSunshine',[string]$KkGameRoot='D:/APP/Koikatus',[string]$Report)
$ErrorActionPreference='Stop'
$taskProject=Split-Path -Parent $PSScriptRoot
$taskPackage=(Resolve-Path -LiteralPath $PackageRoot).Path
$taskManifest=Get-Content -LiteralPath (Join-Path $taskPackage 'manifest.json') -Raw | ConvertFrom-Json
if($taskManifest.Version -ne '0.1.0-preview.26' -or $taskManifest.JiggleVersion -ne '0.11.4.5-fleshsqueeze'){throw 'Expected verified preview.26 / Jiggle 0.11.4.5 package'}
$taskGames=@{KKS=[IO.Path]::GetFullPath($KksGameRoot).TrimEnd('\','/');KK=[IO.Path]::GetFullPath($KkGameRoot).TrimEnd('\','/')}
function Assert-GamesClosed {
    foreach($taskProcess in @(Get-CimInstance Win32_Process -Filter "Name='CharaStudio.exe' OR Name='KoikatsuSunshine.exe' OR Name='KoikatsuSunshine_VR.exe' OR Name='Koikatu.exe' OR Name='KoikatuVR.exe'")){
        if(!$taskProcess.ExecutablePath){throw 'Cannot verify game process path; save and close games before installing'}
        foreach($taskGame in $taskGames.Values){if([IO.Path]::GetFullPath($taskProcess.ExecutablePath).StartsWith($taskGame+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('Save and close game before installing: '+$taskProcess.ExecutablePath)}}
    }
}
Assert-GamesClosed
$taskStamp=[DateTime]::Now.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
$taskRows=@()
foreach($taskPlatform in @('KK','KKS')){
    $taskGame=$taskGames[$taskPlatform]
    $taskExe=if($taskPlatform -eq 'KK'){'Koikatu.exe'}else{'KoikatsuSunshine.exe'}
    if(!(Test-Path -LiteralPath (Join-Path $taskGame $taskExe)) -or !(Test-Path -LiteralPath (Join-Path $taskGame 'BepInEx/core/BepInEx.dll'))){throw "Missing game/BepInEx: $taskGame"}
    $taskRelative=@("BepInEx/plugins/FleshSqueeze/${taskPlatform}_FleshSqueeze.dll",'BepInEx/plugins/FleshSqueeze/FleshSqueeze.assets')
    if($taskPlatform -eq 'KK'){$taskRelative+='BepInEx/plugins/FleshSqueeze/System.ServiceModel.Web.dll'}else{$taskRelative+='BepInEx/plugins/KKS_JigglePhysics/KKS_JigglePhysics.dll'}
    foreach($taskName in $taskRelative){
        $taskPackageName="$taskPlatform/$taskName"
        $taskExpected=@($taskManifest.Files | Where-Object Path -ceq $taskPackageName)
        if($taskExpected.Count -ne 1){throw "Runtime entry missing from verified package manifest: $taskPackageName"}
        $taskSource=Join-Path $taskPackage $taskPackageName
        if((Get-FileHash -LiteralPath $taskSource).Hash -ne $taskExpected[0].SHA256){throw "Package file changed: $taskPackageName"}
        $taskDestination=[IO.Path]::GetFullPath((Join-Path $taskGame $taskName))
        if(!$taskDestination.StartsWith($taskGame+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Destination escaped intended game'}
        if($taskName.EndsWith('.dll') -and !$taskName.EndsWith('System.ServiceModel.Web.dll')){
            $taskVersion=if($taskName.Contains('JigglePhysics')){$taskManifest.JiggleVersion}else{$taskManifest.Version}
            if([Diagnostics.FileVersionInfo]::GetVersionInfo($taskSource).ProductVersion -ne $taskVersion){throw 'Package DLL version mismatch'}
            $taskDuplicates=@(Get-ChildItem -LiteralPath (Join-Path $taskGame 'BepInEx/plugins') -Recurse -File -Filter ([IO.Path]::GetFileName($taskDestination)) | Where-Object {$_.FullName -ne $taskDestination})
            if($taskDuplicates.Count){throw ('Resolve duplicate plugin DLL before installation: '+($taskDuplicates.FullName -join ', '))}
        }
        $taskExisted=Test-Path -LiteralPath $taskDestination -PathType Leaf
        if((Test-Path -LiteralPath $taskDestination) -and !$taskExisted){throw 'Destination is not a file'}
        $taskBackup=[IO.Path]::GetFullPath((Join-Path $taskGame "BepInEx/FleshSqueeze-Jiggle-backups/$taskStamp/$taskName"))
        if(!$taskBackup.StartsWith($taskGame+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Backup escaped intended game'}
        $taskRows+=[pscustomobject]@{Platform=$taskPlatform;GameRoot=$taskGame;Source=$taskSource;File=$taskDestination;Backup=$taskBackup;Existed=$taskExisted;PriorSHA256=if($taskExisted){(Get-FileHash -LiteralPath $taskDestination).Hash}else{$null};InstalledSHA256=$taskExpected[0].SHA256}
    }
}
foreach($taskRow in $taskRows){
    if($taskRow.Existed){
        New-Item -ItemType Directory -Path (Split-Path -Parent $taskRow.Backup) -Force | Out-Null
        Copy-Item -LiteralPath $taskRow.File -Destination $taskRow.Backup
        if((Get-FileHash -LiteralPath $taskRow.Backup).Hash -ne $taskRow.PriorSHA256){throw 'Backup verification failed; no game files replaced'}
    }
}
if(!$Report){$Report=Join-Path $taskProject "docs/test-results/subdivision26/install-$taskStamp.json"}
$taskRecord=@{Status='BACKED_UP';CreatedUTC=[DateTime]::UtcNow.ToString('o');Version=$taskManifest.Version;JiggleVersion=$taskManifest.JiggleVersion;PackageRoot=$taskPackage;Files=$taskRows}
$taskRecord | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Report -Encoding utf8
try{
    foreach($taskRow in $taskRows){
        Assert-GamesClosed
        New-Item -ItemType Directory -Path (Split-Path -Parent $taskRow.File) -Force | Out-Null
        Copy-Item -LiteralPath $taskRow.Source -Destination $taskRow.File -Force
    }
    foreach($taskRow in $taskRows){if((Get-FileHash -LiteralPath $taskRow.File).Hash -ne $taskRow.InstalledSHA256){throw 'Installed file hash mismatch'}}
    $taskRecord.Status='PASS'
}catch{
    $taskFailure=$_
    foreach($taskRow in $taskRows){
        if($taskRow.Existed){Copy-Item -LiteralPath $taskRow.Backup -Destination $taskRow.File -Force; if((Get-FileHash -LiteralPath $taskRow.File).Hash -ne $taskRow.PriorSHA256){throw "Install failed and rollback verification failed; preserve backup $($taskRow.Backup)"}}
        elseif(Test-Path -LiteralPath $taskRow.File -PathType Leaf){Remove-Item -LiteralPath $taskRow.File}
    }
    $taskRecord.Status='ROLLED_BACK';$taskRecord.Error=$taskFailure.Exception.Message
    $taskRecord | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Report -Encoding utf8
    throw $taskFailure
}
$taskRecord | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Report -Encoding utf8
Write-Output ('PASS installed KK/KKS FleshSqueeze '+$taskManifest.Version+' and KKS Jiggle '+$taskManifest.JiggleVersion+'; '+$taskRows.Count+' exact file hashes and backups verified.')
Write-Output ('Install record: '+$Report)
