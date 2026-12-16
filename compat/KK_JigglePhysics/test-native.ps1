param([string]$GameRoot='D:/APP/Koikatus',[string]$Editor='D:/Unity/Hub/Editor/5.6.2f1/Editor/Unity.exe',[switch]$CompileOnly,[switch]$FramesOnly,[string]$ReportRoot)
$ErrorActionPreference='Stop'
$taskRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$taskHost=Join-Path $taskRoot 'tests/FleshSqueezeKKHost'
& (Join-Path $taskRoot 'tools/kk-native-host.ps1') -CompileOnly -GameRoot $GameRoot -Editor $Editor
$taskAssets=Join-Path $taskHost 'Assets/FleshSqueezeChecks'
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data/Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskRefs+=@(Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'; Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll')
$taskFiles=@('JiggleData','JiggleMath','JiggleLegacyMath','JiggleLegacyRuntime','JiggleLegacyRenderer','JiggleMeshCompat','JiggleFrameDriver','JigglePostSkinMath','JiggleTopology','JiggleSubdivision','JiggleTransformPath','JiggleWeightSmoothing','JiggleWind','JiggleBlenderFrameClock','JiggleAnimatedPoseSnapshot','JiggleBoneGeometry','JiggleCollisionMath','JiggleCollisionGeometry','JiggleCollisionSample','JiggleRendererVisibility','JiggleFastRig','JiggleMatrixUtil','JiggleParticle','JiggleTreeBuilder','JiggleSolver','JiggleMeshProcessor','JiggleRendererBinding','JiggleProxyMarker','JiggleCharacterBinding','JigglePerformanceProfiler','JiggleFleshSqueezeCompatibility','JiggleRuntime')
$taskSources=@($taskFiles | ForEach-Object {Join-Path $PSScriptRoot "src/$_.cs"})
$taskSources+=Join-Path $PSScriptRoot 'src/JiggleRigStability.cs'
$taskSources+=@(Join-Path $taskRoot 'tests/native/JiggleHostAdapters.cs'; Join-Path $PSScriptRoot 'tests/native/JiggleCompatibilityChecks.cs'; Join-Path $PSScriptRoot 'tests/native/JiggleKkPlatformChecks.cs')
$taskCompiler='C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe'
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/define:KK','/optimize+','/deterministic+','/target:library')
& $taskCompiler @taskArgs "/out:$(Join-Path $taskAssets 'Jiggle.KkNativeChecks.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskSources
if($LASTEXITCODE -ne 0){throw 'KK Jiggle native subset compile failed'}
$taskEditorManaged=Join-Path (Split-Path $Editor -Parent) 'Data/Managed/UnityEditor.dll'
& $taskCompiler @taskArgs "/out:$(Join-Path $taskAssets 'Editor/Jiggle.KkNativeRunner.dll')" "/reference:$taskEditorManaged" "/reference:$(Join-Path $taskAssets 'Jiggle.KkNativeChecks.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) (Join-Path $PSScriptRoot 'tests/native/UnityJiggleKkRunner.cs')
if($LASTEXITCODE -ne 0){throw 'KK Jiggle native runner compile failed'}
if($CompileOnly){Write-Output 'PASS KK Jiggle native assemblies compiled';return}
$taskReport=if($ReportRoot){[IO.Path]::GetFullPath($ReportRoot)}else{Join-Path $taskRoot 'docs/test-results/jiggle-kk'}
New-Item -ItemType Directory -Path $taskReport -Force | Out-Null
$taskName=if($FramesOnly){'frames'}else{'native'}
$taskMethod=if($FramesOnly){'UnityJiggleKkRunner.RunFrames'}else{'UnityJiggleKkRunner.Run'}
Set-Content -LiteralPath (Join-Path $taskReport ($taskName+'.txt')) -Value 'PENDING'
$taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod',$taskMethod,'-logFile',('"'+(Join-Path $taskReport ($taskName+'.log'))+'"'))
$taskPreviousReport=$env:JIGGLE_KK_NATIVE_REPORT
try {
    $env:JIGGLE_KK_NATIVE_REPORT=Join-Path $taskReport ($taskName+'.txt')
    $taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
}
finally { $env:JIGGLE_KK_NATIVE_REPORT=$taskPreviousReport }
if(!$taskProcess.WaitForExit(180000)){Stop-Process -Id $taskProcess.Id; Set-Content -LiteralPath (Join-Path $taskReport ($taskName+'.txt')) -Value 'FAIL timeout after 180 seconds; no native pass, isolated owned Editor stopped'; throw 'Isolated KK native checks timed out'}
Get-Content -LiteralPath (Join-Path $taskReport ($taskName+'.txt'))
if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport ($taskName+'.log')) -Tail 25;throw 'KK Jiggle native checks failed'}
if((Get-Content -LiteralPath (Join-Path $taskReport ($taskName+'.txt')) -Raw) -notmatch '^PASS Unity 5\.6\.2f1 \d+ native assertions'){throw 'KK native runner exited without a completed pass report'}
