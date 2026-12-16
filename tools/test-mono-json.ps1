param([string]$GameRoot='D:\APP\Koikatus',[string]$EditorRoot='D:\Unity\Hub\Editor\5.6.2f1\Editor')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskOut=Join-Path $taskRoot 'tests\bin\mono-json-checks'
New-Item -ItemType Directory -Path $taskOut -Force | Out-Null
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data\Managed'
$taskFramework=Join-Path $EditorRoot 'Data\Mono\lib\mono\2.0'
$taskWeb=Join-Path $taskFramework 'System.ServiceModel.Web.dll'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=$taskWeb
$taskSources=@();foreach($taskPart in @('Core','Geometry')){$taskSources+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot "src\$taskPart") -Filter '*.cs' | ForEach-Object FullName)}
$taskSources+=Join-Path $taskRoot 'tests\mono\Program.cs'
$taskExe=Join-Path $taskOut 'MonoJsonTests.exe'
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' /nologo /noconfig /nostdlib+ /define:KK /nowarn:0649 /langversion:7.3 /target:exe "/out:$taskExe" @($taskRefs | ForEach-Object {"/reference:$_"}) @taskSources
if($LASTEXITCODE -ne 0){throw 'Mono JSON probe compile failed'}
Copy-Item -LiteralPath $taskWeb -Destination $taskOut
$taskHost=Join-Path $taskOut 'PlayerMonoHost.exe'
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' /nologo /platform:x64 /target:exe "/out:$taskHost" (Join-Path $taskRoot 'tests\mono\PlayerMonoHost.cs')
if($LASTEXITCODE -ne 0){throw 'Player Mono embedding host compilation failed'}
$taskPreviousFixture=$env:FLESHSQUEEZE_MONO_FIXTURE
try{
    $env:FLESHSQUEEZE_MONO_FIXTURE=Join-Path $taskRoot 'docs\test-results\cross-host\kks\canonical-basis.fsq'
    $taskOutput=& $taskHost (Join-Path $GameRoot 'CharaStudio_Data') $taskExe $taskOut
    $taskExit=$LASTEXITCODE
}finally{$env:FLESHSQUEEZE_MONO_FIXTURE=$taskPreviousFixture}
$taskOutput | Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\mono-json.txt') -Encoding UTF8
Write-Output $taskOutput
if($taskExit -ne 0){throw 'Actual KK player Mono JSON/gzip probe failed'}
