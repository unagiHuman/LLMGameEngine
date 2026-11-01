#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$Neural)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Verification requires a new workspace directory.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskToneKey=$null
function Invoke-Authoring([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExit=0){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskText=$taskStdout.GetAwaiter().GetResult();[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskText+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;expectedExit=$ExpectedExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne$ExpectedExit){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
    $taskText
}
try{
    $null=Invoke-Authoring 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskShaders=Join-Path $taskOutput 'shaders'
    if($Gpu){$null=Invoke-Authoring 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        $null=Invoke-Authoring ('build-'+$taskMode) $taskDotnet @($(if($taskMode-ceq'NativeAOT'){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+($taskMode-ceq'NativeAOT').ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'})
        $taskPrefix=@();if($taskMode-ceq'CoreCLR'){$taskPrefix=@((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
        $taskTone=Join-Path $taskOutput ($taskMode+'-tone');$taskWarm=Join-Path $taskOutput ($taskMode+'-warm')
        foreach($taskPreset in @('tone','warm')){
            $taskPackageOutput=$(if($taskPreset-ceq'tone'){$taskTone}else{$taskWarm})
            $taskCook=Invoke-Authoring ($taskMode+'-cook-'+$taskPreset) $taskHost ($taskPrefix+@('--shader','build','--preset',$taskPreset,'--output',$taskPackageOutput,'--engine-root',$taskRoot))|ConvertFrom-Json
            if($taskCook.status-cne'passed'){throw 'Cook report rejected.'}
            if($taskPreset-ceq'tone'){if($null-ne$taskToneKey-and$taskToneKey-cne$taskCook.cacheKey){throw 'CoreCLR/NativeAOT cooked package identity differs.'};$taskToneKey=$taskCook.cacheKey}
        }
        $taskInspection=Invoke-Authoring ($taskMode+'-inspect') $taskHost ($taskPrefix+@('--shader','inspect','--package',(Join-Path $taskTone 'package.json'),'--node','5'))|ConvertFrom-Json
        if($taskInspection.status-cne'passed'-or$taskInspection.inspection.nodes.Count-gt17-or$taskInspection.inspection.nodeCount-lt6){throw 'Local inspection response rejected.'}
        $taskRun=Join-Path $taskOutput $taskMode;$taskRunArgs=$taskPrefix+@('--verify-authoring','--output',$taskRun)
        if($Neural){$taskRunArgs+=@('--model',(Join-Path $taskRoot 'assets/models/fsrcnn-small-x2/package.json'),'--oracle',(Join-Path $taskRoot 'tests/render-pipeline/fsrcnn-oracle.json'))}
        if($Gpu){$taskRunArgs+=@('--gpu','--shaders',(Join-Path $taskShaders 'a'),'--post',(Join-Path $taskTone 'package.json'),'--warm-post',(Join-Path $taskWarm 'package.json'))}
        $null=Invoke-Authoring ('run-'+$taskMode) $taskHost $taskRunArgs
        $taskReportPath=Join-Path $taskRun 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        if($taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId){throw 'Process identity mismatch.'}
        foreach($taskFile in $taskReport.buildFiles){if((Get-FileHash -LiteralPath (Join-Path $taskProduct $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'Build identity mismatch.'}}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;gpu=$taskReport.gpuStatus;report=([IO.Path]::GetRelativePath($taskOutput,$taskReportPath));sha256=(Get-FileHash -LiteralPath $taskReportPath).Hash.ToLowerInvariant()})
        if($Gpu){
            $taskFrameQuery=Invoke-Authoring ($taskMode+'-frame-inspect') $taskHost ($taskPrefix+@('--shader','frame','--report',$taskReportPath,'--pass','tone-color-pass','--package',(Join-Path $taskTone 'package.json')))|ConvertFrom-Json
            if($taskFrameQuery.status-cne'passed'-or$taskFrameQuery.shader.irSha256-cne$taskInspection.irSha256-or$taskFrameQuery.pass.sourceSymbol-cne'ForwardRenderer.DispatchAuthoredPost'){throw 'Frame/Shader lineage query rejected.'}
            $taskBadQuery=Invoke-Authoring ($taskMode+'-frame-mismatch') $taskHost ($taskPrefix+@('--shader','frame','--report',$taskReportPath,'--pass','tone-color-pass','--package',(Join-Path $taskWarm 'package.json'))) 1|ConvertFrom-Json
            if($taskBadQuery.status-cne'failed'-or$taskBadQuery.code-cne'RENDER_SHADER_PROVENANCE'){throw 'Mismatched frame/shader was accepted.'}
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});neural=$Neural.IsPresent;toneCacheKey=$taskToneKey;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Windows x64 typed Compute authoring, fixed compiler cook, selected post pipeline/session paths. No fresh clone, hosted CI, legacy Console integration or other Target acceptance.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Shader authoring verification passed: '+$taskOutput)
