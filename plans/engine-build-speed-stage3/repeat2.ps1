. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$base=Join-Path $stage 'session-two';$product=Join-Path $base 'product-00001';$one=Join-Path $base 'generation-00003';$two=Join-Path $base 'generation-00004'
$bad=Join-Path $stage 'bad-generation-2';Copy-Item -LiteralPath $one -Destination $bad -Recurse;[IO.File]::WriteAllText((Join-Path $bad 'reload.json'),'{}')
$control=Join-Path $stage 'repeat2-control';New-Item -ItemType Directory -Path $control|Out-Null;$run=Join-Path $stage 'repeat2-run';$sample=Join-Path $stage 'repeat2-load.jsonl';$stop=Join-Path $stage 'repeat2-monitor.stop'
function Send-Request($hostProcess,[string]$kind,[string]$generation,[string]$name){
  $id=[guid]::NewGuid().ToString('N');$capture=Join-Path $stage ("repeat2-$name.png");$tmp=Join-Path $control 'request.tmp';$request=Join-Path $control 'request.json';$response=Join-Path $control 'response.json'
  if(Test-Path -LiteralPath $response){Remove-Item -LiteralPath $response};$json=@{id=$id;kind=$kind;generation=$generation;capture=$capture}|ConvertTo-Json -Compress
  $start=[DateTime]::UtcNow;$watch=[Diagnostics.Stopwatch]::StartNew();[IO.File]::WriteAllText($tmp,$json);[IO.File]::Move($tmp,$request)
  if($kind -ceq 'stop'){if(-not $hostProcess.WaitForExit(30000)){throw 'stop timeout'};return}
  while(-not(Test-Path -LiteralPath $response)){if($hostProcess.HasExited){throw 'host exited'};if($watch.Elapsed.TotalSeconds -gt 90){throw 'request timeout'};Start-Sleep -Milliseconds 50}
  $watch.Stop();$result=Get-Content -LiteralPath $response -Raw|ConvertFrom-Json;if($result.id -cne $id){throw 'response mismatch'}
  $memory=@();if(Get-Command nvidia-smi -ErrorAction SilentlyContinue){$memory=@(& nvidia-smi --query-gpu=index,memory.used --format=csv,noheader,nounits 2>$null)}
  [ordered]@{name="repeat2-$name";startUtc=$start.ToString('o');endUtc=[DateTime]::UtcNow.ToString('o');seconds=$watch.Elapsed.TotalSeconds;lockToken=$token;result=$result;gpuMemoryMiB=$memory}|ConvertTo-Json -Depth 8 -Compress|Add-Content -LiteralPath (Join-Path $stage 'repeat2-timings.jsonl')
  return $result
}
With-Gpu 'stage3-repeat' {
  $monitor=Start-Process pwsh -ArgumentList @('-NoProfile','-File',(Join-Path $stage 'monitor.ps1'),'-Output',$sample,'-OwnerPid',"$PID",'-LockPath',$lock,'-Token',$token,'-StopFile',$stop) -WindowStyle Hidden -PassThru;$hostProcess=$null
  try{
    $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$dotnet;$start.UseShellExecute=$false
    foreach($a in @((Join-Path $product 'StageThree.dll'),'--window',(Join-Path $sdk 'shaders'),$run,'--dev-control',$control,'--dev-generation',$one)){$null=$start.ArgumentList.Add($a)}
    $hostProcess=[Diagnostics.Process]::Start($start)
    $initial=Send-Request $hostProcess 'capture' $one 'initial'
    $rejected=Send-Request $hostProcess 'reload' $bad 'rejected'
    if($rejected.applied -or -not $rejected.lodHistoryUnchanged -or $rejected.generation -cne $initial.generation){throw 'failed candidate replaced accepted generation'}
    $recovered=Send-Request $hostProcess 'reload' $two 'recovered'
    if(-not $recovered.applied -or $recovered.generation -ceq $initial.generation){throw 'recovery failed'}
    for($i=1;$i -le 20;$i++){$generation=if($i%2){$one}else{$two};$result=Send-Request $hostProcess 'reload' $generation ('{0:D2}' -f $i);if(-not $result.applied){throw "reload $i failed"};Write-Host "reload $i live=$($result.resources.live) allocation=$($result.resources.allocationBytes)"}
    Send-Request $hostProcess 'stop' '' 'stop';if($hostProcess.ExitCode -ne 0){throw 'repeat host failed'}
  }finally{if($hostProcess -and -not $hostProcess.HasExited){try{Send-Request $hostProcess 'stop' '' 'stop'}catch{Write-Warning 'waiting for host before releasing lock';$hostProcess.WaitForExit()}};Set-Content -LiteralPath $stop -Value stop;$monitor.WaitForExit(15000)|Out-Null}
}
