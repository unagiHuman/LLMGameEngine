#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage 'state-proof/Game'
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
foreach($a in @('-NoProfile','-File',"$sdk/invoke-verified-sdk.ps1",'-Project',$game,'-Script',"$scripts/stdin-inner.ps1",'-Dotnet',$dotnet)){$null=$start.ArgumentList.Add($a)}
$p=[Diagnostics.Process]::Start($start)
try{
 $seen=$false;$clock=[Diagnostics.Stopwatch]::StartNew()
 while($true){$read=$p.StandardOutput.ReadLineAsync();while(-not $read.Wait(1000)){if($clock.Elapsed.TotalSeconds -gt 60){throw 'SESSION_STDIN_TIMEOUT'}};$line=$read.Result;if($null -eq $line){break};Write-Host $line;if($line -ceq 'SESSION_STDIN_READY'){$p.StandardInput.WriteLine('probe');$p.StandardInput.Close()};if($line -ceq 'SESSION_STDIN_PASS'){$seen=$true}}
 $p.WaitForExit();if($p.ExitCode -ne 0 -or -not $seen){throw 'SESSION_STDIN_FAILED'}
}finally{if(-not $p.HasExited){$p.Kill();$p.WaitForExit()}}
