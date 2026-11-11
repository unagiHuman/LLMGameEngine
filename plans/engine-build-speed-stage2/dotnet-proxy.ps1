#Requires -Version 7
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$real='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine-iteration/.tools/dotnet/dotnet.exe'
$log='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2/new-dotnet-invocations.jsonl'
$forward=[Collections.Generic.List[string]]::new()
for($i=0;$i -lt $args.Count;$i++){ $x=[string]$args[$i];if($x -match '^-(p|m|nr):$' -and $i+1 -lt $args.Count){$i++;$x += [string]$args[$i]};$forward.Add($x) }
$start=[DateTime]::UtcNow;$sw=[Diagnostics.Stopwatch]::StartNew(); & $real @forward;$code=$LASTEXITCODE;$sw.Stop()
[ordered]@{startUtc=$start.ToString('o');endUtc=[DateTime]::UtcNow.ToString('o');seconds=$sw.Elapsed.TotalSeconds;arguments=@($forward);exitCode=$code}|ConvertTo-Json -Compress|Add-Content -LiteralPath $log -Encoding utf8
exit $code
