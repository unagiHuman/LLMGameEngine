param([Parameter(Mandatory)][string]$OutputDirectory,[ValidateSet('CoreCLR','NativeAOT','Both')][string]$Runtime='Both',[Parameter(Mandatory)][string]$ShaderDirectory,[string]$LegacyPackage)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shaders are required.'}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NuGetAudit='false'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new()
$taskReports=[Collections.Generic.List[object]]::new()
$taskFailure=$null
function Invoke-ScreenPerformance([string]$Name,[string]$File,[string[]]$Arguments){
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$File;$taskInfo.WorkingDirectory=$taskRoot
    $taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskError.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskCode;seconds=$taskClock.Elapsed.TotalSeconds})
    if($taskCode-ne0){throw ($Name+' failed. See its log.')}
}
try{
    Invoke-ScreenPerformance 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    foreach($taskMode in $(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})){
        $taskAot=$taskMode-ceq'NativeAOT';$taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        Invoke-ScreenPerformance ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet});$taskPrefix=@();if(-not$taskAot){$taskPrefix+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskQuality=Join-Path $taskOutput ('quality-'+$taskMode)
        Invoke-ScreenPerformance ('quality-'+$taskMode) $taskHost ($taskPrefix+@('screen-quality-probe','--output',$taskQuality,'--engine-root',$taskRoot,'--gpu','--shaders',$taskShaders))
        $taskQualityReport=Get-Content -LiteralPath (Join-Path $taskQuality 'report.json') -Raw|ConvertFrom-Json
        if($taskQualityReport.status-cne'passed'-or@($taskQualityReport.checks|Where-Object{-not $_.passed}).Count-ne0-or@($taskQualityReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'Quality report rejected.'}
        $taskRun=Join-Path $taskOutput ('performance-'+$taskMode);$taskArguments=$taskPrefix+@('screen-performance-probe','--output',$taskRun,'--engine-root',$taskRoot,'--shaders',$taskShaders)
        if($LegacyPackage){$taskArguments+=@('--legacy-package',[IO.Path]::GetFullPath($LegacyPackage,$taskRoot))}
        Invoke-ScreenPerformance ('performance-'+$taskMode) $taskHost $taskArguments
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$taskReport.cases.Count-ne2){throw 'Performance report rejected.'}
        foreach($taskCase in $taskReport.cases){
            if($taskCase.status-cne'passed'-or$taskCase.packageBytes-gt524288-or$taskCase.expandedBytes-gt8388608-or$taskCase.frames.Count-lt1-or$taskCase.warmupMilliseconds-lt2000-or$taskCase.measuredMilliseconds-lt6000){throw 'Measured scope or payload bounds rejected.'}
            if($taskCase.present.width-ne1920-or$taskCase.present.height-ne1080-or$taskCase.present.imageReadbackBytes-ne0-or$taskCase.present.cpuImageTransferBytes-ne0){throw 'Actual presentation/transfer rejected.'}
            if($taskCase.producerResources.live-ne0-or$taskCase.producerResources.allocationBytes-ne0-or$taskCase.consumerResources.live-ne0-or$taskCase.consumerResources.allocationBytes-ne0-or$taskCase.sharing.outstandingSlots-ne0-or$taskCase.sharing.exportHandlesOpened-ne$taskCase.sharing.exportHandlesClosed-or$taskCase.sharing.processHandlesOpened-ne$taskCase.sharing.processHandlesClosed-or$taskCase.consumerResources.ntHandlesOpened-ne$taskCase.consumerResources.ntHandlesClosed){throw 'Resources remain live.'}
        }
        if($taskReport.cases[1].signals.ssrHitPixels-lt1-or$taskReport.cases[1].signals.aoOccludedPixels-lt1){throw 'No verified effect signal.'}
        $taskReports.Add([ordered]@{runtime=$taskMode;quality=(Join-Path $taskQuality 'report.json');performance=(Join-Path $taskRun 'report.json')})
    }
}catch{$taskFailure=$_.Exception.Message}
$taskSummary=[ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='16/4 unchanged budget; two-process 1080p Present; 2s warmup + 6s measured; diagnostic outside timing; not long-term/scanout certification'}
[IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'),($taskSummary|ConvertTo-Json -Depth 10))
if($taskFailure){throw $taskFailure}
Write-Host ('Screen capacity/performance passed: '+$taskOutput)
