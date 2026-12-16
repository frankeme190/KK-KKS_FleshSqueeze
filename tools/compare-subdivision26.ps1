$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskReport=Join-Path $taskRoot 'docs/test-results/subdivision26'
$taskOld=@(Import-Csv -LiteralPath (Join-Path $taskReport 'baseline25/performance.csv'))
$taskNew=@(Import-Csv -LiteralPath (Join-Path $taskReport 'candidate26-final-async/performance.csv'))
$taskDefault=@(Import-Csv -LiteralPath (Join-Path $taskReport 'candidate26-default-history/performance.csv'))
foreach($taskLabel in @('candidate26-final-async','candidate26-default-history')){
    if((Get-Content -LiteralPath (Join-Path $taskReport "$taskLabel/performance.txt") -Raw) -cnotmatch '^PASS '){throw 'Native benchmark not passed'}
    foreach($taskInput in Get-Content -LiteralPath (Join-Path $taskReport "$taskLabel/sources.json") -Raw | ConvertFrom-Json){
        if((Get-FileHash -LiteralPath $taskInput.Path).Hash -ne $taskInput.SHA256){throw "Benchmark source changed: $($taskInput.Path)"}
    }
}
$taskRows=@()
foreach($taskLevel in 1..3){
    $taskA=@($taskOld | Where-Object {$_.kind -eq 'candidate' -and [int]$_.level -eq $taskLevel})[0]
    $taskB=@($taskNew | Where-Object {$_.kind -eq 'candidate' -and [int]$_.level -eq $taskLevel})[0]
    if($taskA.signature -ne $taskB.signature -or $taskA.output_faces -ne $taskB.output_faces -or $taskA.output_vertices -ne $taskB.output_vertices){throw 'Same-density legacy comparison changed output'}
    $taskRows+=[pscustomobject]@{LegacyLevel=$taskLevel;Vertices=[int]$taskA.output_vertices;Faces=[int]$taskA.output_faces;BeforeMs=[double]$taskA.total_ms;AfterMs=[double]$taskB.total_ms;ReductionPercent=100*(1-[double]$taskB.total_ms/[double]$taskA.total_ms);BeforeMainMs=[double]$taskA.main_ms;AfterMainMs=[double]$taskB.main_ms;BeforePeakMs=[double]$taskA.peak_slice_ms;AfterPeakMs=[double]$taskB.peak_slice_ms;Signature=$taskB.signature}
    $taskCutA=@($taskNew | Where-Object {$_.kind -eq 'cuts' -and [int]$_.level -eq $taskLevel})[0]
    $taskCutB=@($taskDefault | Where-Object {$_.kind -eq 'cuts' -and [int]$_.level -eq $taskLevel})[0]
    if($taskCutA.signature -ne $taskCutB.signature){throw 'New cut signature differs under default budget'}
}
$taskWarmOld=($taskOld | Where-Object {$_.kind -eq 'scan' -and [int]$_.iteration -gt 0} | Measure-Object total_ms -Average).Average
$taskWarmNew=($taskNew | Where-Object {$_.kind -eq 'scan' -and [int]$_.iteration -gt 0} | Measure-Object total_ms -Average).Average
@{LegacySameOutput=$taskRows;CatalogWarmBeforeMs=$taskWarmOld;CatalogWarmAfterMs=$taskWarmNew;NewCutsDefaultBudget=$taskDefault;HistoryBudgetBytes=268435456;GamesUnmodified=$true;InGameAcceptance='pending'} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskReport 'comparison.json') -Encoding utf8
@('PASS identical legacy output signatures at all three recursive densities; new 1/2/3 cuts match exact signatures with default 256 MiB history and commit/first-live-solve/undo/redo.',('Warm catalog mean before '+$taskWarmOld+' ms; after '+$taskWarmNew+' ms.'),'Measured isolated Unity2019 fixtures; candidate timings include async waiting; peak main-thread slices measured separately. No in-game FPS or freeze-resolution claim.') | Set-Content -LiteralPath (Join-Path $taskReport 'comparison.txt') -Encoding utf8
Get-Content -LiteralPath (Join-Path $taskReport 'comparison.txt')
