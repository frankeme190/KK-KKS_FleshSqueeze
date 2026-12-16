param([string]$GameRoot='D:\APP\KoikatuSunshine',[switch]$PersistenceTests,[switch]$VerifyMainApi)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data\Managed'
if($VerifyMainApi){$taskManaged=Join-Path $GameRoot 'KoikatsuSunshine_Data\Managed'}
$taskCore=Join-Path $GameRoot 'BepInEx\core'
$taskCompiler='C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
if (!(Test-Path -LiteralPath $taskCompiler)) { throw 'Roslyn csc.exe not found' }
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','UniRx.dll') | ForEach-Object { Join-Path $taskManaged $_ }
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object {$_.FullName})
$taskRefs+=@(Join-Path $taskCore 'BepInEx.dll'; Join-Path $taskCore '0Harmony.dll'; Join-Path $GameRoot 'BepInEx\plugins\KKSAPI.dll'; Join-Path $GameRoot 'BepInEx\plugins\KKS_BepisPlugins\KKS_ExtensibleSaveFormat.dll')
foreach ($taskRef in $taskRefs) { if (!(Test-Path -LiteralPath $taskRef)) {throw "Missing reference: $taskRef"} }
$taskOut=if($PersistenceTests){Join-Path $taskRoot 'tests\bin\kks'}else{Join-Path $taskRoot 'dist\KKS'}
if($VerifyMainApi){$taskOut=Join-Path $taskRoot 'tests\bin\main-api'}
New-Item -ItemType Directory -Force -Path $taskOut | Out-Null
$taskFile=if($PersistenceTests){'KksPersistenceTests.exe'}else{'KKS_FleshSqueeze.dll'}
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/optimize+','/deterministic+','/debug:portable',"/out:$(Join-Path $taskOut $taskFile)")
if($PersistenceTests){$taskArgs+=@('/target:exe','/main:KksPersistenceTests',"$(Join-Path $taskRoot 'tests\kks\Program.cs')")}else{$taskArgs+='/target:library'}
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"})
$taskArgs+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -Recurse -Filter '*.cs' | Sort-Object FullName | ForEach-Object {$_.FullName})
& $taskCompiler @taskArgs
if ($LASTEXITCODE -ne 0) { throw 'KKS compile failed' }
if($PersistenceTests){
    $taskTestOutput=& (Join-Path $taskOut $taskFile) $GameRoot
    $taskTestExit=$LASTEXITCODE
    $taskTestOutput | Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\persistence.txt') -Encoding UTF8
    Write-Output $taskTestOutput
    if($taskTestExit -ne 0){throw 'KKS persistence tests failed'}
}else{Get-FileHash -LiteralPath (Join-Path $taskOut $taskFile) -Algorithm SHA256 | Format-List}
