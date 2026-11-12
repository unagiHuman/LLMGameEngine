#Requires -Version 7
$ErrorActionPreference='Stop'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage2'
$cases=@('verify-sdk','search-parity','outdoor','shadow-example','skeleton','tidal')
$results=@();$failed=$false
foreach($name in $cases){
 $started=(Get-Date).ToString('o');$watch=[Diagnostics.Stopwatch]::StartNew()
 & pwsh -NoProfile -File "plans/engine-llm-api-discovery-stage2/$name.ps1" > "$out/final-$name.out.log" 2> "$out/final-$name.err.log"
 $code=$LASTEXITCODE
 if($name -eq 'shadow-example' -and $code -eq 0){
  $log=Get-Content "$out/final-$name.out.log" -Raw
  if($log -notmatch 'before=bfc5eebea74c919f683a54db058091a5d80069dd1d3500360595ebe7faf53f34 after=b33def402d0a46e024fffedaba7eca6626b2e863606fed6bffe4a05718808282'){$code=1;Add-Content "$out/final-$name.err.log" 'Shadow capture hash mismatch.'}
 }
 $watch.Stop();$results+=@{name=$name;started=$started;seconds=$watch.Elapsed.TotalSeconds;exitCode=$code;gpuLock='held by parent measurement';cpuSamples='final-validation-result.json'}
 Write-Output "END $name seconds=$($watch.Elapsed.TotalSeconds) exit=$code"
 if($code -ne 0){$failed=$true}
}
$results|ConvertTo-Json -Depth 5|Set-Content -Encoding utf8 "$out/final-cases.json"
if($failed){exit 1}
