$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskReference=Join-Path $taskRoot 'docs/evidence/subdivision26/reference25'
$taskReport=Join-Path $taskRoot 'docs/test-results/subdivision26'
$taskAllowed=@('AssemblyInfo.cs','Core/Records.cs','Editing/MeshEditor.cs','Geometry/AuthorGeometry.cs','Geometry/CutSubdivision.cs','Geometry/EdgeKeyComparer.cs','Geometry/NormalBuffer.cs','Geometry/Subdivision.cs','Geometry/Surface.cs','Runtime/Catalog.cs','Runtime/Engine.cs','Runtime/MeshData.cs','Runtime/MeshHandle.cs','Runtime/SceneWalk.cs','Runtime/UnityMeshApi.cs','UI/EditorSubdivision.cs','UI/EditorTabs.cs','UI/EditorWindow.cs')
$taskNames=@{}
foreach($taskBase in @((Join-Path $taskReference 'src'),(Join-Path $taskRoot 'src'))){
    Get-ChildItem -LiteralPath $taskBase -Recurse -File -Filter '*.cs' | ForEach-Object {$taskNames[[IO.Path]::GetRelativePath($taskBase,$_.FullName).Replace('\','/')]=$true}
}
$taskRows=@()
foreach($taskName in $taskNames.Keys | Sort-Object){
    $taskBefore=Join-Path $taskReference "src/$taskName"; $taskAfter=Join-Path $taskRoot "src/$taskName"
    if(!(Test-Path -LiteralPath $taskAfter)){throw "Production file removed: $taskName"}
    $taskOld=if(Test-Path -LiteralPath $taskBefore){(Get-FileHash -LiteralPath $taskBefore).Hash}else{$null}
    $taskHash=(Get-FileHash -LiteralPath $taskAfter).Hash
    if($taskOld -ne $taskHash -and $taskAllowed -cnotcontains $taskName){throw "Unreviewed change: $taskName"}
    $taskRows+=[pscustomobject]@{Path="src/$taskName";Before=$taskOld;After=$taskHash;Changed=$taskOld -ne $taskHash}
}
foreach($taskItem in Get-Content -LiteralPath (Join-Path $taskReference 'sources.json') -Raw | ConvertFrom-Json){
    if((Get-FileHash -LiteralPath $taskItem.Path).Hash -ne $taskItem.SHA256){throw 'Reference source snapshot changed'}
}
$taskPrevious=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/optimization25/scope.json') -Raw | ConvertFrom-Json
$taskUnchanged=@($taskPrevious.ProductionFiles | Where-Object {$_.Path -like 'compat/KKS_JigglePhysics/src/*' -or $_.Path -like 'assets/*'})
foreach($taskItem in $taskUnchanged){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskItem.Path)).Hash -ne $taskItem.After){throw "Unchanged Jiggle/assets scope violated: $($taskItem.Path)"}}
$taskInstalled=@($taskPrevious.InstalledFilesUnchanged)
foreach($taskItem in $taskInstalled){if((Get-FileHash -LiteralPath $taskItem.File).Hash -ne $taskItem.SHA256){throw "Installed file changed: $($taskItem.File)"}}
$taskJiggle=Join-Path $taskRoot 'compat/KKS_JigglePhysics/bin/KKS_JigglePhysics.dll'
$taskJiggleProof=Get-Content -LiteralPath (Join-Path $taskRoot 'docs/test-results/jiggle-build.txt') -Raw
if($taskJiggleProof -notmatch '(?m)^DLL SHA256 ([0-9A-Fa-f]{64})' -or (Get-FileHash -LiteralPath $taskJiggle).Hash -ne $Matches[1]){throw 'Unchanged Jiggle binary differs from existing build proof'}
@{Reference=$taskReference;ProductionFiles=$taskRows;UnchangedJiggleAssets=$taskUnchanged;InstalledFilesUnchanged=$taskInstalled;Installed=$false} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $taskReport 'scope.json') -Encoding utf8
@('PASS preview.26 source scope and retained actual game files.',('FS changed/new files: '+@($taskRows | Where-Object Changed).Count),('Unchanged Jiggle source and shader/compute assets: '+$taskUnchanged.Count),('Actual installed DLL/assets/dependency files unchanged: '+$taskInstalled.Count),'Body solver, curves, FollowGraph and Global Shell numerical kernels are byte-identical to preview.25. Shared adjacency hash implementation changed; legacy output signatures and original Blender probes verified separately.','Jiggle KK work remains paused; no Jiggle code/build changes or actual game installation.') | Set-Content -LiteralPath (Join-Path $taskReport 'scope.txt') -Encoding utf8
Get-Content -LiteralPath (Join-Path $taskReport 'scope.txt')
