#Requires -Version 7
$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$stage="$root/artifacts/engine-release-verify-speed/stage1";$scripts="$work/plans/engine-release-verify-speed-stage1"
$sdk=(Get-Content -LiteralPath "$root/artifacts/engine-sdk/current.json" -Raw|ConvertFrom-Json).sdk;$dotnet="$work/.tools/dotnet/dotnet.exe";$lock="$root/artifacts/breaker-swash-r4/gpu.lock"
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_ROOT=Split-Path $dotnet;$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_HOME="$work/.cache/dotnet-home";$env:NUGET_PACKAGES="$work/.cache/nuget/packages";$env:ENGINE_BUILD_TIMING='1';$env:PATH+=';'+(Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer')
$env:GIT_CONFIG_COUNT='1';$env:GIT_CONFIG_KEY_0='safe.directory';$env:GIT_CONFIG_VALUE_0='*'
$token='release-verify-'+[guid]::NewGuid().ToString()
function With-Gpu([string]$name,[scriptblock]$body){
 while($true){try{$h=[IO.File]::Open($lock,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read);break}catch [IO.IOException]{Write-Host "$(Get-Date -Format o) $name waits for GPU lock";Start-Sleep -Seconds 30}}
 try{$bytes=[Text.Encoding]::UTF8.GetBytes("$token $name PID=$PID UTC=$([DateTime]::UtcNow.ToString('o'))");$h.Write($bytes,0,$bytes.Length);$h.Flush();& $body}
 finally{$h.Dispose();if((Test-Path -LiteralPath $lock) -and ((Get-Content -LiteralPath $lock -Raw) -match [regex]::Escape($token))){Remove-Item -LiteralPath $lock}else{Write-Warning 'GPU lock ownership lost; not deleting'}}
}
function Measure-Process([string]$name,[string]$exe,[string[]]$arguments){
 $sample=Join-Path $stage "$name-load.jsonl";$stop=Join-Path $stage "$name-monitor.stop";$log=Join-Path $stage "$name.log";$events=Join-Path $stage "$name-events.jsonl"
 if((Test-Path -LiteralPath $sample) -or (Test-Path -LiteralPath $log)){throw "measurement already exists: $name"}
 $mon=Start-Process pwsh -ArgumentList @('-NoProfile','-File',(Join-Path $scripts 'monitor.ps1'),'-Output',$sample,'-OwnerPid',"$PID",'-LockPath',$lock,'-Token',$token,'-StopFile',$stop) -WindowStyle Hidden -PassThru
 Start-Sleep -Seconds 3;$start=[DateTime]::UtcNow;$watch=[Diagnostics.Stopwatch]::StartNew();$code=-1;$p=$null
 try{
  $startInfo=[Diagnostics.ProcessStartInfo]::new();$startInfo.FileName=$exe;$startInfo.UseShellExecute=$false;$startInfo.CreateNoWindow=$true;$startInfo.RedirectStandardOutput=$true;$startInfo.RedirectStandardError=$true
  foreach($a in $arguments){$null=$startInfo.ArgumentList.Add($a)};$p=[Diagnostics.Process]::Start($startInfo);$out=$p.StandardOutput.ReadLineAsync();$err=$p.StandardError.ReadLineAsync();$outDone=$false;$errDone=$false
  while(-not($outDone -and $errDone)){
   $progress=$false;foreach($channel in @('out','err')){$task=if($channel -eq 'out'){$out}else{$err};$done=if($channel -eq 'out'){$outDone}else{$errDone};if(-not $done -and $task.IsCompleted){$progress=$true;$line=$task.GetAwaiter().GetResult();if($null -eq $line){if($channel -eq 'out'){$outDone=$true}else{$errDone=$true}}else{[ordered]@{utc=[DateTime]::UtcNow.ToString('o');stream=$channel;line=$line}|ConvertTo-Json -Compress|Add-Content -LiteralPath $events -Encoding utf8;Add-Content -LiteralPath $log -Value $line -Encoding utf8;if($channel -eq 'out'){$out=$p.StandardOutput.ReadLineAsync()}else{$err=$p.StandardError.ReadLineAsync()}}}}
   if(-not $progress){Start-Sleep -Milliseconds 20}
  }
  $p.WaitForExit();$code=$p.ExitCode
 }finally{if($p -and -not $p.HasExited){Write-Warning 'waiting for child before releasing GPU';$p.WaitForExit()};$watch.Stop();$end=[DateTime]::UtcNow;Set-Content -LiteralPath $stop -Value 'stop';$mon.WaitForExit(15000)|Out-Null}
 [ordered]@{name=$name;startUtc=$start.ToString('o');endUtc=$end.ToString('o');seconds=$watch.Elapsed.TotalSeconds;exitCode=$code;lockToken=$token}|ConvertTo-Json -Compress|Add-Content -LiteralPath (Join-Path $stage 'timings.jsonl') -Encoding utf8
 Write-Host "END $name $([math]::Round($watch.Elapsed.TotalSeconds,3)) exit=$code";if($code -ne 0){throw "$name failed; log retained"}
}
