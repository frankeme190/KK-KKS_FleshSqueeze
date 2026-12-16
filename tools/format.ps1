$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
& 'C:\Program Files\dotnet\dotnet.exe' run --project (Join-Path $PSScriptRoot 'format\Format.csproj') --configuration Release -- $taskRoot
if($LASTEXITCODE -ne 0){throw 'Source formatting failed'}
