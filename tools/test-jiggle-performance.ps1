param([string]$SourceRoot, [string]$Label='current', [string]$Editor='D:/Unity/Hub/Editor/2019.4.9f1/Editor/Unity.exe', [switch]$Prepared, [switch]$LegacyFollow)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$SourceRoot){$SourceRoot=Join-Path $taskRoot 'compat/KKS_JigglePhysics'}
$taskHost=Join-Path $taskRoot 'tests/FleshSqueezeNativeHost'
$taskAssets=Join-Path $taskHost 'Assets/FleshSqueezeChecks'
if(!$Prepared){& (Join-Path $PSScriptRoot 'ui-host.ps1') -CompileOnly -Editor $Editor}
$taskManaged='D:/APP/KoikatuSunshine/CharaStudio_Data/Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object {$_.FullName})
$taskRefs+=Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'
$taskRefs+=Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll'
$taskFiles=@('JiggleData','JiggleMath','JigglePostSkinMath','JiggleTopology','JiggleSubdivision','JiggleTransformPath','JiggleWeightSmoothing','JiggleWind','JiggleBlenderFrameClock','JiggleAnimatedPoseSnapshot','JiggleBoneGeometry','JiggleCollisionMath','JiggleCollisionGeometry','JiggleCollisionSample','JiggleRendererVisibility','JiggleFastRig','JiggleMatrixUtil','JiggleParticle','JiggleTreeBuilder','JiggleSolver','JiggleMeshProcessor','JiggleRendererBinding','JiggleProxyMarker','JiggleCharacterBinding','JigglePerformanceProfiler','JiggleFleshSqueezeCompatibility','JiggleRuntime')
$taskSources=@($taskFiles | ForEach-Object {Join-Path $SourceRoot "src/$_.cs"})
$taskRigStability=Join-Path $SourceRoot 'src/JiggleRigStability.cs'
if(Test-Path -LiteralPath $taskRigStability){$taskSources+=$taskRigStability}
$taskSources+=@(Join-Path $taskRoot 'tests/native/JiggleHostAdapters.cs'; Join-Path $taskRoot 'tests/native/JigglePerformanceChecks.cs')
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/target:library',"/out:$(Join-Path $taskAssets 'Jiggle.PerformanceChecks.dll')")
if(Select-String -LiteralPath (Join-Path $SourceRoot 'src/JiggleData.cs') -Pattern 'public float FusedSurfaceMilliseconds;' -Quiet){$taskArgs+='/define:JIGGLE_FUSED_SURFACE'}
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"}); $taskArgs+=$taskSources
& 'C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe' @taskArgs
if($LASTEXITCODE -ne 0){throw 'Performance harness compile failed'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityJigglePerformanceRunner.cs') -Destination (Join-Path $taskAssets 'Editor') -Force
if($Label -notmatch '^[a-zA-Z0-9-]+$'){throw 'Invalid performance report label'}
$taskReport=Join-Path $taskRoot "docs/test-results/jiggle-performance/$Label"
New-Item -ItemType Directory -Path $taskReport -Force | Out-Null
$taskPriorReport=$env:FS_JIGGLE_PERFORMANCE_REPORT
$taskPriorAlgorithm=$env:FS_JIGGLE_FOLLOW_ALGORITHM
$env:FS_JIGGLE_PERFORMANCE_REPORT=$taskReport
$env:FS_JIGGLE_FOLLOW_ALGORITHM=if($LegacyFollow){'LegacyGraph'}else{'GlobalShell'}
try{
    Set-Content -LiteralPath (Join-Path $taskReport 'performance.txt') -Value 'PENDING'
    $taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnityJigglePerformanceRunner.Run','-logFile',('"'+(Join-Path $taskReport 'editor.log')+'"'))
    $taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
    $taskProcess.WaitForExit()
    Get-Content -LiteralPath (Join-Path $taskReport 'performance.txt')
    if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport 'editor.log') -Tail 18; throw 'Performance native test failed'}
}finally{$env:FS_JIGGLE_PERFORMANCE_REPORT=$taskPriorReport; $env:FS_JIGGLE_FOLLOW_ALGORITHM=$taskPriorAlgorithm}
