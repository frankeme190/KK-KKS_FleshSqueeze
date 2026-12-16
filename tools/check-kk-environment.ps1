param([string]$GameRoot='D:\APP\Koikatus',[string]$Editor='D:\Unity\Hub\Editor\5.6.2f1\Editor\Unity.exe')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskHosts=foreach($taskName in @('CharaStudio','Koikatu')){
    $taskStream=[IO.File]::OpenRead((Join-Path $GameRoot ($taskName+'_Data\globalgamemanagers')))
    try{$taskHeader=New-Object byte[] 160;[void]$taskStream.Read($taskHeader,0,160)}finally{$taskStream.Dispose()}
    $taskVersion=[regex]::Match([Text.Encoding]::ASCII.GetString($taskHeader),'(?:\d{4}|\d)\.\d+\.\d+[fp]\d+').Value
    if($taskVersion -ne '5.6.2f1'){throw "Unexpected KK Unity version in ${taskName}: $taskVersion"}
    [pscustomobject]@{Host=$taskName;Unity=$taskVersion}
}
$taskPaths=@('BepInEx\core\BepInEx.dll','BepInEx\core\0Harmony.dll','BepInEx\plugins\KKAPI.dll','BepInEx\plugins\KK_BepisPlugins\ExtensibleSaveFormat.dll','CharaStudio_Data\Managed\Assembly-CSharp.dll','Koikatu_Data\Managed\Assembly-CSharp.dll','CharaStudio_Data\Managed\UnityEngine.dll','CharaStudio_Data\Managed\mscorlib.dll')
$taskAssemblies=foreach($taskPath in $taskPaths){
    $taskFile=Join-Path $GameRoot $taskPath
    [pscustomobject]@{Path=$taskPath;Assembly=[Reflection.AssemblyName]::GetAssemblyName($taskFile).FullName;SHA256=(Get-FileHash -LiteralPath $taskFile).Hash}
}
$taskResult=[ordered]@{RecordedAt=(Get-Date -Format o);GameRoot=$GameRoot;Editor=$Editor;EditorVersion=(Get-Item -LiteralPath $Editor).VersionInfo.FileVersion;Hosts=@($taskHosts);Assemblies=@($taskAssemblies);Scope='KK Studio and main API/native Unity 5.6.2f1; actual game mode/compatibility/performance remain user acceptance'}
$taskResult | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\kk-environment.json') -Encoding UTF8
Write-Output 'PASS KK environment: Studio and main game use Unity 5.6.2f1; actual local API references recorded.'
