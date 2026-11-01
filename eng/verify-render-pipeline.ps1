#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$Neural)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Verification requires a new directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Invoke-Pipeline([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
}
try{
    Invoke-Pipeline 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskShaders=Join-Path $taskOutput 'shaders'
    if($Gpu){Invoke-Pipeline 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        $taskArgs=@($(if($taskMode-ceq'NativeAOT'){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+($taskMode-ceq'NativeAOT').ToString().ToLowerInvariant()),'-o',$taskProduct)
        Invoke-Pipeline ('build-'+$taskMode) $taskDotnet $taskArgs
        $taskRun=Join-Path $taskOutput $taskMode
        $taskRunArgs=@('--verify','--output',$taskRun)
        if($Neural){$taskRunArgs+=@('--model',(Join-Path $taskRoot 'assets/models/fsrcnn-small-x2/package.json'),'--oracle',(Join-Path $taskRoot 'tests/render-pipeline/fsrcnn-oracle.json'))}
        if($Gpu){$taskRunArgs+=@('--gpu','--shaders',(Join-Path $taskShaders 'a'))}
        if($taskMode-ceq'CoreCLR'){Invoke-Pipeline ('run-'+$taskMode) $taskDotnet (@((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))+$taskRunArgs)}else{Invoke-Pipeline ('run-'+$taskMode) (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe') $taskRunArgs}
        $taskReportPath=Join-Path $taskRun 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks).Count-eq0-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        $taskCommand=$taskCommands[$taskCommands.Count-1];if($taskReport.processId-ne$taskCommand.processId){throw 'Child process identity mismatch.'}
        foreach($taskFile in $taskReport.buildFiles){if((Get-FileHash -LiteralPath (Join-Path $taskProduct $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw ('Build identity differs: '+$taskFile.path)}}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;report=([IO.Path]::GetRelativePath($taskOutput,$taskReportPath));sha256=(Get-FileHash -LiteralPath $taskReportPath).Hash.ToLowerInvariant();gpu=$taskReport.gpuStatus})
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested'}else{'unverified'});neural=$Neural.IsPresent;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Windows x64 selected pipeline/Neural main paths. No fresh clone, hosted CI, other Targets or release acceptance.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Pipeline verification passed: '+$taskOutput)
