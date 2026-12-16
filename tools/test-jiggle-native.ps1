param([string]$Editor='D:\Unity\Hub\Editor\2019.4.9f1\Editor\Unity.exe')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHost=Join-Path $taskRoot 'tests/FleshSqueezeNativeHost'
$taskAssets=Join-Path $taskHost 'Assets/FleshSqueezeChecks'
& (Join-Path $PSScriptRoot 'ui-host.ps1') -CompileOnly -Editor $Editor
$taskManaged='D:\APP\KoikatuSunshine\CharaStudio_Data\Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object {$_.FullName})
$taskRefs+=Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'
$taskRefs+=Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll'
$taskFiles=@('JiggleData','JiggleMath','JigglePostSkinMath','JiggleTopology','JiggleSubdivision','JiggleTransformPath','JiggleWeightSmoothing','JiggleWind','JiggleBlenderFrameClock','JiggleAnimatedPoseSnapshot','JiggleBoneGeometry','JiggleCollisionMath','JiggleCollisionGeometry','JiggleCollisionSample','JiggleRendererVisibility','JiggleFastRig','JiggleMatrixUtil','JiggleParticle','JiggleTreeBuilder','JiggleSolver','JiggleMeshProcessor','JiggleRendererBinding','JiggleProxyMarker','JiggleCharacterBinding','JigglePerformanceProfiler','JiggleFleshSqueezeCompatibility')
$taskSources=@($taskFiles | ForEach-Object {Join-Path $taskRoot "compat/KKS_JigglePhysics/src/$_.cs"})
$taskSources+=Join-Path $taskRoot 'compat/KKS_JigglePhysics/src/JiggleRuntime.cs'
$taskSources+=Join-Path $taskRoot 'compat/KKS_JigglePhysics/src/JiggleRigStability.cs'
$taskSources+=@(Join-Path $taskRoot 'tests/native/JiggleHostAdapters.cs'; Join-Path $taskRoot 'tests/native/JiggleCompatibilityChecks.cs')
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/target:library',"/out:$(Join-Path $taskAssets 'Jiggle.NativeChecks.dll')")
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"});$taskArgs+=$taskSources
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' @taskArgs
if($LASTEXITCODE -ne 0){throw 'Joint native compile failed'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityJiggleRunner.cs') -Destination (Join-Path $taskAssets 'Editor') -Force
$taskReport=Join-Path $taskRoot 'docs/test-results'
Set-Content -LiteralPath (Join-Path $taskReport 'jiggle-native.txt') -Value 'PENDING'
$taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnityJiggleRunner.Run','-logFile',('"'+(Join-Path $taskReport 'jiggle-native.log')+'"'))
$taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
$taskProcess.WaitForExit()
Get-Content -LiteralPath (Join-Path $taskReport 'jiggle-native.txt')
if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport 'jiggle-native.log') -Tail 22;throw 'Joint native test failed'}
