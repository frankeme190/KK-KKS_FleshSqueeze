param(
    [string]$KksRoot = "D:\APP\KoikatuSunshine",
    [switch]$NoInstall,
    [switch]$Install
)

$ErrorActionPreference = "Stop"

$projectRoot = $PSScriptRoot
$srcDir = Join-Path $projectRoot "src"
$binDir = Join-Path $projectRoot "bin"
$outDll = Join-Path $binDir "KKS_JigglePhysics.dll"
$installDir = Join-Path $KksRoot "BepInEx\plugins\KKS_JigglePhysics"
$installDll = Join-Path $installDir "KKS_JigglePhysics.dll"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (!(Test-Path -LiteralPath $csc)) {
    $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (!(Test-Path -LiteralPath $csc)) {
    throw "Could not find csc.exe"
}

New-Item -ItemType Directory -Force -Path $binDir | Out-Null
$managed = Join-Path $KksRoot "CharaStudio_Data\Managed"
$refs = @(
    (Join-Path $KksRoot "BepInEx\core\BepInEx.dll"),
    (Join-Path $KksRoot "BepInEx\core\0Harmony.dll"),
    (Join-Path $KksRoot "BepInEx\plugins\KKSAPI.dll"),
    (Join-Path $KksRoot "BepInEx\plugins\KKS_BepisPlugins\KKS_ExtensibleSaveFormat.dll"),
    (Join-Path $managed "Assembly-CSharp.dll"),
    (Join-Path $managed "Assembly-CSharp-firstpass.dll"),
    (Join-Path $managed "UnityEngine.dll"),
    (Join-Path $managed "UnityEngine.CoreModule.dll"),
    (Join-Path $managed "UnityEngine.AnimationModule.dll"),
    (Join-Path $managed "UnityEngine.IMGUIModule.dll"),
    (Join-Path $managed "UnityEngine.InputLegacyModule.dll"),
    (Join-Path $managed "UnityEngine.JSONSerializeModule.dll"),
    (Join-Path $managed "UnityEngine.PhysicsModule.dll"),
    (Join-Path $managed "UnityEngine.TextRenderingModule.dll"),
    (Join-Path $managed "UnityEngine.UI.dll"),
    (Join-Path $managed "UnityEngine.UIModule.dll")
)

foreach ($ref in $refs) {
    if (!(Test-Path -LiteralPath $ref)) {
        throw "Missing reference: $ref"
    }
}

$sources = Get-ChildItem -LiteralPath $srcDir -Filter *.cs | Sort-Object FullName | ForEach-Object { $_.FullName }
$args = @(
    "/target:library",
    "/optimize+",
    "/debug:pdbonly",
    "/out:$outDll"
)
$args += $refs | ForEach-Object { "/reference:$_" }
$args += $sources

& $csc $args
if ($LASTEXITCODE -ne 0) {
    throw "KKS Jiggle Physics build failed with exit code $LASTEXITCODE"
}

if ($Install -and !$NoInstall) {
    New-Item -ItemType Directory -Force -Path $installDir | Out-Null
    try {
        Copy-Item -LiteralPath $outDll -Destination $installDll -Force
        Write-Host "Built and installed $installDll"
    }
    catch {
        Write-Warning "Built $outDll but could not install it. Close KKS/Studio if the DLL is locked. $($_.Exception.Message)"
    }
}
else {
    Write-Host "Built $outDll"
}
