#Requires -Version 7
param([Parameter(Mandatory)][string]$LockToken)
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $work 'artifacts/skeleton-reload-stage1b-sdk';$game=Join-Path $stage 'private-feedback/Game';$session=Join-Path $stage 'private-feedback/session';$rules=Join-Path $game 'GameRules.cs'
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
foreach($a in @('-NoProfile','-File',"$sdk/dev-game.ps1",'-Project',$game,'-SessionDirectory',$session,'-Dotnet',$dotnet,'-FixedTick','0')){$null=$start.ArgumentList.Add($a)}
$seen=[Collections.Generic.List[string]]::new()
function Wait-Line($p,[string]$pattern){
 $clock=[Diagnostics.Stopwatch]::StartNew();while($clock.Elapsed.TotalSeconds -lt 240){$task=$p.StandardOutput.ReadLineAsync();while(-not $task.Wait(1000)){if($p.HasExited){throw 'FEEDBACK_EXITED'};if($clock.Elapsed.TotalSeconds -gt 240){throw "FEEDBACK_TIMEOUT $pattern"}};$line=$task.Result;if($null -eq $line){throw "FEEDBACK_EOF $pattern"};$seen.Add($line);Write-Host $line;if($line -match $pattern){return $line}};throw "FEEDBACK_TIMEOUT $pattern"
}
function Capture($p,[string]$name){
 $capture=Join-Path $stage "private-feedback/$name.ppm";$p.StandardInput.WriteLine((@{command='update';capture=$capture}|ConvertTo-Json -Compress))
 $line=Wait-Line $p '^GAME_DEV_(RESULT|REJECTED)';if($line -notmatch '^GAME_DEV_RESULT '){throw $line};return ($line.Substring('GAME_DEV_RESULT '.Length)|ConvertFrom-Json)
}
$p=$null
try{
 $p=[Diagnostics.Process]::Start($start);$null=Wait-Line $p '^GAME_DEV_READY';$null=Capture $p 'baseline'
 $original=[IO.File]::ReadAllText($rules)
 $first=$original.Replace('public void Step(in Input input) { }','public void Step(in Input input) { if (input.Reset) return; }').Replace('to create your game.','to create your level.')
 $second=$first.Replace('if (input.Reset) return;','if (input.Primary) return;').Replace('to create your level.','to create your world.')
 if($first -ceq $original -or $second -ceq $first){throw 'FEEDBACK_INPUT_MISMATCH'}
 foreach($item in @(@{name='feedback-edit-1';text=$first;capture='edit-1'},@{name='feedback-edit-2';text=$second;capture='edit-2'})){
    $begin=[DateTime]::UtcNow;$watch=[Diagnostics.Stopwatch]::StartNew();[IO.File]::WriteAllText($rules,$item.text)
    $value=Capture $p $item.capture;$watch.Stop();$end=[DateTime]::UtcNow
    [ordered]@{name=$item.name;startUtc=$begin.ToString('o');endUtc=$end.ToString('o');seconds=$watch.Elapsed.TotalSeconds;lockToken=$LockToken;mode=$value.mode;pid=$value.pid;retiredPid=$value.retiredPid;retiredExitCode=$value.retiredExitCode}|ConvertTo-Json -Compress|Add-Content -LiteralPath (Join-Path $stage 'timings.jsonl') -Encoding utf8
    if($value.mode -cne 'restart' -or $value.retiredExitCode -ne 0 -or (Get-Process -Id $value.retiredPid -ErrorAction SilentlyContinue)){throw 'FEEDBACK_RETIRE_FAILED'}
 }
 $hashes=@('baseline','edit-1','edit-2')|ForEach-Object {(Get-FileHash -LiteralPath (Join-Path $stage "private-feedback/$_.ppm") -Algorithm SHA256).Hash}
 if($hashes[0] -ceq $hashes[1] -or $hashes[1] -ceq $hashes[2]){throw 'FEEDBACK_IMAGE_UNCHANGED'}
 $p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close();if(-not $p.WaitForExit(60000)){throw 'FEEDBACK_STOP_TIMEOUT'};if($p.ExitCode -ne 0){throw "FEEDBACK_EXIT $($p.ExitCode)"}
 if(-not ($seen|Where-Object {$_ -match '^SDK_FLOW_READ_LOCKED:'}) -or -not ($seen|Where-Object {$_ -match '^SDK_BINARY_RECEIPT_MATCH'})){throw 'FEEDBACK_SESSION_RECEIPT_UNPROVEN'}
 Write-Host 'PRIVATE_SDK_FEEDBACK_PASS'
}finally{if($p -and -not $p.HasExited){try{$p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close()}catch{};if(-not $p.WaitForExit(60000)){Write-Warning 'waiting for processes before releasing GPU';$p.WaitForExit()}}}
