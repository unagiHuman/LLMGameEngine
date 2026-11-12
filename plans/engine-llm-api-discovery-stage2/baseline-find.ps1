#Requires -Version 7
$ErrorActionPreference='Stop';$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $root 'artifacts/api-discovery-sdk';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage2';[IO.Directory]::CreateDirectory($out)|Out-Null
$results=@();foreach($case in @(@('type','-Type','Engine.Rendering.ForwardCamera'),@('code','-Code','RENDER_SHADOW_VALUES_LAYOUT'),@('freeword','-Type','camera'),@('member','-Member','Capture'))){
 $args=@('-NoProfile','-File',"$sdk/find-api.ps1",$case[1],$case[2],'-Limit','4','-MaxMembers','10','-Json');$watch=[Diagnostics.Stopwatch]::StartNew();$p=Start-Process -WindowStyle Hidden -PassThru -FilePath pwsh -ArgumentList $args -RedirectStandardOutput "$out/baseline2-$($case[0]).json" -RedirectStandardError "$out/baseline2-$($case[0]).err.log";$peak=0L
 while(-not $p.HasExited){$p.Refresh();if(-not $p.HasExited){$peak=[Math]::Max($peak,$p.PeakWorkingSet64)};Start-Sleep -Milliseconds 250};$watch.Stop()
 $results+=@{name=$case[0];seconds=$watch.Elapsed.TotalSeconds;peakWorkingSetBytes=$peak;exitCode=$p.ExitCode};if($p.ExitCode){throw "Find API failed: $($case[0])"}
}
$results|ConvertTo-Json -Depth 5|Set-Content -Encoding utf8 "$out/baseline2-find-results.json"
