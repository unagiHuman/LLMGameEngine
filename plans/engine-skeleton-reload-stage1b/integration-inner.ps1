#Requires -Version 7
param([Parameter(Mandatory)][string]$LockToken)
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'integration/Game';$session=Join-Path $stage 'integration/session';$rules=Join-Path $game 'GameRules.cs'
$original=[IO.File]::ReadAllText($rules).Replace('public sealed class StateData { }','public sealed class StateData { public int Value { get; set; } = 1; }').Replace('public void Inspect(JsonFields fields) { }','public void Inspect(JsonFields fields) { fields.Add("value", (long)State.Value); }')
[IO.File]::WriteAllText($rules,$original)
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName='pwsh';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
foreach($a in @('-NoProfile','-File',"$sdk/dev-game.ps1",'-Project',$game,'-SessionDirectory',$session,'-Dotnet',$dotnet,'-FixedTick','0')){$null=$start.ArgumentList.Add($a)}
$seen=[Collections.Generic.List[string]]::new()
function Wait-Line($p,[string]$pattern){
 $clock=[Diagnostics.Stopwatch]::StartNew();while($clock.Elapsed.TotalSeconds -lt 240){$task=$p.StandardOutput.ReadLineAsync();while(-not $task.Wait(1000)){if($p.HasExited){throw 'DEV_EXITED'};if($clock.Elapsed.TotalSeconds -gt 240){throw "DEV_TIMEOUT $pattern"}};$line=$task.Result;if($null -eq $line){throw "DEV_EOF $pattern"};$seen.Add($line);Write-Host $line;if($line -match $pattern){return $line}};throw "DEV_TIMEOUT $pattern"
}
function Update($p,[string]$name,[string]$expected='result',[string]$operation='update'){
 $capture=Join-Path $stage "integration/$name.ppm";$begin=[DateTime]::UtcNow;$watch=[Diagnostics.Stopwatch]::StartNew()
 $p.StandardInput.WriteLine((@{command=$operation;capture=$capture}|ConvertTo-Json -Compress));$line=Wait-Line $p '^GAME_DEV_(RESULT|REJECTED)';$watch.Stop()
 [ordered]@{name="swap-$name";startUtc=$begin.ToString('o');endUtc=[DateTime]::UtcNow.ToString('o');seconds=$watch.Elapsed.TotalSeconds;lockToken=$LockToken;result=$line}|ConvertTo-Json -Compress|Add-Content -LiteralPath (Join-Path $stage 'timings.jsonl') -Encoding utf8
 if($expected -ceq 'result'){
    if($line -notmatch '^GAME_DEV_RESULT '){throw $line};$value=$line.Substring('GAME_DEV_RESULT '.Length)|ConvertFrom-Json
    if($value.mode -ceq 'restart' -and (Get-Process -Id $value.retiredPid -ErrorAction SilentlyContinue)){throw 'OLD_PROCESS_STILL_ALIVE'}
    if($value.mode -ceq 'restart' -and $value.retiredExitCode -ne 0){throw "OLD_PROCESS_RETIRE_FAILED $($value.retiredExitCode)"}
    return $value
 }
 if($line -notmatch $expected){throw "UNEXPECTED_RESULT $line"}
 return $null
}
$p=$null
try{
 $p=[Diagnostics.Process]::Start($start);$null=Wait-Line $p '^GAME_DEV_READY';$result=Update $p 'baseline';$activeId=$result.pid
 $baselineHash=(Get-FileHash -LiteralPath (Join-Path $stage 'integration/baseline.ppm') -Algorithm SHA256).Hash.ToLowerInvariant()
 if($baselineHash -cne '0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a'){throw "BASELINE_IMAGE_MISMATCH $baselineHash"}
 $first=$original.Replace('= 1; }','= 99; }').Replace('public void Step(in Input input) { }','public void Step(in Input input) { if (input.Reset) State.Value = 2; }').Replace('to create your game.','to create your level.')
 [IO.File]::WriteAllText($rules,$first);$result=Update $p 'logic-1';$activeId=$result.pid
 $firstHash=(Get-FileHash -LiteralPath (Join-Path $stage 'integration/logic-1.ppm') -Algorithm SHA256).Hash.ToLowerInvariant()
 if($firstHash -ceq $baselineHash){throw 'LOGIC_1_NOT_VISIBLE'}
 $latest=@(Get-ChildItem -LiteralPath $session -Directory -Filter 'control-*'|Sort-Object Name)[-1]
 $state=Get-Content -LiteralPath (Join-Path $latest.FullName 'ready.txt') -Raw|ConvertFrom-Json
 if($state.value -ne 1 -or $state.tick -ne 0){throw 'STATE_TRANSFER_MISMATCH'}
 Write-Host 'STATE_TRANSFER_PASS'
 $second=$first.Replace('State.Value = 2','State.Value = 3').Replace('to create your level.','to create your world.');[IO.File]::WriteAllText($rules,$second);$result=Update $p 'logic-2';$activeId=$result.pid
 $secondHash=(Get-FileHash -LiteralPath (Join-Path $stage 'integration/logic-2.ppm') -Algorithm SHA256).Hash.ToLowerInvariant()
 if($secondHash -ceq $firstHash){throw 'LOGIC_2_NOT_VISIBLE'}
 $baselineSource=$second.Replace('to create your world.','to create your game.');[IO.File]::WriteAllText($rules,$baselineSource);$result=Update $p 'baseline-restored';$activeId=$result.pid
 if((Get-FileHash -LiteralPath (Join-Path $stage 'integration/baseline-restored.ppm') -Algorithm SHA256).Hash.ToLowerInvariant() -cne $baselineHash){throw 'SWAP_IMAGE_MISMATCH'}
 Write-Host 'FIXED_TICK_IMAGE_MATCH_PASS'
 [IO.File]::WriteAllText($rules,$second+"`nnot valid csharp !`n");$null=Update $p 'compile-fail' 'GAME_DEV_COMPILE_FAILED';if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw 'OLD_LOST_AFTER_COMPILE'}
 [IO.File]::WriteAllText($rules,$second+"`n// recovered compile`n");$result=Update $p 'compile-recover';$activeId=$result.pid
 $badState=$original.Replace('public sealed class StateData { public int Value { get; set; } = 1; }','public sealed class StateData { }').Replace('public void Inspect(JsonFields fields) { fields.Add("value", (long)State.Value); }','public void Inspect(JsonFields fields) { }')
 [IO.File]::WriteAllText($rules,$badState);$null=Update $p 'state-fail' 'GAME_DEV_STATE_INCOMPATIBLE';if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw 'OLD_LOST_AFTER_STATE'}
 [IO.File]::WriteAllText($rules,$second+"`n// recovered state`n");$result=Update $p 'state-recover';$activeId=$result.pid
 $badDraw=$second.Replace('public void Describe(SceneDraw draw) { if (Physics is null) draw.Plane("floor", 12, 12); }','public void Describe(SceneDraw draw) { throw new InvalidOperationException("TEST_DRAW_FAILED"); }')
 if($badDraw -ceq $second){throw 'DRAW_FIXTURE_MISMATCH'}
 [IO.File]::WriteAllText($rules,$badDraw);$null=Update $p 'draw-fail' 'GAME_DEV_CANDIDATE_FAILED';if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw 'OLD_LOST_AFTER_DRAW'}
 [IO.File]::WriteAllText($rules,$second+"`n// recovered draw`n");$result=Update $p 'draw-recover';$activeId=$result.pid
 # The session owns read locks on existing SDK files. New files are detected by
 # the receipt inventory and force full verification, which must reject them.
 try{$handle=[IO.File]::Open((Join-Path $sdk 'dev-game.ps1'),[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None);$handle.Dispose();throw 'SDK_LOCK_NOT_HELD'}catch [IO.IOException]{Write-Host 'SDK_READ_LOCK_PASS'}
 $extra=Join-Path $sdk 'sdk-tamper-fixture.tmp';if(Test-Path -LiteralPath $extra){throw 'SDK_TAMPER_FIXTURE_EXISTS'}
 try{
    [IO.File]::WriteAllText($extra,'test');[IO.File]::WriteAllText($rules,$second+"`n// sdk inventory test`n")
    $null=Update $p 'sdk-added-file' 'GAME_DEV_COMPILE_FAILED';if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw 'OLD_LOST_AFTER_SDK_CHANGE'}
 }finally{if(Test-Path -LiteralPath $extra){Remove-Item -LiteralPath $extra}}
 [IO.File]::WriteAllText($rules,$second+"`n// sdk inventory recovered`n");$result=Update $p 'sdk-recover';$activeId=$result.pid
 $shader=Join-Path $game 'candidate.slang';if(Test-Path -LiteralPath $shader){throw 'SHADER_FIXTURE_EXISTS'}
 try{[IO.File]::WriteAllText($shader,'invalid shader');$null=Update $p 'authoring-reject' 'GAME_DEV_AUTHORING_UNSUPPORTED';if(-not (Get-Process -Id $activeId -ErrorAction SilentlyContinue)){throw 'OLD_LOST_AFTER_AUTHORING'}}finally{if(Test-Path -LiteralPath $shader){Remove-Item -LiteralPath $shader}}
 $referenceResources=$null
 for($i=1;$i -le 20;$i++){
    [IO.File]::WriteAllText($rules,$second+"`n// repeat $i`n");$result=Update $p ('repeat-{0:D2}' -f $i);$activeId=$result.pid
    $latest=@(Get-ChildItem -LiteralPath $session -Directory -Filter 'control-*'|Sort-Object Name)[-1]
    $resources=[IO.File]::ReadAllText((Join-Path $latest.FullName 'resources.txt'))
    if($null -eq $referenceResources){$referenceResources=$resources}elseif($resources -cne $referenceResources){throw "RENDERER_RESOURCES_CHANGED $referenceResources -> $resources"}
    Add-Content -LiteralPath (Join-Path $stage 'integration/resources.txt') -Value ("$i $activeId $resources")
 }
 $result=Update $p 'explicit-reset' 'result' 'reset';$activeId=$result.pid
 $p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close();if(-not $p.WaitForExit(60000)){throw 'DEV_STOP_TIMEOUT'};if($p.ExitCode -ne 0){throw "DEV_EXIT $($p.ExitCode)"}
 if(-not ($seen | Where-Object {$_ -match '^SDK_FLOW_READ_LOCKED:'}) -or -not ($seen | Where-Object {$_ -match '^SDK_BINARY_RECEIPT_MATCH'})){throw 'SDK_SESSION_RECEIPT_UNPROVEN'}
 if(Get-Process -Id $activeId -ErrorAction SilentlyContinue){throw 'FINAL_PROCESS_STILL_ALIVE'}
 Write-Host 'INTEGRATION_SWAP_PASS'
}finally{if($p -and -not $p.HasExited){try{$p.StandardInput.WriteLine('{"command":"stop"}');$p.StandardInput.Close()}catch{};if(-not $p.WaitForExit(60000)){Write-Warning 'waiting for processes before releasing GPU';$p.WaitForExit()}}}
