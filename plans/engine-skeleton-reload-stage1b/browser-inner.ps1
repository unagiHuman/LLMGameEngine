#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $stage 'sdk-fixture'
$game=Join-Path $stage 'browser/BrowserCheck'
$session=Join-Path $stage 'browser/session'
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
foreach($a in @('-NoProfile','-File',"$sdk/dev-game.ps1",'-Project',$game,'-SessionDirectory',$session,'-Dotnet',$dotnet,'-FixedTick','10')){$null=$start.ArgumentList.Add($a)}
function Wait-Line($p,[string]$pattern){
 while($true){$task=$p.StandardOutput.ReadLineAsync();if(-not $task.Wait(300000)){throw 'BROWSER_WAIT_TIMEOUT'};$line=$task.Result;if($null -eq $line){throw 'BROWSER_HOST_EXITED'};Write-Host $line;if($line -match $pattern){return $line}}
}
$p=$null
try{
 $p=[Diagnostics.Process]::Start($start);$null=Wait-Line $p '^GAME_DEV_READY'
 $file=Join-Path $game 'SurfaceRecipe.cs';$text=[IO.File]::ReadAllText($file)
 if(-not $text.Contains('g.Constant(.015f)')){throw 'BROWSER_SHADER_FIXTURE_CHANGED'}
 [IO.File]::WriteAllText($file,$text.Replace('g.Constant(.015f)','g.Constant(.016f)'))
 $p.StandardInput.WriteLine((@{command='update';capture=(Join-Path $stage 'browser/shader.png')}|ConvertTo-Json -Compress))
 $line=Wait-Line $p '^GAME_DEV_(RESULT|REJECTED)'
 if($line -notmatch '^GAME_DEV_RESULT '){throw $line}
 $result=$line.Substring('GAME_DEV_RESULT '.Length)|ConvertFrom-Json
 if($result.mode -cne 'reload' -or -not $result.result.applied){throw 'BROWSER_RELOAD_NOT_APPLIED'}
 $p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close()
 if(-not $p.WaitForExit(60000)){throw 'BROWSER_STOP_TIMEOUT'}
 if($p.ExitCode -ne 0){throw "BROWSER_EXIT_$($p.ExitCode)"}
 Write-Host 'BROWSER_SHADER_RELOAD_PASS'
}finally{
 if($p -and -not $p.HasExited){try{$p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close()}catch{};if(-not $p.WaitForExit(60000)){Write-Warning 'Waiting for host before releasing GPU';$p.WaitForExit()}}
}
