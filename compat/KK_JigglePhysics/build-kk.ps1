param([string]$GameRoot='D:/APP/Koikatus')
$ErrorActionPreference='Stop'
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data/Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskRefs+=@(Join-Path $GameRoot 'BepInEx/core/BepInEx.dll'; Join-Path $GameRoot 'BepInEx/core/0Harmony.dll'; Join-Path $GameRoot 'BepInEx/plugins/KKAPI.dll'; Join-Path $GameRoot 'BepInEx/plugins/KK_BepisPlugins/ExtensibleSaveFormat.dll')
foreach($taskRef in $taskRefs){if(!(Test-Path -LiteralPath $taskRef)){throw "Missing KK reference: $taskRef"}}
$taskOut=Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $taskOut -Force | Out-Null
$taskSources=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Sort-Object FullName | ForEach-Object FullName)
& 'C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe' /nologo /noconfig /nostdlib+ /langversion:7.3 /define:KK /optimize+ /deterministic+ /target:library "/out:$(Join-Path $taskOut 'KK_JigglePhysics.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskSources
if($LASTEXITCODE -ne 0){throw 'KK Jiggle compile failed'}
Get-FileHash -LiteralPath (Join-Path $taskOut 'KK_JigglePhysics.dll')
