param([string]$Editor='D:/Unity/Hub/Editor/2019.4.9f1/Editor/Unity.exe',[switch]$Baseline,[string]$SourceRoot,[string]$Label,[string]$ReportRoot)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHost=Join-Path $taskRoot 'tests/FleshSqueezePreviewPerformanceHost'
$taskAssets=Join-Path $taskHost 'Assets/FleshSqueezeChecks'
$taskLabel=if($Label){$Label}elseif($Baseline){'preview23'}else{'preview25'}
$taskReport=if($ReportRoot){Join-Path $ReportRoot $taskLabel}else{Join-Path $taskRoot "docs/test-results/preview-performance/$taskLabel"}
$taskFullReference=[bool]$SourceRoot
if(!$SourceRoot){$SourceRoot=$taskRoot}
$taskSnapshot=Join-Path $taskRoot 'docs/evidence/preview24-baseline'
if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {$_.CommandLine -like "*$taskHost*"}){throw 'Preview performance host is already running'}
New-Item -ItemType Directory -Path (Join-Path $taskAssets 'Editor'),$taskReport -Force | Out-Null
foreach($taskFolder in @('ProjectSettings','Packages')){
    $taskDestination=Join-Path $taskHost $taskFolder
    New-Item -ItemType Directory -Path $taskDestination -Force | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $taskRoot "tests/FleshSqueezeNativeHost/$taskFolder") -File | ForEach-Object {
        if(!(Test-Path -LiteralPath (Join-Path $taskDestination $_.Name))){Copy-Item -LiteralPath $_.FullName -Destination $taskDestination}
    }
}
$taskCompiler='C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe'
$taskManaged='D:/APP/KoikatuSunshine/CharaStudio_Data/Managed'
$taskReferences=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskReferences+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskManifest=@()
function Resolve-PreviewSource([string]$taskRelative){
    $taskPath=Join-Path $SourceRoot $taskRelative
    $taskOldPath=Join-Path $taskSnapshot $taskRelative
    if(!$taskFullReference -and $Baseline -and (Test-Path -LiteralPath $taskOldPath)){$taskPath=$taskOldPath}
    $script:taskManifest+=@{Path=$taskRelative;Source=$taskPath;SHA256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash}
    return $taskPath
}
if($Baseline){
    foreach($taskRecord in (Get-Content -LiteralPath (Join-Path $taskSnapshot 'manifest.json') -Raw | ConvertFrom-Json)){
        if((Get-FileHash -LiteralPath (Join-Path $taskSnapshot $taskRecord.Path) -Algorithm SHA256).Hash -ne $taskRecord.SHA256){throw "Baseline changed: $($taskRecord.Path)"}
    }
}
function Build-PreviewChecks([string]$taskOutput,[string[]]$taskSources,[string[]]$taskExtraRefs=@()){
    $taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/target:library',"/out:$taskOutput")
    $taskArgs+=@(($taskReferences+$taskExtraRefs) | ForEach-Object {"/reference:$_"})
    & $taskCompiler @taskArgs @taskSources
    if($LASTEXITCODE -ne 0){throw "Preview harness compile failed: $taskOutput"}
}
$taskNativeSources=@()
foreach($taskPart in @('Core','Geometry','Backends')){
    $taskNativeSources+=@(Get-ChildItem -LiteralPath (Join-Path $SourceRoot "src/$taskPart") -Filter '*.cs' | ForEach-Object {Resolve-PreviewSource "src/$taskPart/$($_.Name)"})
}
foreach($taskFile in @('Runtime/MeshData.cs','Runtime/MeshHandle.cs','Runtime/MeshInterop.cs','Runtime/UnityMeshApi.cs','UI/UnityUiApi.cs','UI/HostChecks.cs')){$taskNativeSources+=Resolve-PreviewSource "src/$taskFile"}
$taskNative=Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'
Build-PreviewChecks $taskNative $taskNativeSources
$taskUiSources=@()
foreach($taskFile in @('UI/Widgets.cs','UI/WorkspaceView.cs','UI/SelectionPreview.cs','Runtime/SceneWalk.cs','Runtime/Catalog.cs','Runtime/Engine.cs','Persistence/Store.cs','UI/AuthorToolbar.cs','UI/Overlay.cs','Runtime/FollowRuntime.cs','UI/WeightPalette.cs','UI/EditorBindingContext.cs','UI/PreviewDemand.cs','Runtime/StaticEvaluation.cs','Runtime/EngineRebuild.cs','Persistence/StoreLoads.cs')){$taskUiSources+=Resolve-PreviewSource "src/$taskFile"}
if(!$Baseline -or $taskFullReference){$taskUiSources+=Resolve-PreviewSource 'src/UI/NativeOverlay.cs'}
$taskUiSources+=@(Get-ChildItem -LiteralPath (Join-Path $SourceRoot 'src/Editing') -Filter '*.cs' | ForEach-Object {Resolve-PreviewSource "src/Editing/$($_.Name)"})
$taskUiSources+=Join-Path $taskRoot 'tests/native/KksCatalogStubs.cs'
$taskUi=Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll'
Build-PreviewChecks $taskUi $taskUiSources @($taskNative)
$taskJiggleNames=@('JiggleData','JiggleMath','JigglePostSkinMath','JiggleTopology','JiggleSubdivision','JiggleTransformPath','JiggleWeightSmoothing','JiggleWind','JiggleBlenderFrameClock','JiggleAnimatedPoseSnapshot','JiggleBoneGeometry','JiggleCollisionMath','JiggleCollisionGeometry','JiggleCollisionSample','JiggleRendererVisibility','JiggleFastRig','JiggleMatrixUtil','JiggleParticle','JiggleTreeBuilder','JiggleSolver','JiggleMeshProcessor','JiggleRendererBinding','JiggleProxyMarker','JiggleCharacterBinding','JigglePerformanceProfiler','JiggleFleshSqueezeCompatibility','JiggleRuntime')
$taskJiggleSources=@($taskJiggleNames | ForEach-Object {Resolve-PreviewSource "compat/KKS_JigglePhysics/src/$_.cs"})
$taskJiggleSources+=@(Join-Path $taskRoot 'tests/native/JiggleHostAdapters.cs';Join-Path $taskRoot 'tests/native/JigglePerformanceChecks.cs';Join-Path $taskRoot 'tests/native/PreviewPerformanceChecks.cs')
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/define:JIGGLE_FUSED_SURFACE','/optimize+','/deterministic+','/target:library',"/out:$(Join-Path $taskAssets 'Jiggle.PreviewPerformanceChecks.dll')")
$taskArgs+=@(($taskReferences+@($taskNative,$taskUi)) | ForEach-Object {"/reference:$_"})
& $taskCompiler @taskArgs @taskJiggleSources
if($LASTEXITCODE -ne 0){throw 'Joint preview performance harness compile failed'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityPreviewPerformanceRunner.cs') -Destination (Join-Path $taskAssets 'Editor') -Force
Copy-Item -LiteralPath (Resolve-PreviewSource 'assets/FleshSqueezeWeights.shader') -Destination $taskAssets -Force
Set-Content -LiteralPath (Join-Path $taskReport 'sources.json') -Value ($taskManifest | ConvertTo-Json -Depth 4)
$taskPriorReport=$env:FS_PREVIEW_PERFORMANCE_REPORT
$taskPriorBaseline=$env:FS_PREVIEW_PERFORMANCE_BASELINE
$env:FS_PREVIEW_PERFORMANCE_REPORT=$taskReport
$env:FS_PREVIEW_PERFORMANCE_BASELINE=if($Baseline -and !$taskFullReference){'1'}else{'0'}
try{
    Set-Content -LiteralPath (Join-Path $taskReport 'performance.txt') -Value 'PENDING'
    Set-Content -LiteralPath (Join-Path $taskAssets 'PreviewRunStamp.cs') -Value ('public static class PreviewRunStamp { public const string Value="'+[Guid]::NewGuid().ToString('N')+'"; }')
    $taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnityPreviewPerformanceRunner.Run','-logFile',('"'+(Join-Path $taskReport 'unity.log')+'"'))
    $taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
    $taskProcess.WaitForExit()
    Get-Content -LiteralPath (Join-Path $taskReport 'performance.txt')
    if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport 'unity.log') -Tail 16;throw "Preview performance failed: $taskLabel"}
}finally{$env:FS_PREVIEW_PERFORMANCE_REPORT=$taskPriorReport;$env:FS_PREVIEW_PERFORMANCE_BASELINE=$taskPriorBaseline}
