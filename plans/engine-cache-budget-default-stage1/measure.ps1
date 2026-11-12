#Requires -Version 7
param([Parameter(Mandatory)][string]$Name,[Parameter(Mandatory)][string]$Task)
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$stage='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-cache-budget-default/stage1'
$lock='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/breaker-swash-r4/gpu.lock'
New-Item -ItemType Directory -Force -Path $stage|Out-Null
$prefix=Join-Path $stage $Name
if(Test-Path ($prefix+'-result.json')){throw 'Existing run'}
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$token='cache-budget-'+[guid]::NewGuid().ToString('N');$wait=[Diagnostics.Stopwatch]::StartNew();$events=@();$handle=$null
while($true){
 try{$handle=[IO.File]::Open($lock,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read);break}
 catch [IO.IOException]{$owner=try{Get-Content -LiteralPath $lock -Raw -ErrorAction Stop}catch{'unreadable'};$events+=@{at=(Get-Date).ToString('o');owner=$owner};Write-Output "GPU lock occupied: $owner";Start-Sleep -Seconds 30}
}
$wait.Stop();$bytes=[Text.Encoding]::UTF8.GetBytes("$token $Name PID=$PID UTC=$([DateTime]::UtcNow.ToString('o'))`n");$handle.Write($bytes,0,$bytes.Length);$handle.Flush()
$child=$null;$counter=$null
try{
 $counter=[Diagnostics.PerformanceCounter]::new('Processor','% Processor Time','_Total');$null=$counter.NextValue();Start-Sleep -Seconds 1
 $before=[double]$counter.NextValue();$samples=[Collections.Generic.List[object]]::new();$others=@{};$start=(Get-Date).ToString('o');$watch=[Diagnostics.Stopwatch]::StartNew()
 $child=Start-Process -WindowStyle Hidden -PassThru -FilePath pwsh -ArgumentList @('-NoProfile','-File',$Task) -WorkingDirectory $work -RedirectStandardOutput ($prefix+'.out.log') -RedirectStandardError ($prefix+'.err.log')
 while(-not $child.HasExited){
  $procs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -match 'dotnet|MSBuild|csc|cl.exe|link.exe|pwsh'}|Select-Object ProcessId,ParentProcessId,Name,CommandLine)
  foreach($process in $procs){$cmd=[string]$process.CommandLine;if($process.Name -match 'dotnet|MSBuild|csc|cl.exe|link.exe' -and $cmd -match '(?i)engine-(round4-publish|integration|round5)' -and $cmd -match '(?i)(dotnet(?:\.exe)?["\s]+(?:build|publish|restore)\b|MSBuild\.dll|csc\.dll|\bcl\.exe|\blink\.exe)' -and $cmd -notmatch '(?i)nodemode:1'){$others[[string]$process.ProcessId]=$cmd}}
  $samples.Add(@{at=(Get-Date).ToString('o');cpuPercent=[double]$counter.NextValue();otherBuildPids=@($others.Keys)});Start-Sleep -Seconds 3;$child.Refresh()
 }
 $watch.Stop();$result=[ordered]@{name=$Name;started=$start;seconds=$watch.Elapsed.TotalSeconds;exitCode=$child.ExitCode;cpuPercentBefore=$before;gpuLock='held by measurement';gpuLockOwner=$token;gpuLockWaitSeconds=$wait.Elapsed.TotalSeconds;lockWaitObservations=$events;otherBuildObserved=($others.Count -gt 0);otherBuildProcesses=@($others.GetEnumerator()|ForEach-Object {@{pid=$_.Key;command=$_.Value}});samples=$samples}
 $result|ConvertTo-Json -Depth 10|Set-Content -Encoding utf8 ($prefix+'-result.json');Write-Output "END $Name seconds=$($result.seconds) exit=$($child.ExitCode) otherBuild=$($result.otherBuildObserved)";exit $child.ExitCode
}finally{
 if($child -and -not $child.HasExited){$child.WaitForExit()};if($counter){$counter.Dispose()};$handle.Dispose()
 if((Test-Path -LiteralPath $lock) -and (Get-Content -LiteralPath $lock -Raw).StartsWith($token)){Remove-Item -LiteralPath $lock}else{Write-Warning 'Lock not owned; left intact'}
}
