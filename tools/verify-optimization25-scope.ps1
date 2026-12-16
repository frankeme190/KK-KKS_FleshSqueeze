param([string]$ReferenceRoot)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
if(!$ReferenceRoot){$ReferenceRoot=Join-Path $taskRoot 'docs/evidence/optimization25/reference-preview24-20261005-165345'}
$taskReference=(Resolve-Path -LiteralPath $ReferenceRoot).Path
$taskAllowed=@(
    'src/AssemblyInfo.cs','src/Core/DocumentCopy.cs','src/Core/FollowMaterials.cs',
    'src/Core/FollowSettings.cs','src/Core/ParameterEdits.cs','src/Core/ShellSettings.cs',
    'src/Geometry/FollowAttachment.cs','src/Geometry/GlobalShell.cs',
    'src/Geometry/GlobalShellMaterial.cs','src/Geometry/GlobalShellSafety.cs',
    'src/Geometry/GlobalShellSolve.cs','src/Geometry/ShellLinearSystem.cs',
    'src/Runtime/FollowRuntime.cs','src/Runtime/MeshData.cs','src/Runtime/MeshHandle.cs',
    'src/Runtime/MeshInterop.cs','src/Runtime/StaticEvaluation.cs',
    'src/UI/EditorActions.cs','src/UI/EditorTabs.cs',
    'compat/KKS_JigglePhysics/src/JiggleAssemblyInfo.cs',
    'compat/KKS_JigglePhysics/src/JiggleFleshSqueezeCompatibility.cs',
    'compat/KKS_JigglePhysics/src/JigglePhysicsPlugin.cs',
    'compat/KKS_JigglePhysics/src/JiggleRendererBinding.cs')
$taskRows=@()
foreach($taskFolder in @('src','compat/KKS_JigglePhysics/src','assets')){
    $taskReferencePrefix=[IO.Path]::GetFullPath((Join-Path $taskReference $taskFolder)).TrimEnd('\','/')+'\'
    $taskCurrentPrefix=[IO.Path]::GetFullPath((Join-Path $taskRoot $taskFolder)).TrimEnd('\','/')+'\'
    $taskNames=@{}
    foreach($taskPrefix in @($taskReferencePrefix,$taskCurrentPrefix)){
        Get-ChildItem -LiteralPath $taskPrefix -Recurse -File | Where-Object {$_.Extension -in @('.cs','.shader','.compute','.hlsl')} | ForEach-Object {$taskNames[$_.FullName.Substring($taskPrefix.Length)]=$true}
    }
    foreach($taskName in $taskNames.Keys | Sort-Object){
        $taskRelative=($taskFolder+'/'+$taskName).Replace('\','/')
        $taskBefore=Join-Path $taskReference $taskRelative
        $taskAfter=Join-Path $taskRoot $taskRelative
        if(!(Test-Path -LiteralPath $taskAfter)){throw "Production file removed: $taskRelative"}
        $taskOldHash=if(Test-Path -LiteralPath $taskBefore){(Get-FileHash -LiteralPath $taskBefore).Hash}else{$null}
        $taskHash=(Get-FileHash -LiteralPath $taskAfter).Hash
        $taskChanged=$taskOldHash -ne $taskHash
        if($taskChanged -and $taskAllowed -cnotcontains $taskRelative){throw "Unreviewed production change: $taskRelative"}
        $taskRows+=[pscustomobject]@{Path=$taskRelative;Before=$taskOldHash;After=$taskHash;Changed=$taskChanged}
    }
}
$taskInstalled=Get-Content -LiteralPath (Join-Path $taskReference 'installed-manifest.json') -Raw | ConvertFrom-Json
foreach($taskItem in $taskInstalled){
    if((Get-FileHash -LiteralPath $taskItem.File).Hash -ne $taskItem.SHA256 -or (Get-FileHash -LiteralPath $taskItem.Backup).Hash -ne $taskItem.SHA256){throw "Installed/reference file changed: $($taskItem.File)"}
}
$taskReportRoot=Join-Path $taskRoot 'docs/test-results/optimization25'
@{Reference=$taskReference;ProductionFiles=$taskRows;InstalledFilesUnchanged=$taskInstalled;Installed=$false} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskReportRoot 'scope.json') -Encoding UTF8
$taskLines=@('PASS source scope and retained game files against complete preview.24 release backup.',
    'Body solver, Legacy FollowGraph, shader/compute assets, and all unlisted Jiggle physics/collision/FastRig files are byte-identical.',
    'Allowed source changes include intentional Global Shell material weighting and shared material ownership; output equivalence is checked separately by native/player fixtures.',
    ('Checked production files: '+$taskRows.Count+'; changed/new: '+@($taskRows | Where-Object Changed).Count),
    ('Verified untouched installed files and corresponding backups: '+$taskInstalled.Count),
    'No actual game installation. Complete hashes in scope.json.')
$taskLines | Set-Content -LiteralPath (Join-Path $taskReportRoot 'scope.txt') -Encoding UTF8
$taskLines
