param([Parameter(Mandatory)][ValidatePattern('^measure-[0-9]+$')][string]$Run)
. "$PSScriptRoot/environment.ps1"
Set-Location -LiteralPath $PSScriptRoot
$dir="$PSScriptRoot/$Run"
New-Item -ItemType Directory -Path $dir | Out-Null
if ((node -v) -notmatch '^v24\.') { throw 'Node 24 が必要です' }
function Invoke-FishTrial([string]$name,[string[]]$arguments) {
    $log="$dir/$name.log"
    "node $arguments $([DateTimeOffset]::Now.ToString('o'))" | Set-Content $log
    & node @arguments 2>&1 | Tee-Object -FilePath $log -Append
    $code=$LASTEXITCODE
    "exit=$code" | Add-Content $log
    if ($code) { throw "$name ($code)" }
}
Invoke-FishTrial check @('node/check.mjs')
Invoke-FishTrial sizes @('node/sizes.mjs',"$Run/sizes.json")
Invoke-FishTrial verify @('node/run.mjs','verify',"$Run/verify.json")
foreach ($round in 1..3) {
    foreach ($mode in 'js','wasm') {
        Invoke-FishTrial "$mode-$round" @('node/run.mjs',$mode,"$Run/$mode-$round.json")
    }
}
Invoke-FishTrial summary @('node/summary.mjs',$Run)
