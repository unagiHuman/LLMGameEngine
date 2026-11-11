. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$game=Join-Path $root 'artifacts/bs3-new';$session=Join-Path $stage 'scene-session-two';$author=Join-Path $stage 'scene-authoring-two';$env:ENGINE_BUILD_TIMING='1'
New-Item -ItemType Directory -Path $author|Out-Null;foreach($name in @('plan.json','scene.json')){Copy-Item -LiteralPath (Join-Path $stage "session-one/generation-00005/$name") -Destination (Join-Path $author $name)}
$sample=Join-Path $stage 'scene-session-two-load.jsonl';$stop=Join-Path $stage 'scene-session-two-monitor.stop';$log=Join-Path $stage 'scene-session-two.log'
function Wait-Line($p,[string]$pattern){$watch=[Diagnostics.Stopwatch]::StartNew();while($watch.Elapsed.TotalSeconds -lt 300){$task=$p.StandardOutput.ReadLineAsync();if(-not $task.Wait(300000)){throw 'timeout'};$line=$task.Result;if($null -eq $line){throw 'process exited'};Add-Content -LiteralPath $log -Value $line;if($line -match $pattern){return $line}};throw 'timeout'}
function Update($p,[string]$name,[bool]$expectFailure=$false){$start=[DateTime]::UtcNow;$watch=[Diagnostics.Stopwatch]::StartNew();$capture=Join-Path $stage "$name.png";$p.StandardInput.WriteLine((@{command='update';capture=$capture}|ConvertTo-Json -Compress));$line=Wait-Line $p '^GAME_DEV_(RESULT|REJECTED)';$watch.Stop();[ordered]@{name=$name;startUtc=$start.ToString('o');endUtc=[DateTime]::UtcNow.ToString('o');seconds=$watch.Elapsed.TotalSeconds;lockToken=$token;result=$line}|ConvertTo-Json -Compress|Add-Content -LiteralPath (Join-Path $stage 'scene-session-two-timings.jsonl');if(($line -match '^GAME_DEV_REJECTED') -ne $expectFailure){throw "unexpected result $line"};Write-Host "$name $($watch.Elapsed.TotalSeconds)"}
With-Gpu 'stage3-scene-session-two' {
 $monitor=Start-Process pwsh -ArgumentList @('-NoProfile','-File',(Join-Path $stage 'monitor.ps1'),'-Output',$sample,'-OwnerPid',"$PID",'-LockPath',$lock,'-Token',$token,'-StopFile',$stop) -WindowStyle Hidden -PassThru;$p=$null
 try{
  $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
  foreach($a in @('-NoProfile','-File',(Join-Path $sdk 'dev-game.ps1'),'-Project',$game,'-SessionDirectory',$session,'-AuthoringDirectory',$author,'-FixedTick','10','-Dotnet',$dotnet)){$null=$start.ArgumentList.Add($a)}
  $p=[Diagnostics.Process]::Start($start);$null=Wait-Line $p '^GAME_DEV_READY';Update $p 'scene2-baseline'
  $file=Join-Path $author 'scene.json';$text=[IO.File]::ReadAllText($file);$camera='"eye":[6,4,8]';if(([regex]::Matches($text,[regex]::Escape($camera))).Count-ne 1){throw 'camera test input mismatch'}
  [IO.File]::WriteAllText($file,$text.Replace($camera,'"eye":[7,4,8]'));Update $p 'camera-live-owned' $true;[IO.File]::WriteAllText($file,$text)
  $pattern='(?<="id":"box-material","baseColorLinear":\[0\.85,0\.19,0\.08,1\],"metallic":0,"roughness":)0\.35';if([regex]::Matches($text,$pattern).Count-ne 1){throw 'material test input mismatch'}
  $text=[regex]::Replace($text,$pattern,'0.45');[IO.File]::WriteAllText($file,$text);Update $p 'material2-change'
  [IO.File]::WriteAllText($file,$text.Replace('"roughness":0.45','"roughness":-1'));Update $p 'invalid-material2' $true
  $text=$text.Replace('"roughness":0.45','"roughness":0.55');[IO.File]::WriteAllText($file,$text);Update $p 'material2-recovered'
  $old='"world":[1,0,0,0,0,1,0,0,0,0,1,0,3,1.5,0,1]';$new='"world":[1,0,0,0,0,1,0,0,0,0,1,0,2.5,1.5,0,1]';if(([regex]::Matches($text,[regex]::Escape($old))).Count-ne1){throw 'scene input mismatch'}
  [IO.File]::WriteAllText($file,$text.Replace($old,$new));Update $p 'scene2-change'
  $p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close();if(-not $p.WaitForExit(60000)){throw 'stop timeout'};if($p.ExitCode -ne 0){throw "exit $($p.ExitCode)"}
 }finally{if($p -and -not $p.HasExited){$p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close();if(-not $p.WaitForExit(60000)){Write-Warning 'waiting for host before releasing lock';$p.WaitForExit()}};Set-Content -LiteralPath $stop -Value stop;$monitor.WaitForExit(15000)|Out-Null}
}
