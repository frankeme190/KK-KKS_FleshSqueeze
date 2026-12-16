param([string]$GameRoot='D:\APP\KoikatuSunshine')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskRows=@()
foreach($taskHost in @('CharaStudio','KoikatsuSunshine')){
    $taskData=Join-Path $GameRoot ($taskHost+'_Data')
    $taskStream=[IO.File]::OpenRead((Join-Path $taskData 'globalgamemanagers'))
    try{$taskHeader=New-Object byte[] 160;[void]$taskStream.Read($taskHeader,0,160)}finally{$taskStream.Dispose()}
    $taskUnity=[regex]::Match([Text.Encoding]::ASCII.GetString($taskHeader),'\d{4}\.\d+\.\d+[fp]\d+').Value
    $taskRows+=[pscustomobject]@{Host=$taskHost;Unity=$taskUnity}
    if($taskUnity -ne '2019.4.9f1'){throw "Unexpected Unity version in ${taskHost}: $taskUnity"}
}
$taskPaths=@('BepInEx\core\BepInEx.dll','BepInEx\core\0Harmony.dll','BepInEx\plugins\KKSAPI.dll','BepInEx\plugins\KKS_BepisPlugins\KKS_ExtensibleSaveFormat.dll','CharaStudio_Data\Managed\Assembly-CSharp.dll','KoikatsuSunshine_Data\Managed\Assembly-CSharp.dll','CharaStudio_Data\Managed\UnityEngine.CoreModule.dll')
$taskAssemblies=foreach($taskRelative in $taskPaths){
    $taskFile=Join-Path $GameRoot $taskRelative
    if(!(Test-Path -LiteralPath $taskFile)){throw "Missing: $taskFile"}
    [pscustomobject]@{Path=$taskRelative;AssemblyVersion=[Reflection.AssemblyName]::GetAssemblyName($taskFile).Version.ToString();FileVersion=(Get-Item -LiteralPath $taskFile).VersionInfo.FileVersion;SHA256=(Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash}
}
$taskCompiler='C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
if(!(Test-Path -LiteralPath $taskCompiler)){throw 'Roslyn compiler missing'}
$taskReport=[ordered]@{RecordedAt=(Get-Date -Format o);GameRoot=$GameRoot;Hosts=$taskRows;Compiler=$taskCompiler;CompilerVersion=(Get-Item -LiteralPath $taskCompiler).VersionInfo.FileVersion;Assemblies=@($taskAssemblies);NativeEditor='2019.4.9f1';Scope='KKS only; VR and KK are not tested'}
$taskOutput=Join-Path $taskRoot 'docs\test-results\environment.json'
$taskReport | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $taskOutput -Encoding UTF8
Write-Output "PASS environment: Studio and main game Unity 2019.4.9f1; report $taskOutput"
