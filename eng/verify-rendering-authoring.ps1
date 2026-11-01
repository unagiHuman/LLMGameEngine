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
function Invoke-RenderingAuthoring([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
}
try{
    Invoke-RenderingAuthoring 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    $taskShaders=$null
    if($Gpu){
        if($ShaderDirectory){$taskShaders=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($ShaderDirectory)){$ShaderDirectory}else{Join-Path $taskRoot $ShaderDirectory}))}
        else{Invoke-RenderingAuthoring 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'));$taskShaders=Join-Path $taskOutput 'shaders/a'}
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))){throw 'Fixed shader directory is missing.'}
    }
    $taskModes=$(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})
    foreach($taskMode in $taskModes){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode);$taskAot=$taskMode-ceq'NativeAOT'
        Invoke-RenderingAuthoring ('build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'-o',$taskProduct)
        $taskHost=$(if($taskAot){Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet});$taskArguments=@()
        if(-not$taskAot){$taskArguments+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'}
        $taskRun=Join-Path $taskOutput ('run-'+$taskMode);$taskArguments+=@('authoring-probe','--output',$taskRun,'--engine-root',$taskRoot)
        if($Gpu){$taskArguments+=@('--gpu','--shaders',$taskShaders)}
        Invoke-RenderingAuthoring ('run-'+$taskMode) $taskHost $taskArguments
        $taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Report rejected: '+$taskMode)}
        if(@($taskReport.teardowns|Where-Object{$_.live-ne0-or$_.allocationBytes-ne0}).Count-ne0){throw 'GPU resources remain live.'}
        $taskShaderPrefix=@();if(-not$taskAot){$taskShaderPrefix+=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'};$taskShaderPrefix+='--shader'
        Invoke-RenderingAuthoring ('catalog-'+$taskMode) $taskHost ($taskShaderPrefix+@('catalog','--id','development.authoring-job'))
        $taskCatalog=Get-Content -LiteralPath (Join-Path $taskOutput ('catalog-'+$taskMode+'.log')) -Raw|ConvertFrom-Json
        if($taskCatalog.schemaVersion-ne1-or@($taskCatalog.entries).Count-ne1){throw 'Catalog CLI result is inconsistent.'}
        foreach($taskKind in @('post','material')){
            $taskCli=Join-Path $taskOutput ('cli-'+$taskKind+'-'+$taskMode)
            $taskCookArgs=$(if($taskKind-ceq'material'){@('material','build','--preset','surface-default')}else{@('build','--preset','tone')})
            Invoke-RenderingAuthoring ('cook-'+$taskKind+'-'+$taskMode) $taskHost ($taskShaderPrefix+$taskCookArgs+@('--output',$taskCli,'--engine-root',$taskRoot))
            $taskCookResult=Get-Content -LiteralPath (Join-Path $taskOutput ('cook-'+$taskKind+'-'+$taskMode+'.log')) -Raw|ConvertFrom-Json
            if($taskCookResult.status-cne'passed'-or-not$taskCookResult.packagePath){throw 'Shared Cook CLI result rejected.'}
            $taskInspectArgs=$(if($taskKind-ceq'material'){@('material','inspect')}else{@('inspect')})
            Invoke-RenderingAuthoring ('inspect-'+$taskKind+'-'+$taskMode) $taskHost ($taskShaderPrefix+$taskInspectArgs+@('--package',$taskCookResult.packagePath))
            $taskInspectResult=Get-Content -LiteralPath (Join-Path $taskOutput ('inspect-'+$taskKind+'-'+$taskMode+'.log')) -Raw|ConvertFrom-Json
            if($taskInspectResult.status-cne'passed'-or$taskInspectResult.irSha256-cne$taskCookResult.irSha256-or$taskInspectResult.cacheKey-cne$taskCookResult.cacheKey){throw 'CLI Inspect disagrees with the Cooked product.'}
        }
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;gpu=$taskReport.gpuStatus;teardowns=@($taskReport.teardowns).Count;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$Gpu.IsPresent;runtime=$Runtime;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();scope='Standard C# Scene edit and Shader intent, shared development Cook, auto Binding/owned candidate, typed value update, current DPV3 save and separate PID restore, GPU oracle/warm History retention and resource reclamation. Windows CoreCLR/NativeAOT main routes; Console/live C# watcher/other Target/LLM efficacy/60FPS are separate.'}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Rendering authoring verification passed: '+$taskOutput)
