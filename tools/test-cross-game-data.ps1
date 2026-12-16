param([switch]$SkipBuild)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskReport=Join-Path $taskRoot 'docs/test-results/cross-game-data.txt'
Set-Content -LiteralPath $taskReport -Value 'PENDING current KK/KKS shared payload exchange'
function Get-PayloadHash([string]$Path) {
    $taskBytes=[IO.File]::ReadAllBytes($Path)
    if($taskBytes.Length -lt 4 -or [Text.Encoding]::ASCII.GetString($taskBytes,0,4) -ne 'FSQ1'){throw 'Unexpected payload envelope'}
    $taskInput=New-Object IO.MemoryStream(,$taskBytes)
    $taskInput.Position=4
    $taskZip=New-Object IO.Compression.GZipStream($taskInput,[IO.Compression.CompressionMode]::Decompress)
    $taskOutput=New-Object IO.MemoryStream
    $taskSha=[Security.Cryptography.SHA256]::Create()
    try {
        $taskZip.CopyTo($taskOutput)
        return [BitConverter]::ToString($taskSha.ComputeHash($taskOutput.ToArray())).Replace('-','')
    } finally {$taskSha.Dispose();$taskOutput.Dispose();$taskZip.Dispose();$taskInput.Dispose()}
}
try {
    if(!$SkipBuild){
        & (Join-Path $PSScriptRoot 'build-kks.ps1') -PersistenceTests | Out-Null
        & (Join-Path $PSScriptRoot 'build-kk.ps1') -PersistenceTests | Out-Null
    }
    $taskFixtures=Join-Path $taskRoot 'docs/test-results/cross-data'
    New-Item -ItemType Directory -Force -Path $taskFixtures | Out-Null
    $taskExe=@{KKS=(Join-Path $taskRoot 'tests/bin/kks/KksPersistenceTests.exe');KK=(Join-Path $taskRoot 'tests/bin/kk/KkPersistenceTests.exe')}
    $taskGame=@{KKS='D:/APP/KoikatuSunshine';KK='D:/APP/Koikatus'}
    $taskLines=New-Object 'Collections.Generic.List[string]'
    $taskLines.Add('PASS KK/KKS current schema 3 shared payload exchange')
    foreach($taskWriter in @('KKS','KK')){
        $taskReader=if($taskWriter -eq 'KK'){'KKS'}else{'KK'}
        $taskStart=Join-Path $taskFixtures ($taskWriter.ToLowerInvariant()+'-start.fsq')
        $taskMiddle=Join-Path $taskFixtures ($taskWriter.ToLowerInvariant()+'-via-'+$taskReader.ToLowerInvariant()+'.fsq')
        $taskEnd=Join-Path $taskFixtures ($taskWriter.ToLowerInvariant()+'-returned.fsq')
        $taskOutput=& $taskExe[$taskWriter] $taskGame[$taskWriter] --write $taskStart
        if($LASTEXITCODE -ne 0){throw "Writer tests failed: $taskWriter"}
        $taskLines.Add(($taskOutput -join [Environment]::NewLine))
        $taskOutput=& $taskExe[$taskReader] $taskGame[$taskReader] --read $taskStart --write $taskMiddle
        if($LASTEXITCODE -ne 0){throw "Reader tests failed: $taskWriter -> $taskReader"}
        $taskLines.Add(($taskOutput -join [Environment]::NewLine))
        $taskOutput=& $taskExe[$taskWriter] $taskGame[$taskWriter] --read $taskMiddle --write $taskEnd
        if($LASTEXITCODE -ne 0){throw "Return reader tests failed: $taskReader -> $taskWriter"}
        $taskLines.Add(($taskOutput -join [Environment]::NewLine))
        $taskHash=Get-PayloadHash $taskStart
        if((Get-PayloadHash $taskMiddle) -ne $taskHash -or (Get-PayloadHash $taskEnd) -ne $taskHash){throw "Roundtrip changed uncompressed payload bytes: $taskWriter"}
        $taskLines.Add("$taskWriter -> $taskReader -> $taskWriter exact uncompressed JSON SHA256 $taskHash")
        foreach($taskPayload in @($taskStart,$taskMiddle,$taskEnd)){$taskLines.Add([IO.Path]::GetFileName($taskPayload)+' envelope SHA256 '+(Get-FileHash -LiteralPath $taskPayload).Hash)}
    }
    $taskLines.Add('Verified target corrective smoothing, source groups and independent member masks, shared material marker/backups and explicit integration mode, follow/ownership policies, saved parameters, identity/coordinate semantics, basis/blendshape paired bakes, weld settings and signed-zero metadata. Native replay and actual game callbacks have separate reports.')
    $taskLines.Add('The .NET 2.0 and 4.x compression implementations can emit different deflate bytes. The JSON payload is compared byte-for-byte by SHA256 after decompression; no numeric tolerance or field dropping is allowed.')
    $taskLines | Set-Content -LiteralPath $taskReport -Encoding UTF8
    $taskLines
} catch {
    Set-Content -LiteralPath $taskReport -Value ('FAIL current payload exchange: '+$_.Exception.Message)
    throw
}
