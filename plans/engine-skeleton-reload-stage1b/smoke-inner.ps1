#Requires -Version 7
param([switch]$Physics)
. "$PSScriptRoot/common.ps1"
$prefix=if($Physics){'smoke-physics'}else{'smoke'}
$sdk=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage "$prefix/Probe";$session=Join-Path $stage "$prefix/session"
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
foreach($a in @('-NoProfile','-File',"$sdk/dev-game.ps1",'-Project',$game,'-SessionDirectory',$session,'-Dotnet',$dotnet,'-FixedTick',$(if($Physics){'10'}else{'0'}))){$null=$start.ArgumentList.Add($a)}
function Wait-Line($p,[string]$pattern){
 $clock=[Diagnostics.Stopwatch]::StartNew();while($clock.Elapsed.TotalSeconds -lt 240){$task=$p.StandardOutput.ReadLineAsync();while(-not $task.Wait(1000)){if($p.HasExited){throw 'DEV_EXITED'};if($clock.Elapsed.TotalSeconds -gt 240){throw "DEV_TIMEOUT $pattern"}};$line=$task.Result;if($null -eq $line){throw "DEV_EOF $pattern"};Write-Host $line;if($line -match $pattern){return $line}};throw "DEV_TIMEOUT $pattern"
}
$p=$null
try{
 $p=[Diagnostics.Process]::Start($start);$null=Wait-Line $p '^GAME_DEV_READY'
 $p.StandardInput.WriteLine((@{command='update';capture=(Join-Path $stage "$prefix/base.ppm")}|ConvertTo-Json -Compress));$line=Wait-Line $p '^GAME_DEV_(RESULT|REJECTED)';if($line -notmatch '^GAME_DEV_RESULT'){throw $line}
 Add-Content -LiteralPath (Join-Path $game 'GameRules.cs') -Value '// test change'
 $p.StandardInput.WriteLine((@{command='update';capture=(Join-Path $stage "$prefix/after.ppm")}|ConvertTo-Json -Compress));$line=Wait-Line $p '^GAME_DEV_(RESULT|REJECTED)';if($line -notmatch '"mode":"restart"'){throw $line}
 $p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close();if(-not $p.WaitForExit(60000)){throw 'DEV_STOP_TIMEOUT'};if($p.ExitCode -ne 0){throw "DEV_EXIT $($p.ExitCode)"}
 Write-Host 'SMOKE_SWAP_PASS'
}finally{if($p -and -not $p.HasExited){try{$p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close()}catch{};if(-not $p.WaitForExit(60000)){Write-Warning 'waiting for processes before releasing GPU';$p.WaitForExit()}}}
