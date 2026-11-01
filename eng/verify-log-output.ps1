#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory=('artifacts/diagnostics/log-output-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),[string]$CoreTimingReferenceDirectory,[string]$NativeTimingReferenceDirectory)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Log output verification needs a new workspace output directory.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_MULTILEVEL_LOOKUP='0'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true);$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskPerformance=[Collections.Generic.List[object]]::new();$taskStatus='failed';$taskFailure=$null
function Get-LogHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Get-LogTextHash([string]$Value){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($Value)))}
function Get-LogSource{
    $taskFiles=[Collections.Generic.List[string]]::new();foreach($taskSourceDirectory in @('src/Engine.Diagnostics','src/Engine.Diagnostics.Runner')){foreach($taskSource in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskSourceDirectory) -File -Recurse|Where-Object{$_.FullName-notmatch'[\\/](obj|bin)[\\/]'-and$_.Extension-in@('.cs','.csproj','.json')}){$taskFiles.Add($taskSource.FullName)}}
    foreach($taskSourceFile in @('src/Engine.DebugConsole/DiagnosticClient.cs','eng/verify-log-output.ps1','spec/log-output.md')){$taskSourcePath=Join-Path $taskRoot $taskSourceFile;if(Test-Path -LiteralPath $taskSourcePath){$taskFiles.Add($taskSourcePath)}}
    @($taskFiles|Sort-Object -Unique|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$_).Replace('\','/');sha256=Get-LogHash $_}})
}
function Check-Log([string]$Name,[bool]$Passed,$Observed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed});if(-not$Passed){throw ('Log check failed: '+$Name)}}
function Invoke-Log([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Log output: '+$Name);$taskClock=[Diagnostics.Stopwatch]::StartNew();$taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE;$taskClock.Stop();$taskLog=($taskLines-join"`n")+"`n";[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskLog,$taskUtf8);$taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;milliseconds=$taskClock.Elapsed.TotalMilliseconds});if($taskExit-ne0){throw ($Name+' failed; see its log.')};return $taskLog
}
function Verify-LogRunner([string]$Id,[string]$Executable,[string[]]$Prefix,[string]$Mode,[string]$Scene,[string]$InputPath){
    $taskDirectory=Join-Path $taskOutput ('runner-'+$Id);$taskRun=[Guid]::NewGuid().ToString('D');$taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardInput=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArg in ($Prefix+@('--serve','--scene',$Scene,'--input',$InputPath,'--output',$taskDirectory,'--runId',$taskRun))){$taskStart.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskError=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.StandardInput.NewLine="`n";$script:taskLogSequence=0;$taskConversation=[Collections.Generic.List[object]]::new()
    try{
        function Exchange-Log([string]$Action,$Checkpoint=$null){
            $script:taskLogSequence++;$taskRequest=ConvertTo-Json -Compress -Depth 32 -InputObject ([ordered]@{protocolVersion=1;sequence=$script:taskLogSequence;runId=$taskRun;action=$Action;checkpoint=$Checkpoint});$taskProcess.StandardInput.WriteLine($taskRequest);$taskProcess.StandardInput.Flush();$taskRead=$taskProcess.StandardOutput.ReadLineAsync();if(-not$taskRead.Wait(30000)){throw 'Log Runner IPC timeout.'};$taskLine=$taskRead.Result;if($null-eq$taskLine-or$taskUtf8.GetByteCount($taskLine)-gt1048576){throw 'Log Runner IPC missing/oversized reply.'};$taskReply=$taskLine|ConvertFrom-Json
            if($taskReply.protocolVersion-ne1-or$taskReply.sequence-ne$script:taskLogSequence-or$taskReply.runId-cne$taskRun-or$taskReply.processId-ne$taskProcess.Id-or$taskReply.mode-cne$Mode-or$taskReply.runtimeHostPath-ine$Executable-or$taskReply.runtimeHostSha256-cne(Get-LogHash $Executable)-or(Get-LogTextHash $taskReply.canonicalState)-cne$taskReply.stateSha256-or$null-ne$taskReply.frame){throw 'Log Runner reply identity/State differs.'}
            $taskBuildDirectory=$(if($Prefix.Count-gt0){Split-Path $Prefix[0]}else{Split-Path $Executable});foreach($taskFile in $taskReply.buildFiles){if((Get-LogHash (Join-Path $taskBuildDirectory $taskFile.name))-cne$taskFile.sha256){throw 'Log Runner Build file differs.'}}
            $taskBuildText=(@($taskReply.buildFiles|ForEach-Object{$_.name+'='+$_.sha256})-join"`n")+"`n";if((Get-LogTextHash $taskBuildText)-cne$taskReply.buildHash){throw 'Log Runner Build aggregate differs.'}
            $taskConversation.Add([ordered]@{request=$taskRequest;reply=$taskLine});return $taskReply
        }
        $taskHello=Exchange-Log 'hello';$taskInitialHash=Get-LogHash (Join-Path $taskDirectory 'live-prefix.json');$taskInitialLogHash=Get-LogHash (Join-Path $taskDirectory 'telemetry.json');$taskOne=Exchange-Log 'step';$taskTwo=Exchange-Log 'step'
        $taskJournalRows=@(Get-Content -LiteralPath (Join-Path $taskDirectory 'live-prefix.ndjson'));$taskLastCommit=$taskJournalRows[-1]|ConvertFrom-Json
        Check-Log ($Id+'-step-appends-without-full-rewrite') ((Get-LogHash (Join-Path $taskDirectory 'live-prefix.json'))-ceq$taskInitialHash-and(Get-LogHash (Join-Path $taskDirectory 'telemetry.json'))-ceq$taskInitialLogHash-and$taskJournalRows.Count-eq10-and$taskLastCommit.action-ceq'commit'-and$taskLastCommit.sequence-eq$taskTwo.sequence) 'Tick0 complete base remains; 2 State/attempt pairs and 3 request commits append and flush before the last reply.'
        $taskCheckpoint=(Exchange-Log 'checkpoint').checkpoint;$taskStrict=Get-Content -LiteralPath (Join-Path $taskDirectory 'live-prefix.json') -Raw|ConvertFrom-Json
        Check-Log ($Id+'-strict-checkpoint-full-compatible') ($taskCheckpoint.tick-eq2-and$taskStrict.states.Count-eq3-and$taskStrict.states[-1].sha256-ceq$taskTwo.stateSha256-and-not$taskStrict.complete) $taskStrict.states.Count
        $taskTerminal=Exchange-Log 'run';$taskTerminalLive=Get-Content -LiteralPath (Join-Path $taskDirectory 'live-prefix.json') -Raw|ConvertFrom-Json
        Check-Log ($Id+'-terminal-full-history-complete') ($taskTerminalLive.complete-and$taskTerminalLive.states.Count-eq56-and$taskTerminalLive.states[-1].canonicalJson-ceq$taskTerminal.canonicalState) $taskTerminalLive.states.Count
        $taskRestored=Exchange-Log 'restore' $taskCheckpoint;$taskRestoreBase=Get-Content -LiteralPath (Join-Path $taskDirectory 'live-prefix.json') -Raw|ConvertFrom-Json
        Check-Log ($Id+'-restore-classified-full-prefix') ($taskRestoreBase.kind-ceq'verified-reconstructed-prefix-plus-observed-suffix'-and$taskRestoreBase.states.Count-eq3-and$taskRestored.canonicalState-ceq$taskTwo.canonicalState-and($taskTerminal.canonicalState|ConvertFrom-Json).status-ceq'SUCCESS') $taskRestoreBase.kind
        $taskBad=$taskCheckpoint|ConvertTo-Json -Depth 32|ConvertFrom-Json;$taskBad.buildHash='0'*64;$taskRejected=Exchange-Log 'restore' $taskBad
        Check-Log ($Id+'-bad-restore-state-held') ($taskRejected.status-ceq'rejected'-and$taskRejected.errorCode-ceq'CHECKPOINT_BUILD'-and$taskRejected.canonicalState-ceq$taskRestored.canonicalState) $taskRejected.errorCode
        $taskReset=Exchange-Log 'reset';$taskFinal=Exchange-Log 'step';$taskBeforeKill=Get-LogHash (Join-Path $taskDirectory 'live-prefix.json')
        Check-Log ($Id+'-reset-archives-strict-previous-epoch') ((Test-Path -LiteralPath (Join-Path $taskDirectory 'live-0001.json'))-and($taskReset.canonicalState|ConvertFrom-Json).tick-ceq'0'-and$taskFinal.canonicalState-ceq$taskOne.canonicalState) 'Reset preserves prior reconstructed epoch; new observed prefix is separate.'
        $taskProcess.Kill($true);if(-not$taskProcess.WaitForExit(5000)){throw 'Log Runner kill timeout.'}
        Check-Log ($Id+'-real-kill-no-eager-full-rewrite') ($taskProcess.ExitCode-ne0-and(Get-LogHash (Join-Path $taskDirectory 'live-prefix.json'))-ceq$taskBeforeKill) $taskProcess.ExitCode
        $taskRecovery=(Invoke-Log ($Id+'-recover-killed') $Executable ($Prefix+@('--recover',$taskDirectory)))|ConvertFrom-Json;$taskRecovered=Get-Content -LiteralPath (Join-Path $taskDirectory 'live-prefix.json') -Raw|ConvertFrom-Json;$taskTelemetry=Get-Content -LiteralPath (Join-Path $taskDirectory 'telemetry.json') -Raw|ConvertFrom-Json;$taskReference=Get-Content -LiteralPath (Join-Path $taskDirectory 'reference-replay.json') -Raw|ConvertFrom-Json
        Check-Log ($Id+'-kill-recovers-every-accepted-state') ($taskRecovery.sequence-eq$script:taskLogSequence-and$taskRecovery.epoch-eq3-and-not$taskRecovery.incompleteTail-and$taskRecovered.kind-ceq'observed-lossless-prefix'-and-not$taskRecovered.complete-and$taskRecovered.states.Count-eq2-and$taskRecovered.states[1].canonicalJson-ceq$taskFinal.canonicalState-and$taskTelemetry.accepted-eq1-and$taskTelemetry.events[0].tick-eq1-and$taskReference.complete-and$taskReference.states.Count-eq56) $taskRecovery
        foreach($taskState in $taskRecovered.states){if($taskState.canonicalJson-cne$taskReference.states[$taskState.tick].canonicalJson-or(Get-LogTextHash $taskState.canonicalJson)-cne$taskState.sha256){throw 'Recovered State differs from bound reference.'}}
        Check-Log ($Id+'-source-input-build-retained') ($taskRecovered.runId-ceq$taskRun-and$taskRecovered.buildHash-ceq$taskFinal.buildHash-and$taskRecovered.sourceSha256-ceq(Get-LogHash $Scene)-and$taskRecovered.inputSha256-ceq(Get-LogHash $InputPath)) $taskRecovered.buildHash
    }finally{
        if(-not$taskProcess.HasExited){$taskProcess.Kill($true);$null=$taskProcess.WaitForExit(5000)};[IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-runner.stderr.log')),$taskError.GetAwaiter().GetResult(),$taskUtf8);[IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-ipc.json')),(ConvertTo-Json -Depth 64 -InputObject $taskConversation.ToArray())+"`n",$taskUtf8);$taskProcess.Dispose()
    }
    $taskNormalDirectory=Join-Path $taskOutput ('normal-'+$Id);$taskNormalStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskNormalStart.UseShellExecute=$false;$taskNormalStart.CreateNoWindow=$true;$taskNormalStart.RedirectStandardInput=$true;$taskNormalStart.RedirectStandardOutput=$true;$taskNormalStart.RedirectStandardError=$true
    foreach($taskArg in ($Prefix+@('--serve','--scene',$Scene,'--input',$InputPath,'--output',$taskNormalDirectory,'--runId',$taskRun))){$taskNormalStart.ArgumentList.Add($taskArg)}
    $taskNormal=[Diagnostics.Process]::Start($taskNormalStart);$taskNormal.StandardInput.NewLine="`n";$taskNormalError=$taskNormal.StandardError.ReadToEndAsync()
    try{
        $taskNormal.StandardInput.WriteLine((ConvertTo-Json -Compress -InputObject ([ordered]@{protocolVersion=1;sequence=1;runId=$taskRun;action='step';checkpoint=$null})));$taskNormal.StandardInput.Flush();$taskReplyRead=$taskNormal.StandardOutput.ReadLineAsync();if(-not$taskReplyRead.Wait(30000)){throw 'Normal EOF Runner timed out.'};$taskNormalReply=$taskReplyRead.Result|ConvertFrom-Json;$taskNormal.StandardInput.Close();if(-not$taskNormal.WaitForExit(30000)){throw 'Normal EOF Runner did not close.'};$taskFull=Get-Content -LiteralPath (Join-Path $taskNormalDirectory 'live-prefix.json') -Raw|ConvertFrom-Json
        Check-Log ($Id+'-normal-eof-strict-full-save') ($taskNormal.ExitCode-eq0-and$taskFull.states.Count-eq2-and$taskFull.states[-1].canonicalJson-ceq$taskNormalReply.canonicalState) $taskNormal.ExitCode
    }finally{if(-not$taskNormal.HasExited){$taskNormal.Kill($true);$null=$taskNormal.WaitForExit(5000)};[IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-normal.stderr.log')),$taskNormalError.GetAwaiter().GetResult(),$taskUtf8);$taskNormal.Dispose()}
}
Push-Location $taskRoot
try{
    $taskSourceBefore=@(Get-LogSource);[IO.File]::WriteAllText((Join-Path $taskOutput 'source-before.json'),(ConvertTo-Json -Depth 8 -InputObject $taskSourceBefore)+"`n",$taskUtf8)
    $taskProject='src/Engine.Diagnostics.Runner/Engine.Diagnostics.Runner.csproj';$taskCore=Join-Path $taskOutput 'coreclr';$taskNative=Join-Path $taskOutput 'native'
    $null=Invoke-Log 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $null=Invoke-Log 'core-build' $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','-p:PublishAot=false','--no-restore','-o',$taskCore)
    $null=Invoke-Log 'aot-publish' $taskDotnet @('publish',$taskProject,'-c','Release','-r','win-x64','-p:PublishAot=true','--no-restore','-o',$taskNative)
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskId=$taskMode.ToLowerInvariant();$taskExecutable=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskNative 'Engine.Diagnostics.Runner.exe'});[string[]]$taskPrefix=@(if($taskMode-ceq'CoreCLR'){Join-Path $taskCore 'Engine.Diagnostics.Runner.dll'})
        $taskSuiteDirectory=Join-Path $taskOutput ('suite-'+$taskId);[string[]]$taskSuiteArguments=$taskPrefix+@('--log-output',(Join-Path $taskRoot 'tests/diagnostics/manifest.json'),'--output',$taskSuiteDirectory);$taskTimingReference=$null
        $taskReferenceDirectory=$(if($taskMode-ceq'CoreCLR'){$CoreTimingReferenceDirectory}else{$NativeTimingReferenceDirectory})
        if(-not[string]::IsNullOrEmpty($taskReferenceDirectory)){$taskSuiteArguments+=@('--skip-log-timing')}
        $taskSuite=(Invoke-Log ($taskId+'-suite') $taskExecutable $taskSuiteArguments)|ConvertFrom-Json
        Check-Log ($taskId+'-suite-major-paths') ($taskSuite.status-ceq'passed'-and$taskSuite.mode-ceq$taskMode-and$taskSuite.checks.Count-eq32-and@($taskSuite.checks|Where-Object{-not$_.passed}).Count-eq0) $taskSuite.checks.Count
        $taskTiming=$taskSuite.logTiming
        if(-not[string]::IsNullOrEmpty($taskReferenceDirectory)){$taskReferencePath=Join-Path ([IO.Path]::GetFullPath($taskReferenceDirectory)) ('suite-'+$taskId+'/report.json');$taskTiming=(Get-Content -LiteralPath $taskReferencePath -Raw|ConvertFrom-Json).logTiming;$taskTimingReference=[ordered]@{path=$taskReferencePath;sha256=Get-LogHash $taskReferencePath;scope='Earlier unchanged Telemetry/MeasureLogs implementation measurement retained; current journal-only repair does not trigger another performance sample.'}}
        Check-Log ($taskId+'-fixed-log-measurement-retained') ($taskTiming.offMilliseconds.Count-eq7-and$taskTiming.onMilliseconds.Count-eq7-and$taskTiming.targetMet-eq($taskTiming.overheadPercent-le5)-and$taskTiming.method.StartsWith('3 warmup pairs;7 alternating ON/OFF samples;20 complete fixed course replays per sample;',[StringComparison]::Ordinal)) $taskTiming
        $taskPerformance.Add([ordered]@{mode=$taskMode;allocation=$taskSuite.allocation;replyAllocation=$taskSuite.replyAllocation;fixedLogOverhead=$taskTiming;timingReference=$taskTimingReference})
        Verify-LogRunner $taskId $taskExecutable $taskPrefix $taskMode (Join-Path $taskSuiteDirectory 'corrected.jsonc') (Join-Path $taskSuiteDirectory 'input.json')
    }
    $taskSourceAfter=@(Get-LogSource);[IO.File]::WriteAllText((Join-Path $taskOutput 'source-after.json'),(ConvertTo-Json -Depth 8 -InputObject $taskSourceAfter)+"`n",$taskUtf8);Check-Log 'tested-source-unchanged' ((ConvertTo-Json -Compress -InputObject $taskSourceBefore)-ceq(ConvertTo-Json -Compress -InputObject $taskSourceAfter)) $taskSourceAfter.Count
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.ToString();[IO.File]::WriteAllText((Join-Path $taskOutput 'failure.txt'),$taskFailure+"`n"+$_.ScriptStackTrace,$taskUtf8);Write-Error $taskFailure -ErrorAction Continue}
finally{
    [IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),(ConvertTo-Json -Depth 64 -InputObject ([ordered]@{schemaVersion=1;event='engine.diagnostics.log-output.verification';status=$taskStatus;sourceCommit=(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) rev-parse HEAD).Trim();commands=$taskCommands.ToArray();checks=$taskChecks.ToArray();performance=$taskPerformance.ToArray();failure=$taskFailure;limitations=@('Windows x64 only; GPU/visible UI/other targets unverified by this scoped script.','Process kill recovery covers flushed complete commits; power-loss durability is not certified.','Original fixed log overhead conditions and 5% target are preserved; output/disk I/O is outside that historical benchmark.','No full old regression/fresh clone/CI/formal evidence archive audit.') }))+"`n",$taskUtf8);Pop-Location
}
if($taskStatus-ne'passed'){throw ('Log output verification failed: '+$taskFailure)}
Write-Host ('Log output evidence: '+$taskOutput)
