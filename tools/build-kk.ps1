param([string]$GameRoot='D:\APP\Koikatus',[switch]$PersistenceTests,[switch]$VerifyMainApi)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskManaged=Join-Path $GameRoot 'CharaStudio_Data\Managed'
if($VerifyMainApi){$taskManaged=Join-Path $GameRoot 'Koikatu_Data\Managed'}
$taskCompiler='C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
$taskFramework='D:\Unity\Hub\Editor\5.6.2f1\Editor\Data\Mono\lib\mono\2.0'
$taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@(Get-ChildItem -LiteralPath $taskManaged -Filter 'UnityEngine*.dll' | ForEach-Object FullName)
$taskRefs+=@(Join-Path $GameRoot 'BepInEx\core\BepInEx.dll'; Join-Path $GameRoot 'BepInEx\core\0Harmony.dll'; Join-Path $GameRoot 'BepInEx\plugins\KKAPI.dll'; Join-Path $GameRoot 'BepInEx\plugins\KK_BepisPlugins\ExtensibleSaveFormat.dll'; Join-Path $taskFramework 'System.ServiceModel.Web.dll')
foreach($taskRef in $taskRefs){if(!(Test-Path -LiteralPath $taskRef)){throw "Missing KK reference: $taskRef"}}
$taskOut=if($PersistenceTests){Join-Path $taskRoot 'tests\bin\kk'}else{Join-Path $taskRoot 'dist\KK'}
if($VerifyMainApi){$taskOut=Join-Path $taskRoot 'tests\bin\kk-main-api'}
New-Item -ItemType Directory -Path $taskOut -Force | Out-Null
$taskFile=if($PersistenceTests){'KkPersistenceTests.exe'}else{'KK_FleshSqueeze.dll'}
$taskArgs=@('/nologo','/noconfig','/nostdlib+','/langversion:7.3','/define:KK','/optimize+','/deterministic+','/debug:portable',"/out:$(Join-Path $taskOut $taskFile)")
if($PersistenceTests){$taskArgs+=@('/target:exe','/main:KksPersistenceTests',"$(Join-Path $taskRoot 'tests\kks\Program.cs')")}else{$taskArgs+='/target:library'}
$taskArgs+=@($taskRefs | ForEach-Object {"/reference:$_"})
$taskArgs+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -Recurse -Filter '*.cs' | Sort-Object FullName | ForEach-Object FullName)
& $taskCompiler @taskArgs
if($LASTEXITCODE -ne 0){throw 'KK compile failed'}
Copy-Item -LiteralPath (Join-Path $taskFramework 'System.ServiceModel.Web.dll') -Destination $taskOut
if($PersistenceTests){
    $taskResult=& (Join-Path $taskOut $taskFile) $GameRoot
    $taskExit=$LASTEXITCODE
    $taskResult | Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\kk-persistence.txt') -Encoding UTF8
    Write-Output $taskResult
    if($taskExit -ne 0){throw 'KK persistence checks failed'}
}else{Get-FileHash -LiteralPath (Join-Path $taskOut $taskFile)}
