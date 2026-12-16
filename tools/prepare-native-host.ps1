param([string]$Editor='D:\Unity\Hub\Editor\2019.4.9f1\Editor\Unity.exe',[string]$UnityCli=(Join-Path $env:LOCALAPPDATA 'Unity\bin\unity.exe'),[switch]$Ui)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHost=Join-Path $taskRoot 'tests\FleshSqueezeNativeHost'
if(!(Test-Path -LiteralPath (Join-Path $taskHost 'ProjectSettings\ProjectVersion.txt'))){
    & $UnityCli projects create FleshSqueezeNativeHost --path (Join-Path $taskRoot 'tests') --editor-version 2019.4.9f1 --json
    if($LASTEXITCODE -ne 0){throw 'Unity CLI could not create native host'}
}
if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {$_.CommandLine -like "*$taskHost*"}){throw 'Native host is already running'}
$taskEditorFolder=Join-Path $taskHost 'Assets\FleshSqueezeChecks\Editor'
New-Item -ItemType Directory -Path $taskEditorFolder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityHostBootstrap.cs') -Destination $taskEditorFolder
$taskLog=Join-Path $taskRoot 'docs\test-results\unity-bootstrap.log'
# The installed CLI lacks an execute-method command. The asynchronous package API
# requires the Editor to keep pumping updates; no -quit flag is used here.
$taskArguments=@('-batchmode','-nographics','-projectPath',('"'+$taskHost+'"'),'-executeMethod','UnityHostBootstrap.Run','-logFile',('"'+$taskLog+'"'))
if($Ui){$taskArguments+='-fleshUi'}
$taskProcess=Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $taskArguments
$taskProcess.WaitForExit()
if($taskProcess.ExitCode -ne 0){throw "Native host bootstrap failed; inspect $taskLog"}
if((Get-Content -LiteralPath (Join-Path $taskHost 'Packages\manifest.json') -Raw) -notmatch 'com.unity.modules.assetbundle'){throw 'AssetBundle module missing after bootstrap'}
Write-Output 'Native host ready; game installation unchanged.'
