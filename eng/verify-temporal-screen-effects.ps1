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
function Invoke-TemporalEffects([string]$Name,[string]$File,[string[]]$Arguments){
    $taskStart=[DateTime]::UtcNow
    $taskProcess=Start-Process -FilePath $File -ArgumentList ($Arguments|ForEach-Object{'"'+$_+'"'}) -WorkingDirectory $taskRoot -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $taskOutput ($Name+'.stdout.log')) -RedirectStandardError (Join-Path $taskOutput ($Name+'.stderr.log'))
    # Wait for the requested command, not persistent compiler-server descendants.
    $taskProcess.WaitForExit()
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskProcess.Id;exitCode=$taskProcess.ExitCode;seconds=([DateTime]::UtcNow-$taskStart).TotalSeconds})
    if($taskProcess.ExitCode-ne0){throw ($Name+' failed. See its output log.')}
}
try{
    Invoke-TemporalEffects 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskShaders=$null
    if($Gpu){
        if($ShaderDirectory){$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)}
        else{Invoke-TemporalEffects 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'));$taskShaders=Join-Path $taskOutput 'shaders/a'}
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shader directory is missing.'}
    }
    $taskModes=$(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})
    foreach($taskMode in $taskModes){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode);$taskAot=$taskMode-ceq'NativeAOT'
        Invoke-TemporalEffects ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet})
        $taskArguments=@();if(-not$taskAot){$taskArguments+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode);$taskArguments+=@('temporal-effects-probe','--output',$taskRun,'--engine-root',$taskRoot)
        if($Gpu){$taskArguments+=@('--gpu','--shaders',$taskShaders)}
        Invoke-TemporalEffects ('run-'+$taskMode) $taskHost $taskArguments
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        if(@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'GPU resources remain live.'}
        if($Gpu){$taskChild=Get-Content -LiteralPath (Join-Path $taskRun 'restored/resources.json') -Raw|ConvertFrom-Json;if($taskChild.live-ne0-or$taskChild.allocationBytes-ne0){throw 'Restore child GPU resources remain live.'}}
        $taskRegressionArgs=@();if(-not$taskAot){$taskRegressionArgs+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRegressionArgs+=@('temporal-probe','--output',(Join-Path $taskOutput ('regression-'+$taskMode)),'--engine-root',$taskRoot)
        if($Gpu){$taskRegressionArgs+=@('--gpu','--shaders',$taskShaders)}
        Invoke-TemporalEffects ('regression-'+$taskMode) $taskHost $taskRegressionArgs
        $taskRegression=Get-Content -LiteralPath (Join-Path $taskOutput ('regression-'+$taskMode+'/report.json')) -Raw|ConvertFrom-Json
        if($taskRegression.status-cne'passed'-or@($taskRegression.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'Related Motion/TAA regression failed.'}
        if($Gpu){$taskRegressionChild=Get-Content -LiteralPath (Join-Path $taskOutput ('regression-'+$taskMode+'/restored/resources.json')) -Raw|ConvertFrom-Json;if($taskRegressionChild.live-ne0-or$taskRegressionChild.allocationBytes-ne0){throw 'Regression restore child GPU resources remain live.'}}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;gpu=$taskReport.gpuStatus;teardowns=@($taskReport.teardowns).Count;regressionChecks=@($taskRegression.checks).Count;regressionTeardowns=@($taskRegression.teardowns).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$Gpu.IsPresent;runtime=$Runtime;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Public surface-checked Temporal AO/SSR; exact integer ID, same donor Depth/Normal/identity/generation, separate signal histories and current SSR miss rejection. Independent GPU resolve, coplanar mismatch, normal change, cut/generation, retained diagnostics, cold owned separate PID restore and reclamation; controlled signal variation reduction. Related Motion/TAA regression. Broad video quality/reflected-source Motion/Hi-Z/Console/SDK/1080p/other Target/performance/LLM efficacy remain separate.'}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Temporal screen effects verification passed: '+$taskOutput)

