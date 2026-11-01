#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[string]$ShaderDirectory,[ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both')
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Verification requires a new workspace directory.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:NuGetAudit='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Invoke-SurfaceData([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
}
try{
    Invoke-SurfaceData 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskShaders=$null
    if($Gpu){
        if($ShaderDirectory){$taskShaders=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($ShaderDirectory)){$ShaderDirectory}else{Join-Path $taskRoot $ShaderDirectory}))}
        else{Invoke-SurfaceData 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'));$taskShaders=Join-Path $taskOutput 'shaders/a'}
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shader directory is missing.'}
    }
    $taskModes=$(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})
    foreach($taskMode in $taskModes){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode);$taskAot=$taskMode-ceq'NativeAOT'
        Invoke-SurfaceData ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet});$taskArguments=@()
        if(-not$taskAot){$taskArguments+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode);$taskArguments+=@('screen-data-probe','--output',$taskRun,'--engine-root',$taskRoot)
        if($Gpu){$taskArguments+=@('--gpu','--shaders',$taskShaders)}
        Invoke-SurfaceData ('run-'+$taskMode) $taskHost $taskArguments
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        if(@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'GPU resources remain live.'}
        $taskRegressionArgs=@();if(-not$taskAot){$taskRegressionArgs+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRegressionArgs+=@('authoring-probe','--output',(Join-Path $taskOutput ('regression-'+$taskMode)),'--engine-root',$taskRoot)
        if($Gpu){$taskRegressionArgs+=@('--gpu','--shaders',$taskShaders)}
        Invoke-SurfaceData ('regression-'+$taskMode) $taskHost $taskRegressionArgs
        $taskRegression=Get-Content -LiteralPath (Join-Path $taskOutput ('regression-'+$taskMode+'/report.json')) -Raw|ConvertFrom-Json
        if($taskRegression.status-cne'passed'-or@($taskRegression.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'Related authoring regression failed.'}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;gpu=$taskReport.gpuStatus;teardowns=@($taskReport.teardowns).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$Gpu.IsPresent;runtime=$Runtime;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Current Forward Normal/Roughness typed sampling, Color/View/Compute ABI, optional actual MRT, Material schema2, immutable products, GPU oracle/UV/depth and values, owned DPV1/2/3 and fresh PID restore, failure/warm retention and reclamation. Related authoring regression; Console/SDK/1080p/other Target/performance/LLM efficacy are separate.'}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Surface data verification passed: '+$taskOutput)
