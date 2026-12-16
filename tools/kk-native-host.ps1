param([string]$GameRoot='D:\APP\Koikatus',[string]$Editor='D:\Unity\Hub\Editor\5.6.2f1\Editor\Unity.exe',[switch]$CompileOnly,[switch]$Ui)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHost=Join-Path $taskRoot 'tests\FleshSqueezeKKHost'
$taskReport=Join-Path $taskRoot 'docs\test-results'
if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {$_.CommandLine -like "*$taskHost*"}){throw 'KK native host is already running'}
if(!(Test-Path -LiteralPath (Join-Path $taskHost 'ProjectSettings\ProjectVersion.txt'))){
    $taskCreate=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-quit','-nographics','-createProject',('"'+$taskHost+'"'),'-logFile',('"'+(Join-Path $taskReport 'kk-project-create.log')+'"'))
    $taskCreate.WaitForExit()
    if($taskCreate.ExitCode -ne 0){throw 'Unity 5.6 project creation failed; inspect kk-project-create.log'}
}
if((Get-Content -LiteralPath (Join-Path $taskHost 'ProjectSettings\ProjectVersion.txt') -Raw) -notmatch '5\.6\.2f1'){throw 'KK native host must use Unity 5.6.2f1'}
$taskAssets=Join-Path $taskHost 'Assets\FleshSqueezeChecks'
$taskEditorAssets=Join-Path $taskAssets 'Editor'
New-Item -ItemType Directory -Path $taskEditorAssets -Force | Out-Null
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data\Managed'
$taskEditorManaged=Join-Path (Split-Path $Editor -Parent) 'Data\Managed'
$taskFramework=Join-Path (Split-Path $Editor -Parent) 'Data\Mono\lib\mono\2.0'
$taskCompiler='C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskRefs+=Join-Path $taskFramework 'System.ServiceModel.Web.dll'
$taskNative=Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/define:KK','/optimize+','/deterministic+','/target:library')
$taskSources=@(); foreach($taskPart in @('Core','Geometry','Backends')){$taskSources+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot "src\$taskPart") -Filter '*.cs' | ForEach-Object FullName)}
foreach($taskFile in @('Runtime\MeshData.cs','Runtime\MeshHandle.cs','Runtime\MeshInterop.cs','Runtime\UnityMeshApi.cs','UI\UnityUiApi.cs','UI\HostChecks.cs')){$taskSources+=Join-Path $taskRoot "src\$taskFile"}
$taskSources+=Join-Path $taskRoot 'tests\native\CrossHostChecks.cs'
$taskSources+=Join-Path $taskRoot 'tests\GlobalShellTests.cs'
$taskSources+=Join-Path $taskRoot 'tests\OptimizationTests.cs'
$taskSources+=Join-Path $taskRoot 'tests\ShellComparison.cs'
& $taskCompiler @taskArgs "/out:$taskNative" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskSources
if($LASTEXITCODE -ne 0){throw 'KK native subset compile failed'}
Copy-Item -LiteralPath (Join-Path $taskFramework 'System.ServiceModel.Web.dll') -Destination $taskAssets
foreach($taskFile in @('FleshSqueeze.compute','FleshSqueezeWeights.shader')){Copy-Item -LiteralPath (Join-Path $taskRoot "assets\$taskFile") -Destination $taskAssets}
$taskUiSources=@('UI\Widgets.cs','UI\WorkspaceView.cs','UI\SelectionPreview.cs','Runtime\SceneWalk.cs','Runtime\Catalog.cs','Runtime\Engine.cs','Persistence\Store.cs','UI\AuthorToolbar.cs','UI\Overlay.cs','Runtime\FollowRuntime.cs','UI\WeightPalette.cs','UI\EditorBindingContext.cs','Runtime\StaticEvaluation.cs','Runtime\EngineRebuild.cs','Persistence\StoreLoads.cs') | ForEach-Object {Join-Path $taskRoot "src\$_"}
$taskUiSources+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src\Editing') -Filter '*.cs' | ForEach-Object FullName)
$taskUiSources+=Join-Path $taskRoot 'tests\native\KksCatalogStubs.cs'
$taskUiSources+=Join-Path $taskRoot 'src\UI\PreviewDemand.cs'
$taskUiSources+=Join-Path $taskRoot 'src\UI\NativeOverlay.cs'
$taskUi=Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll'
& $taskCompiler @taskArgs "/out:$taskUi" "/reference:$taskNative" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskUiSources
if($LASTEXITCODE -ne 0){throw 'KK UGUI/runtime subset compile failed'}
if($CompileOnly){Write-Output 'PASS migrated KK native and UGUI assemblies compiled for CLR 2; no native execution requested';return}
if($Ui){
    & (Join-Path $PSScriptRoot 'compile-kk-ui-tests.ps1') -GameRoot $GameRoot -EditorRoot (Split-Path $Editor -Parent)
    $taskMethod='UnityUiTests.Run'; $taskName='kk-ui'
}else{
    $taskTestSources=@('KkNativeHostRunner.cs','UnityGpuTests.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
    & $taskCompiler @taskArgs "/out:$(Join-Path $taskEditorAssets 'FleshSqueeze.KkNativeRunner.dll')" "/reference:$taskNative" "/reference:$(Join-Path $taskEditorManaged 'UnityEditor.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskTestSources
    if($LASTEXITCODE -ne 0){throw 'KK native runner compile failed'}
    $taskMethod='KkNativeHostRunner.Run'; $taskName='kk-host'
}
Set-Content -LiteralPath (Join-Path $taskReport ($taskName+'.txt')) -Value 'PENDING native execution'
$taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod',$taskMethod,'-logFile',('"'+(Join-Path $taskReport ($taskName+'.log'))+'"'),'-screen-width','1440','-screen-height','960','-fleshUiOnly')
$taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
$taskProcess.WaitForExit()
Get-Content -LiteralPath (Join-Path $taskReport ($taskName+'.txt'))
if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport ($taskName+'.log')) -Tail 20;throw "KK native check failed: $taskName"}
