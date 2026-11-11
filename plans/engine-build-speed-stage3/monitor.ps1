#Requires -Version 7
param([string]$Output,[int]$OwnerPid,[string]$LockPath,[string]$Token,[string]$StopFile)
$ErrorActionPreference='Continue'
while (-not (Test-Path -LiteralPath $StopFile)) {
  $clock=[Diagnostics.Stopwatch]::StartNew()
  $before=@{}; Get-Process | ForEach-Object { if ($null -ne $_.CPU) { $before[$_.Id]=$_.CPU } }
  $cpu=$null
  try { $cpu=(Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 2).CounterSamples[-1].CookedValue } catch {}
  $processInventory='ok';$procs=@();try{$procs=@(Get-CimInstance Win32_Process -ErrorAction Stop)}catch{$processInventory='unavailable'}
  $ours=@{}; $ours[$OwnerPid]=$true; $ours[$PID]=$true
  for($i=0;$i -lt 8;$i++){foreach($p in $procs){if($ours.ContainsKey([int]$p.ParentProcessId)){$ours[[int]$p.ProcessId]=$true}}}
  $external=@($procs | Where-Object { -not $ours.ContainsKey([int]$_.ProcessId) -and $_.CommandLine -match '(?i)(dotnet(?:\.exe)?["'']?\s+(?:build|restore|publish|msbuild)\b|MSBuild\.dll|csc\.dll|(?:pwsh|powershell)(?:\.exe)?["'']?.{0,100}-File\s+["'']?\S*(?:build-game|build-product|eng[\\/]build))' } | ForEach-Object { [ordered]@{pid=$_.ProcessId;name=$_.Name;command=$_.CommandLine} })
  $lockState='absent'; if(Test-Path -LiteralPath $LockPath){try{$v=Get-Content -LiteralPath $LockPath -Raw -ErrorAction Stop;$lockState=if($v -match [regex]::Escape($Token)){'owned'}else{'other'}}catch{$lockState='unreadable'}}
  $clock.Stop();$elapsed=$clock.Elapsed.TotalSeconds;$n=[Environment]::ProcessorCount
  $top=@(Get-Process | Where-Object {$null -ne $_.CPU -and $before.ContainsKey($_.Id)} | ForEach-Object {[pscustomobject]@{pid=$_.Id;name=$_.ProcessName;cpuPercent=[math]::Round(100*($_.CPU-$before[$_.Id])/$n/$elapsed,2)}} | Sort-Object cpuPercent -Descending | Select-Object -First 8)
  [ordered]@{utc=[DateTime]::UtcNow.ToString('o');cpuPercent=$cpu;sampleSeconds=$elapsed;lock=$lockState;processInventory=$processInventory;externalBuild=$external;top=$top} | ConvertTo-Json -Depth 6 -Compress | Add-Content -LiteralPath $Output -Encoding utf8
  Start-Sleep -Seconds 2
}
