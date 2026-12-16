$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskReport=Join-Path $taskRoot 'docs\test-results\cross-build.txt'
Set-Content -LiteralPath $taskReport -Value 'PENDING'
$taskLines=New-Object 'Collections.Generic.List[string]'
$taskLines.Add('PASS KK/KKS actual Studio and main-game API compile checks')
foreach($taskPlatform in @('KK','KKS')){
    $taskScript=Join-Path $PSScriptRoot ('build-'+$taskPlatform.ToLowerInvariant()+'.ps1')
    & $taskScript | Out-Null
    & $taskScript -VerifyMainApi | Out-Null
    $taskFile=Join-Path $taskRoot ('dist\'+$taskPlatform+'\'+$taskPlatform+'_FleshSqueeze.dll')
    $taskMain=Join-Path $taskRoot $(if($taskPlatform -eq 'KK'){'tests\bin\kk-main-api\KK_FleshSqueeze.dll'}else{'tests\bin\main-api\KKS_FleshSqueeze.dll'})
    $taskVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($taskFile)
    $taskLines.Add($taskPlatform+' '+$taskVersion.ProductVersion+'; file version '+$taskVersion.FileVersion)
    $taskLines.Add('  Studio SHA256 '+(Get-FileHash -LiteralPath $taskFile).Hash)
    $taskLines.Add('  Main API compile SHA256 '+(Get-FileHash -LiteralPath $taskMain).Hash)
}
$taskLines.Add('Actual native Unity/Mono, data and game acceptance have separate reports.')
$taskLines | Set-Content -LiteralPath $taskReport -Encoding UTF8
$taskLines
