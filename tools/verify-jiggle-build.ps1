$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskJiggle=Join-Path $taskRoot 'compat/KKS_JigglePhysics'
& (Join-Path $taskJiggle 'build-kks.ps1') -NoInstall
$taskMath=@(& (Join-Path $taskJiggle 'test-math.ps1'))
if($LASTEXITCODE -ne 0 -or ($taskMath -join "`n") -notmatch 'Jiggle Blender Exact math tests passed'){throw 'Jiggle math checks failed'}
$taskDll=Join-Path $taskJiggle 'bin/KKS_JigglePhysics.dll'
$taskVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($taskDll)
if($taskVersion.ProductVersion -ne '0.11.4.5-fleshsqueeze'){throw 'Unexpected compatibility DLL version'}
$taskLines=@('PASS Jiggle actual KKS Studio assembly compilation',('Version '+$taskVersion.ProductVersion),('DLL SHA256 '+(Get-FileHash -LiteralPath $taskDll).Hash))
$taskLines+=@($taskMath | Where-Object {$_ -match 'passed'})
$taskLines+='Scope original Blender math/collision/FastRig regressions; joint native and actual Studio have separate evidence.'
$taskLines | Set-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/jiggle-build.txt') -Encoding UTF8
$taskLines
