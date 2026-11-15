#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][ValidateSet('coreclr','native')][string]$Mode,
    [Parameter(Mandatory)][string]$VersionOneDirectory,
    [Parameter(Mandatory)][string]$VersionThreeDirectory,
    [string]$FallbackSnapshot,
    [string]$FallbackRequest
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Restart evidence requires a new directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$taskFixtureData=Get-Content -LiteralPath $Fixture -Raw|ConvertFrom-Json
$taskInputSha=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes(('fixed-input-v1:'+($taskFixtureData.inputRaw)+':100'))))
[IO.File]::WriteAllText((Join-Path $taskOutput 'input-contract.txt'),('fixed-input-v1:'+($taskFixtureData.inputRaw)+':100'),$taskUtf8)
$taskProcesses=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskCycles=[Collections.Generic.List[object]]::new();$taskStates=[Collections.Generic.List[object]]::new()
$taskRestartSamples=[Collections.Generic.List[double]]::new();$taskStatus='failed';$taskFailure=$null;$taskCurrent=$null;$taskExpectedRaw=[bigint]0
function Write-RestartJson([string]$Path,$Value){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 80)+"`n",$taskUtf8)}
function Get-RestartHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Get-RestartTextHash([string]$Text){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($Text)))}
function Confirm-Restart([string]$Name,[bool]$Passed,$Observed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed});if(-not$Passed){throw ('Restart check failed: '+$Name)}}
function Read-RestartLine($Session){
    $taskRead=$Session.process.StandardOutput.ReadLineAsync()
    if(-not$taskRead.Wait(30000)){throw 'Runner read timed out. This session is terminated before another read.'}
    $taskLine=$taskRead.GetAwaiter().GetResult()
    if($null-eq$taskLine){return $null}
    if($taskUtf8.GetByteCount($taskLine)-gt4194304){throw 'Runner reply exceeded frozen Host JSON bound.'}
    $taskReply=$taskLine|ConvertFrom-Json
    [IO.File]::WriteAllText((Join-Path $Session.directory ('reply-'+('{0:D4}'-f$taskReply.sequence)+'.json')),$taskLine+"`n",$taskUtf8)
    return $taskReply
}
function Confirm-RestartIdentity($Session,$Reply){
    if($Reply.schemaVersion-ne1-or$Reply.sequence-ne$Session.sequence-or$Reply.processId-ne$Session.process.Id-or$Reply.codeFactor-ne$Session.factor-or
        $Reply.mode-cne$(if($Mode-ceq'coreclr'){'CoreCLR'}else{'NativeAOT'})-or$Reply.dynamicCodeUpdatePerformed-or
        $Reply.runtimeVersion-cne'10.0.14'-or$Reply.architecture-cne'X64'-or$Reply.runtimeIdentifier-cne'win-x64'-or$Reply.runtimeHostPath-ine$Session.executable-or
        $Reply.runtimeHostSha256-cne(Get-RestartHash $Session.executable)-or
        $Reply.stateSha256-cne(Get-RestartTextHash $Reply.canonicalState)-or$Reply.codeHash-cne$Reply.state.codeHash){throw 'Actual Runner identity/state/code binding failed.'}
    $taskExpectedFiles=$(if($Mode-ceq'coreclr'){@('Engine.Core.dll','Engine.Reload.Runner.dll','Engine.Reload.dll')}else{@('Engine.Reload.Runner.exe')})
    if(@($Reply.buildFiles).Count-ne$taskExpectedFiles.Count){throw 'Actual Runner mandatory Build file count differs.'}
    foreach($taskFile in $Reply.buildFiles){
        if($taskFile.path-cnotin$taskExpectedFiles){throw 'Unexpected actual Runner Build file.'}
        $taskPath=Join-Path $Session.buildDirectory $taskFile.path
        if($taskFile.sha256-cne(Get-RestartHash $taskPath)-or$taskFile.bytes-ne(Get-Item -LiteralPath $taskPath).Length){throw 'Actual Runner Build bytes differ.'}
    }
    $taskBuildCanonical=ConvertTo-Json -InputObject @($Reply.buildFiles) -Depth 8 -Compress
    $taskActualBuildHash=Get-RestartTextHash $taskBuildCanonical
    $taskActualCodeHash=Get-RestartTextHash ('limited-gameplay-compile-time-factor:'+$Session.factor+':actual-build:'+$taskActualBuildHash)
    if($Reply.buildHash-cne$taskActualBuildHash-or$Reply.codeHash-cne$taskActualCodeHash){throw 'Runner aggregate Build/code hash differs from mandatory actual files.'}
}
function Start-RestartRunner([int]$Factor,[string]$Id,[string]$SnapshotPath='', [bool]$AllowCodeChange=$false,[bool]$ExpectRejected=$false){
    $taskBuild=$(if($Factor-eq1){$VersionOneDirectory}else{$VersionThreeDirectory})
    $taskSessionDir=Join-Path $taskOutput $Id;New-Item -ItemType Directory -Path $taskSessionDir | Out-Null
    $taskExecutable=$(if($Mode-ceq'coreclr'){$Dotnet}else{Join-Path $taskBuild 'Engine.Reload.Runner.exe'})
    $taskArgs=@('--serve','--inputSha256',$taskInputSha,'--output',(Join-Path $taskSessionDir 'runner'))
    if($SnapshotPath){$taskArgs+=@('--snapshot',$SnapshotPath)}
    if($AllowCodeChange){$taskArgs+='--allowCodeChange'}
    if($Mode-ceq'coreclr'){$taskArgs=@((Join-Path $taskBuild 'Engine.Reload.Runner.dll'))+$taskArgs}
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskExecutable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardInput=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $taskArgs){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskInfo
    if(-not$taskProcess.Start()){throw 'Actual Runner Process.Start failed.'}
    $taskProcess.StandardInput.NewLine="`n"
    $taskSession=[pscustomobject]@{process=$taskProcess;sequence=0;directory=$taskSessionDir;buildDirectory=$taskBuild;factor=$Factor;executable=$taskExecutable;arguments=$taskArgs;errorRead=$taskProcess.StandardError.ReadToEndAsync();closed=$false;ready=$null}
    $taskProcesses.Add($taskSession)
    $taskReady=Read-RestartLine $taskSession
    if($ExpectRejected){
        if($null-ne$taskReady-and$taskReady.status-cne'rejected'){throw 'Corrupt Snapshot candidate was accepted.'}
        if(-not$taskProcess.WaitForExit(30000)-or$taskProcess.ExitCode-eq0){throw 'Rejected snapshot process did not terminate with failure.'}
        return $taskSession
    }
    if($null-eq$taskReady-or$taskReady.status-cne'ready'){throw 'Actual Runner did not provide an accepted ready reply.'}
    Confirm-RestartIdentity $taskSession $taskReady;$taskSession.ready=$taskReady
    return $taskSession
}
function Exchange-Restart($Session,[string]$Action,$Transaction=$null,[string]$InputRaw=''){
    $Session.sequence++
    $taskRequest=[ordered]@{schemaVersion=1;sequence=$Session.sequence;action=$Action;transaction=$Transaction;inputRaw=$(if($InputRaw){$InputRaw}else{$null})}
    $taskJson=$taskRequest|ConvertTo-Json -Depth 80 -Compress
    if($taskUtf8.GetByteCount($taskJson)-gt32768){throw 'Runner request exceeds bounded IPC size.'}
    [IO.File]::WriteAllText((Join-Path $Session.directory ('request-'+('{0:D4}'-f$Session.sequence)+'.json')),$taskJson+"`n",$taskUtf8)
    $Session.process.StandardInput.WriteLine($taskJson);$Session.process.StandardInput.Flush()
    $taskReply=Read-RestartLine $Session
    if($null-eq$taskReply){throw 'Runner exited before request reply.'}
    Confirm-RestartIdentity $Session $taskReply
    return $taskReply
}
function Close-Restart($Session,[bool]$Graceful=$true){
    if($Session.closed){return}
    if(-not$Session.process.HasExited){
        if($Graceful){$null=Exchange-Restart $Session 'exit';if(-not$Session.process.WaitForExit(30000)){throw 'Runner orderly exit timed out.'}}
        else{$Session.process.Kill($true);$null=$Session.process.WaitForExit(5000)}
    }
    [IO.File]::WriteAllText((Join-Path $Session.directory 'stderr.log'),$Session.errorRead.GetAwaiter().GetResult(),$taskUtf8)
    Write-RestartJson (Join-Path $Session.directory 'process.json') ([ordered]@{processId=$Session.process.Id;executable=$Session.executable;arguments=$Session.arguments;factor=$Session.factor;exitCode=$Session.process.ExitCode;graceful=$Graceful})
    $Session.closed=$true
}
try{
    Confirm-Restart 'frozen-fixture' ((Get-RestartHash $Fixture)-ceq'78274f52234dac0930187c7079ebb514a6b8164e87187c96c5cc97ce6f207f11') '100 rebuild/restart swaps of two precompiled versions.'
    if($FallbackSnapshot){
        $taskFallback=Get-Content -LiteralPath $FallbackSnapshot -Raw|ConvertFrom-Json
        $taskFallbackRequest=Get-Content -LiteralPath $FallbackRequest -Raw|ConvertFrom-Json
        $taskLoopInputSha=$taskInputSha;$taskInputSha=$taskFallback.state.inputSha256
        $taskFallbackRunner=Start-RestartRunner 3 'actual-alc-failure-fallback' $FallbackSnapshot $true
        $taskFallbackReady=$taskFallbackRunner.ready
        Confirm-Restart 'actual-alc-failure-snapshot-new-process-restore' ($taskFallbackRequest.status-ceq'restart-required'-and$taskFallbackRequest.oldProcessId-gt0-and-not$taskFallbackRequest.replacementRunnerStarted-and
            -not$taskFallbackRequest.failure.unloaded-and$taskFallbackRequest.failure.restartRequired-and$taskFallbackRequest.stateSha256-ceq$taskFallback.stateSha256-and$taskFallbackReady.processId-ne$taskFallbackRequest.oldProcessId-and
            $taskFallbackReady.state.tick-eq$taskFallback.state.tick-and$taskFallbackReady.state.inputCursor-eq$taskFallback.state.inputCursor-and$taskFallbackReady.state.revision-eq$taskFallback.state.revision-and
            ($taskFallbackReady.state.values|ConvertTo-Json -Compress)-ceq($taskFallback.state.values|ConvertTo-Json -Compress)-and
            ($taskFallbackReady.state.descriptor|ConvertTo-Json -Depth 20 -Compress)-ceq($taskFallback.state.descriptor|ConvertTo-Json -Depth 20 -Compress)-and
            ($taskFallbackReady.snapshot.pending|ConvertTo-Json -Depth 20 -Compress)-ceq($taskFallback.pending|ConvertTo-Json -Depth 20 -Compress)-and
            ($taskFallbackReady.snapshot.journal|ConvertTo-Json -Depth 20 -Compress)-ceq($taskFallback.journal|ConvertTo-Json -Depth 20 -Compress)-and
            $taskFallbackReady.state.codeEpoch-eq($taskFallback.state.codeEpoch+1)-and$taskFallbackReady.state.simEpoch-eq($taskFallback.state.simEpoch+1)-and
            $taskFallbackReady.state.branches[-1].parentId-ceq$taskFallback.state.branchId) @{inputSha256=$taskInputSha;failureRequestSha256=(Get-RestartHash $FallbackRequest);snapshotSha256=(Get-RestartHash $FallbackSnapshot);newPid=$taskFallbackReady.processId;oldPid=$taskFallbackRequest.oldProcessId}
        $taskFallbackTick=Exchange-Restart $taskFallbackRunner 'step' $null $taskFixtureData.inputRaw
        $taskFallbackPriorRaw=[bigint](($taskFallback.state.values|Where-Object fieldId -eq 1).raw)
        $taskFallbackStepRaw=[bigint](($taskFallback.state.values|Where-Object fieldId -eq 2).raw)
        $taskFallbackExpected=$taskFallbackPriorRaw+$taskFallbackStepRaw*3
        Confirm-Restart 'actual-alc-failure-fallback-new-code-input-suffix' ($taskFallbackTick.status-ceq'ok'-and($taskFallbackTick.state.values|Where-Object fieldId -eq 1).raw-ceq$taskFallbackExpected.ToString()-and$taskFallbackTick.state.tick-eq($taskFallback.state.tick+1)) $taskFallbackTick.stateSha256
        Write-RestartJson (Join-Path $taskOutput 'actual-alc-fallback.json') ([ordered]@{status='passed';oldProcessId=$taskFallbackRequest.oldProcessId;newProcessId=$taskFallbackTick.processId;failureRequestSha256=(Get-RestartHash $FallbackRequest);snapshotSha256=(Get-RestartHash $FallbackSnapshot);inputSha256=$taskInputSha;ready=$taskFallbackReady;nextTick=$taskFallbackTick;replacementRunnerStarted=$true;scope='Actual new compiled Runner restores the exact limited Host snapshot produced after retained-delegate ALC unload failure. This is separate from the 100-cycle benchmark.'})
        Close-Restart $taskFallbackRunner;$taskInputSha=$taskLoopInputSha
    }
    $taskCurrent=Start-RestartRunner 3 'initial'
    $taskInitial=$taskCurrent.ready
    for($taskCycle=1;$taskCycle-le100;$taskCycle++){
        $taskFactor=$(if($taskCycle%2){1}else{3});$taskStepRaw=$(if($taskCycle%2){$taskFixtureData.oddStepRaw}else{$taskFixtureData.evenStepRaw})
        $taskBefore=Exchange-Restart $taskCurrent 'snapshot'
        $taskTransaction=[ordered]@{txId=[guid]::NewGuid().ToString('D');expectedRevision=$taskBefore.state.revision;reason=('cycle-'+$taskCycle+' runtime numeric edit');changes=@([ordered]@{fieldId=2;newRaw=$taskStepRaw});undoOf=$null}
        $taskQueued=Exchange-Restart $taskCurrent 'queue' $taskTransaction
        Confirm-Restart ('cycle-'+$taskCycle+'-queue-held') ($taskQueued.status-ceq'ok'-and$taskQueued.canonicalState-ceq$taskBefore.canonicalState-and@($taskQueued.snapshot.pending).Count-eq1) $taskQueued.stateSha256
        $taskSnapshotPath=Join-Path $taskOutput ('snapshot-'+('{0:D3}'-f$taskCycle)+'.json');Write-RestartJson $taskSnapshotPath $taskQueued.snapshot
        if($taskCycle-in@(25,50,75)){
            $taskBad=$taskQueued.snapshot|ConvertTo-Json -Depth 80|ConvertFrom-Json;$taskBad.contentSha256='0'*64
            $taskBadPath=Join-Path $taskOutput ('invalid-snapshot-'+$taskCycle+'.json');Write-RestartJson $taskBadPath $taskBad
            $taskRejected=Start-RestartRunner $taskFactor ('rejected-'+$taskCycle) $taskBadPath $true $true
            Close-Restart $taskRejected $false
            $taskHeld=Exchange-Restart $taskCurrent 'snapshot'
            Confirm-Restart ('cycle-'+$taskCycle+'-failed-candidate-old-process-and-full-snapshot-held') ($taskHeld.processId-eq$taskBefore.processId-and$taskHeld.canonicalState-ceq$taskBefore.canonicalState-and$taskHeld.snapshot.contentSha256-ceq$taskQueued.snapshot.contentSha256) $taskHeld.stateSha256
        }
        $taskClock=[Diagnostics.Stopwatch]::StartNew()
        $taskCandidate=Start-RestartRunner $taskFactor ('accepted-'+('{0:D3}'-f$taskCycle)) $taskSnapshotPath $true
        $taskRestored=$taskCandidate.ready
        Confirm-Restart ('cycle-'+$taskCycle+'-actual-new-pid-build-and-compatible-snapshot') ($taskRestored.processId-ne$taskBefore.processId-and$taskRestored.buildHash-cne$taskBefore.buildHash-and$taskRestored.codeHash-cne$taskBefore.codeHash-and
            $taskRestored.state.tick-eq$taskBefore.state.tick-and$taskRestored.state.inputCursor-eq$taskBefore.state.inputCursor-and$taskRestored.state.revision-eq$taskBefore.state.revision-and
            (($taskRestored.state.values|ConvertTo-Json -Compress)-ceq($taskBefore.state.values|ConvertTo-Json -Compress))-and$taskRestored.state.codeEpoch-eq($taskBefore.state.codeEpoch+1)-and$taskRestored.state.simEpoch-eq($taskBefore.state.simEpoch+1)-and@($taskRestored.snapshot.pending).Count-eq1) @{oldPid=$taskBefore.processId;newPid=$taskRestored.processId;oldBuild=$taskBefore.buildHash;newBuild=$taskRestored.buildHash}
        $taskStepped=Exchange-Restart $taskCandidate 'step' $null $taskFixtureData.inputRaw
        $taskExpectedRaw+=([bigint]$taskStepRaw)*$taskFactor
        $taskRaw=($taskStepped.state.values|Where-Object fieldId -eq 1).raw
        Confirm-Restart ('cycle-'+$taskCycle+'-new-code-next-tick-and-branch') ($taskStepped.status-ceq'ok'-and$taskRaw-ceq$taskExpectedRaw.ToString([Globalization.CultureInfo]::InvariantCulture)-and$taskStepped.state.tick-eq$taskCycle-and$taskStepped.state.inputCursor-eq$taskCycle-and$taskStepped.state.revision-eq$taskCycle-and$taskStepped.state.codeEpoch-eq$taskCycle-and$taskStepped.state.simEpoch-eq$taskCycle-and$taskStepped.state.branches[-1].parentId-ceq$taskBefore.state.branchId-and$taskStepped.state.branches[-1].changeTick-eq($taskCycle-1)-and$taskStepped.state.branches[-1].codeHash-ceq$taskStepped.codeHash) $taskStepped.stateSha256
        Close-Restart $taskCurrent
        $taskCurrent=$taskCandidate;$taskClock.Stop();$taskRestartSamples.Add($taskClock.Elapsed.TotalMilliseconds)
        $taskCycles.Add([ordered]@{cycle=$taskCycle;oldProcessId=$taskBefore.processId;newProcessId=$taskStepped.processId;oldBuildHash=$taskBefore.buildHash;newBuildHash=$taskStepped.buildHash;codeFactor=$taskFactor;inputRaw=$taskFixtureData.inputRaw;stepRaw=$taskStepRaw;restoredCanonicalState=$taskRestored.canonicalState;canonicalState=$taskStepped.canonicalState;stateSha256=$taskStepped.stateSha256;snapshotPath=[IO.Path]::GetFileName($taskSnapshotPath);snapshotSha256=(Get-RestartHash $taskSnapshotPath);restartMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
        $taskStates.Add([ordered]@{cycle=$taskCycle;canonicalState=$taskStepped.canonicalState;stateSha256=$taskStepped.stateSha256})
    }
    Confirm-Restart 'all-100-final-independent-raw-oracle' ($taskExpectedRaw.ToString([Globalization.CultureInfo]::InvariantCulture)-ceq$taskFixtureData.expectedFinalPositionRaw-and$taskStates.Count-eq100) $taskExpectedRaw.ToString()
    Close-Restart $taskCurrent
    Write-RestartJson (Join-Path $taskOutput 'cycle-states.json') @($taskStates.ToArray())
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    foreach($taskSession in $taskProcesses){try{Close-Restart $taskSession $false}catch{if(-not$taskSession.process.HasExited){$taskSession.process.Kill($true);$null=$taskSession.process.WaitForExit(5000)}}}
    $taskSorted=@($taskRestartSamples|Sort-Object)
    $taskP95=$(if($taskSorted.Count){$taskSorted[[Math]::Ceiling($taskSorted.Count*.95)-1]}else{$null})
    Write-RestartJson (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;suiteVersion='w27-real-restart-restore-v1';status=$taskStatus;failure=$taskFailure;mode=$Mode;generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');fixtureSha256=(Get-RestartHash $Fixture);inputSha256=$taskInputSha;initialCanonicalState=$taskInitial.canonicalState;cycles=@($taskCycles.ToArray());checks=@($taskChecks.ToArray());processCount=$taskProcesses.Count;actualSuccessfulRestartCount=$taskCycles.Count;dynamicCodeUpdatePerformed=$false;timing=[ordered]@{operation='snapshot-candidate-start-ready-step-and-old-process-exit';milliseconds=@($taskRestartSamples.ToArray());p50=$(if($taskSorted.Count){$taskSorted[[Math]::Ceiling($taskSorted.Count*.5)-1]}else{$null});p95=$taskP95;maximum=$(if($taskSorted.Count){$taskSorted[-1]}else{$null});goalP95=15000;goalMet=($null-ne$taskP95-and$taskP95-le15000);scope='100 switches between two actually rebuilt versions. Excludes build/publish time, includes process startup/DTO restore/first suffix tick/old Runner exit.'};scope='Compatible full limited-Host DTO Snapshot, pending Data commands and journal; actual different PIDs and compiled Build hashes; old process retained until candidate restore and first suffix tick succeed. Not a general ECS World Snapshot.'})
    foreach($taskSession in $taskProcesses){$taskSession.process.Dispose()}
}
if($taskStatus-cne'passed'){throw $taskFailure}
Write-Output ('Actual restart verification passed: '+(Join-Path $taskOutput 'report.json'))
