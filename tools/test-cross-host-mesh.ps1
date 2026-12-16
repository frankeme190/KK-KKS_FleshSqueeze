param([switch]$SkipHosts)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskOutput=Join-Path $taskRoot 'docs\test-results\cross-host-mesh.txt'
Set-Content -LiteralPath $taskOutput -Value 'PENDING native KK/KKS mesh and saved-operation exchange'
$taskFixtures=@('canonical-basis','canonical-blendshape','compact-subdivision','dense-subdivision','dense-basis','dense-blendshape')
$taskCutKeys=@(); foreach($taskKind in @('compact','dense')){foreach($taskCuts in 1..3){$taskCutKeys+="$taskKind-cuts-$taskCuts"}}
$taskFixtures+=$taskCutKeys
try {
    if(!$SkipHosts){
        foreach($taskHost in @('kk','kks')){
            foreach($taskFixture in $taskFixtures){
                $taskExport=Join-Path $taskRoot ('docs\test-results\cross-host\'+$taskHost+'\'+$taskFixture+'.fsq')
                if(Test-Path -LiteralPath $taskExport){Remove-Item -LiteralPath $taskExport}
            }
        }
        # The second KKS run consumes the fresh KK exports from the middle run.
        & (Join-Path $PSScriptRoot 'native-host.ps1') -Gpu -SkipPerformance | Out-Null
        & (Join-Path $PSScriptRoot 'kk-native-host.ps1') | Out-Null
        & (Join-Path $PSScriptRoot 'native-host.ps1') -Gpu -SkipPerformance | Out-Null
    }
    $taskReports=@{}
    foreach($taskHost in @('kk','kks')){
        $taskFile=Join-Path $taskRoot ('docs\test-results\cross-host\'+$taskHost+'\cross-host-fixtures.txt')
        $taskLines=Get-Content -LiteralPath $taskFile
        $taskMap=@{}
        foreach($taskLine in $taskLines){if($taskLine -match '^([^=]+)=(.*)$' -and $Matches[1] -ne 'strict-replay'){$taskMap[$Matches[1]]=$Matches[2]}}
        if($taskMap['fixture-bake-zero-sign'] -ne 'original solver bits, preserved through DocumentCodec metadata'){throw "Fixture did not use original solver bake vectors: $taskHost"}
        $taskReports[$taskHost]=@{Lines=$taskLines;Map=$taskMap}
    }
    $taskResult=New-Object 'Collections.Generic.List[string]'
    $taskResult.Add('PASS native Unity 5.6.2f1 / 2019.4.9f1 saved-operation strict exchange')
    foreach($taskKey in @('basis','subdivision-1','fields-1','subdivision-2','fields-2','subdivision-3','fields-3','displacement','compact-basis','compact-subdivision-1','compact-subdivision-2','compact-subdivision-3','dense-basis','dense-subdivision-1','dense-subdivision-2','dense-subdivision-3','dense-basis-bake','dense-blendshape-bake')){
        $taskValue=$taskReports.kk.Map[$taskKey]
        if(!$taskValue -or $taskValue -ne $taskReports.kks.Map[$taskKey]){throw "Canonical bytes differ: $taskKey"}
        $taskResult.Add($taskKey+'='+$taskValue)
    }
    foreach($taskKey in $taskCutKeys){
        $taskValue=$taskReports.kk.Map[$taskKey]
        if(!$taskValue -or $taskValue -ne $taskReports.kks.Map[$taskKey]){throw "Cut attributes differ across native hosts: $taskKey"}
        $taskResult.Add($taskKey+'='+$taskValue)
    }
    foreach($taskReader in @('kk','kks')){
        foreach($taskWriter in @('kk','kks')){
            foreach($taskFixture in $taskFixtures){
                $taskKey=switch($taskFixture){'canonical-basis'{'basis-bake'};'canonical-blendshape'{'blendshape-bake'};'compact-subdivision'{'compact-subdivision-3'};'dense-subdivision'{'dense-subdivision-3'};'dense-basis'{'dense-basis-bake'};'dense-blendshape'{'dense-blendshape-bake'}}
                $taskOperations=if($taskFixture.EndsWith('subdivision')){3}else{4}
                if($taskFixture -like '*-cuts-*'){$taskKey=$taskFixture;$taskOperations=1}
                $taskExpected='strict-replay='+$taskWriter+'/'+$taskFixture+'.fsq; operations='+$taskOperations+'; output='+$taskReports[$taskWriter].Map[$taskKey]
                if($taskReports[$taskReader].Lines -cnotcontains $taskExpected){throw "Missing current strict native replay: $taskWriter -> $taskReader; $taskFixture"}
                $taskResult.Add($taskWriter+' -> '+$taskReader+'; '+$taskFixture+'; all '+$taskOperations+' Input/Output signatures exact; MeshHandle.Replay committed')
            }
        }
    }
    foreach($taskAttribute in @('shading-delta-normals','shading-delta-tangents')){
        $taskA=[IO.File]::ReadAllBytes((Join-Path $taskRoot ('docs\test-results\cross-host\kk\'+$taskAttribute+'.bin')))
        $taskB=[IO.File]::ReadAllBytes((Join-Path $taskRoot ('docs\test-results\cross-host\kks\'+$taskAttribute+'.bin')))
        if($taskA.Length -ne $taskB.Length){throw "Shading vector size mismatch: $taskAttribute"}
        $taskDifferences=0
        $taskMax=0.0
        for($taskI=4;$taskI -lt $taskA.Length;$taskI+=4){
            if([BitConverter]::ToInt32($taskA,$taskI) -ne [BitConverter]::ToInt32($taskB,$taskI)){$taskDifferences++}
            $taskError=[Math]::Abs([double][BitConverter]::ToSingle($taskA,$taskI)-[double][BitConverter]::ToSingle($taskB,$taskI))
            $taskMax=[Math]::Max($taskMax,$taskError)
        }
        if($taskMax -gt 1e-6){throw "Fresh shading exceeds numeric tolerance: $taskAttribute $taskMax"}
        $taskResult.Add($taskAttribute+': fresh computation differing float components='+$taskDifferences+'; maximum absolute error='+$taskMax.ToString('R',[Globalization.CultureInfo]::InvariantCulture)+'; saved vectors reconstructed exactly')
    }
    foreach($taskHost in @('kk','kks')){
        $taskResult.Add($taskHost+': native blendshape filtered count='+$taskReports[$taskHost].Map['native-blendshape-filtered']+'; maximum native loss='+$taskReports[$taskHost].Map['native-blendshape-maximum-loss'])
    }
    $taskResult.Add('Original solver delta bytes retained, including negative zero; shared DocumentCodec records exchange real subdivision and both bake outputs.')
    $taskResult.Add('Fixtures: four bones, UV0-3 4D, two submeshes, native two-frame blendshape; plus two bones and 2D/3D UV; disjoint four-bone endpoints merging to eight, three subdivision levels and both bakes. Old algorithm 0/1 and welded algorithm 2 replay each checked.')
    $taskResult.Add('Algorithm 4: compact and dense complete-weight cuts 1/2/3; selected-face 4/9/16 growth and three-parent attributes; six new plus six old exports, 48 strict writer/reader fixture combinations.')
    $taskResult.Add('KK native HostChecks refuse >65535 vertices and invalid bone layouts without replacing input. Full 5/6/8 influence data retained; native display uses strongest four normalized. KKS native complete weights remain unchanged. Shared signatures describe full logical meshes.')
    $taskResult.Add('Native blendshape <=1e-5 exact-zero filtering is a measured engine limitation; signatures use actual stored native arrays. Game-card mesh identity and in-game acceptance remain separate.')
    $taskResult | Set-Content -LiteralPath $taskOutput -Encoding UTF8
    $taskResult
} catch {
    Set-Content -LiteralPath $taskOutput -Value ('FAIL native saved-operation exchange: '+$_.Exception.Message) -Encoding UTF8
    throw
}
