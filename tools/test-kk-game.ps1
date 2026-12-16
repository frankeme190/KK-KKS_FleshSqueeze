param([string]$GameRoot='D:\APP\Koikatus')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/kk-game-smoke.txt') -Value 'PENDING isolated actual KK Studio smoke'
$taskSandbox=Join-Path $taskRoot ('tests\bin\kk-game-smoke-'+[Guid]::NewGuid().ToString('N'))
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data\Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','UnityEngine.dll','UnityEngine.UI.dll') | ForEach-Object {'/reference:'+(Join-Path $taskManaged $_)}
foreach($taskFile in @('BepInEx\core\BepInEx.dll','BepInEx\plugins\KKAPI.dll','BepInEx\plugins\KK_BepisPlugins\ExtensibleSaveFormat.dll')){$taskRefs+='/reference:'+(Join-Path $GameRoot $taskFile)}
$taskRefs+='/reference:'+(Join-Path $taskRoot 'dist\KK\KK_FleshSqueeze.dll')
New-Item -ItemType Directory -Path $taskSandbox,(Join-Path $taskSandbox 'BepInEx'),(Join-Path $taskSandbox 'UserData') -Force | Out-Null
foreach($taskDirectory in @('core','patchers','plugins')){Copy-Item -LiteralPath (Join-Path $GameRoot "BepInEx\$taskDirectory") -Destination (Join-Path $taskSandbox 'BepInEx') -Recurse}
foreach($taskFile in @('CharaStudio.exe','winhttp.dll','doorstop_config.ini')){Copy-Item -LiteralPath (Join-Path $GameRoot $taskFile) -Destination $taskSandbox}
foreach($taskDirectory in @('CharaStudio_Data','abdata','mods')){New-Item -ItemType Junction -Path (Join-Path $taskSandbox $taskDirectory) -Target (Join-Path $GameRoot $taskDirectory) | Out-Null}
New-Item -ItemType Directory -Path (Join-Path $taskSandbox 'UserData\chara\female') -Force | Out-Null
$taskCard=Get-ChildItem -LiteralPath (Join-Path $GameRoot 'UserData\chara\female') -File -Filter '*.png' | Sort-Object Length | Where-Object {[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains('KoiKatuChara')} | Select-Object -First 1
if(!$taskCard){throw 'No readable local KK character fixture available'}
Copy-Item -LiteralPath $taskCard.FullName -Destination (Join-Path $taskSandbox 'UserData\chara\female\fixture.png')
Copy-Item -LiteralPath (Join-Path $taskRoot 'docs\test-results\cross-host\kks\canonical-basis.fsq') -Destination (Join-Path $taskSandbox 'complex.fsq')
$taskPlugin=Join-Path $taskSandbox 'BepInEx\plugins\FleshSqueeze'
New-Item -ItemType Directory -Path $taskPlugin -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $taskRoot 'dist\KK') -File | Where-Object {$_.Extension -eq '.dll' -or $_.Name -eq 'FleshSqueeze.assets'} | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $taskPlugin -Force}
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' /nologo /noconfig /nostdlib+ /target:library "/out:$(Join-Path $taskSandbox 'BepInEx\plugins\KkGameSmoke.dll')" @taskRefs (Join-Path $taskRoot 'tests\mono\KkGameSmoke.cs')
if($LASTEXITCODE -ne 0){throw 'Actual KK smoke plugin compilation failed'}
Write-Output "Isolated KK game runtime: $taskSandbox"
$taskProcess=Start-Process -FilePath (Join-Path $taskSandbox 'CharaStudio.exe') -WorkingDirectory $taskSandbox -WindowStyle Hidden -PassThru -ArgumentList @('-screen-fullscreen','0','-screen-width','960','-screen-height','540','-logFile',('"'+(Join-Path $taskSandbox 'player.log')+'"'))
$taskResult=Join-Path $taskSandbox 'smoke-result.txt'
$taskWait=[Diagnostics.Stopwatch]::StartNew()
while(!$taskProcess.HasExited -and !(Test-Path -LiteralPath $taskResult) -and $taskWait.Elapsed.TotalSeconds -lt 360){Start-Sleep -Milliseconds 1000;$taskProcess.Refresh()}
if(!$taskProcess.HasExited -and !$taskProcess.WaitForExit(10000)){
    $taskRunning=Get-CimInstance Win32_Process -Filter "ProcessId=$($taskProcess.Id)"
    if($taskRunning.ExecutablePath -ne (Join-Path $taskSandbox 'CharaStudio.exe')){throw 'Refusing to stop a process outside the isolated test'}
    Stop-Process -Id $taskProcess.Id
}
if(!(Test-Path -LiteralPath $taskResult)){Get-Content -LiteralPath (Join-Path $taskSandbox 'BepInEx\LogOutput.log') -Tail 25;throw "KK smoke exited without result: $taskSandbox"}
$taskText=Get-Content -LiteralPath $taskResult -Raw
$taskText | Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\kk-game-smoke.txt') -Encoding UTF8
Write-Output $taskText
if($taskText -cnotmatch '^PASS\b'){throw "Actual KK game smoke failed: $taskSandbox"}
