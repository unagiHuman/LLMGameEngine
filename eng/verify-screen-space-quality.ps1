param([Parameter(Mandatory=$true)][string]$OutputDirectory,[switch]$Gpu,[ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',[string]$ShaderDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Verification requires a new workspace directory.'}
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
function Invoke-ScreenQuality([string]$Name,[string]$File,[string[]]$Arguments){
    $taskStart=[DateTime]::UtcNow
    $taskInfo=[Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName=$File
    $taskInfo.WorkingDirectory=$taskRoot
    $taskInfo.UseShellExecute=$false
    $taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardOutput=$true
    $taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{
        $taskPid=$taskProcess.Id
        $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync()
        $taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        # Wait for the requested command, not persistent compiler-server descendants.
        $taskProcess.WaitForExit()
        $taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;exitCode=$taskExit;seconds=([DateTime]::UtcNow-$taskStart).TotalSeconds})
    if($taskExit-ne0){throw ($Name+' failed. See its output log.')}
}
try{
    Invoke-ScreenQuality 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskShaders=$null
    if($Gpu){
        if($ShaderDirectory){$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)}
        else{Invoke-ScreenQuality 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'));$taskShaders=Join-Path $taskOutput 'shaders/a'}
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shader directory is missing.'}
    }
    $taskModes=$(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})
    foreach($taskMode in $taskModes){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode);$taskAot=$taskMode-ceq'NativeAOT'
        Invoke-ScreenQuality ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet})
        $taskArguments=@();if(-not$taskAot){$taskArguments+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode);$taskArguments+=@('screen-quality-probe','--output',$taskRun,'--engine-root',$taskRoot)
        if($Gpu){$taskArguments+=@('--gpu','--shaders',$taskShaders)}
        Invoke-ScreenQuality ('run-'+$taskMode) $taskHost $taskArguments
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        if(@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'GPU resources remain live.'}
        if($Gpu){
            # screen-quality-probe invokes screen-quality-restore in a separate process.
            if(@($taskReport.checks|Where-Object{$_.name-ceq'quality-separate-pid-restore'-and$_.passed}).Count-ne1){throw 'Separate-process quality restore was not verified.'}
            if((Get-Item -LiteralPath (Join-Path $taskRun 'quality.dpv')).Length-gt512*1024){throw 'Owned quality payload exceeds 512 KiB.'}
            $taskChild=Get-Content -LiteralPath (Join-Path $taskRun 'restored/resources.json') -Raw|ConvertFrom-Json
            if($taskChild.live-ne0-or$taskChild.allocationBytes-ne0){throw 'Restore child GPU resources remain live.'}
        }
        $taskRegressionRun=Join-Path $taskOutput ('regression-'+$taskMode)
        $taskRegressionArgs=@();if(-not$taskAot){$taskRegressionArgs+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRegressionArgs+=@('temporal-effects-probe','--output',$taskRegressionRun,'--engine-root',$taskRoot)
        if($Gpu){$taskRegressionArgs+=@('--gpu','--shaders',$taskShaders)}
        Invoke-ScreenQuality ('regression-'+$taskMode) $taskHost $taskRegressionArgs
        $taskRegression=Get-Content -LiteralPath (Join-Path $taskRegressionRun 'report.json') -Raw|ConvertFrom-Json
        if($taskRegression.status-cne'passed'-or$taskRegression.runtime-cne$taskMode-or$taskRegression.processId-ne$taskCommands[$taskCommands.Count-1].processId-or@($taskRegression.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskRegression.gpuStatus-cne'passed'){throw ('Related Temporal AO/SSR report rejected: '+$taskMode)}
        if(@($taskRegression.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'Related Temporal AO/SSR GPU resources remain live.'}
        if($Gpu){
            if(@($taskRegression.checks|Where-Object{$_.name-ceq'temporal-effects-separate-pid-cold'-and$_.passed}).Count-ne1){throw 'Separate-process Temporal AO/SSR restore was not verified.'}
            $taskRegressionChild=Get-Content -LiteralPath (Join-Path $taskRegressionRun 'restored/resources.json') -Raw|ConvertFrom-Json
            if($taskRegressionChild.live-ne0-or$taskRegressionChild.allocationBytes-ne0){throw 'Regression restore child GPU resources remain live.'}
        }
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;gpu=$taskReport.gpuStatus;teardowns=@($taskReport.teardowns).Count;regressionChecks=@($taskRegression.checks).Count;regressionTeardowns=@($taskRegression.teardowns).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'));regressionReport=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRegressionRun 'report.json'))})
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$Gpu.IsPresent;runtime=$Runtime;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Public Hi-Z grouped NPOT min/max and surface coverage; conditional Depth fetch with an actual SPIR-V branch; same-texel first-bracket SSR refinement with explicit coarse fallback; spatial AO/SSR independent GPU oracles with orthographic, perspective and oblique cameras. Retained candidates/current values, owned 512 KiB DPV budget, separate-PID cold restore and normal/candidate/child resource reclamation. Related Temporal AO/SSR regression. Broad video quality/reflected-source Motion/performance/1080p/Console/SDK/other Target/LLM efficacy remain unverified.'}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Screen-space quality verification passed: '+$taskOutput)
