param(
    [string]$GameRoot = "D:\APP\Koikatus"
)

$ErrorActionPreference = "Stop"
$projectRoot = $PSScriptRoot
$testDir = Join-Path $projectRoot "tests"
$binDir = Join-Path $projectRoot "bin\tests"
$testExe = Join-Path $binDir "JiggleMathTests.exe"
$referenceCsv = Join-Path $binDir "blender-reference.csv"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

New-Item -ItemType Directory -Force -Path $binDir | Out-Null

& python (Join-Path $testDir "blender_reference.py") $referenceCsv
if ($LASTEXITCODE -ne 0) {
    throw "Blender reference generation failed with exit code $LASTEXITCODE"
}

& $csc "/target:exe" "/optimize+" "/nowarn:0649" "/out:$testExe" `
    (Join-Path $testDir "UnityMathStub.cs") `
    (Join-Path $testDir "UnityOptimizationStub.cs") `
    (Join-Path $projectRoot "src\JiggleData.cs") `
    (Join-Path $projectRoot "src\JigglePersistenceJson.cs") `
    (Join-Path $projectRoot "src\JiggleBonePresetManager.cs") `
    (Join-Path $projectRoot "src\JiggleMatrixUtil.cs") `
    (Join-Path $projectRoot "src\JiggleMath.cs") `
    (Join-Path $projectRoot "src\JiggleLegacyMath.cs") `
    (Join-Path $projectRoot "src\JigglePostSkinMath.cs") `
    (Join-Path $projectRoot "src\JiggleTopology.cs") `
    (Join-Path $projectRoot "src\JiggleSubdivision.cs") `
    (Join-Path $projectRoot "src\JiggleTransformPath.cs") `
    (Join-Path $projectRoot "src\JiggleWeightSmoothing.cs") `
    (Join-Path $projectRoot "src\JiggleWind.cs") `
    (Join-Path $projectRoot "src\JiggleBlenderFrameClock.cs") `
    (Join-Path $projectRoot "src\JiggleRigStability.cs") `
    (Join-Path $projectRoot "src\JiggleAnimatedPoseSnapshot.cs") `
    (Join-Path $projectRoot "src\JiggleBoneGeometry.cs") `
    (Join-Path $projectRoot "src\JiggleCollisionMath.cs") `
    (Join-Path $projectRoot "src\JiggleCollisionGeometry.cs") `
    (Join-Path $projectRoot "src\JiggleCollisionSample.cs") `
    (Join-Path $projectRoot "src\JiggleRendererVisibility.cs") `
    (Join-Path $projectRoot "src\JiggleFastRig.cs") `
    (Join-Path $testDir "JiggleOptimizationTests.cs") `
    (Join-Path $testDir "JiggleMathTests.cs")
if ($LASTEXITCODE -ne 0) {
    throw "Math test compilation failed with exit code $LASTEXITCODE"
}

& $testExe $referenceCsv
if ($LASTEXITCODE -ne 0) {
    throw "Math tests failed with exit code $LASTEXITCODE"
}
