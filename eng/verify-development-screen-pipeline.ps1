#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [switch]$SdkV2,[switch]$SdkOnly,
    [string]$ConsoleDirectory,[Alias('Input')][string]$InputFile,[switch]$Deferred
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-ScreenPath([string]$Path){[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Path)){$Path}else{Join-Path $taskRoot $Path}))}
$taskOutput=Resolve-ScreenPath $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
$taskPipeline=Resolve-ScreenPath $Pipeline;$taskShaders=Resolve-ScreenPath $ShaderDirectory;$taskDevShaders=Resolve-ScreenPath $DevelopmentShaderDirectory
foreach($taskFile in @($taskPipeline,(Join-Path $taskShaders 'effects.comp.spv'),(Join-Path $taskDevShaders 'forward-original.payload.json'))){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing owned input: '+$taskFile)}}
$taskPayload=[IO.File]::ReadAllBytes($taskPipeline)
$taskEncoding=$(if($Deferred){@('DPV5')}else{@('DPV3','DPV4')})
if($taskPayload.Length-gt524288-or$taskPayload.Length-lt13-or[Text.Encoding]::ASCII.GetString($taskPayload,0,4)-cnotin$taskEncoding){throw ('A bounded '+($taskEncoding-join'/')+' owned Pipeline package is required.')}
$taskSdk=$SdkV2.IsPresent-or$SdkOnly.IsPresent
if($taskSdk-and$Runtime-ceq'NativeAOT'){throw 'SDK verification currently selects CoreCLR; choose Both or CoreCLR.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm-Screen([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw ('Screen Pipeline integration failed: '+$Name)}}
function Invoke-Screen([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
    foreach($taskKey in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_GPU_PROFILE_LOCAL_BUFFERS','ENGINE_GPU_PROFILE_LEGACY_BUFFERS')){$taskInfo.Environment.Remove($taskKey)|Out-Null}
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskTimeout=$false
    try{
        $taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not$taskProcess.WaitForExit(900000)){$taskTimeout=$true;$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;timedOut=$taskTimeout;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    Confirm-Screen ($Name+'-exit') (-not$taskTimeout-and$taskExit-eq0);$taskPid
}
function Build-Screen([string]$Name,[string]$Project,[switch]$Development){
    $taskProperties=@('-r','win-x64','-p:PublishAot=false','-p:NuGetAudit=false');if($Development){$taskProperties+=@('-p:EnableGameDevelopment=true')}
    $taskRestore=$(if($Development){$taskProperties}else{@('-r','win-x64','-p:PublishAot=true','-p:NuGetAudit=false')})
    $null=Invoke-Screen ($Name+'-restore') $taskDotnet (@('restore',$Project)+$taskRestore+@('--locked-mode'))
    $taskProduct=Join-Path $taskOutput ('build-'+$Name);$null=Invoke-Screen ($Name+'-build') $taskDotnet (@('build',$Project,'-c','Release','--no-restore')+$taskProperties+@('-o',$taskProduct));$taskProduct
}
function Read-Screen([string]$Path){Confirm-Screen ('evidence-'+[IO.Path]::GetRelativePath($taskOutput,$Path)) (Test-Path -LiteralPath $Path -PathType Leaf);Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json -Depth 50}
try{
    $taskRevision=@(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    Confirm-Screen 'source-revision' ($LASTEXITCODE-eq0-and$taskRevision.Count-eq1-and$taskRevision[0]-match'^[0-9a-f]{40}$')
    # Copy only the already-owned binary. Authoring IR/Slang/Cook inputs are not staged or rebuilt.
    $taskOwned=Join-Path $taskOutput 'owned-input.dpv';[IO.File]::WriteAllBytes($taskOwned,$taskPayload)
    if($ConsoleDirectory){$taskConsole=Resolve-ScreenPath $ConsoleDirectory;Confirm-Screen 'supplied-console' (Test-Path -LiteralPath (Join-Path $taskConsole 'Engine.DebugConsole.dll') -PathType Leaf)}
    else{$taskConsole=Build-Screen 'console-CoreCLR' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') -Development}
    if($InputFile){$taskInput=Resolve-ScreenPath $InputFile;Confirm-Screen 'supplied-input' (Test-Path -LiteralPath $taskInput -PathType Leaf)}
    else{
        $taskGameplay=Build-Screen 'gameplay-probe' (Join-Path $taskRoot 'src/Engine.Gameplay.Probe/Engine.Gameplay.Probe.csproj');$taskInputs=Join-Path $taskOutput 'input-fixtures'
        $null=Invoke-Screen 'input-fixtures' $taskDotnet @((Join-Path $taskGameplay 'Engine.Gameplay.Probe.dll'),'--suite',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--output',$taskInputs);$taskInput=Join-Path $taskInputs 'input-open.json'
    }
    $null=Invoke-Screen 'locked-windows-sdk' $taskDotnet @('restore',(Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'),'--locked-mode','-p:NuGetAudit=false')
    $taskGames=[Collections.Generic.List[object]]::new();$taskSample=Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'
    if(-not$SdkOnly-and$Runtime-cin@('Both','CoreCLR')){$taskGames.Add(@{name='sample-CoreCLR';runtime='CoreCLR';project=$taskSample})}
    if(-not$SdkOnly-and$Runtime-cin@('Both','NativeAOT')){$taskGames.Add(@{name='sample-NativeAOT';runtime='NativeAOT';project=$taskSample})}
    if($taskSdk){
        $taskGenerator=Build-Screen 'sdk-generator' (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj');$taskGenerated=Join-Path $taskOutput 'sdk-v2-project'
        $null=Invoke-Screen 'generate-sdk-v2' $taskDotnet @((Join-Path $taskGenerator 'Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate-development'),'--engineRoot',$taskRoot,'--name','ScreenPipelineGate','--output',$taskGenerated)
        $taskGeneratedProject=Join-Path $taskGenerated 'ScreenPipelineGate.csproj';$taskProperties=@('-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false')
        $null=Invoke-Screen 'sdk-first-lock' $taskDotnet (@('restore',$taskGeneratedProject)+$taskProperties+@('--force-evaluate'));$null=Invoke-Screen 'sdk-locked-restore' $taskDotnet (@('restore',$taskGeneratedProject)+$taskProperties+@('--locked-mode'))
        Confirm-Screen 'sdk-registration-and-resource-provenance' ((Get-Content -LiteralPath (Join-Path $taskGenerated 'DevelopmentPresentation.cs') -Raw).Contains('/registration-1',[StringComparison]::Ordinal))
        $taskGames.Add(@{name='sdk-v2-CoreCLR';runtime='CoreCLR';project=$taskGeneratedProject})
    }
    foreach($taskGame in $taskGames){
        $taskRun=Join-Path $taskOutput $taskGame.name
        $taskProbe=$(if($Deferred){'--deferred-pipeline-probe'}else{'--screen-pipeline-probe'})
        $taskPid=Invoke-Screen $taskGame.name $taskDotnet @((Join-Path $taskConsole 'Engine.DebugConsole.dll'),'--game-development',$taskProbe,'--pipeline',$taskOwned,'--root',$taskRoot,'--dotnet',$taskDotnet,'--project',$taskGame.project,'--runtime',$taskGame.runtime,'--input',$taskInput,'--shaders',$taskShaders,'--development-shaders',$taskDevShaders,'--output',$taskRun,'--source-revision',$taskRevision[0].Trim())
        $taskReport=Read-Screen (Join-Path $taskRun 'report.json')
        Confirm-Screen ($taskGame.name+'-report') ($taskReport.status-ceq'passed'-and$taskReport.consoleProcessId-eq$taskPid-and$taskReport.runtime-ceq$taskGame.runtime-and$taskReport.gpu-and@($taskReport.checks|Where-Object passed -ne $true).Count-eq0)
        $taskSwitches=@(Read-Screen (Join-Path $taskRun 'switches.json'))
        Confirm-Screen ($taskGame.name+'-exact-accepted-runner-switches') ($taskSwitches.Count-cin@(1,2)-and@($taskSwitches|Where-Object{$_.status-cne'passed'-or$_.mode-cne'exact'-or$_.beforeSnapshotSha256-cne$_.afterSnapshotSha256-or$_.oldProcessId-eq$_.newProcessId}).Count-eq0)
        # One restart is required; Play may also replace a valid runner after inventory/product
        # changes. Both replacements must have exact accepted Snapshot receipts.
        $taskExpectedConnections=3+$taskSwitches.Count;$taskExpectedShared=2+$taskSwitches.Count
        $taskConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');Confirm-Screen ($taskGame.name+'-actual-runner-connections') ($taskConnections.Count-eq$taskExpectedConnections)
        $taskRendererCount=0;$taskSharedCount=0
        foreach($taskConnection in $taskConnections){
            $taskEvidence=Join-Path $taskConnection.FullName 'runner/renderer-evidence';$taskDispose=Read-Screen (Join-Path $taskEvidence 'renderer-dispose.json')
            Confirm-Screen ($taskGame.name+'-'+$taskConnection.Name+'-dispose') ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-and$taskDispose.deviceWaitIdleResult-eq0)
            $taskRetirements=@(Read-Screen (Join-Path $taskEvidence 'renderer-retirements.json'));$taskRendererCount+=$taskRetirements.Count
            Confirm-Screen ($taskGame.name+'-'+$taskConnection.Name+'-retirements') (@($taskRetirements|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.poisoned-or-not$_.deviceDestroyed-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
            foreach($taskHandleFile in @(Get-ChildItem -LiteralPath $taskEvidence -File -Filter 'gpu-producer-handles-*.json')){
                $taskHandles=Read-Screen $taskHandleFile.FullName;$taskSharedCount++
                Confirm-Screen ($taskGame.name+'-'+$taskConnection.Name+'-nt-handles-'+$taskSharedCount) ($taskHandles.exportHandlesOpened-eq9-and$taskHandles.exportHandlesClosed-eq9-and$taskHandles.processHandlesOpened-eq1-and$taskHandles.processHandlesClosed-eq1-and$taskHandles.outstandingSlots-eq0)
            }
            $taskWires=@(Get-ChildItem -LiteralPath $taskConnection.FullName -File -Filter 'reply-*.wire.json');Confirm-Screen ($taskGame.name+'-'+$taskConnection.Name+'-wire-budget') ($taskWires.Count-ge1-and@($taskWires|Where-Object Length -gt 4194304).Count-eq0)
        }
        Confirm-Screen ($taskGame.name+'-actual-gpu-producers') ($taskSharedCount-eq$taskExpectedShared)
        $taskConsumer=@(Read-Screen (Join-Path $taskRun 'gpu-consumer-retirements.json'))
        Confirm-Screen ($taskGame.name+'-actual-gpu-consumers') ($taskConsumer.Count-eq$taskExpectedShared-and@($taskConsumer|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.created-ne$_.resources.destroyed-or$_.resources.ntHandlesOpened-ne$_.resources.ntHandlesClosed-or$_.observation.imageReadbackBytes-ne0-or$_.observation.cpuImageTransferBytes-ne0}).Count-eq0)
        $taskCases.Add([ordered]@{name=$taskGame.name;runtime=$taskGame.runtime;checks=@($taskReport.checks).Count;acceptedRunnerSwitches=$taskSwitches.Count;runnerConnections=$taskConnections.Count;rendererCount=$taskRendererCount;gpuProducers=$taskSharedCount;gpuConsumers=$taskConsumer.Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
    }
}catch{$taskFailure=$_.Exception.Message}
$taskScope=$(if($Deferred){'Windows x64 owned Plan10/DPV5 same-G-buffer Depth/Identity/Normal/Roughness/Motion and 4History; Sample CoreCLR/NativeAOT and optional SDK v2 CoreCLR. Actual Console 1080p shared Game View, child-window/swapchain Resize 1280x720 and return to 1080p with fixed 1080p producer, complete bounded G-buffer diagnostics and Simulation/Visual Snapshot, independent Runner cold reaccumulation, successful asset Reload and process restart, malformed candidate retention and normal GPU/NT disposal. No GPU pixels checkpoint, no warm-to-cold image equivalence, no generalized game-scene AO/SSR quality, method-update or 60FPS certification, no other Target/CI/release certification.'}else{'Windows x64 owned Plan9/DPV3 or DPV4/4History/Motion declaration, Sample CoreCLR/NativeAOT and optional SDK v2 CoreCLR; actual Console 1080p shared Game View, full Simulation/Visual Snapshot, separate Runner cold reaccumulation, successful asset Reload and process restart, rejected malformed candidate retention and normal GPU/NT disposal. No GPU pixels checkpoint, no warm-to-cold image equivalence, no generalized game-scene AO/SSR quality or 60FPS certification, no other Target/CI/release certification.'})
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;pipelineSha256=(Get-FileHash -LiteralPath $taskOwned -ErrorAction SilentlyContinue).Hash;payloadBytes=$taskPayload.Length;runtime=$Runtime;sdkV2=$taskSdk;sdkOnly=$SdkOnly.IsPresent;deferred=$Deferred.IsPresent;checks=$taskChecks.ToArray();commands=$taskCommands.ToArray();cases=$taskCases.ToArray();scope=$taskScope}|ConvertTo-Json -Depth 40|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Development screen Pipeline integration passed: '+$taskOutput)
