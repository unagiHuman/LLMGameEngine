#Requires -Version 7
$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine'
$stage=Join-Path $root 'artifacts/engine-build-speed/stage2b'
$sdk=Join-Path $root 'artifacts/engine-sdk/builds/20261110-195252-e4fba5d/EngineSdk'
$dotnet=Join-Path $root 'artifacts/worktrees/engine-iteration/.tools/dotnet/dotnet.exe'
$lock=Join-Path $root 'artifacts/breaker-swash-r4/gpu.lock'
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_ROOT=Split-Path $dotnet;$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:PATH+=';'+(Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer')
$env:DOTNET_CLI_HOME=Join-Path $root 'artifacts/worktrees/engine-iteration/.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root 'artifacts/worktrees/engine-iteration/.cache/nuget/packages'
$env:GIT_CONFIG_COUNT='1';$env:GIT_CONFIG_KEY_0='safe.directory';$env:GIT_CONFIG_VALUE_0='*'
$token='build-speed-'+[guid]::NewGuid().ToString()
function With-Gpu([string]$name,[scriptblock]$body){
  while($true){try{$h=[IO.File]::Open($lock,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read);break}catch [IO.IOException]{Write-Host "$(Get-Date -Format o) $name waits for GPU lock";Start-Sleep -Seconds 30}}
  try{$bytes=[Text.Encoding]::UTF8.GetBytes("$token $name PID=$PID UTC=$([DateTime]::UtcNow.ToString('o'))");$h.Write($bytes,0,$bytes.Length);$h.Flush();& $body}
  finally{$h.Dispose();if((Test-Path -LiteralPath $lock) -and ((Get-Content -LiteralPath $lock -Raw) -match [regex]::Escape($token))){Remove-Item -LiteralPath $lock}else{Write-Warning 'GPU lock ownership lost; not deleting'}}
}
function Measure-Process([string]$name,[string]$exe,[string[]]$arguments){
  $sample=Join-Path $stage "$name-load.jsonl";$stop=Join-Path $stage "$name-monitor.stop";$log=Join-Path $stage "$name.log"
  if((Test-Path $sample) -or (Test-Path $log)){throw "measurement already exists: $name"}
  $mon=Start-Process -FilePath pwsh -ArgumentList @('-NoProfile','-File',(Join-Path $stage 'monitor.ps1'),'-Output',$sample,'-OwnerPid',"$PID",'-LockPath',$lock,'-Token',$token,'-StopFile',$stop) -WindowStyle Hidden -PassThru
  Start-Sleep -Seconds 3
  $start=[DateTime]::UtcNow;$sw=[Diagnostics.Stopwatch]::StartNew();$code=-1
  try{ & $exe @arguments *> $log;$code=$LASTEXITCODE }finally{$sw.Stop();$end=[DateTime]::UtcNow;Set-Content -LiteralPath $stop -Value 'stop';$mon.WaitForExit(15000)|Out-Null}
  [ordered]@{name=$name;startUtc=$start.ToString('o');endUtc=$end.ToString('o');seconds=$sw.Elapsed.TotalSeconds;exitCode=$code;lockToken=$token} | ConvertTo-Json -Compress | Add-Content -LiteralPath (Join-Path $stage 'timings.jsonl') -Encoding utf8
  Write-Host "END $name $([math]::Round($sw.Elapsed.TotalSeconds,3)) exit=$code"
  if($code -ne 0){throw "$name failed; log retained"}
}

