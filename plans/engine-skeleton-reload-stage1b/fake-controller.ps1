#Requires -Version 7
param([string]$FakeSdk,[string]$Game,[string]$Dotnet,[string]$Root,[switch]$BadStop)
$ErrorActionPreference='Stop'
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
foreach($a in @('-NoProfile','-File',(Join-Path $FakeSdk 'dev-skeleton.ps1'),'-Project',$Game,'-SessionDirectory',(Join-Path $Root 'session'),'-Dotnet',$Dotnet)){$null=$start.ArgumentList.Add($a)}
function Read-Until($p,[string]$pattern){while($true){$task=$p.StandardOutput.ReadLineAsync();if(-not $task.Wait(30000)){throw 'FAKE_TIMEOUT'};$line=$task.Result;if($null -eq $line){throw 'FAKE_EOF'};Write-Host $line;if($line -match $pattern){return $line}}}
function Send-Update($p,[string]$name,[string]$expected,[string]$command='update'){
 $p.StandardInput.WriteLine((@{command=$command;capture=(Join-Path $Root "$name.txt")}|ConvertTo-Json -Compress))
 $line=Read-Until $p '^GAME_DEV_(RESULT|REJECTED)';if($line -notmatch $expected){throw "FAKE_UNEXPECTED $line"}
 if($line.StartsWith('GAME_DEV_RESULT ')){return ($line.Substring('GAME_DEV_RESULT '.Length)|ConvertFrom-Json)}
 return $null
}
$p=$null
try{
 $p=[Diagnostics.Process]::Start($start);$null=Read-Until $p '^GAME_DEV_READY'
 $source=Join-Path $Game 'GameRules.cs';$original=[IO.File]::ReadAllText($source)
 [IO.File]::WriteAllText($source,$original+"`n// fake process exchange");$result=Send-Update $p 'valid' '"mode":"restart"';$activeId=$result.pid
 foreach($kind in @('COMPILE','LOAD','DRAW')){
  [IO.File]::WriteAllText($source,$original+"`n// FAKE_${kind}_FAIL")
  $expected=switch($kind){'COMPILE'{'GAME_DEV_COMPILE_FAILED'}'LOAD'{'GAME_DEV_STATE_INCOMPATIBLE'}'DRAW'{'GAME_DEV_CANDIDATE_FAILED'}}
  $null=Send-Update $p "failed-$kind" $expected
  if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw "FAKE_OLD_LOST_$kind"}
  if($kind -eq 'LOAD'){$result=Send-Update $p 'explicit-reset' '"mode":"restart"' 'reset'}
  else{[IO.File]::WriteAllText($source,$original+"`n// recovered $kind");$result=Send-Update $p "recovered-$kind" '"mode":"restart"'}
  $activeId=$result.pid
 }
 [IO.File]::WriteAllText($source,$original+"`n// FAKE_SLOW_READY")
 $job=Start-Job -ArgumentList $source -ScriptBlock {param($path) Start-Sleep -Seconds 2;Add-Content -LiteralPath $path -Value '// changed during candidate startup'}
 try{$null=Send-Update $p 'input-race' 'GAME_DEV_INPUT_CHANGED'}finally{Receive-Job $job -Wait | Out-Null;Remove-Job $job}
 if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw 'FAKE_OLD_LOST_INPUT_RACE'}
 [IO.File]::WriteAllText($source,$original+"`n// recovered input race");$result=Send-Update $p 'input-race-recovered' '"mode":"restart"';$activeId=$result.pid
 if($BadStop){[IO.File]::WriteAllText($source,$original+"`n// FAKE_BAD_STOP");$result=Send-Update $p 'bad-stop-ready' '"mode":"restart"'}
 $p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close();if(-not $p.WaitForExit(30000)){throw 'FAKE_STOP_TIMEOUT'}
 if($BadStop -and $p.ExitCode -eq 0){throw 'FAKE_BAD_STOP_ACCEPTED'}
 if(-not $BadStop -and $p.ExitCode -ne 0){throw 'FAKE_STOP_FAILED'}
 if($BadStop){Write-Host 'FAKE_BAD_STOP_REJECTED'}
 Write-Host 'FAKE_CONTROLLER_SWAP_PASS'
}finally{if($p -and -not $p.HasExited){try{$p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close()}catch{};if(-not $p.WaitForExit(30000)){$p.Kill();$p.WaitForExit()}}}
