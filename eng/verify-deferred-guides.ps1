#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [switch]$Present
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shaders are required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NuGetAudit='false'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new()
$taskReports=[Collections.Generic.List[object]]::new()
$taskFailure=$null
function Invoke-DeferredGuides([string]$Name,[string]$File,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName=$File;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskClock=[Diagnostics.Stopwatch]::StartNew();$taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{
        $taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskOut.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskError.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskCode;seconds=$taskClock.Elapsed.TotalSeconds})
    if($taskCode-ne0){throw ($Name+' failed; see its log.')}
}
try{
    Invoke-DeferredGuides 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    foreach($taskMode in $(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})){
        $taskAot=$taskMode-ceq'NativeAOT';$taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        Invoke-DeferredGuides ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet})
        $taskPrefix=@();if(-not $taskAot){$taskPrefix+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode)
        $taskRunArguments=$taskPrefix+@('deferred-guides-probe','--output',$taskRun,'--engine-root',$taskRoot,'--shaders',$taskShaders)
        if($Present){$taskRunArguments+='--present'}
        Invoke-DeferredGuides ('run-'+$taskMode) $taskHost $taskRunArguments
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        $taskChild=Get-Content -LiteralPath (Join-Path $taskRun 'restored/resources.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or$taskReport.checks.Count-eq0-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0-or$taskChild.live-ne0-or$taskChild.allocationBytes-ne0){throw 'Deferred guide GPU/owned child report rejected.'}
        $taskPresentChecks=0
        if($Present){
            $taskPresent=Get-Content -LiteralPath (Join-Path $taskRun 'present/report.json') -Raw|ConvertFrom-Json
            if($taskPresent.status-cne'passed'-or$taskPresent.lastObservation.presentCount-ne12-or$taskPresent.lastObservation.width-ne1920-or$taskPresent.lastObservation.height-ne1080-or$taskPresent.lastObservation.imageReadbackBytes-ne0-or$taskPresent.lastObservation.cpuImageTransferBytes-ne0-or$taskPresent.producerResources.live-ne0-or$taskPresent.consumerResources.live-ne0){throw 'Deferred guide actual Present report rejected.'}
            $taskPresentChecks=$taskPresent.checks.Count
        }
        foreach($taskCase in @('guides','repacked')){
            $taskCli='cli-'+$taskMode+'-'+$taskCase
            Invoke-DeferredGuides $taskCli $taskHost ($taskPrefix+@('--development-pipeline','inspect-deferred','--payload',(Join-Path $taskRun ($taskCase+'.dpv'))))
            $taskReply=Get-Content -LiteralPath (Join-Path $taskOutput ($taskCli+'.stdout.log')) -Raw|ConvertFrom-Json
            if($taskReply.status-cne'passed'-or$taskReply.physicalEncoding-cne'DPV5'-or$taskReply.logicalPayloadVersion-ne4-or$taskReply.planSchemaVersion-ne10-or$taskReply.deviceQueried-or$taskReply.gpuExecuted-or$taskReply.compilerInvoked){throw 'Deferred guide owned CLI inspection rejected.'}
        }
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=$taskReport.checks.Count;presentChecks=$taskPresentChecks;cliCases=2;payloadBytes=(Get-Item -LiteralPath (Join-Path $taskRun 'guides.dpv')).Length;repackedPayloadBytes=(Get-Item -LiteralPath (Join-Path $taskRun 'repacked.dpv')).Length;report=(Join-Path $taskRun 'report.json')})
    }
    if($Runtime-ceq'Both'){
        foreach($taskCase in @('guides','repacked')){
            $taskCore=[IO.File]::ReadAllBytes((Join-Path $taskOutput ('run-CoreCLR/'+$taskCase+'.dpv')))
            $taskNative=[IO.File]::ReadAllBytes((Join-Path $taskOutput ('run-NativeAOT/'+$taskCase+'.dpv')))
            if(-not [Linq.Enumerable]::SequenceEqual[byte]($taskCore,$taskNative)){throw ('Cross-runtime owned '+$taskCase+' bytes differ.')}
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),([ordered]@{
    status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;commands=$taskCommands.ToArray();reports=$taskReports.ToArray()
    scope='Public Deferred G-buffer Depth/Normal/Roughness/exact ID/rigid Motion -> existing Hi-Z/AO/SSR/spatial/Temporal; independent retained Surface, hierarchy, Motion, spatial and temporal oracles; author-selected packing, failed candidate retention, current values/owned DPV5/separate PID cold restore/native cleanup. Optional 1080p actual shared Present is separate from performance/60FPS. Console/SDK/other Targets remain separate.'
}|ConvertTo-Json -Depth 7))
if($taskFailure){throw $taskFailure}
Write-Host ('Deferred guides passed: '+$taskOutput)
