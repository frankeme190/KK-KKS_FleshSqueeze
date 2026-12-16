param([string]$EditorRoot='D:\Unity\Hub\Editor\5.6.2f1\Editor',[string]$HostRoot,[string]$GameRoot='D:\APP\Koikatus')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$HostRoot){$HostRoot=Join-Path $taskRoot 'tests\FleshSqueezeKKHost'}
$taskAssets=Join-Path $HostRoot 'Assets\FleshSqueezeChecks'
$taskOut=Join-Path $taskAssets 'Editor'
$taskFramework=Join-Path $EditorRoot 'Data\Mono\lib\mono\2.0'
$taskManaged=Join-Path $EditorRoot 'Data\Managed'
$taskGameManaged=Join-Path $GameRoot 'CharaStudio_Data\Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll','UnityEngine.dll','UnityEngine.UI.dll') | ForEach-Object {Join-Path $taskGameManaged $_}
$taskRefs+=@(Join-Path $taskFramework 'System.ServiceModel.Web.dll'; Join-Path $taskManaged 'UnityEditor.dll'; Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'; Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll')
foreach($taskRef in $taskRefs){if(!(Test-Path -LiteralPath $taskRef)){throw "Missing KK author test reference: $taskRef"}}
$taskSources=@('UnityTestCompat.cs','UnityUiTests.cs','UnityAuthorTests.cs','UnityWeightPaintTests.cs','UnityFollowTests.cs','UnityGlobalShellTests.cs','UnityFunctionalTests.cs','UnityPreviewTests.cs','UnityGroupTests.cs','UnityRebuildTests.cs','UnityLegacySignature.cs','UnityHostPerformance.cs','UnityEnginePerformance.cs','UnityAuthorPerformance.cs','UnityBrushPerformance.cs','UnityStaticPerformance.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
New-Item -ItemType Directory -Force -Path $taskOut | Out-Null
$taskCompiler='C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/define:KK','/optimize+','/deterministic+','/target:library',"/out:$(Join-Path $taskOut 'FleshSqueeze.KkAuthorChecks.dll')")
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"})
$taskArgs+=$taskSources
& $taskCompiler @taskArgs
if($LASTEXITCODE -ne 0){throw 'KK author tests precompile failed'}
Get-FileHash -LiteralPath (Join-Path $taskOut 'FleshSqueeze.KkAuthorChecks.dll')
