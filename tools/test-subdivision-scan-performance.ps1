param([string]$SourceRoot,[string]$Label='candidate26',[string]$Editor='D:/Unity/Hub/Editor/2019.4.9f1/Editor/Unity.exe',[switch]$Commit,[switch]$NewOnly,[switch]$DefaultHistory)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$SourceRoot){$SourceRoot=$taskRoot}
& (Join-Path $PSScriptRoot 'ui-host.ps1') -CompileOnly -Editor $Editor
$taskHost=Join-Path $taskRoot 'tests/FleshSqueezeNativeHost'
$taskAssets=Join-Path $taskHost 'Assets/FleshSqueezeChecks'
$taskManaged='D:/APP/KoikatuSunshine/CharaStudio_Data/Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskCompiler='C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe'
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/target:library')
$taskNative=@(); foreach($taskPart in @('Core','Geometry','Backends')){$taskNative+=@(Get-ChildItem -LiteralPath (Join-Path $SourceRoot "src/$taskPart") -Filter '*.cs' | ForEach-Object FullName)}
foreach($taskPart in @('Runtime/MeshData.cs','Runtime/MeshHandle.cs','Runtime/MeshInterop.cs','Runtime/UnityMeshApi.cs','UI/UnityUiApi.cs','UI/HostChecks.cs')){$taskNative+=Join-Path $SourceRoot "src/$taskPart"}
$taskNative+=@(Join-Path $taskRoot 'tests/native/CrossHostChecks.cs';Join-Path $taskRoot 'tests/GlobalShellTests.cs';Join-Path $taskRoot 'tests/OptimizationTests.cs';Join-Path $taskRoot 'tests/ShellComparison.cs')
& $taskCompiler @taskArgs "/out:$(Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskNative
if($LASTEXITCODE -ne 0){throw 'Benchmark native source compile failed'}
$taskUi=@('UI/Widgets.cs','UI/WorkspaceView.cs','UI/SelectionPreview.cs','Runtime/SceneWalk.cs','Runtime/Catalog.cs','Runtime/Engine.cs','Persistence/Store.cs','UI/AuthorToolbar.cs','UI/Overlay.cs','Runtime/FollowRuntime.cs','UI/WeightPalette.cs','UI/EditorBindingContext.cs','UI/PreviewDemand.cs','UI/NativeOverlay.cs','Runtime/StaticEvaluation.cs','Runtime/EngineRebuild.cs','Persistence/StoreLoads.cs') | ForEach-Object {Join-Path $SourceRoot "src/$_"}
$taskUi+=@(Get-ChildItem -LiteralPath (Join-Path $SourceRoot 'src/Editing') -Filter '*.cs' | ForEach-Object FullName)
$taskUi+=Join-Path $taskRoot 'tests/native/KksCatalogStubs.cs'
& $taskCompiler @taskArgs "/out:$(Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll')" "/reference:$(Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskUi
if($LASTEXITCODE -ne 0){throw 'Benchmark author source compile failed'}
$taskEditorManaged=Join-Path (Split-Path $Editor -Parent) 'Data/Managed/UnityEditor.dll'
& $taskCompiler @taskArgs "/out:$(Join-Path $taskAssets 'Editor/FleshSqueeze.SubdivisionBenchmark.dll')" "/reference:$taskEditorManaged" "/reference:$(Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll')" "/reference:$(Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll')" @($taskRefs | ForEach-Object {"/reference:$_"}) (Join-Path $PSScriptRoot 'UnitySubdivisionScanPerformance.cs')
if($LASTEXITCODE -ne 0){throw 'Benchmark runner compile failed'}
$taskReport=Join-Path $taskRoot "docs/test-results/subdivision26/$Label"
New-Item -ItemType Directory -Path $taskReport -Force | Out-Null
@($taskNative+$taskUi | ForEach-Object {[pscustomobject]@{Path=$_;SHA256=(Get-FileHash -LiteralPath $_).Hash}}) | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskReport 'sources.json') -Encoding utf8
Set-Content -LiteralPath (Join-Path $taskReport 'performance.txt') -Value 'PENDING'
$taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnitySubdivisionScanPerformance.Run','-subdivisionReport',('"'+$taskReport+'"'),'-logFile',('"'+(Join-Path $taskReport 'native.log')+'"'))
if($Commit){$taskArguments+='-subdivisionCommit'}
if($NewOnly){$taskArguments+='-subdivisionNewOnly'}
if($DefaultHistory){$taskArguments+='-subdivisionDefaultHistory'}
$taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
$taskProcess.WaitForExit()
Get-Content -LiteralPath (Join-Path $taskReport 'performance.txt')
if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport 'native.log') -Tail 20;throw 'Subdivision/catalog native benchmark failed'}
Get-Content -LiteralPath (Join-Path $taskReport 'performance.csv')
