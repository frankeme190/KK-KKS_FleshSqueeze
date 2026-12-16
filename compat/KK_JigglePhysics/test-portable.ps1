param([string]$KkGameRoot='D:/APP/Koikatus',[string]$KksGameRoot='D:/APP/KoikatuSunshine',[string]$KksEditor='D:/Unity/Hub/Editor/2019.4.9f1/Editor/Unity.exe',[string]$ReportRoot)
$ErrorActionPreference='Stop'
$taskRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$taskBin=Join-Path $PSScriptRoot 'bin/portable-tests'
$taskReport=if($ReportRoot){[IO.Path]::GetFullPath($ReportRoot)}else{Join-Path $taskRoot 'docs/test-results/jiggle-kk/portable'}
$taskHost=Join-Path $taskRoot 'tests/JiggleKksDataHost'
$taskCompiler='C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe'
New-Item -ItemType Directory -Path $taskBin,$taskReport -Force | Out-Null
$taskRun=Join-Path $taskReport (Get-Date -Format 'yyyyMMdd-HHmmss')
New-Item -ItemType Directory -Path $taskRun -Force | Out-Null
if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {$_.CommandLine -like "*$taskHost*"}){throw 'Portable data host already running'}
if(!(Test-Path -LiteralPath (Join-Path $taskHost 'ProjectSettings/ProjectVersion.txt'))){
    $taskProcess=Start-Process -FilePath $KksEditor -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-quit','-nographics','-createProject',('"'+$taskHost+'"'),'-logFile',('"'+(Join-Path $taskRun 'create.log')+'"'))
    if(!$taskProcess.WaitForExit(120000)){Stop-Process -Id $taskProcess.Id;throw 'Isolated portable project creation timed out'}
    if($taskProcess.ExitCode -ne 0){throw 'Isolated portable project creation failed'}
}
$taskAssets=Join-Path $taskHost 'Assets/Editor'
New-Item -ItemType Directory -Path $taskAssets -Force | Out-Null
$taskKksManaged=Join-Path $KksGameRoot 'CharaStudio_Data/Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll') | ForEach-Object {Join-Path $taskKksManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskKksManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskRefs+=Join-Path (Split-Path $KksEditor -Parent) 'Data/Managed/UnityEditor.dll'
$taskSources=@('JiggleData','JigglePersistenceJson','JiggleBonePresetManager') | ForEach-Object {Join-Path $taskRoot "compat/KKS_JigglePhysics/src/$_.cs"}
$taskSources+=@(Join-Path $PSScriptRoot 'tests/JigglePortableDataChecks.cs'; Join-Path $PSScriptRoot 'tests/native/JigglePortableDataRunner.cs')
& $taskCompiler /nologo /noconfig /nostdlib+ /nowarn:0649 /langversion:7.3 /target:library "/out:$(Join-Path $taskAssets 'Jiggle.PortableDataChecks.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskSources
if($LASTEXITCODE -ne 0){throw 'KKS native portable tests compile failed'}

$taskKkManaged=Join-Path $KkGameRoot 'CharaStudio_Data/Managed'
$taskKkRefs=@('mscorlib.dll','System.dll','System.Core.dll') | ForEach-Object {Join-Path $taskKkManaged $_}
$taskFiles=@('JiggleData','JigglePersistenceJson','JiggleBonePresetManager','JiggleMatrixUtil','JiggleMath','JiggleLegacyMath','JigglePostSkinMath','JiggleTopology','JiggleSubdivision','JiggleTransformPath','JiggleWeightSmoothing','JiggleWind','JiggleBlenderFrameClock','JiggleAnimatedPoseSnapshot','JiggleBoneGeometry','JiggleCollisionMath','JiggleCollisionGeometry','JiggleCollisionSample','JiggleRendererVisibility','JiggleFastRig')
$taskKkSources=@($taskFiles | ForEach-Object {Join-Path $PSScriptRoot "src/$_.cs"})
$taskKkSources+=Join-Path $PSScriptRoot 'src/JiggleRigStability.cs'
$taskKkSources+=@('UnityMathStub','UnityOptimizationStub','JiggleOptimizationTests','JiggleMathTests','JigglePortableDataChecks','JigglePlayerMonoChecks') | ForEach-Object {Join-Path $PSScriptRoot "tests/$_.cs"}
$taskExe=Join-Path $taskBin 'Jiggle.PlayerMonoChecks.exe'
& $taskCompiler /nologo /noconfig /nostdlib+ /nowarn:0649 /langversion:7.3 /target:exe /main:JigglePlayerMonoChecks "/out:$taskExe" @($taskKkRefs | ForEach-Object {"/reference:$_"}) @taskKkSources
if($LASTEXITCODE -ne 0){throw 'Actual KK player Mono probe compile failed'}
$taskMonoHost=Join-Path $taskBin 'PlayerMonoHost.exe'
& $taskCompiler /nologo /platform:x64 /target:exe "/out:$taskMonoHost" (Join-Path $taskRoot 'tests/mono/PlayerMonoHost.cs')
if($LASTEXITCODE -ne 0){throw 'Player Mono embedding host compile failed'}
$taskCsv=Join-Path $taskBin 'blender-reference.csv'
& python (Join-Path $PSScriptRoot 'tests/blender_reference.py') $taskCsv
if($LASTEXITCODE -ne 0){throw 'Reference CSV generation failed'}

function Invoke-JiggleDataEditor([string]$taskDirectory){
    New-Item -ItemType Directory -Path $taskDirectory -Force | Out-Null
    $taskProcess=Start-Process -FilePath $KksEditor -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-nographics','-projectPath',('"'+$taskHost+'"'),'-executeMethod','JigglePortableDataRunner.Run','-logFile',('"'+(Join-Path $taskDirectory 'native.log')+'"'))
    if(!$taskProcess.WaitForExit(60000)){Stop-Process -Id $taskProcess.Id;throw 'KKS portable data check timed out'}
    $taskResult=Get-Content -LiteralPath (Join-Path $taskDirectory 'native.txt') -Raw
    if($taskProcess.ExitCode -ne 0 -or $taskResult -notmatch '^PASS Unity 2019\.4\.9f1 portable data'){throw ('KKS portable data check failed '+$taskResult)}
    $taskResult.Trim()
}
function Invoke-JiggleDataPlayer([string]$taskDirectory){
    $taskLines=@(& $taskMonoHost (Join-Path $KkGameRoot 'CharaStudio_Data') $taskExe $taskBin)
    $taskCode=$LASTEXITCODE
    $taskLines | Set-Content -LiteralPath (Join-Path $taskDirectory 'player-mono.txt') -Encoding UTF8
    if($taskCode -ne 0 -or ($taskLines -join "`n") -notmatch 'PASS actual KK player Mono portable data'){throw 'KK player portable data check failed'}
    $taskLines
}
$taskPreviousIn=$env:JIGGLE_DATA_IN; $taskPreviousOut=$env:JIGGLE_DATA_OUT; $taskPreviousMath=$env:JIGGLE_MONO_MATH
try{
    $env:JIGGLE_DATA_IN=$null; $env:JIGGLE_DATA_OUT=Join-Path $taskRun 'kks-write'; $env:JIGGLE_MONO_MATH=$null
    $taskResults=@(Invoke-JiggleDataEditor $env:JIGGLE_DATA_OUT)
    $env:JIGGLE_DATA_IN=$env:JIGGLE_DATA_OUT; $env:JIGGLE_DATA_OUT=Join-Path $taskRun 'kk-read-write'; $env:JIGGLE_MONO_MATH=$taskCsv
    New-Item -ItemType Directory -Path $env:JIGGLE_DATA_OUT -Force | Out-Null
    $taskResults+=@(Invoke-JiggleDataPlayer $env:JIGGLE_DATA_OUT)
    $env:JIGGLE_DATA_IN=$env:JIGGLE_DATA_OUT; $env:JIGGLE_DATA_OUT=Join-Path $taskRun 'kks-read-write'; $env:JIGGLE_MONO_MATH=$null
    $taskResults+=@(Invoke-JiggleDataEditor $env:JIGGLE_DATA_OUT)
    $env:JIGGLE_DATA_IN=$env:JIGGLE_DATA_OUT; $env:JIGGLE_DATA_OUT=Join-Path $taskRun 'kk-final'; $env:JIGGLE_MONO_MATH=$null
    New-Item -ItemType Directory -Path $env:JIGGLE_DATA_OUT -Force | Out-Null
    $taskResults+=@(Invoke-JiggleDataPlayer $env:JIGGLE_DATA_OUT)
    $taskResults+='PASS KKS native -> KK player Mono -> KKS native -> KK player Mono V6/preset V1 exact public-field values'
    $taskResults | Set-Content -LiteralPath (Join-Path $taskReport 'result.txt') -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $taskReport 'latest.txt') -Value $taskRun -Encoding UTF8
    $taskResults
}finally{ $env:JIGGLE_DATA_IN=$taskPreviousIn; $env:JIGGLE_DATA_OUT=$taskPreviousOut; $env:JIGGLE_MONO_MATH=$taskPreviousMath }
