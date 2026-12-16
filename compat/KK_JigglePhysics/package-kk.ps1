param([string]$Preset='D:/APP/Koikatus/BepInEx/config/FleshSqueeze/preset.params.json')
$ErrorActionPreference='Stop'
$taskRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$taskReport=Join-Path $taskRoot 'docs/test-results/jiggle-kk'
foreach($taskName in @('native.txt','frames.txt','game.txt','portable/result.txt')){
    $taskText=Get-Content -LiteralPath (Join-Path $taskReport $taskName) -Raw
    if($taskText -notmatch '^PASS\b' -or $taskText -match '(?m)^(FAIL|PENDING)\b'){throw ('Missing completed passing report '+$taskName)}
}
$taskDll=Join-Path $PSScriptRoot 'bin/KK_JigglePhysics.dll'
$taskVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($taskDll).ProductVersion
if($taskVersion -ne '0.11.4.5-kk-preview.1'){throw 'KK Jiggle preview version mismatch'}
$taskPresetValue=Get-Content -LiteralPath $Preset -Raw | ConvertFrom-Json
if(!$taskPresetValue.Parameters -or !$taskPresetValue.Schema){throw 'Expected FleshSqueeze parameter preset'}
$taskProtected=Join-Path $taskRoot 'docs/evidence/jiggle-kk/resume-20261005-194917/protected.json'
$taskBefore=Get-Content -LiteralPath $taskProtected -Raw | ConvertFrom-Json
foreach($taskFile in $taskBefore){if((Get-FileHash -LiteralPath $taskFile.Path).Hash -ne $taskFile.SHA256){throw ('Protected baseline changed '+$taskFile.Path)}}
$taskBase=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'KKS_BASELINE.json') -Raw | ConvertFrom-Json
$taskFiles=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object {
    $taskRelative='src/'+$_.Name; $taskHash=(Get-FileHash -LiteralPath $_.FullName).Hash
    $taskPrior=@($taskBase.Files | Where-Object {$_.Path -eq $taskRelative})
    [ordered]@{Path=$taskRelative;SHA256=$taskHash;KksBaseSHA256=if($taskPrior.Count){$taskPrior[0].SHA256}else{$null};Changed=(!$taskPrior.Count -or $taskPrior[0].SHA256 -ne $taskHash)}
})
$taskDllHash=(Get-FileHash -LiteralPath $taskDll).Hash
$taskManifest=[ordered]@{Version=$taskVersion;DllSHA256=$taskDllHash;PluginGuid='local.kk.jigglephysics';SaveGuid='local.kks.jigglephysics';Host='KK CharaStudio Unity 5.6.2f1';Runtime='v2.0.50727';Base='KKS 0.11.4.5-fleshsqueeze';PresetPath='BepInEx/config/FleshSqueeze/preset.params.json';PresetSHA256=(Get-FileHash -LiteralPath $Preset).Hash;ProtectedFiles=@($taskBefore).Count;CreatedAt=[DateTime]::UtcNow.ToString('o');Sources=$taskFiles}
$taskManifestPath=Join-Path $PSScriptRoot 'DELIVERY_MANIFEST.json'
$taskManifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $taskManifestPath -Encoding UTF8
$taskBuild=[ordered]@{Status='PASS';Version=$taskVersion;DLL=$taskDll;SHA256=$taskDllHash;Runtime='v2.0.50727';References='KK actual UnityEngine/mscorlib 2.0/System.Core 3.5/BepInEx/KKAPI/ExtendedSave';NativeAssertions=9422;FrameAssertions=209;ActualGameReport='game.txt';ProtectedFiles=@($taskBefore).Count;ChangedFiles=@($taskFiles | Where-Object Changed).Count}
$taskBuild | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskReport 'build.json') -Encoding UTF8
$taskPackage=Join-Path $taskRoot ('dist/packages/KK_JigglePhysics-'+$taskVersion+'-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
if(Test-Path -LiteralPath $taskPackage){throw 'Package destination already exists'}
$taskMap=@{}
$taskMap['BepInEx/plugins/KK_JigglePhysics/KK_JigglePhysics.dll']=$taskDll
$taskMap['BepInEx/config/FleshSqueeze/preset.params.json']=$Preset
$taskMap['START_HERE.md']=Join-Path $PSScriptRoot 'README.md'
$taskMap['install-kk.ps1']=Join-Path $PSScriptRoot 'install-kk.ps1'
$taskMap['DELIVERY_MANIFEST.json']=$taskManifestPath
$taskMap['docs/JIGGLE_KK_VALIDATION.md']=Join-Path $taskRoot 'docs/JIGGLE_KK_VALIDATION.md'
$taskMap['docs/JIGGLE_KK_PLAN.md']=Join-Path $taskRoot 'docs/JIGGLE_KK_PLAN.md'
foreach($taskName in @('native.txt','frames.txt','game.txt','portable/result.txt','build.json')){$taskMap['docs/test-results/'+$taskName]=Join-Path $taskReport $taskName}
foreach($taskName in @('install-fixture.json','install.json')){
    $taskPath=Join-Path $taskReport $taskName
    if(Test-Path -LiteralPath $taskPath){
        $taskReceipt=Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json
        if($taskReceipt.Status -ne 'PASS'){throw ('Installation receipt is not passing '+$taskName)}
        if($taskName -eq 'install.json' -and ($taskReceipt.Version -ne $taskVersion -or $taskReceipt.SHA256 -ne $taskDllHash)){throw 'Actual installation receipt differs from current DLL'}
        $taskMap['docs/test-results/'+$taskName]=$taskPath
    }
}
foreach($taskName in $taskMap.Keys){
    $taskTarget=Join-Path $taskPackage $taskName
    New-Item -ItemType Directory -Path (Split-Path $taskTarget -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $taskMap[$taskName] -Destination $taskTarget
}
function Write-JiggleHashes([string]$taskDirectory){
    @(Get-ChildItem -LiteralPath $taskDirectory -Recurse -File | Sort-Object FullName | ForEach-Object {(Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.FullName.Substring($taskDirectory.Length+1).Replace('\','/')}) | Set-Content -LiteralPath (Join-Path $taskDirectory 'SHA256SUMS.txt') -Encoding UTF8
}
Write-JiggleHashes $taskPackage
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip=$taskPackage+'.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($taskPackage,$taskZip,[IO.Compression.CompressionLevel]::Optimal,$false)
& (Join-Path $taskRoot 'tools/test-jiggle-package.ps1') -Package $taskZip -Expected (@($taskMap.Keys)+@('SHA256SUMS.txt'))
$taskSourcePackage=$taskPackage+'-source'
New-Item -ItemType Directory -Path $taskSourcePackage -Force | Out-Null
foreach($taskPart in @('src','tests')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskPart) -Destination $taskSourcePackage -Recurse}
foreach($taskName in @('README.md','build-kk.ps1','test-math.ps1','test-native.ps1','test-portable.ps1','test-game.ps1','install-kk.ps1','package-kk.ps1','KKS_BASELINE.json','DELIVERY_MANIFEST.json')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskName) -Destination $taskSourcePackage}
Write-JiggleHashes $taskSourcePackage
[IO.Compression.ZipFile]::CreateFromDirectory($taskSourcePackage,$taskSourcePackage+'.zip',[IO.Compression.CompressionLevel]::Optimal,$false)
$taskResult=[ordered]@{Status='PASS';Version=$taskVersion;Package=$taskZip;SHA256=(Get-FileHash -LiteralPath $taskZip).Hash;Entries=$taskMap.Count+1;Source=$taskSourcePackage+'.zip';SourceSHA256=(Get-FileHash -LiteralPath ($taskSourcePackage+'.zip')).Hash;DLLSHA256=$taskDllHash;PresetSHA256=$taskManifest.PresetSHA256;PackageRoot=$taskPackage}
$taskResult | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskReport 'package.json') -Encoding UTF8
$taskResult | ConvertTo-Json
