param([string]$Editor='D:\Unity\Hub\Editor\2019.4.9f1\Editor\Unity.exe',[switch]$SkipPerformance,[switch]$FollowProfile,[string]$AuthorProfile,[string]$BrushProfile,[string]$StaticProfile,[switch]$CompileOnly,[switch]$ShellProfile)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHost=Join-Path $taskRoot 'tests\FleshSqueezeNativeHost'
$taskAssets=Join-Path $taskHost 'Assets\FleshSqueezeChecks'
if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {$_.CommandLine -like "*$taskHost*"}){throw 'Native host is already running'}
if((Get-Content -LiteralPath (Join-Path $taskHost 'Packages\manifest.json') -Raw) -notmatch 'com.unity.ugui'){throw 'Run prepare-native-host.ps1 -Ui first'}
& (Join-Path $PSScriptRoot 'native-host.ps1') -Editor $Editor -CompileOnly
$taskManaged='D:\APP\KoikatuSunshine\CharaStudio_Data\Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object {$_.FullName})
$taskRefs+=Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll'
$taskSources=@('UI\Widgets.cs','UI\WorkspaceView.cs','UI\SelectionPreview.cs','Runtime\SceneWalk.cs','Runtime\Catalog.cs','Runtime\Engine.cs','Persistence\Store.cs','UI\AuthorToolbar.cs','UI\Overlay.cs') | ForEach-Object {Join-Path $taskRoot "src\$_"}
$taskSources+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src\Editing') -Filter '*.cs' | ForEach-Object {$_.FullName})
$taskSources+=Join-Path $taskRoot 'src\Runtime\FollowRuntime.cs'
$taskSources+=Join-Path $taskRoot 'src\UI\WeightPalette.cs'
$taskSources+=Join-Path $taskRoot 'src\UI\EditorBindingContext.cs'
$taskSources+=Join-Path $taskRoot 'src\UI\PreviewDemand.cs'
$taskSources+=Join-Path $taskRoot 'src\UI\NativeOverlay.cs'
$taskSources+=Join-Path $taskRoot 'src\Runtime\StaticEvaluation.cs'
$taskSources+=Join-Path $taskRoot 'src\Runtime\EngineRebuild.cs'
$taskSources+=Join-Path $taskRoot 'src\Persistence\StoreLoads.cs'
$taskSources+=Join-Path $taskRoot 'tests\native\KksCatalogStubs.cs'
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/target:library',"/out:$(Join-Path $taskAssets 'FleshSqueeze.UiChecks.dll')")
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"});$taskArgs+=$taskSources
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' @taskArgs
if($LASTEXITCODE -ne 0){throw 'UI native subset compile failed'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityGroupTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityAuthorTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityWeightPaintTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityBrushPerformance.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityStaticPerformance.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $taskRoot 'assets\FleshSqueezeWeights.shader') -Destination $taskAssets
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityFollowTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityGlobalShellTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityFunctionalTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityPreviewTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityHostPerformance.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityEnginePerformance.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityAuthorPerformance.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityLegacySignature.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityRebuildTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityUiTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityTestCompat.cs') -Destination (Join-Path $taskAssets 'Editor')
if($CompileOnly){Write-Output 'Compiled UI/native assemblies; runtime verification not requested.';return}
$taskReport=Join-Path $taskRoot 'docs\test-results'
Set-Content -LiteralPath (Join-Path $taskReport 'unity-ui.txt') -Value 'PENDING'
Set-Content -LiteralPath (Join-Path $taskAssets 'NativeRunStamp.cs') -Value ('public static class NativeRunStamp { public const string Value="'+[Guid]::NewGuid().ToString('N')+'"; }')
$taskArguments=@('-batchmode','-force-d3d11','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnityUiTests.Run','-logFile',('"'+(Join-Path $taskReport 'unity-ui.log')+'"'),'-screen-width','1440','-screen-height','960')
if($SkipPerformance){$taskArguments+='-fleshUiOnly'}
if($FollowProfile){$taskArguments+='-fleshFollowProfile'}
if($ShellProfile){$taskArguments+='-fleshShellProfile'}
if($AuthorProfile){$taskArguments+=@('-fleshAuthorProfile','-fleshProfileLabel',$AuthorProfile)}
if($BrushProfile){$taskArguments+=@('-fleshBrushProfile',$BrushProfile)}
if($StaticProfile){$taskArguments+=@('-fleshStaticProfile',$StaticProfile)}
$taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
$taskProcess.WaitForExit()
Get-Content -LiteralPath (Join-Path $taskReport 'unity-ui.txt')
if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $taskReport 'unity-ui.log') -Tail 18;throw 'Native UI checks failed'}
