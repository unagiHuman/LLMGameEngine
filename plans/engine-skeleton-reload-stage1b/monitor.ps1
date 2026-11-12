#Requires -Version 7
param([string]$Output,[int]$OwnerPid,[string]$LockPath,[string]$Token,[string]$StopFile)
$ErrorActionPreference='Continue'
while(-not(Test-Path -LiteralPath $StopFile)){
 $watch=[Diagnostics.Stopwatch]::StartNew();$before=@{};Get-Process|ForEach-Object {if($null -ne $_.CPU){$before[$_.Id]=$_.CPU}}
 $cpu=$null;try{$cpu=(Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 2 -ErrorAction Stop).CounterSamples[-1].CookedValue}catch{}
 $inventory='ok';$all=@();try{$all=@(Get-CimInstance Win32_Process -ErrorAction Stop)}catch{$inventory='unavailable'}
 $ours=@{};$ours[$OwnerPid]=$true;$ours[$PID]=$true;for($i=0;$i -lt 10;$i++){foreach($p in $all){if($ours.ContainsKey([int]$p.ParentProcessId)){$ours[[int]$p.ProcessId]=$true}}}
 $pattern='(?i)(dotnet(?:\.exe)?["'']?\s+(build|restore|publish|msbuild)\b|MSBuild\.dll|csc\.dll|ilc\.exe|link\.exe|build-game\.ps1|build-product\.ps1|export-binary-sdk\.ps1|publish-engine-sdk\.ps1|eng[\\/]engine\.ps1\s+sdk\s+build)'
 $other=@($all|Where-Object {-not $ours.ContainsKey([int]$_.ProcessId) -and $_.Name -notmatch '^codex(?:\.exe)?$' -and ($_.CommandLine -match $pattern -or $_.CommandLine -match '(?i)(rp-b1-|threejs-b1-replay|engine-integration)' -or $_.Name -match '^(ilc|link|csc)\.exe$')}|ForEach-Object {[ordered]@{pid=$_.ProcessId;name=$_.Name;command=$_.CommandLine}})
 $children=@($all|Where-Object {$ours.ContainsKey([int]$_.ProcessId) -and ($_.Name -match '^(dotnet|pwsh|CoastalShallows|ilc|link|csc|cl|mspdbsrv|slangc)\.exe$')}|ForEach-Object {[ordered]@{pid=$_.ProcessId;ppid=$_.ParentProcessId;name=$_.Name;command=$_.CommandLine}})
 $lockState='absent';if(Test-Path -LiteralPath $LockPath){try{$value=Get-Content -LiteralPath $LockPath -Raw -ErrorAction Stop;$lockState=if($value -match [regex]::Escape($Token)){'owned'}else{'other'}}catch{$lockState='unreadable'}}
 $watch.Stop();$elapsed=$watch.Elapsed.TotalSeconds;$n=[Environment]::ProcessorCount
 $top=@(Get-Process|Where-Object {$null -ne $_.CPU -and $before.ContainsKey($_.Id)}|ForEach-Object {[pscustomobject]@{pid=$_.Id;name=$_.ProcessName;cpuPercent=[math]::Round(100*($_.CPU-$before[$_.Id])/$n/$elapsed,2)}}|Sort-Object cpuPercent -Descending|Select-Object -First 8)
 [ordered]@{utc=[DateTime]::UtcNow.ToString('o');cpuPercent=$cpu;sampleSeconds=$elapsed;lock=$lockState;processInventory=$inventory;externalBuild=$other;children=$children;top=$top}|ConvertTo-Json -Depth 7 -Compress|Add-Content -LiteralPath $Output -Encoding utf8
 Start-Sleep -Seconds 1
}
