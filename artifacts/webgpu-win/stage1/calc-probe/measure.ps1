#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Path $OutputDirectory).FullName
$win=Join-Path $PSScriptRoot 'bin/Release/net10.0/win-x64/Calc.dll'
$wasm=Join-Path $PSScriptRoot 'run.cjs'
function Get-ActivitySample {
    $snapshot=[ordered]@{time=[DateTimeOffset]::Now.ToString('o')}
    foreach($name in 'dotnet','codex','node'){
        $processes=@(Get-Process -Name $name -ErrorAction SilentlyContinue | Sort-Object Id)
        $snapshot[$name]=[ordered]@{count=$processes.Count;processes=@(
            foreach($p in $processes){[ordered]@{id=$p.Id;cpuSeconds=$p.CPU;workingSet=$p.WorkingSet64}}
        )}
    }
    return $snapshot
}
$results=foreach($round in 1..3){
    foreach($target in 'win','wasm'){
        $out=Join-Path $dir "$round-$target.json"
        $before=Get-ActivitySample
        if($target -eq 'win'){& dotnet $win > $out 2> "$out.err.log"}
        else{& node $wasm > $out 2> "$out.err.log"}
        $rc=$LASTEXITCODE
        $after=Get-ActivitySample
        [ordered]@{round=$round;target=$target;before=$before;after=$after;exitCode=$rc}
        if($rc -ne 0){throw "Failed $out"}
    }
}
$results|ConvertTo-Json -Depth 8|Set-Content "$dir/processes.json"
$winTrace=Get-Content "$PSScriptRoot/trace-win.json" -Raw|ConvertFrom-Json
$wasmTrace=Get-Content "$PSScriptRoot/trace-wasm.json" -Raw|ConvertFrom-Json
$rows=foreach($r in $results){
    $observation=Get-Content "$dir/$($r.round)-$($r.target).json" -Raw |ConvertFrom-Json
    foreach($scene in 'swarm','cube'){
        $s=$observation.$scene
        if(!$s.sha256 -or $s.threads -ne 1 -or $s.rawTicks.Count -ne $s.ticks){throw "Invalid sample $scene"}
        $n=if($scene -eq 'swarm'){64}else{128}
        $traceOK=$winTrace.$scene.trace.Count -eq $n -and $wasmTrace.$scene.trace.Count -eq $n
        for($i=0;$i -lt $n;$i++){
            if($winTrace.$scene.trace[$i] -cne $wasmTrace.$scene.trace[$i]){throw "$scene differs at $($i+1)"}
        }
        if(!$traceOK -or $s.ticks -ne $n -or $s.sha256 -cne $winTrace.$scene.trace[-1]){throw "Hash mismatch $scene"}
        [pscustomobject]@{round=$r.round;target=$r.target;scene=$scene;ticks=$n;threads=$s.threads;
            medianUs=$s.medianUs;p95Us=$s.p95Us;maxUs=$s.maxUs;hash=$s.sha256}
    }
}
$rows|ConvertTo-Json -Depth 4|Set-Content "$dir/summary.json"
$rows | Format-Table round,target,scene,ticks,threads,medianUs,p95Us,maxUs
