param([Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9-]+$')][string]$Run)
. "$PSScriptRoot/environment.ps1"
$dir="$PSScriptRoot/$Run"
New-Item -ItemType Directory -Path $dir | Out-Null
if ((node -v) -notmatch '^v24\.') { throw 'Node 24 が必要です' }
function Write-HerdProcesses([string]$phase) {
    $snapshot=[ordered]@{run=$name;phase=$phase;time=[DateTimeOffset]::Now.ToString('o')}
    foreach ($tool in 'dotnet','codex','node') {
        $snapshot[$tool]=@(Get-Process -Name $tool -ErrorAction SilentlyContinue | ForEach-Object {
            [ordered]@{id=$_.Id;cpuSeconds=$_.CPU}
        })
    }
    $snapshot|ConvertTo-Json -Depth 5 -Compress|Add-Content "$dir/processes.jsonl"
}

foreach ($count in 30000,70000,100000,0) {
    $case=if ($count) { "stride-$($count/1000)k" } else { 'tour' }
    foreach ($round in 1..3) {
        $save="$env:TEMP/$Run-$round.bin"
        foreach ($runtime in 'win','wasm') {
            $name="$case-$round-$runtime"
            "$name $([DateTimeOffset]::Now.ToString('o'))" | Tee-Object -FilePath "$dir/run.log" -Append
            Write-HerdProcesses before
            try {
                if ($runtime -eq 'win') { $result=& $dn $win $count $save 2>> "$dir/run.log" }
                else { $result=node "$PSScriptRoot/run.cjs" $count $save 2>> "$dir/run.log" }
                $code=$LASTEXITCODE
            } finally { Write-HerdProcesses after }
            $result | Set-Content "$dir/$name.json"
            "$name exit=$code" | Tee-Object -FilePath "$dir/run.log" -Append
            if ($code) { throw $name }
            $data=$result|ConvertFrom-Json
            if ($data.threads -ne 1 -or $data.writeThreads -ne 1 -or ($count -and $data.tick -ne 448)) { throw $name }
        }
    }
}
node "$PSScriptRoot/summary.mjs" $dir 2>&1 | Tee-Object -FilePath "$dir/run.log" -Append
if ($LASTEXITCODE) { throw '照合失敗' }
