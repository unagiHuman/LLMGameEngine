. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$game=Join-Path $root 'artifacts/bs3-new';$session=Join-Path $stage 'session-one';$env:ENGINE_BUILD_TIMING='1'
$sample=Join-Path $stage 'session-load.jsonl';$stop=Join-Path $stage 'session-monitor.stop';$log=Join-Path $stage 'session.log'
function Wait-Line($process,[string]$pattern){
  $watch=[Diagnostics.Stopwatch]::StartNew()
  while($watch.Elapsed.TotalSeconds -lt 300){$task=$process.StandardOutput.ReadLineAsync();if(-not $task.Wait(300000)){throw "timeout waiting for $pattern"};$line=$task.Result;if($null -eq $line){throw "process exited while waiting for $pattern"};Add-Content -LiteralPath $log -Value $line;if($line -match $pattern){return $line}}
  throw "timeout waiting for $pattern"
}
function Measure-Update($process,[string]$name){
  $capture=Join-Path $stage "$name.png";$start=[DateTime]::UtcNow;$watch=[Diagnostics.Stopwatch]::StartNew()
  $process.StandardInput.WriteLine((@{command='update';capture=$capture}|ConvertTo-Json -Compress));$line=Wait-Line $process '^GAME_DEV_(RESULT|REJECTED)';$watch.Stop();$end=[DateTime]::UtcNow
  [ordered]@{name=$name;startUtc=$start.ToString('o');endUtc=$end.ToString('o');seconds=$watch.Elapsed.TotalSeconds;lockToken=$token;result=$line}|ConvertTo-Json -Compress|Add-Content -LiteralPath (Join-Path $stage 'session-timings.jsonl')
  if($line -notmatch '^GAME_DEV_RESULT'){throw $line};Write-Host "$name $($watch.Elapsed.TotalSeconds)"
}
With-Gpu 'stage3-session' {
  $monitor=Start-Process pwsh -ArgumentList @('-NoProfile','-File',(Join-Path $stage 'monitor.ps1'),'-Output',$sample,'-OwnerPid',"$PID",'-LockPath',$lock,'-Token',$token,'-StopFile',$stop) -WindowStyle Hidden -PassThru
  $process=$null
  try{
    $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
    foreach($a in @('-NoProfile','-File',(Join-Path $sdk 'dev-game.ps1'),'-Project',$game,'-SessionDirectory',$session,'-Dotnet',$dotnet)){$null=$start.ArgumentList.Add($a)}
    $process=[Diagnostics.Process]::Start($start);$null=Wait-Line $process '^GAME_DEV_READY'
    Measure-Update $process 'baseline'
    $file=Join-Path $game 'SurfaceRecipe.cs';$text=[IO.File]::ReadAllText($file);if(-not $text.Contains('g.Constant(.015f)')){throw 'shader test input mismatch'}
    [IO.File]::WriteAllText($file,$text.Replace('g.Constant(.015f)','g.Constant(.016f)'));Measure-Update $process 'shader-first'
    $text=[IO.File]::ReadAllText($file);[IO.File]::WriteAllText($file,$text.Replace('g.Constant(.016f)','g.Constant(.017f)'));Measure-Update $process 'shader-second'
    $text=[IO.File]::ReadAllText($file);[IO.File]::WriteAllText($file,$text.Replace('CodeVersion="v1"','CodeVersion="v2"'));Measure-Update $process 'logic-restart'
    $process.StandardInput.WriteLine('{"command":"stop"}');$process.StandardInput.Close();if(-not $process.WaitForExit(60000)){throw 'session stop timed out'};if($process.ExitCode -ne 0){throw "session failed $($process.ExitCode)"}
  }finally{if($process -and -not $process.HasExited){$process.StandardInput.WriteLine('{"command":"stop"}');$process.StandardInput.Close();if(-not $process.WaitForExit(60000)){Write-Warning 'host did not stop; GPU lock must remain held';$process.WaitForExit()}};Set-Content -LiteralPath $stop -Value stop;$monitor.WaitForExit(15000)|Out-Null}
}
