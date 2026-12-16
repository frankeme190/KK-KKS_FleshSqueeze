param([string]$GameRoot='D:/APP/Koikatus')
$ErrorActionPreference='Stop'
$taskRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$taskReport=Join-Path $taskRoot 'docs/test-results/jiggle-kk'
$taskSandbox=Join-Path $PSScriptRoot ('bin/game-smoke-'+[Guid]::NewGuid().ToString('N'))
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data/Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','UnityEngine.dll','UnityEngine.UI.dll') | ForEach-Object {'/reference:'+(Join-Path $taskManaged $_)}
$taskRefs+='/reference:'+(Join-Path $GameRoot 'BepInEx/core/BepInEx.dll')
$taskRefs+='/reference:'+(Join-Path $PSScriptRoot 'bin/KK_JigglePhysics.dll')
New-Item -ItemType Directory -Path $taskSandbox,(Join-Path $taskSandbox 'BepInEx/plugins/KK_JigglePhysics'),(Join-Path $taskSandbox 'UserData/chara/female') -Force | Out-Null
foreach($taskDirectory in @('core','patchers')){Copy-Item -LiteralPath (Join-Path $GameRoot "BepInEx/$taskDirectory") -Destination (Join-Path $taskSandbox 'BepInEx') -Recurse}
Copy-Item -LiteralPath (Join-Path $GameRoot 'BepInEx/plugins/KKAPI.dll') -Destination (Join-Path $taskSandbox 'BepInEx/plugins')
New-Item -ItemType Directory -Path (Join-Path $taskSandbox 'BepInEx/plugins/KK_BepisPlugins') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $GameRoot 'BepInEx/plugins/KK_BepisPlugins/ExtensibleSaveFormat.dll') -Destination (Join-Path $taskSandbox 'BepInEx/plugins/KK_BepisPlugins')
foreach($taskFile in @('CharaStudio.exe','winhttp.dll','doorstop_config.ini')){Copy-Item -LiteralPath (Join-Path $GameRoot $taskFile) -Destination $taskSandbox}
foreach($taskDirectory in @('CharaStudio_Data','abdata','mods')){New-Item -ItemType Junction -Path (Join-Path $taskSandbox $taskDirectory) -Target (Join-Path $GameRoot $taskDirectory) | Out-Null}
$taskCard=Get-ChildItem -LiteralPath (Join-Path $GameRoot 'UserData/chara/female') -File -Filter '*.png' | Sort-Object Length | Where-Object {[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains('KoiKatuChara')} | Select-Object -First 1
if(!$taskCard){throw 'No readable local KK character fixture'}
Copy-Item -LiteralPath $taskCard.FullName -Destination (Join-Path $taskSandbox 'UserData/chara/female/fixture.png')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'bin/KK_JigglePhysics.dll') -Destination (Join-Path $taskSandbox 'BepInEx/plugins/KK_JigglePhysics')
& 'C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe' /nologo /noconfig /nostdlib+ /langversion:7.3 /target:library "/out:$(Join-Path $taskSandbox 'BepInEx/plugins/Jiggle.KkSmoke.dll')" @taskRefs (Join-Path $PSScriptRoot 'tests/JiggleKkGameSmoke.cs')
if($LASTEXITCODE -ne 0){throw 'KK actual game smoke plugin compile failed'}
Set-Content -LiteralPath (Join-Path $taskReport 'game.txt') -Value 'PENDING isolated actual KK Studio smoke'
Set-Content -LiteralPath (Join-Path $taskReport 'game-reference.txt') -Value $taskSandbox
Write-Output "Isolated actual Studio test: $taskSandbox"
$taskProcess=Start-Process -FilePath (Join-Path $taskSandbox 'CharaStudio.exe') -WorkingDirectory $taskSandbox -WindowStyle Hidden -PassThru -ArgumentList @('-screen-fullscreen','0','-screen-width','960','-screen-height','540','-logFile',('"'+(Join-Path $taskSandbox 'player.log')+'"'))
$taskResult=Join-Path $taskSandbox 'smoke-result.txt'
$taskWatch=[Diagnostics.Stopwatch]::StartNew()
while(!$taskProcess.HasExited -and !(Test-Path -LiteralPath $taskResult) -and $taskWatch.Elapsed.TotalSeconds -lt 300){
    Start-Sleep -Milliseconds 500;$taskProcess.Refresh()
    $taskPlayerLog=Join-Path $taskSandbox 'player.log'
    if((Test-Path -LiteralPath $taskPlayerLog) -and (Get-Content -LiteralPath $taskPlayerLog -Raw) -match '(?m)^Crash!!!|\*\*\*\* Crash!'){
        Set-Content -LiteralPath $taskResult -Value 'FAIL actual KK native player crash; inspect player.log'
        break
    }
}
if(!$taskProcess.HasExited -and !$taskProcess.WaitForExit(10000)){
    $taskRunning=Get-CimInstance Win32_Process -Filter "ProcessId=$($taskProcess.Id)"
    if($taskRunning.ExecutablePath -ne (Join-Path $taskSandbox 'CharaStudio.exe')){throw 'Refusing to stop a process outside the isolated test'}
    Stop-Process -Id $taskProcess.Id
}
if(!(Test-Path -LiteralPath $taskResult)){
    Set-Content -LiteralPath (Join-Path $taskReport 'game.txt') -Value ('FAIL actual Studio exited or timed out without a result: '+$taskSandbox)
    throw "KK actual smoke has no result: $taskSandbox"
}
$taskText=Get-Content -LiteralPath $taskResult -Raw
$taskText | Set-Content -LiteralPath (Join-Path $taskReport 'game.txt') -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $taskSandbox 'BepInEx/LogOutput.log') -Destination (Join-Path $taskReport 'game-bepinex.log')
Copy-Item -LiteralPath (Join-Path $taskSandbox 'player.log') -Destination (Join-Path $taskReport 'game-player.log')
$taskText
if($taskText -cnotmatch '^PASS\b'){throw 'Actual KK game smoke failed'}
