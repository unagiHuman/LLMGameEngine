#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$ConsoleCoreClrDirectory,
    [Parameter(Mandatory)][string]$ConsoleNativeExecutable,
    [Parameter(Mandatory)][string]$RepositoryDirectory,
    [switch]$Gpu,
    [switch]$UpdateLocks
)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Diagnostic evidence must stay in this workspace.'}
if(Test-Path -LiteralPath $taskOutput){throw 'Diagnostic verification requires a new output directory.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not(Test-Path -LiteralPath $taskDotnet)){$taskDotnet=(Get-Command dotnet -ErrorAction Stop).Source}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_MULTILEVEL_LOOKUP='0'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskFailureDetail=$null;$taskCpuStatus='unverified';$taskGpuStatus='unverified';$taskSourceCommit=$null
$taskPerformance=[Collections.Generic.List[object]]::new()
$taskExpectedRuntime=(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw|ConvertFrom-Json).sdk.runtimeVersion
$taskCore=Join-Path $taskOutput 'coreclr';$taskNative=Join-Path $taskOutput 'native'
$taskRequiredClr=@('Engine.Contracts.dll','Engine.Core.dll','Engine.Course.dll','Engine.Diagnostics.Runner.dll','Engine.Diagnostics.dll','Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Silk.NET.Core.dll','Silk.NET.Vulkan.dll')
[Array]::Sort($taskRequiredClr,[StringComparer]::Ordinal)
$taskExpectedSuite=@(
 'frozen-scenes-created-by-shared-handler','bounded-ring-rate-exact-counters','telemetry-allowlist-rejects-arbitrary-content','telemetry-repeat-canonical-equal',
 'gltf-two-cooks-exact','gltf-positive-independent-fixed-values','gltf-duplicate-property','gltf-uri-escape','gltf-network-uri','gltf-unsupported-texture','gltf-accessor-bounds','gltf-alignment','gltf-index-range','gltf-binary-nonfinite','gltf-buffer-truncated',
 'lossless-full-traces-and-independent-outcomes','first-metadata-zero-gameplay-thirtysix','reconvergence-first-difference-linear-control','trace-gap-rejected','trace-duplicate-tick-rejected','trace-state-hash-rejected','trace-terminal-suffix-rejected','trace-input-binding-rejected','trace-other-valid-input-rejected','trace-incomplete-rejected','trace-mixed-build-rejected',
 'checkpoint-prefix-exact-state','checkpoint-suffix-all-states-equal','checkpoint-invalid-build-state-held','checkpoint-invalid-state-state-held','checkpoint-other-source-state-held','checkpoint-other-input-state-held','checkpoint-rule-state-held','checkpoint-missing-state-state-held','checkpoint-null-state-state-held','checkpoint-forged-position-state-held','checkpoint-external-invalid-source-state-held','checkpoint-external-invalid-input-state-held',
 'frame-codec-synthetic-roundtrip','frame-stale-sequence-rejected','frame-stale-frame-number-rejected','frame-running-prefix-cannot-claim-complete','frame-source-commit-claim-rejected','frame-mixed-build-rejected','frame-rehashed-other-shader-rejected','frame-mixed-state-rejected','frame-mixed-camera-rejected','frame-png-crc-rejected','frame-short-rgba-rejected','frame-png-raw-mismatch-rejected',
 'failure-artifact-trace-source-input-linked','failure-artifact-other-cause-rejected'
)
$taskExpectedUi=@('real-hwnd-twelve-native-controls','real-separate-runner-process-build-runtime','initial-gpu-frame-reference-live-separated','pause-holds-accepted-frame','play-step-child-then-pause','native-checkpoint-prefix-contract','native-run-child-lossless-terminal','terminal-frame-capture-linked','native-restore-prefix-frame-exact','reset-step-live-prefix-incomplete','actual-force-kill-runner-confirmed','console-hwnd-responsive-after-kill','last-gpu-frame-state-held-after-kill','saved-log-survives-force-kill','killed-live-prefix-not-complete','capture-after-kill-retains-real-bytes','real-native-gdi-paint-after-kill','all-ten-native-button-routes','no-native-handler-error')
function Get-DiagnosticHash([string]$Path){return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Get-DiagnosticTextHash([string]$Value){return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($Value))).ToLowerInvariant()}
function Test-DiagnosticBytes([string]$Left,[string]$Right){return [Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($Left),[IO.File]::ReadAllBytes($Right))}
function Confirm-Diagnostic([string]$Name,[bool]$Passed,$Observed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed});if(-not $Passed){throw ('Diagnostic check failed: '+$Name)}}
function Invoke-DiagnosticCommand([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExit=0){
    Write-Host ('Running diagnostics '+$Name);$taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE;$taskClock.Stop()
    [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExit;passed=($taskExit-eq$ExpectedExit);wallClockMilliseconds=$taskClock.Elapsed.TotalMilliseconds;log=$Name+'.log'})
    if($taskExit-ne$ExpectedExit){throw ($Name+' failed; see its log.')};return ($taskLines -join "`n")
}
function Confirm-DiagnosticBuild($Files,[string]$Directory,[string]$ExpectedHash,[bool]$CoreClr){
    $taskExpectedNames=$(if($CoreClr){$taskRequiredClr}else{@('Engine.Diagnostics.Runner.exe')})
    if((@($Files.name)-join '|')-cne($taskExpectedNames-join '|')){throw ('Runner required artifact set/order differs. Expected: '+($taskExpectedNames-join '|')+'; observed: '+(@($Files.name)-join '|'))}
    foreach($taskFile in $Files){if($taskFile.sha256-cne(Get-DiagnosticHash (Join-Path $Directory $taskFile.name))){throw ('Runner artifact hash differs: '+$taskFile.name)}}
    $taskBuildText=(@($Files|ForEach-Object{$_.name+'='+$_.sha256})-join "`n")+"`n"
    if((Get-DiagnosticTextHash $taskBuildText)-cne$ExpectedHash){throw 'Runner aggregate Build hash differs.'}
}
function Confirm-DiagnosticTrace($Trace,[string]$Source,[string]$TapePath){
    if($Trace.schemaVersion-ne1-or$Trace.contractId-cne'course-lossless-trace-v1'-or-not$Trace.complete-or
       $Trace.sourceSha256-cne(Get-DiagnosticHash $Source)-or$Trace.inputSha256-cne(Get-DiagnosticHash $TapePath)-or
       -not[Linq.Enumerable]::SequenceEqual[byte]([Convert]::FromBase64String($Trace.sourceBase64),[IO.File]::ReadAllBytes($Source))-or
       -not[Linq.Enumerable]::SequenceEqual[byte]([Convert]::FromBase64String($Trace.inputBase64),[IO.File]::ReadAllBytes($TapePath))){throw 'Trace source/input/full binding differs.'}
    for($taskI=0;$taskI-lt@($Trace.states).Count;$taskI++){
        $taskState=$Trace.states[$taskI]
        if($taskState.tick-ne$taskI-or(Get-DiagnosticTextHash $taskState.canonicalJson)-cne$taskState.sha256-or
           ($taskState.canonicalJson|ConvertFrom-Json).tick-cne[string]$taskI){throw 'Trace mandatory State/tick/hash differs.'}
    }
}
function Invoke-DiagnosticCpuServer([string]$Id,[string]$Executable,[string[]]$Prefix,[string]$Mode,[string]$BuildDirectory,[string]$Scene,[string]$TapePath){
    $taskServerOut=Join-Path $taskOutput ('ipc-'+$Id);$taskRunId=[Guid]::NewGuid().ToString('D')
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardInput=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    [string[]]$taskArgs=$Prefix+@('--serve','--scene',$Scene,'--input',$TapePath,'--output',$taskServerOut,'--runId',$taskRunId)
    foreach($taskArg in $taskArgs){$taskStart.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskErrorRead=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.StandardInput.NewLine="`n"
    $taskConversation=[Collections.Generic.List[object]]::new();$taskClock=[Diagnostics.Stopwatch]::StartNew();$taskSequence=0;$taskProcessPassed=$false
    try{
        function Exchange-DiagnosticCpu([string]$Action,$Checkpoint=$null){
            $script:taskIpcSequence=$script:taskIpcSequence+1
            $taskRequest=[ordered]@{protocolVersion=1;sequence=$script:taskIpcSequence;runId=$taskRunId;action=$Action;checkpoint=$Checkpoint}
            $taskRequestJson=ConvertTo-Json -InputObject $taskRequest -Compress -Depth 32
            if($taskUtf8.GetByteCount($taskRequestJson)-gt32768){throw 'Harness IPC request exceeds frozen bound.'}
            $taskProcess.StandardInput.WriteLine($taskRequestJson);$taskProcess.StandardInput.Flush()
            $taskLineRead=$taskProcess.StandardOutput.ReadLineAsync()
            if(-not$taskLineRead.Wait(30000)){throw 'Runner IPC timed out; harness will terminate this process before another read.'}
            $taskLine=$taskLineRead.Result;if($null-eq$taskLine-or$taskUtf8.GetByteCount($taskLine)-gt1048576){throw 'Runner IPC EOF/oversized reply.'}
            $taskReply=$taskLine|ConvertFrom-Json
            [IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-request-'+('{0:D4}'-f$script:taskIpcSequence)+'.json')),$taskRequestJson+"`n",$taskUtf8)
            [IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-reply-'+('{0:D4}'-f$script:taskIpcSequence)+'.json')),$taskLine+"`n",$taskUtf8)
            if($taskReply.protocolVersion-ne1-or$taskReply.sequence-ne$script:taskIpcSequence-or$taskReply.runId-cne$taskRunId-or
               $taskReply.processId-ne$taskProcess.Id-or$taskReply.mode-cne$Mode-or$taskReply.runtimeVersion-cne$taskExpectedRuntime-or$taskReply.architecture-cne'X64'-or$taskReply.runtimeIdentifier-cne'win-x64'-or
               $taskReply.runtimeHostPath-ine$Executable-or$taskReply.runtimeHostSha256-cne(Get-DiagnosticHash $Executable)-or
               (Get-DiagnosticTextHash $taskReply.canonicalState)-cne$taskReply.stateSha256-or$null-ne$taskReply.frame-or[string]::IsNullOrEmpty($taskReply.frameUnavailableReason)){throw 'Actual CPU Runner identity/sequence/state/GPU omission binding failed.'}
            Confirm-DiagnosticBuild $taskReply.buildFiles $BuildDirectory $taskReply.buildHash ($Mode-ceq'CoreCLR')
            $taskConversation.Add([ordered]@{sequence=$taskReply.sequence;action=$Action;status=$taskReply.status;errorCode=$taskReply.errorCode;stateSha256=$taskReply.stateSha256;processId=$taskReply.processId})
            return $taskReply
        }
        $script:taskIpcSequence=0
        $taskHello=Exchange-DiagnosticCpu 'hello';$taskOne=Exchange-DiagnosticCpu 'step';$taskCheckpoint=(Exchange-DiagnosticCpu 'checkpoint').checkpoint
        Confirm-Diagnostic ($Id+'-actual-ipc-tick-and-checkpoint') (($taskHello.canonicalState|ConvertFrom-Json).tick-ceq'0'-and($taskOne.canonicalState|ConvertFrom-Json).tick-ceq'1'-and$taskCheckpoint.tick-eq1-and$taskCheckpoint.restoreMethod-ceq'prefix-reconstruction-exact-validation') @{pid=$taskProcess.Id;checkpointTick=$taskCheckpoint.tick}
        $taskTerminal=Exchange-DiagnosticCpu 'run';$taskRestored=Exchange-DiagnosticCpu 'restore' $taskCheckpoint
        Confirm-Diagnostic ($Id+'-actual-ipc-run-restore') (($taskTerminal.canonicalState|ConvertFrom-Json).status-ceq'DOOR'-and($taskTerminal.canonicalState|ConvertFrom-Json).tick-ceq'36'-and$taskRestored.canonicalState-ceq$taskOne.canonicalState) $taskTerminal.stateSha256
        $taskBad=$taskCheckpoint|ConvertTo-Json -Depth 32|ConvertFrom-Json;$taskBad.buildHash='0'*64
        $taskRefused=Exchange-DiagnosticCpu 'restore' $taskBad
        Confirm-Diagnostic ($Id+'-actual-ipc-invalid-build-state-held') ($taskRefused.status-ceq'rejected'-and$taskRefused.errorCode-ceq'CHECKPOINT_BUILD'-and$taskRefused.canonicalState-ceq$taskOne.canonicalState) $taskRefused.errorCode
        $taskBad=$taskCheckpoint|ConvertTo-Json -Depth 32|ConvertFrom-Json;$taskBad.canonicalState=$null
        $taskRefused=Exchange-DiagnosticCpu 'restore' $taskBad
        Confirm-Diagnostic ($Id+'-actual-ipc-null-state-state-held') ($taskRefused.status-ceq'rejected'-and$taskRefused.errorCode-ceq'CHECKPOINT_SCHEMA'-and$taskRefused.canonicalState-ceq$taskOne.canonicalState) $taskRefused.errorCode
        foreach($taskCandidate in @('scene.jsonc','input.json')){
            $taskPath=Join-Path $taskServerOut $taskCandidate;$taskOriginal=[IO.File]::ReadAllBytes($taskPath)
            try{
                [IO.File]::WriteAllText($taskPath,'{',$taskUtf8);$taskRefused=Exchange-DiagnosticCpu 'restore' $taskCheckpoint
                Confirm-Diagnostic ($Id+'-actual-ipc-invalid-'+$taskCandidate+'-state-held') ($taskRefused.status-ceq'rejected'-and$taskRefused.errorCode-ceq'CHECKPOINT_CANDIDATE_INVALID'-and$taskRefused.canonicalState-ceq$taskOne.canonicalState-and[IO.File]::ReadAllText($taskPath)-ceq'{') $taskRefused.errorCode
            }finally{[IO.File]::WriteAllBytes($taskPath,$taskOriginal)} # Controlled-copy negative harness cleanup, not an engine Restore.
        }
        $null=Exchange-DiagnosticCpu 'reset';$taskOneAgain=Exchange-DiagnosticCpu 'step';$taskExitReply=Exchange-DiagnosticCpu 'exit'
        if(-not$taskProcess.WaitForExit(30000)){throw 'CPU Runner exit timed out.'}
        Confirm-Diagnostic ($Id+'-actual-ipc-reset-exit') ($taskProcess.ExitCode-eq0-and$taskOneAgain.canonicalState-ceq$taskOne.canonicalState-and$taskExitReply.canonicalState-ceq$taskOne.canonicalState) $taskProcess.ExitCode
        $taskLive=Get-Content -LiteralPath (Join-Path $taskServerOut 'live-prefix.json') -Raw|ConvertFrom-Json
        $taskReference=Get-Content -LiteralPath (Join-Path $taskServerOut 'reference-replay.json') -Raw|ConvertFrom-Json
        Confirm-DiagnosticTrace $taskReference $Scene $TapePath
        Confirm-Diagnostic ($Id+'-actual-live-prefix-reference-separated') (-not$taskLive.complete-and$taskLive.kind-ceq'observed-lossless-prefix'-and@($taskLive.states).Count-eq2-and$taskReference.complete-and@($taskReference.states).Count-eq37-and$taskLive.states[1].canonicalJson-ceq$taskOne.canonicalState) @{liveStates=@($taskLive.states).Count;referenceStates=@($taskReference.states).Count}
        $taskProcessPassed=$true
    }finally{
        if(-not$taskProcess.HasExited){$taskProcess.Kill($true);$null=$taskProcess.WaitForExit(5000)};$taskClock.Stop()
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-ipc.stderr.log')),$taskErrorRead.GetAwaiter().GetResult(),$taskUtf8)
        $taskCommands.Add([ordered]@{name=$Id+'-actual-cpu-runner-ipc';executable=$Executable;arguments=$taskArgs;processId=$taskProcess.Id;exitCode=$taskProcess.ExitCode;passed=$taskProcessPassed;conversation=$taskConversation;wallClockMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
        $taskProcess.Dispose()
    }
}
function Invoke-DiagnosticBadSequence([string]$Id,[string]$Executable,[string[]]$Prefix,[string]$Scene,[string]$TapePath){
    $taskBadOutput=Join-Path $taskOutput ('bad-sequence-'+$Id);$taskRun=[Guid]::NewGuid().ToString('D');$taskStart=[Diagnostics.ProcessStartInfo]::new($Executable)
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardInput=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    [string[]]$taskArgs=$Prefix+@('--serve','--scene',$Scene,'--input',$TapePath,'--output',$taskBadOutput,'--runId',$taskRun);foreach($taskArg in $taskArgs){$taskStart.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskOutRead=$taskProcess.StandardOutput.ReadToEndAsync();$taskErrRead=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.StandardInput.NewLine="`n"
    try{
        $taskJson=ConvertTo-Json -Compress ([ordered]@{protocolVersion=1;sequence=2;runId=$taskRun;action='hello';checkpoint=$null})
        $taskProcess.StandardInput.WriteLine($taskJson);$taskProcess.StandardInput.Close()
        if(-not$taskProcess.WaitForExit(30000)){throw 'Sequence negative Runner timed out.'}
        $taskOut=$taskOutRead.GetAwaiter().GetResult();$taskErr=$taskErrRead.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-bad-sequence.stdout.log')),$taskOut,$taskUtf8);[IO.File]::WriteAllText((Join-Path $taskOutput ($Id+'-bad-sequence.stderr.log')),$taskErr,$taskUtf8)
        Confirm-Diagnostic ($Id+'-actual-ipc-out-of-order-rejected') ($taskProcess.ExitCode-eq1-and$taskOut-ceq''-and$taskErr.Contains('IPC_SEQUENCE',[StringComparison]::Ordinal)) @{pid=$taskProcess.Id;exitCode=$taskProcess.ExitCode;diagnostic=$taskErr.Trim()}
        $taskCommands.Add([ordered]@{name=$Id+'-bad-sequence';executable=$Executable;arguments=$taskArgs;processId=$taskProcess.Id;exitCode=$taskProcess.ExitCode;expectedExitCode=1;passed=$true})
    }finally{if(-not$taskProcess.HasExited){$taskProcess.Kill($true);$null=$taskProcess.WaitForExit(5000)};$taskProcess.Dispose()}
}
function Get-DiagnosticBigEndian([byte[]]$Bytes,[int]$Offset){return [uint32]([uint64]$Bytes[$Offset]*16777216+[uint64]$Bytes[$Offset+1]*65536+[uint64]$Bytes[$Offset+2]*256+$Bytes[$Offset+3])}
function Get-DiagnosticCrc([byte[]]$Bytes,[int]$Offset,[int]$Count){
    [uint32]$taskCrc=[uint32]::MaxValue
    for($taskI=$Offset;$taskI-lt$Offset+$Count;$taskI++){$taskCrc=$taskCrc-bxor[uint32]$Bytes[$taskI];for($taskBit=0;$taskBit-lt8;$taskBit++){if(($taskCrc-band1)-ne0){$taskCrc=($taskCrc-shr1)-bxor[uint32]3988292384}else{$taskCrc=$taskCrc-shr1}}}
    return $taskCrc-bxor[uint32]::MaxValue
}
function Confirm-DiagnosticPng([string]$Png,[string]$Raw){
    [byte[]]$taskBytes=[IO.File]::ReadAllBytes($Png);[byte[]]$taskRgba=[IO.File]::ReadAllBytes($Raw)
    if($taskRgba.Length-ne262144-or$taskBytes.Length-lt57-or$taskBytes.Length-gt400000-or[Convert]::ToHexString($taskBytes[0..7])-cne'89504E470D0A1A0A'){throw 'Diagnostic PNG/raw size/signature failed.'}
    $taskCompressed=[IO.MemoryStream]::new();$taskOffset=8;$taskStage=0;$taskEnd=$false
    try{
        while($taskOffset-lt$taskBytes.Length){
            if($taskOffset-gt$taskBytes.Length-12){throw 'PNG chunk truncated.'};$taskLength=Get-DiagnosticBigEndian $taskBytes $taskOffset
            if($taskLength-gt400000-or$taskLength-gt$taskBytes.Length-$taskOffset-12){throw 'PNG chunk bounds failed.'}
            $taskKind=[Text.Encoding]::ASCII.GetString($taskBytes,$taskOffset+4,4)
            if((Get-DiagnosticCrc $taskBytes ($taskOffset+4) ($taskLength+4))-ne(Get-DiagnosticBigEndian $taskBytes ($taskOffset+8+$taskLength))){throw 'PNG CRC differs.'}
            if($taskKind-ceq'IHDR'-and$taskStage-eq0){
                if($taskLength-ne13-or(Get-DiagnosticBigEndian $taskBytes ($taskOffset+8))-ne256-or(Get-DiagnosticBigEndian $taskBytes ($taskOffset+12))-ne256-or
                   (@($taskBytes[($taskOffset+16)..($taskOffset+20)])-join ',')-cne'8,6,0,0,0'){throw 'PNG frozen RGBA8 header differs.'};$taskStage=1
            }elseif($taskKind-ceq'IDAT'-and$taskStage-eq1){$taskCompressed.Write($taskBytes,$taskOffset+8,$taskLength)}
            elseif($taskKind-ceq'IEND'-and$taskStage-eq1-and$taskLength-eq0-and$taskCompressed.Length-gt0){$taskOffset+=12;$taskEnd=$true;break}
            else{throw 'PNG chunk order/type differs.'};$taskOffset+=12+$taskLength
        }
        if(-not$taskEnd-or$taskOffset-ne$taskBytes.Length){throw 'PNG end/trailing bytes differ.'};$taskCompressed.Position=0
        $taskZlib=[IO.Compression.ZLibStream]::new($taskCompressed,[IO.Compression.CompressionMode]::Decompress)
        try{$taskDecoded=[byte[]]::new(256*1025);$taskZlib.ReadExactly($taskDecoded,0,$taskDecoded.Length);if($taskZlib.ReadByte()-ne-1){throw 'PNG decompressed length differs.'}}finally{$taskZlib.Dispose()}
        $taskExtracted=[byte[]]::new(262144)
        for($taskRow=0;$taskRow-lt256;$taskRow++){if($taskDecoded[$taskRow*1025]-ne0){throw 'PNG filter differs.'};[Array]::Copy($taskDecoded,$taskRow*1025+1,$taskExtracted,$taskRow*1024,1024)}
        if(-not[Linq.Enumerable]::SequenceEqual[byte]($taskExtracted,$taskRgba)){throw 'PNG full decoded bytes differ from GPU raw.'}
    }finally{$taskCompressed.Dispose()}
}
Push-Location $taskRoot
try{
    $taskSourceCommit=(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) rev-parse --verify HEAD).Trim()
    $taskSdk=Invoke-DiagnosticCommand 'sdk-version' $taskDotnet @('--version')
    Confirm-Diagnostic 'fixed-sdk' ($taskSdk.Trim()-ceq(Get-Content -LiteralPath 'global.json' -Raw|ConvertFrom-Json).sdk.version) $taskSdk.Trim()
    [string[]]$taskLockArgs=@(if($UpdateLocks){'--force-evaluate'}else{'--locked-mode'})
    $null=Invoke-DiagnosticCommand 'windows-sdk-restore' $taskDotnet (@('restore','eng/WindowsSdk/WindowsSdk.csproj')+$taskLockArgs)
    $taskProject='src/Engine.Diagnostics.Runner/Engine.Diagnostics.Runner.csproj'
    $null=Invoke-DiagnosticCommand 'runner-restore' $taskDotnet (@('restore',$taskProject,'-r','win-x64','-p:PublishAot=true')+$taskLockArgs)
    $null=Invoke-DiagnosticCommand 'runner-coreclr-build' $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskCore)
    $null=Invoke-DiagnosticCommand 'runner-nativeaot-publish' $taskDotnet @('publish',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$taskNative)
    $taskManifest=Join-Path $taskRoot 'tests/diagnostics/manifest.json'
    Copy-Item -LiteralPath $taskManifest -Destination (Join-Path $taskOutput 'fixture-manifest.json')
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskId=$taskMode.ToLowerInvariant();$taskBuildDirectory=$(if($taskMode-ceq'CoreCLR'){$taskCore}else{$taskNative})
        $taskExecutable=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskNative 'Engine.Diagnostics.Runner.exe'})
        [string[]]$taskPrefix=@(if($taskMode-ceq'CoreCLR'){Join-Path $taskCore 'Engine.Diagnostics.Runner.dll'})
        $taskSuiteOutput=Join-Path $taskOutput ('suite-'+$taskId)
        $taskJson=Invoke-DiagnosticCommand ($taskId+'-suite') $taskExecutable ($taskPrefix+@('--suite',$taskManifest,'--output',$taskSuiteOutput))
        [IO.File]::WriteAllText((Join-Path $taskOutput ($taskId+'-suite.json')),$taskJson+"`n",$taskUtf8);$taskSuite=$taskJson|ConvertFrom-Json
        Confirm-Diagnostic ($taskId+'-suite-metadata-exact-checks') ($taskSuite.event-ceq'engine.diagnostics.suite'-and$taskSuite.suiteVersion-ceq'w17-w20-diagnostics-v1'-and$taskSuite.status-ceq'passed'-and$taskSuite.mode-ceq$taskMode-and$taskSuite.runtimeVersion-ceq$taskExpectedRuntime-and$taskSuite.architecture-ceq'X64'-and
            (@($taskSuite.checks.name)-join '|')-ceq($taskExpectedSuite-join '|')-and@($taskSuite.checks|Where-Object{-not$_.passed}).Count-eq0) @{status=$taskSuite.status;count=@($taskSuite.checks).Count;mode=$taskSuite.mode}
        Confirm-Diagnostic ($taskId+'-deterministic-payload-hash') ((Get-DiagnosticTextHash $taskSuite.rawPayload)-ceq$taskSuite.rawFingerprint) $taskSuite.rawFingerprint
        Confirm-Diagnostic ($taskId+'-performance-raw-samples-retained') (@($taskSuite.logTiming.offMilliseconds).Count-eq7-and@($taskSuite.logTiming.onMilliseconds).Count-eq7-and$taskSuite.performanceStatus-ceq$(if($taskSuite.logTiming.targetMet){'target-met'}else{'unmet'})-and$taskSuite.logTiming.targetMet-eq($taskSuite.logTiming.overheadPercent-le5)-and$null-eq$taskSuite.actualLlmTokens-and$null-eq$taskSuite.humanInterventionSeconds-and-not[string]::IsNullOrEmpty($taskSuite.actualLlmTokensReason)-and-not[string]::IsNullOrEmpty($taskSuite.humanInterventionReason)) $taskSuite.performanceStatus
        $taskPerformance.Add([ordered]@{mode=$taskMode;status=$taskSuite.performanceStatus;targetPercent=5;measurement=$taskSuite.logTiming})
        $taskScene=Join-Path $taskSuiteOutput 'broken.jsonc';$taskInput=Join-Path $taskSuiteOutput 'input.json'
        $taskLeft=Get-Content -LiteralPath (Join-Path $taskSuiteOutput 'left-trace.json') -Raw|ConvertFrom-Json;$taskRight=Get-Content -LiteralPath (Join-Path $taskSuiteOutput 'right-trace.json') -Raw|ConvertFrom-Json
        Confirm-DiagnosticTrace $taskLeft $taskScene $taskInput;Confirm-DiagnosticTrace $taskRight (Join-Path $taskSuiteOutput 'corrected.jsonc') $taskInput
        $taskFailureArtifact=Get-Content -LiteralPath (Join-Path $taskSuiteOutput 'failure-artifact/artifact.json') -Raw|ConvertFrom-Json
        Confirm-Diagnostic ($taskId+'-frozen-failure-case-and-full-traces') (@($taskLeft.states).Count-eq37-and@($taskRight.states).Count-eq56-and$taskFailureArtifact.difference.firstMetadataTick-eq0-and$taskFailureArtifact.difference.firstGameplayTick-eq36-and(@($taskFailureArtifact.difference.fields.field)-join '|')-ceq'status|failureCode|failureEntityId|failureTick') $taskFailureArtifact.difference
        foreach($taskRef in $taskFailureArtifact.references|Where-Object{$null-ne$_.sha256}){if($taskRef.sha256-cne(Get-DiagnosticHash (Join-Path $taskRoot $taskRef.path))){throw 'Failure source/test reference hash differs.'}}
        $taskOldReportHash=Get-DiagnosticHash (Join-Path $taskSuiteOutput 'report.json')
        $null=Invoke-DiagnosticCommand ($taskId+'-reject-existing-evidence') $taskExecutable ($taskPrefix+@('--suite',$taskManifest,'--output',$taskSuiteOutput)) 1
        Confirm-Diagnostic ($taskId+'-existing-report-bytes-preserved') ((Get-DiagnosticHash (Join-Path $taskSuiteOutput 'report.json'))-ceq$taskOldReportHash) $taskOldReportHash
        Invoke-DiagnosticCpuServer $taskId $taskExecutable $taskPrefix $taskMode $taskBuildDirectory $taskScene $taskInput
        Invoke-DiagnosticBadSequence $taskId $taskExecutable $taskPrefix $taskScene $taskInput
    }
    $taskClr=Get-Content -LiteralPath (Join-Path $taskOutput 'coreclr-suite.json') -Raw|ConvertFrom-Json;$taskAot=Get-Content -LiteralPath (Join-Path $taskOutput 'nativeaot-suite.json') -Raw|ConvertFrom-Json
    Confirm-Diagnostic 'both-runtime-complete-deterministic-payload' ($taskClr.rawPayload-ceq$taskAot.rawPayload-and$taskClr.rawFingerprint-ceq$taskAot.rawFingerprint) $taskClr.rawFingerprint
    foreach($taskProduct in @('left-trace.json','right-trace.json','checkpoint.json','asset-cook.json','telemetry.json')){
        Confirm-Diagnostic ('both-runtime-byte-product-'+$taskProduct) (Test-DiagnosticBytes (Join-Path $taskOutput ('suite-coreclr/'+$taskProduct)) (Join-Path $taskOutput ('suite-nativeaot/'+$taskProduct))) $taskProduct
    }
    $taskCpuStatus='passed'
    if($Gpu){
        $taskVertex=Join-Path $ShaderDirectory 'course.vert.spv';$taskFragment=Join-Path $ShaderDirectory 'course.frag.spv'
        foreach($taskMode in @('CoreCLR','NativeAOT')){
            $taskId=$taskMode.ToLowerInvariant();$taskGpuOutput=Join-Path $taskOutput ('gpu-'+$taskId)
            $taskConsoleExe=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{$ConsoleNativeExecutable})
            [string[]]$taskConsolePrefix=@(if($taskMode-ceq'CoreCLR'){Join-Path $ConsoleCoreClrDirectory 'Engine.DebugConsole.dll'})
            $taskRunnerPath=$(if($taskMode-ceq'CoreCLR'){Join-Path $taskCore 'Engine.Diagnostics.Runner.dll'}else{Join-Path $taskNative 'Engine.Diagnostics.Runner.exe'})
            [string[]]$taskArgs=@('--diagnostic','--runner',$taskRunnerPath,'--scene',(Join-Path $taskOutput 'suite-coreclr/broken.jsonc'),'--input',(Join-Path $taskOutput 'suite-coreclr/input.json'),'--vertex',$taskVertex,'--fragment',$taskFragment,'--output',$taskGpuOutput,'--probe')
            if($taskMode-ceq'CoreCLR'){$taskArgs+=@('--dotnet',$taskDotnet)}
            $taskJson=Invoke-DiagnosticCommand ($taskId+'-gpu-separated-console') $taskConsoleExe ($taskConsolePrefix+$taskArgs)
            [IO.File]::WriteAllText((Join-Path $taskOutput ($taskId+'-gpu-console.json')),$taskJson+"`n",$taskUtf8);$taskProbe=$taskJson|ConvertFrom-Json
            Confirm-Diagnostic ($taskId+'-actual-separated-ui-metadata') ($taskProbe.event-ceq'engine.diagnostics.console.probe'-and$taskProbe.suiteVersion-ceq'w19-separated-runner-win32-v1'-and$taskProbe.status-ceq'passed'-and$taskProbe.mode-ceq$taskMode-and$taskProbe.runnerMode-ceq$taskMode-and$taskProbe.runtimeVersion-ceq$taskExpectedRuntime-and$taskProbe.runnerRuntimeVersion-ceq$taskExpectedRuntime-and$taskProbe.architecture-ceq'X64'-and$taskProbe.runnerArchitecture-ceq'X64'-and$taskProbe.hiddenWindow-and$taskProbe.runnerProcessId-gt0-and$taskProbe.runnerExitCode-ne0-and$taskProbe.paintCalls-gt0-and$taskProbe.nativePaintDcCount-gt0-and$taskProbe.gdiCopiedScanlines-gt0-and
                (@($taskProbe.checks.name)-join '|')-ceq($taskExpectedUi-join '|')-and@($taskProbe.checks|Where-Object{-not$_.passed}).Count-eq0-and(@($taskProbe.captureDirectories)-join '|')-ceq'capture-0001|capture-0002|capture-0003') @{checks=@($taskProbe.checks).Count;runnerProcessId=$taskProbe.runnerProcessId;exit=$taskProbe.runnerExitCode}
            $taskBuildDirectory=$(if($taskMode-ceq'CoreCLR'){$taskCore}else{$taskNative});Confirm-DiagnosticBuild $taskProbe.runnerBuildFiles $taskBuildDirectory $taskProbe.runnerBuildHash ($taskMode-ceq'CoreCLR')
            $taskExpectedLauncher=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{$taskRunnerPath})
            Confirm-Diagnostic ($taskId+'-launcher-path-and-hash') ($taskProbe.runnerPath-ieq$taskRunnerPath-and$taskProbe.launcherPath-ieq$taskExpectedLauncher-and$taskProbe.launcherSha256-ceq(Get-DiagnosticHash $taskExpectedLauncher)) $taskProbe.launcherSha256
            $taskReference=Get-Content -LiteralPath (Join-Path $taskGpuOutput 'child-run/reference-replay.json') -Raw|ConvertFrom-Json
            Confirm-DiagnosticTrace $taskReference (Join-Path $taskGpuOutput 'child-run/scene.jsonc') (Join-Path $taskGpuOutput 'child-run/input.json')
            $taskExpectedTicks=@(36,1,1);$taskExpectedComplete=@($true,$false,$false)
            for($taskIndex=0;$taskIndex-lt3;$taskIndex++){
                $taskCapture=Join-Path $taskGpuOutput ('capture-'+('{0:D4}'-f($taskIndex+1)));$taskBundle=Get-Content -LiteralPath (Join-Path $taskCapture 'bundle.json') -Raw|ConvertFrom-Json
                $taskLive=Get-Content -LiteralPath (Join-Path $taskCapture 'live-prefix.json') -Raw|ConvertFrom-Json;$taskState=Get-Content -LiteralPath (Join-Path $taskCapture 'state.json') -Raw
                Confirm-DiagnosticPng (Join-Path $taskCapture 'frame.png') (Join-Path $taskCapture 'frame.rgba')
                Confirm-Diagnostic ($taskId+'-capture-'+($taskIndex+1)+'-full-frame-binding') ($taskBundle.schemaVersion-eq1-and$taskBundle.origin-ceq'vulkan-gpu-readback'-and$taskBundle.runId-ceq$taskProbe.runId-and$taskBundle.buildHash-ceq$taskProbe.runnerBuildHash-and$taskBundle.tick-eq$taskExpectedTicks[$taskIndex]-and$taskBundle.liveTraceComplete-eq$taskExpectedComplete[$taskIndex]-and$taskBundle.canonicalState-ceq$taskState-and$taskState-ceq$taskReference.states[$taskBundle.tick].canonicalJson-and$taskBundle.stateSha256-ceq(Get-DiagnosticTextHash $taskState)-and$taskBundle.sourceSha256-ceq(Get-DiagnosticHash (Join-Path $taskCapture 'scene.jsonc'))-and$taskBundle.inputSha256-ceq(Get-DiagnosticHash (Join-Path $taskCapture 'input.json'))-and
                    $taskBundle.rgbaSha256-ceq(Get-DiagnosticHash (Join-Path $taskCapture 'frame.rgba'))-and$taskBundle.pngSha256-ceq(Get-DiagnosticHash (Join-Path $taskCapture 'frame.png'))-and$taskBundle.vertexShaderSha256-ceq(Get-DiagnosticHash $taskVertex)-and$taskBundle.fragmentShaderSha256-ceq(Get-DiagnosticHash $taskFragment)-and$taskBundle.depthFormat-cin@('D32Sfloat','D16Unorm')-and$taskBundle.depthMode-ceq'LESS/write/clear1'-and$taskLive.complete-eq$taskExpectedComplete[$taskIndex]-and@($taskLive.states).Count-eq($taskExpectedTicks[$taskIndex]+1)-and$taskBundle.sourceRevision-ceq'8'-and$taskBundle.sourceRevisionKind-ceq'authoring-scene-revision'-and$null-eq$taskBundle.sourceCommit-and-not[string]::IsNullOrEmpty($taskBundle.sourceCommitReason)-and$taskBundle.simEpoch-ceq'1'-and$taskBundle.renderEpoch-ceq'1'-and$taskBundle.interpolationAlpha-eq0-and$null-eq$taskBundle.gpuMilliseconds-and-not[string]::IsNullOrEmpty($taskBundle.gpuMillisecondsReason)-and$null-eq$taskBundle.xrPredictedTime-and-not[string]::IsNullOrEmpty($taskBundle.xrPredictedTimeReason)) @{tick=$taskBundle.tick;frameNumber=$taskBundle.frameNumber;stateSha256=$taskBundle.stateSha256;rgbaSha256=$taskBundle.rgbaSha256;depthFormat=$taskBundle.depthFormat}
                for($taskTick=0;$taskTick-lt@($taskLive.states).Count;$taskTick++){if($taskLive.states[$taskTick].canonicalJson-cne$taskReference.states[$taskTick].canonicalJson-or$taskLive.states[$taskTick].sha256-cne$taskReference.states[$taskTick].sha256){throw 'Actual live State stream differs from bound reference.'}}
                $taskAssetText="course-box-assets-v1`n"+$taskBundle.sourceSha256+"`n"+$taskBundle.vertexShaderSha256+"`n"+$taskBundle.fragmentShaderSha256+"`n"+$taskBundle.boxesJson+"`n"+$taskBundle.cameraJson+"`n"
                if((Get-DiagnosticTextHash $taskAssetText)-cne$taskBundle.assetHash){throw 'Actual Frame asset/camera/boxes identity differs.'}
                if(-not[Linq.Enumerable]::SequenceEqual[byte]([Convert]::FromBase64String($taskBundle.rgbaBase64),[IO.File]::ReadAllBytes((Join-Path $taskCapture 'frame.rgba')))-or-not[Linq.Enumerable]::SequenceEqual[byte]([Convert]::FromBase64String($taskBundle.pngBase64),[IO.File]::ReadAllBytes((Join-Path $taskCapture 'frame.png')))){throw 'Actual Frame inline PNG/RGBA differ from artifact bytes.'}
            }
            Confirm-Diagnostic ($taskId+'-post-kill-last-bytes-and-log-held') ((Test-DiagnosticBytes (Join-Path $taskGpuOutput 'capture-0002/frame.rgba') (Join-Path $taskGpuOutput 'capture-0003/frame.rgba'))-and(Test-DiagnosticBytes (Join-Path $taskGpuOutput 'capture-0002/state.json') (Join-Path $taskGpuOutput 'capture-0003/state.json'))-and(Test-DiagnosticBytes (Join-Path $taskGpuOutput 'capture-0002/telemetry.json') (Join-Path $taskGpuOutput 'capture-0003/telemetry.json'))-and(Test-DiagnosticBytes (Join-Path $taskGpuOutput 'capture-0002/live-prefix.json') (Join-Path $taskGpuOutput 'capture-0003/live-prefix.json'))) $taskProbe.runnerExitCode
            $taskOldReport=Get-DiagnosticHash (Join-Path $taskGpuOutput 'report.json')
            $null=Invoke-DiagnosticCommand ($taskId+'-gpu-reject-existing-output') $taskConsoleExe ($taskConsolePrefix+$taskArgs) 1
            Confirm-Diagnostic ($taskId+'-gpu-existing-report-held') ((Get-DiagnosticHash (Join-Path $taskGpuOutput 'report.json'))-ceq$taskOldReport) $taskOldReport
        }
        foreach($taskCaptureName in @('capture-0001','capture-0002','capture-0003')){
            foreach($taskFile in @('frame.rgba','frame.png','state.json','scene.jsonc','input.json')){Confirm-Diagnostic ('both-runtime-'+$taskCaptureName+'-'+$taskFile) (Test-DiagnosticBytes (Join-Path $taskOutput ('gpu-coreclr/'+$taskCaptureName+'/'+$taskFile)) (Join-Path $taskOutput ('gpu-nativeaot/'+$taskCaptureName+'/'+$taskFile))) $taskFile}
        }
        $taskGpuStatus='passed'
    }
    # This artifact uses actual compiled Runner hashes and the independently verified repository packet.
    # The synthetic fixed-build CPU regression artifact above remains a separate fixture control.
    $taskRepositoryReport=Get-Content -LiteralPath (Join-Path $RepositoryDirectory 'report.json') -Raw|ConvertFrom-Json
    $taskContextPath=Join-Path $RepositoryDirectory 'diagnosis-context.json';$taskContext=Get-Content -LiteralPath $taskContextPath -Raw|ConvertFrom-Json
    $taskContextRelative=[IO.Path]::GetRelativePath($taskRoot,$taskContextPath).Replace('\','/')
    $taskRecordedContext=@($taskRepositoryReport.artifacts|Where-Object{$_.path-ceq'diagnosis-context.json'})
    Confirm-Diagnostic 'actual-repository-context-report-source-index-scope' ($taskRepositoryReport.status-ceq'passed'-and$taskContext.event-ceq'engine.repository.query'-and$taskContext.status-ceq'passed'-and$taskContext.operation-ceq'context'-and
        $taskContext.indexRevision-ceq$taskRepositoryReport.indexRevision-and$taskContext.scopeHash-ceq$taskRepositoryReport.scopeHash-and$taskContext.sourceRevision-ceq$taskRepositoryReport.sourceRevision-and$taskContext.sourceRevision-ceq$taskSourceCommit-and
        $taskRecordedContext.Count-eq1-and$taskRecordedContext[0].sha256-ceq(Get-DiagnosticHash $taskContextPath)-and
        @($taskContext.results|Where-Object{$_.kind-ceq'code'-and$_.location.file-ceq'src/Engine.Course/CourseSession.cs'}).Count-gt0-and
        @($taskContext.results|Where-Object{$_.location.file-ceq'tests/course/vectors-course-v1.json'}).Count-gt0) @{indexRevision=$taskContext.indexRevision;scopeHash=$taskContext.scopeHash;contextSha256=(Get-DiagnosticHash $taskContextPath)}
    foreach($taskHit in $taskContext.results|Where-Object{$null-ne$_.location}){
        if($taskHit.location.fileHash-cne(Get-DiagnosticHash (Join-Path $taskRoot $taskHit.location.file))){throw 'Actual diagnostic Context source location is stale.'}
    }
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskId=$taskMode.ToLowerInvariant();$taskExecutable=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskNative 'Engine.Diagnostics.Runner.exe'})
        [string[]]$taskPrefix=@(if($taskMode-ceq'CoreCLR'){Join-Path $taskCore 'Engine.Diagnostics.Runner.dll'})
        $taskBuildDirectory=$(if($taskMode-ceq'CoreCLR'){$taskCore}else{$taskNative})
        $taskFramePath=Join-Path $taskOutput ('gpu-'+$taskId+'/capture-0001/bundle.json')
        $taskRefs=[Collections.Generic.List[object]]::new()
        foreach($taskLink in @(@{kind='source';path='src/Engine.Course/CourseSession.cs'},@{kind='test';path='tests/course/vectors-course-v1.json'},@{kind='context';path=$taskContextRelative})){
            $taskRefs.Add([ordered]@{kind=$taskLink.kind;path=$taskLink.path;sha256=(Get-DiagnosticHash (Join-Path $taskRoot $taskLink.path));reason='Actual frozen cause source/test/repository Context bytes, verified by the integration harness.'})
        }
        $taskRefs.Add([ordered]@{kind='frame';path=[IO.Path]::GetRelativePath($taskRoot,$taskFramePath).Replace('\','/');sha256=$(if($Gpu){Get-DiagnosticHash $taskFramePath}else{$null});reason=$(if($Gpu){'Actual same-compiled-Runner DOOR36 completed live GPU capture.'}else{'GPU was explicitly omitted; no actual frame is claimed.'})})
        $taskRefsPath=Join-Path $taskOutput ($taskId+'-diagnosis-references.json')
        [IO.File]::WriteAllText($taskRefsPath,(ConvertTo-Json -InputObject ([ordered]@{schemaVersion=1;references=$taskRefs.ToArray()}) -Depth 16)+"`n",$taskUtf8)
        [string[]]$taskDiagnosisArgs=@('--diagnose','--left',(Join-Path $taskOutput 'suite-coreclr/broken.jsonc'),'--right',(Join-Path $taskOutput 'suite-coreclr/corrected.jsonc'),'--input',(Join-Path $taskOutput 'suite-coreclr/input.json'),'--references',$taskRefsPath,'--repositoryRoot',$taskRoot)
        if($Gpu){$taskDiagnosisArgs+=@('--frame',$taskFramePath,'--vertex',(Join-Path $ShaderDirectory 'course.vert.spv'),'--fragment',(Join-Path $ShaderDirectory 'course.frag.spv'))}
        $taskDiagnosisOutput=Join-Path $taskOutput ('diagnosis-'+$taskId)
        $taskJson=Invoke-DiagnosticCommand ($taskId+'-actual-compiled-diagnosis') $taskExecutable ($taskPrefix+$taskDiagnosisArgs+@('--output',$taskDiagnosisOutput));$taskDiagnosis=$taskJson|ConvertFrom-Json
        Confirm-DiagnosticBuild $taskDiagnosis.buildFiles $taskBuildDirectory $taskDiagnosis.buildHash ($taskMode-ceq'CoreCLR')
        $taskActualArtifact=Get-Content -LiteralPath (Join-Path $taskDiagnosisOutput 'failure-artifact/artifact.json') -Raw|ConvertFrom-Json
        Confirm-Diagnostic ($taskId+'-actual-diagnosis-build-context-frame-linked') ($taskDiagnosis.schemaVersion-eq1-and$taskDiagnosis.event-ceq'engine.diagnostics.diagnosis'-and$taskDiagnosis.status-ceq'passed'-and$taskDiagnosis.mode-ceq$taskMode-and$taskDiagnosis.runtimeVersion-ceq$taskExpectedRuntime-and$taskDiagnosis.architecture-ceq'X64'-and$taskDiagnosis.runtimeIdentifier-ceq'win-x64'-and
            $taskDiagnosis.runtimeHostPath-ieq$taskExecutable-and$taskDiagnosis.runtimeHostSha256-ceq(Get-DiagnosticHash $taskExecutable)-and$taskDiagnosis.contextSha256-ceq(Get-DiagnosticHash $taskContextPath)-and$taskDiagnosis.contextIndexRevision-ceq$taskContext.indexRevision-and$taskDiagnosis.contextScopeHash-ceq$taskContext.scopeHash-and$taskDiagnosis.contextSourceRevision-ceq$taskSourceCommit-and
            $taskDiagnosis.referencesSha256-ceq(Get-DiagnosticHash $taskRefsPath)-and$taskDiagnosis.failureArtifactSha256-ceq(Get-DiagnosticHash (Join-Path $taskDiagnosisOutput 'failure-artifact/artifact.json'))-and$taskActualArtifact.buildHash-ceq$taskDiagnosis.buildHash-and$taskDiagnosis.firstMetadataTick-eq0-and$taskDiagnosis.firstGameplayTick-eq36-and
            $taskDiagnosis.frameStatus-ceq$(if($Gpu){'real-gpu-bound'}else{'unverified'})-and$taskDiagnosis.frameSha256-ceq$(if($Gpu){Get-DiagnosticHash $taskFramePath}else{$null})) @{buildHash=$taskDiagnosis.buildHash;contextSha256=$taskDiagnosis.contextSha256;frameStatus=$taskDiagnosis.frameStatus}
        foreach($taskSnapshot in $taskDiagnosis.snapshots){if($taskSnapshot.sha256-cne(Get-DiagnosticHash (Join-Path $taskDiagnosisOutput $taskSnapshot.savedPath))-or$taskSnapshot.sha256-cne(Get-DiagnosticHash (Join-Path $taskRoot $taskSnapshot.sourcePath))){throw 'Actual diagnosis saved reference bytes differ.'}}
        $taskDiagLeft=Get-Content -LiteralPath (Join-Path $taskDiagnosisOutput 'failure-artifact/left-trace.json') -Raw|ConvertFrom-Json;$taskDiagRight=Get-Content -LiteralPath (Join-Path $taskDiagnosisOutput 'failure-artifact/right-trace.json') -Raw|ConvertFrom-Json
        Confirm-DiagnosticTrace $taskDiagLeft (Join-Path $taskOutput 'suite-coreclr/broken.jsonc') (Join-Path $taskOutput 'suite-coreclr/input.json')
        Confirm-DiagnosticTrace $taskDiagRight (Join-Path $taskOutput 'suite-coreclr/corrected.jsonc') (Join-Path $taskOutput 'suite-coreclr/input.json')
        $taskStatesText=(@($taskDiagLeft.states.canonicalJson)-join "`n")+"`n"+(@($taskDiagRight.states.canonicalJson)-join "`n")+"`n"
        if((Get-DiagnosticTextHash $taskStatesText)-cne$taskDiagnosis.canonicalStatesSha256){throw 'Actual diagnosis complete State fingerprint differs.'}
        $taskWrongOutput=Join-Path $taskOutput ($taskId+'-diagnosis-wrong-cause')
        $taskWrongArgs=$taskDiagnosisArgs.Clone();$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--left')+1]=Join-Path $taskRoot 'tests/course/course.jsonc'
        $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-other-cause') $taskExecutable ($taskPrefix+$taskWrongArgs+@('--output',$taskWrongOutput)) 1
        Confirm-Diagnostic ($taskId+'-diagnosis-wrong-cause-no-artifact') ($taskRejected.Contains('FAILURE_CASE_SCOPE',[StringComparison]::Ordinal)-and-not(Test-Path -LiteralPath $taskWrongOutput)) 'FALL17 cannot be presented as DOOR36.'
        $taskNamedScene=Join-Path $taskOutput ($taskId+'-diagnosis-box-name.jsonc')
        $taskOriginalNamedScene=[IO.File]::ReadAllText((Join-Path $taskOutput 'suite-coreclr/corrected.jsonc'),$taskUtf8)
        $taskWrongNamedScene=$taskOriginalNamedScene.Replace('"West support"','"West support diagnostic"',[StringComparison]::Ordinal)
        if($taskWrongNamedScene-ceq$taskOriginalNamedScene){throw 'The frozen unrelated Box.Name negative did not change its intended source.'}
        [IO.File]::WriteAllText($taskNamedScene,$taskWrongNamedScene,$taskUtf8)
        $taskWrongArgs=$taskDiagnosisArgs.Clone();$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--right')+1]=$taskNamedScene;$taskWrongOutput=Join-Path $taskOutput ($taskId+'-diagnosis-wrong-box-name')
        $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-unrelated-box-name') $taskExecutable ($taskPrefix+$taskWrongArgs+@('--output',$taskWrongOutput)) 1
        Confirm-Diagnostic ($taskId+'-diagnosis-full-frozen-pair-before-output') ($taskRejected.Contains('FAILURE_CASE_SCOPE',[StringComparison]::Ordinal)-and-not(Test-Path -LiteralPath $taskWrongOutput)) 'Same physical DOOR36/SUCCESS55 and first diff0/36 are insufficient; unrelated Box.Name change is rejected before any outer artifact directory.'
        $taskBadRefs=Get-Content -LiteralPath $taskRefsPath -Raw|ConvertFrom-Json;$taskBadRefs.references[0].sha256='0'*64
        $taskBadRefsPath=Join-Path $taskOutput ($taskId+'-diagnosis-bad-references.json');[IO.File]::WriteAllText($taskBadRefsPath,(ConvertTo-Json -InputObject $taskBadRefs -Depth 16)+"`n",$taskUtf8)
        $taskWrongArgs=$taskDiagnosisArgs.Clone();$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--references')+1]=$taskBadRefsPath;$taskWrongOutput=Join-Path $taskOutput ($taskId+'-diagnosis-bad-hash')
        $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-reference-hash') $taskExecutable ($taskPrefix+$taskWrongArgs+@('--output',$taskWrongOutput)) 1
        Confirm-Diagnostic ($taskId+'-diagnosis-invalid-reference-no-artifact') ($taskRejected.Contains('DIAGNOSIS_REFERENCE_HASH',[StringComparison]::Ordinal)-and-not(Test-Path -LiteralPath $taskWrongOutput)) 'Actual Source/test/context/frame bytes must equal the supplied reference hash.'
        $taskBadRefs=Get-Content -LiteralPath $taskRefsPath -Raw|ConvertFrom-Json;$taskBadRefs.references[0].path='../outside.txt';$taskBadRefsPath=Join-Path $taskOutput ($taskId+'-diagnosis-outside-references.json');[IO.File]::WriteAllText($taskBadRefsPath,(ConvertTo-Json -InputObject $taskBadRefs -Depth 16)+"`n",$taskUtf8)
        $taskWrongArgs=$taskDiagnosisArgs.Clone();$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--references')+1]=$taskBadRefsPath;$taskWrongOutput=Join-Path $taskOutput ($taskId+'-diagnosis-outside')
        $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-outside-reference') $taskExecutable ($taskPrefix+$taskWrongArgs+@('--output',$taskWrongOutput)) 1
        Confirm-Diagnostic ($taskId+'-diagnosis-outside-reference-no-artifact') ($taskRejected.Contains('DIAGNOSIS_REFERENCE_PATH',[StringComparison]::Ordinal)-and-not(Test-Path -LiteralPath $taskWrongOutput)) 'References cannot escape repository root or traverse links.'
        if($Gpu){
            $taskMixed=Get-Content -LiteralPath $taskFramePath -Raw|ConvertFrom-Json;$taskMixed.buildHash='0'*64
            $taskMixedPath=Join-Path $taskOutput ($taskId+'-diagnosis-mixed-frame.json');[IO.File]::WriteAllText($taskMixedPath,(ConvertTo-Json -InputObject $taskMixed -Depth 32)+"`n",$taskUtf8)
            $taskBadRefs=Get-Content -LiteralPath $taskRefsPath -Raw|ConvertFrom-Json;$taskBadRefs.references[-1].path=[IO.Path]::GetRelativePath($taskRoot,$taskMixedPath).Replace('\','/');$taskBadRefs.references[-1].sha256=Get-DiagnosticHash $taskMixedPath
            $taskBadRefsPath=Join-Path $taskOutput ($taskId+'-diagnosis-mixed-frame-references.json');[IO.File]::WriteAllText($taskBadRefsPath,(ConvertTo-Json -InputObject $taskBadRefs -Depth 16)+"`n",$taskUtf8)
            $taskWrongArgs=$taskDiagnosisArgs.Clone();$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--references')+1]=$taskBadRefsPath;$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--frame')+1]=$taskMixedPath;$taskWrongOutput=Join-Path $taskOutput ($taskId+'-diagnosis-mixed-frame')
            $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-rehashed-mixed-frame') $taskExecutable ($taskPrefix+$taskWrongArgs+@('--output',$taskWrongOutput)) 1
            Confirm-Diagnostic ($taskId+'-diagnosis-mixed-compiled-build-no-artifact') ($taskRejected.Contains('FRAME_BUILD',[StringComparison]::Ordinal)-and-not(Test-Path -LiteralPath $taskWrongOutput)) 'Rehashing a frame reference does not substitute a different compiled Runner Build.'
            $taskMixed=Get-Content -LiteralPath $taskFramePath -Raw|ConvertFrom-Json;$taskMixed.deviceJson='{}'
            $taskMixedPath=Join-Path $taskOutput ($taskId+'-diagnosis-empty-device.json');[IO.File]::WriteAllText($taskMixedPath,(ConvertTo-Json -InputObject $taskMixed -Depth 32)+"`n",$taskUtf8)
            $taskBadRefs=Get-Content -LiteralPath $taskRefsPath -Raw|ConvertFrom-Json;$taskBadRefs.references[-1].path=[IO.Path]::GetRelativePath($taskRoot,$taskMixedPath).Replace('\','/');$taskBadRefs.references[-1].sha256=Get-DiagnosticHash $taskMixedPath
            $taskBadRefsPath=Join-Path $taskOutput ($taskId+'-diagnosis-empty-device-references.json');[IO.File]::WriteAllText($taskBadRefsPath,(ConvertTo-Json -InputObject $taskBadRefs -Depth 16)+"`n",$taskUtf8)
            $taskWrongArgs=$taskDiagnosisArgs.Clone();$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--references')+1]=$taskBadRefsPath;$taskWrongArgs[[Array]::IndexOf($taskWrongArgs,'--frame')+1]=$taskMixedPath;$taskWrongOutput=Join-Path $taskOutput ($taskId+'-diagnosis-empty-device')
            $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-empty-device') $taskExecutable ($taskPrefix+$taskWrongArgs+@('--output',$taskWrongOutput)) 1
            Confirm-Diagnostic ($taskId+'-diagnosis-real-frame-device-schema-required') ($taskRejected.Contains('FRAME_DEVICE',[StringComparison]::Ordinal)-and-not(Test-Path -LiteralPath $taskWrongOutput)) 'Actual GPU frames require device/version/system-loader byte provenance; synthetic CPU controls remain explicitly separate.'
        }
        $taskDiagnosisOldHash=Get-DiagnosticHash (Join-Path $taskDiagnosisOutput 'diagnosis-report.json')
        $taskRejected=Invoke-DiagnosticCommand ($taskId+'-diagnosis-reject-existing-output') $taskExecutable ($taskPrefix+$taskDiagnosisArgs+@('--output',$taskDiagnosisOutput)) 1
        Confirm-Diagnostic ($taskId+'-actual-diagnosis-existing-evidence-held') ($taskRejected.Contains('OUTPUT_EXISTS',[StringComparison]::Ordinal)-and(Get-DiagnosticHash (Join-Path $taskDiagnosisOutput 'diagnosis-report.json'))-ceq$taskDiagnosisOldHash) $taskDiagnosisOldHash
    }
    $taskDiagnosisClr=Get-Content -LiteralPath (Join-Path $taskOutput 'diagnosis-coreclr/diagnosis-report.json') -Raw|ConvertFrom-Json;$taskDiagnosisAot=Get-Content -LiteralPath (Join-Path $taskOutput 'diagnosis-nativeaot/diagnosis-report.json') -Raw|ConvertFrom-Json
    Confirm-Diagnostic 'actual-diagnosis-all-states-both-runtime-equal' ($taskDiagnosisClr.canonicalStatesSha256-ceq$taskDiagnosisAot.canonicalStatesSha256-and$taskDiagnosisClr.buildHash-cne$taskDiagnosisAot.buildHash-and$taskDiagnosisClr.firstMetadataTick-eq0-and$taskDiagnosisAot.firstMetadataTick-eq0-and$taskDiagnosisClr.firstGameplayTick-eq36-and$taskDiagnosisAot.firstGameplayTick-eq36) $taskDiagnosisClr.canonicalStatesSha256
    $taskStatus='passed'
}catch{
    $taskFailure=$_.Exception.Message
    $taskFailureDetail=[ordered]@{exceptionType=$_.Exception.GetType().FullName;exception=$_.Exception.ToString();scriptStackTrace=$_.ScriptStackTrace;position=$_.InvocationInfo.PositionMessage}
    [IO.File]::WriteAllText((Join-Path $taskOutput 'failure-details.json'),(ConvertTo-Json -InputObject $taskFailureDetail -Depth 8)+"`n",$taskUtf8)
    Write-Error $taskFailure -ErrorAction Continue
}
finally{
    $taskEvidence=@(Get-ChildItem -LiteralPath $taskOutput -File -Recurse|Where-Object{$_.Name-ne'report.json'}|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');sha256=Get-DiagnosticHash $_.FullName;bytes=$_.Length}})
    $taskReport=[ordered]@{schemaVersion=1;event='engine.diagnostics.verification';status=$taskStatus;sourceCommit=$taskSourceCommit;cpuStatus=$taskCpuStatus;gpuStatus=$taskGpuStatus;runtimeTarget='win-x64';runnerCoreClrDirectory=$taskCore;runnerNativeExecutable=(Join-Path $taskNative 'Engine.Diagnostics.Runner.exe');commands=$taskCommands;checks=$taskChecks;performance=$taskPerformance;performanceStatus=$(if($taskPerformance.Count-eq0){'unmeasured'}elseif(@($taskPerformance|Where-Object{$_.status-cne'target-met'}).Count-gt0){'unmet'}else{'target-met'});failure=$taskFailure;failureDetail=$taskFailureDetail;evidenceFiles=$taskEvidence;actualLlmTokens=$null;actualLlmTokensReason='API model-token consumption unavailable; budget units are not measured tokens.';humanInterventionSeconds=$null;humanInterventionReason='Human work was not timed.';limitations=@('Windows x64 only; ARM64/mobile unverified.','CPU synthetic Frame controls are separate from optional real GPU/hidden HWND evidence.','glTF Mesh/Material is cooked, not displayed by W11 box renderer.','Checkpoint is exact prefix reconstruction, not general ECS buffer restore.','Log overhead target <=5% is reported independently; unmet performance is retained.','Human visible UI usability/DPI/keyboard and GPU timing/XR unverified.')}
    [IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),(ConvertTo-Json -InputObject $taskReport -Depth 64)+"`n",$taskUtf8);Pop-Location
}
if($taskStatus-ne'passed'){throw ('Diagnostic verification failed: '+$taskFailure)}
Write-Host ('Diagnostic evidence: '+$taskOutput)
