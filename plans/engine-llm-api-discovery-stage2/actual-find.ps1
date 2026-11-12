#Requires -Version 7
$ErrorActionPreference='Stop'
$work='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine-iteration'
$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage2'
& node plans/engine-llm-api-discovery-stage2/analyze-codes.cjs > "$out/code-mentions-recheck.json"
if($LASTEXITCODE){exit $LASTEXITCODE}
$a=Get-Content "$out/code-mentions.json" -Raw | ConvertFrom-Json;$b=Get-Content "$out/code-mentions-recheck.json" -Raw | ConvertFrom-Json
if((ConvertTo-Json -InputObject $a -Depth 30 -Compress) -cne (ConvertTo-Json -InputObject $b -Depth 30 -Compress)){throw 'Diagnostic mention ranking changed'}
Write-Output "PASS $($a.ranking.Count) diagnostic mention rankings reproduced"
$results=@();foreach($case in @(@('type','-Type','Engine.Rendering.ForwardCamera'),@('code','-Code','RENDER_SHADOW_VALUES_LAYOUT'),@('freeword','-Type','camera'),@('member','-Member','Capture'))){
 $args=@('-NoProfile','-File',"$sdk/find-api.ps1",$case[1],$case[2],'-Limit','4','-MaxMembers','10','-Json');$watch=[Diagnostics.Stopwatch]::StartNew();$p=Start-Process -WindowStyle Hidden -PassThru -FilePath pwsh -ArgumentList $args -RedirectStandardOutput "$out/actual-$($case[0]).json" -RedirectStandardError "$out/actual-$($case[0]).err.log";$peak=0L
 while(-not $p.HasExited){$p.Refresh();if(-not $p.HasExited){$peak=[Math]::Max($peak,$p.PeakWorkingSet64)};Start-Sleep -Milliseconds 250};$watch.Stop();$results+=@{name=$case[0];seconds=$watch.Elapsed.TotalSeconds;peakWorkingSetBytes=$peak;exitCode=$p.ExitCode};if($p.ExitCode){throw "Find API failed: $($case[0])"}
}
$results|ConvertTo-Json -Depth 5|Set-Content -Encoding utf8 "$out/actual-find-results.json"
