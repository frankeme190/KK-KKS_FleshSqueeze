param([string]$SourceRoot,[string]$Label='candidate25',[ValidateSet('KK','KKS','Both')][string]$Platform='Both')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$SourceRoot){$SourceRoot=$taskRoot}
$taskCompiler='C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe'
foreach($taskPlatform in $(if($Platform -eq 'Both'){@('KKS','KK')}else{@($Platform)})){
    $taskGame=if($taskPlatform -eq 'KKS'){'D:/APP/KoikatuSunshine'}else{'D:/APP/Koikatus'}
    $taskManaged=Join-Path $taskGame 'CharaStudio_Data/Managed'
    $taskOut=Join-Path $taskRoot "tests/bin/optimization25-$Label-$taskPlatform"
    $taskReport=Join-Path $taskRoot "docs/test-results/optimization25/player-$Label-$taskPlatform"
    New-Item -ItemType Directory -Force -Path $taskOut,$taskReport | Out-Null
    $taskRefs=@('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll') | ForEach-Object {Join-Path $taskManaged $_}
    $taskDefine=@()
    if($taskPlatform -eq 'KK'){
        $taskWeb='D:/Unity/Hub/Editor/5.6.2f1/Editor/Data/Mono/lib/mono/2.0/System.ServiceModel.Web.dll'
        $taskRefs+=$taskWeb; Copy-Item -LiteralPath $taskWeb -Destination $taskOut; $taskDefine=@('/define:KK')
        $taskMono=Join-Path $taskGame 'CharaStudio_Data/Mono/mono.dll';$taskConfig=Join-Path $taskGame 'CharaStudio_Data/Mono/etc';$taskVersion='v2.0.50727'
    }else{$taskMono=Join-Path $taskGame 'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll';$taskConfig=Join-Path $taskGame 'MonoBleedingEdge/etc';$taskVersion='v4.0.30319'}
    $taskSources=@();foreach($taskPart in @('Core','Geometry')){$taskSources+=@(Get-ChildItem -LiteralPath (Join-Path $SourceRoot "src/$taskPart") -Filter '*.cs' | ForEach-Object FullName)}
    $taskSources+=Join-Path $SourceRoot 'tests/GlobalShellTests.cs'
    $taskSources+=Join-Path $taskRoot 'tests/mono/OptimizationBenchmark.cs'
    $taskProbe=Join-Path $taskOut 'OptimizationTests.exe';$taskHost=Join-Path $taskOut 'ShellMonoHost.exe'
    & $taskCompiler /nologo /noconfig /nostdlib+ /langversion:7.3 /optimize+ /target:exe "/out:$taskProbe" @taskDefine @($taskRefs | ForEach-Object {"/reference:$_"}) @taskSources
    if($LASTEXITCODE -ne 0){throw 'Optimization probe compile failed'}
    & $taskCompiler /nologo /platform:x64 /target:exe "/out:$taskHost" (Join-Path $taskRoot 'tests/mono/ShellMonoHost.cs')
    if($LASTEXITCODE -ne 0){throw 'Optimization host compile failed'}
    $taskSources | ForEach-Object {[pscustomobject]@{Path=$_;SHA256=(Get-FileHash -LiteralPath $_).Hash}} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskReport 'sources.json')
    $taskPrevious=$env:FLESHSQUEEZE_SHELL_REPORT
    try{$env:FLESHSQUEEZE_SHELL_REPORT=$taskReport; & $taskHost $taskMono $taskManaged $taskConfig $taskProbe $taskOut $taskVersion | Set-Content -LiteralPath (Join-Path $taskReport 'benchmark.log');$taskExit=$LASTEXITCODE}finally{$env:FLESHSQUEEZE_SHELL_REPORT=$taskPrevious}
    if($taskExit -ne 0){throw "$taskPlatform optimization benchmark failed"}
    Get-Content -LiteralPath (Join-Path $taskReport 'player.txt')
}
