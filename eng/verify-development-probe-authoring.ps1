#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ConsoleDirectory,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [Parameter(Mandatory)][Alias('Input')][string]$InputFile,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [string]$Project='src/Samples.GravityGate/Samples.GravityGate.csproj',
    [string]$ModuleManifest
)
# Built CoreCLR Console, one selected Runner and fixed inputs only. This helper does not Build or re-Cook Capture.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-AuthorPath([string]$Path){[IO.Path]::GetFullPath($Path,$taskRoot)}
$taskOutput=Resolve-AuthorPath $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskConsole=Resolve-AuthorPath $ConsoleDirectory;$taskPipeline=Resolve-AuthorPath $Pipeline
$taskShaders=Resolve-AuthorPath $ShaderDirectory;$taskDevShaders=Resolve-AuthorPath $DevelopmentShaderDirectory
$taskInput=Resolve-AuthorPath $InputFile;$taskProject=Resolve-AuthorPath $Project
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskFiles=[Collections.Generic.List[string]]::new()
foreach($taskFile in @($taskDotnet,(Join-Path $taskConsole 'Engine.DebugConsole.dll'),$taskPipeline,$taskInput,$taskProject,
    (Join-Path $taskRoot 'assets/probe-authoring/FixedRoomProbeAuthor.cs'),
    (Join-Path $taskRoot 'artifacts/probe-shared-capture/before-core-v1/probe-scene-tuning/capture-c16.dpv'),
    (Join-Path $taskRoot 'artifacts/probe-shared-capture/before-core-v1/probe-scene-tuning/capture-c32.dpv'))){$taskFiles.Add($taskFile)}
foreach($taskName in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','finite-validation.comp.spv')){$taskFiles.Add((Join-Path $taskShaders $taskName))}
foreach($taskFile in @(Get-ChildItem -LiteralPath $taskConsole -File|Where-Object{$_.Extension-in@('.dll','.exe','.json')})){$taskFiles.Add($taskFile.FullName)}
foreach($taskFile in @(Get-ChildItem -LiteralPath $taskDevShaders -File)){$taskFiles.Add($taskFile.FullName)}
$taskManifest=$null
if($ModuleManifest){
    $taskManifest=Resolve-AuthorPath $ModuleManifest;$taskFiles.Add($taskManifest)
    $taskManifestContent=Get-Content -LiteralPath $taskManifest -Raw|ConvertFrom-Json
    foreach($taskSource in $taskManifestContent.files){$taskFiles.Add([IO.Path]::GetFullPath($taskSource,(Split-Path $taskManifest -Parent)))}
}
foreach($taskFile in $taskFiles){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing fixed input: '+$taskFile)}}
$taskPayload=[IO.File]::ReadAllBytes($taskPipeline)
if($taskPayload.Length-lt48-or$taskPayload.Length-gt524288-or[Text.Encoding]::ASCII.GetString($taskPayload,0,4)-cne'TPB2'){throw 'A bounded owned TPB2 is required.'}
function Get-AuthorInputs {
    foreach($taskFile in @($taskFiles|Sort-Object -Unique)){
        [ordered]@{path=$taskFile;bytes=(Get-Item -LiteralPath $taskFile).Length;sha256=(Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskBefore=@(Get-AuthorInputs);$taskBefore|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'inputs-before.json') -Encoding utf8
$taskRun=Join-Path $taskOutput 'console'
$taskArguments=@((Join-Path $taskConsole 'Engine.DebugConsole.dll'),'--game-development','--probe-authoring-probe','--pipeline',$taskPipeline,
    '--root',$taskRoot,'--dotnet',$taskDotnet,'--project',$taskProject,'--runtime',$Runtime,'--input',$taskInput,
    '--shaders',$taskShaders,'--development-shaders',$taskDevShaders,'--output',$taskRun)
if($taskManifest){$taskArguments+=@('--probe-authoring',$taskManifest)}
$taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskDotnet;$taskInfo.WorkingDirectory=$taskRoot
$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
foreach($taskArgument in $taskArguments){$taskInfo.ArgumentList.Add($taskArgument)}
$taskInfo.Environment['DOTNET_CLI_HOME']=Join-Path $taskRoot '.cache/dotnet-home';$taskInfo.Environment['NUGET_PACKAGES']=Join-Path $taskRoot '.cache/nuget/packages'
$taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary'
$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
foreach($taskKey in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_GPU_PROFILE_LOCAL_BUFFERS','ENGINE_GPU_PROFILE_LEGACY_BUFFERS')){$taskInfo.Environment.Remove($taskKey)|Out-Null}
$taskChecks=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskExit=-1;$taskPid=0;$taskTimedOut=$false
function Confirm-Author([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw ('Probe authoring integration failed: '+$Name)}}
function Read-Author([string]$Path){Confirm-Author ('evidence-'+[IO.Path]::GetRelativePath($taskOutput,$Path)) (Test-Path -LiteralPath $Path -PathType Leaf);Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json -Depth 80}
$taskClock=[Diagnostics.Stopwatch]::StartNew()
try{
    Write-Host ('Running Probe authoring CoreCLR Console / '+$Runtime+' Runner')
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskPid=$taskProcess.Id
    try{
        $taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync()
        $taskTimedOut=-not$taskProcess.WaitForExit(600000)
        if($taskTimedOut){$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput 'console.stdout.log'),$taskOut.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskOutput 'console.stderr.log'),$taskErr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    Confirm-Author 'console-exit' (-not$taskTimedOut-and$taskExit-eq0)
    $taskReport=Read-Author (Join-Path $taskRun 'report.json')
    Confirm-Author 'console-focused-report' ($taskReport.status-ceq'passed'-and$taskReport.consoleProcessId-eq$taskPid-and$taskReport.runtime-ceq$Runtime-and$taskReport.gpu-and@($taskReport.checks|Where-Object passed -ne $true).Count-eq0)
    $taskAttempts=@(Read-Author (Join-Path $taskRun 'probe-authoring-attempts.json'))
    $taskApplied=@($taskAttempts|Where-Object status -eq 'applied')
    Confirm-Author 'exact-two-authored-pair-publications' ($taskApplied.Count-eq2-and@($taskApplied|Where-Object{$null-eq$_.captureTeardown-or$_.captureTeardown.live-ne0-or$_.captureTeardown.allocationBytes-ne0-or$_.captureTeardown.created-ne$_.captureTeardown.destroyed-or$_.captureTeardown.poisoned-or$_.bakeTimings.captureMilliseconds-le0}).Count-eq0)
    Confirm-Author 'budget-and-csharp-reject-before-capture' (@($taskAttempts|Where-Object{$_.code-ceq'PROBE_BAKE_BUDGET_CONVOLUTION'-and$null-eq$_.captureTeardown}).Count-eq1-and@($taskAttempts|Where-Object{$_.code-ceq'DEV_PROBE_AUTHORING_COMPILE'-and$null-eq$_.captureTeardown}).Count-eq1)
    $taskSwitches=@(Read-Author (Join-Path $taskRun 'switches.json'))
    Confirm-Author 'one-exact-runner-restart' ($taskSwitches.Count-eq1-and$taskSwitches[0].status-ceq'passed'-and$taskSwitches[0].mode-ceq'exact'-and$taskSwitches[0].oldProcessId-ne$taskSwitches[0].newProcessId-and$taskSwitches[0].beforeSnapshotSha256-ceq$taskSwitches[0].afterSnapshotSha256)
    $taskConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');$taskProducerCount=0;$taskRendererCount=0
    Confirm-Author 'three-independent-runner-connections' ($taskConnections.Count-eq3)
    foreach($taskConnection in $taskConnections){
        $taskEvidence=Join-Path $taskConnection.FullName 'runner/renderer-evidence'
        $taskDispose=Read-Author (Join-Path $taskEvidence 'renderer-dispose.json')
        Confirm-Author ($taskConnection.Name+'-normal-dispose') ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-and$taskDispose.deviceWaitIdleResult-eq0)
        $taskRetired=@(Read-Author (Join-Path $taskEvidence 'renderer-retirements.json'));$taskRendererCount+=$taskRetired.Count
        Confirm-Author ($taskConnection.Name+'-retirements') (@($taskRetired|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.created-ne$_.resources.destroyed-or$_.resources.poisoned-or-not$_.deviceDestroyed-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
        foreach($taskHandleFile in @(Get-ChildItem -LiteralPath $taskEvidence -File -Filter 'gpu-producer-handles-*.json')){
            $taskHandles=Read-Author $taskHandleFile.FullName;$taskProducerCount++
            Confirm-Author ($taskConnection.Name+'-handles-'+$taskProducerCount) ($taskHandles.exportHandlesOpened-eq9-and$taskHandles.exportHandlesClosed-eq9-and$taskHandles.processHandlesOpened-eq1-and$taskHandles.processHandlesClosed-eq1-and$taskHandles.outstandingSlots-eq0)
        }
        $taskWires=@(Get-ChildItem -LiteralPath $taskConnection.FullName -File -Filter 'reply-*.wire.json')
        Confirm-Author ($taskConnection.Name+'-wire-budget') ($taskWires.Count-ge1-and@($taskWires|Where-Object Length -gt 4194304).Count-eq0)
    }
    Confirm-Author 'four-normal-gpu-producers' ($taskProducerCount-eq4)
    $taskConsumers=@(Read-Author (Join-Path $taskRun 'gpu-consumer-retirements.json'))
    Confirm-Author 'four-normal-gpu-consumers' ($taskConsumers.Count-eq4-and@($taskConsumers|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.created-ne$_.resources.destroyed-or$_.resources.ntHandlesOpened-ne$_.resources.ntHandlesClosed-or$_.observation.imageReadbackBytes-ne0-or$_.observation.cpuImageTransferBytes-ne0}).Count-eq0)
}catch{$taskFailure=$_.Exception.Message}
$taskClock.Stop();$taskAfter=@(Get-AuthorInputs);$taskAfter|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'inputs-after.json') -Encoding utf8
$taskUnchanged=(ConvertTo-Json -InputObject $taskBefore -Depth 5 -Compress)-ceq(ConvertTo-Json -InputObject $taskAfter -Depth 5 -Compress)
if(-not$taskUnchanged-and$null-eq$taskFailure){$taskFailure='Fixed product/input bytes changed during verification.'}
[ordered]@{executable=$taskDotnet;arguments=$taskArguments;processId=$taskPid;exitCode=$taskExit;timedOut=$taskTimedOut;wallMilliseconds=$taskClock.Elapsed.TotalMilliseconds}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskOutput 'commands.json') -Encoding utf8
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;runtime=$Runtime;consoleRuntime='CoreCLR';inputsUnchanged=$taskUnchanged;checks=$taskChecks.ToArray();consoleChecks=$(if($taskReport){@($taskReport.checks).Count}else{0});renderers=$taskRendererCount;captureRenderers=$taskApplied.Count;gpuProducers=$taskProducerCount;gpuConsumers=$taskConsumers.Count;scope='One selected Windows Runner through the CoreCLR Console: explicit copied author C#, CPU clearance and budget, changed position/Capture extent/near/far, one atomic TPB2 candidate per Bake, C# failure old-warm retention, repair, complete ownership, one independent cold restore and exact restart/shared Present. Fixed Capture products are loaded, not re-Cooked. No automatic Bake/scheduler, general Scene quality, frame deadline/60FPS, broad old regression or independent Source-closure certification.'}|ConvertTo-Json -Depth 40|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Probe authoring integration passed: '+$taskOutput)
