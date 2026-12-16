$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskOutput=& 'C:\Program Files\dotnet\dotnet.exe' run --project (Join-Path $taskRoot 'tests\FleshSqueeze.Tests.csproj') --configuration Release
$taskExitCode=$LASTEXITCODE
$taskOutput | Set-Content -LiteralPath (Join-Path $taskRoot 'docs\test-results\core.txt') -Encoding UTF8
Write-Output $taskOutput
if ($taskExitCode -ne 0) { throw 'Core tests failed' }
