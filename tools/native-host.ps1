param([string]$Editor='D:\Unity\Hub\Editor\2019.4.9f1\Editor\Unity.exe',[switch]$Gpu,[switch]$CompileOnly,[switch]$SkipPerformance)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHost=Join-Path $taskRoot 'tests\FleshSqueezeNativeHost'
if (!(Test-Path -LiteralPath $Editor)) { throw "Unity 2019.4.9f1 not found: $Editor" }
if (!(Test-Path -LiteralPath (Join-Path $taskHost 'ProjectSettings\ProjectVersion.txt'))) { throw 'Create the disposable 2019.4.9f1 host with Unity CLI before running this check.' }
if (Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {$_.CommandLine -like "*$taskHost*"}) {throw 'Native host is already running'}
$taskAssets=Join-Path $taskHost 'Assets\FleshSqueezeChecks'
New-Item -ItemType Directory -Force -Path $taskAssets | Out-Null
# Compile the native subset with the same optimized Roslyn configuration as the game DLL.
# Only generated test copies are removed; original product source is never touched.
Get-ChildItem -LiteralPath $taskAssets -Recurse -Filter '*.cs' | Where-Object {$_.FullName -notlike '*\Editor\*'} | ForEach-Object {
    if(!$_.FullName.StartsWith($taskAssets+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Test copy outside host'}
    Remove-Item -LiteralPath $_.FullName
}
$taskCompiler='C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
$taskManaged='D:\APP\KoikatuSunshine\CharaStudio_Data\Managed'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object {$_.FullName})
$taskSources=@();foreach($taskPart in @('Core','Geometry','Backends')){$taskSources+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot "src\$taskPart") -Filter '*.cs' | ForEach-Object {$_.FullName})}
foreach($taskFile in @('Runtime\MeshData.cs','Runtime\MeshHandle.cs','Runtime\MeshInterop.cs','Runtime\UnityMeshApi.cs','UI\UnityUiApi.cs','UI\HostChecks.cs')){$taskSources+=Join-Path $taskRoot "src\$taskFile"}
$taskSources+=Join-Path $taskRoot 'tests\native\CrossHostChecks.cs'
$taskSources+=Join-Path $taskRoot 'tests\GlobalShellTests.cs'
$taskSources+=Join-Path $taskRoot 'tests\OptimizationTests.cs'
$taskSources+=Join-Path $taskRoot 'tests\ShellComparison.cs'
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/target:library',"/out:$(Join-Path $taskAssets 'FleshSqueeze.NativeChecks.dll')")
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"});$taskArgs+=$taskSources
& $taskCompiler @taskArgs
if($LASTEXITCODE -ne 0){throw 'Optimized native subset compile failed'}
New-Item -ItemType Directory -Force -Path (Join-Path $taskAssets 'Editor') | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityHostRunner.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityHostPerformance.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityGpuTests.cs') -Destination (Join-Path $taskAssets 'Editor')
Copy-Item -LiteralPath (Join-Path $taskRoot 'assets\FleshSqueeze.compute') -Destination $taskAssets
Copy-Item -LiteralPath (Join-Path $taskRoot 'assets\FleshSqueezeWeights.shader') -Destination $taskAssets
if($CompileOnly){Write-Output 'Compiled native test assembly; no runtime verification requested.';return}
$taskReport=Join-Path $taskRoot 'docs\test-results'
New-Item -ItemType Directory -Force -Path $taskReport | Out-Null
$taskLog=Join-Path $taskReport 'unity-host.log'
Set-Content -LiteralPath (Join-Path $taskAssets 'NativeRunStamp.cs') -Value ('public static class NativeRunStamp { public const string Value="'+[Guid]::NewGuid().ToString('N')+'"; }')
Set-Content -LiteralPath (Join-Path $taskReport 'unity-host.txt') -Value 'PENDING: this invocation has not completed native checks'
$taskArguments=@('-batchmode','-quit','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnityHostRunner.Run','-logFile',('"'+$taskLog+'"'))
if($Gpu){$taskArguments+=@('-force-d3d11','-fleshGpu')}else{$taskArguments+='-nographics'}
if($SkipPerformance){$taskArguments+='-fleshSkipPerformance'}
$taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
$taskProcess.WaitForExit()
Get-Content -LiteralPath (Join-Path $taskReport 'unity-host.txt')
if($taskProcess.ExitCode -ne 0){Get-Content -LiteralPath $taskLog -Tail 8;throw "Native host exited with code $($taskProcess.ExitCode)"}
