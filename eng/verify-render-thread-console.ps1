#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ConsoleDirectory,
    [Parameter(Mandatory)][string]$BuiltRunner,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [Parameter(Mandatory)][string]$InputFile,
    [Parameter(Mandatory)][string]$Pipeline,
    [string]$WaterConfiguration,
    [string]$Project='src/Samples.GravityGate/Samples.GravityGate.csproj',
    [switch]$AsyncGpu,
    [ValidateSet(0,2,3)][int]$GpuPresentContexts=0
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-ThreadConsole([string]$Path){[IO.Path]::GetFullPath($Path,$taskRoot)}
$taskOutput=Resolve-ThreadConsole $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new workspace output directory.'
}
$taskConsole=Resolve-ThreadConsole $ConsoleDirectory
$taskDll=Join-Path $taskConsole 'Engine.DebugConsole.dll'
$taskRunner=Resolve-ThreadConsole $BuiltRunner
$taskRunnerDirectory=Split-Path $taskRunner -Parent
$taskProject=Resolve-ThreadConsole $Project
$taskShaders=Resolve-ThreadConsole $ShaderDirectory
$taskDevelopmentShaders=Resolve-ThreadConsole $DevelopmentShaderDirectory
$taskFixedFiles=@($taskDll,$taskRunner,$taskProject,(Resolve-ThreadConsole $InputFile),(Resolve-ThreadConsole $Pipeline),
    (Join-Path $taskRunnerDirectory 'Content/GravityGateGoalRule.cs'),(Join-Path $taskRunnerDirectory 'Content/GravityGateModule.cs'))
if($WaterConfiguration){$taskFixedFiles+=Resolve-ThreadConsole $WaterConfiguration}
foreach($taskFile in $taskFixedFiles){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing fixed input: '+$taskFile)}}
foreach($taskName in @('forward.vert.spv','forward.frag.spv','forward.frag.spv.reflection.json','shadow.vert.spv','ui.vert.spv','ui.frag.spv',
    'effects.comp.spv','finite-validation.comp.spv','resource-pack.comp.spv','geometry-validate.comp.spv')){
    $taskShader=Join-Path $taskShaders $taskName
    if(-not(Test-Path -LiteralPath $taskShader -PathType Leaf)-or(Get-Item -LiteralPath $taskShader).Length-le0-or(Get-Item -LiteralPath $taskShader).Length-gt524288){
        throw ('Current fixed Shader required: '+$taskName)
    }
}
if(-not(Test-Path -LiteralPath (Join-Path $taskDevelopmentShaders 'forward-original.payload.json') -PathType Leaf)){
    throw 'Fixed development Shader products are required.'
}
foreach($taskContract in @('Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Engine.Gameplay.Development.dll')){
    $taskConsoleContract=Join-Path $taskConsole $taskContract;$taskRunnerContract=Join-Path $taskRunnerDirectory $taskContract
    if(-not(Test-Path -LiteralPath $taskConsoleContract -PathType Leaf)-or-not(Test-Path -LiteralPath $taskRunnerContract -PathType Leaf)-or
        (Get-FileHash -LiteralPath $taskConsoleContract).Hash-cne(Get-FileHash -LiteralPath $taskRunnerContract).Hash){
        throw ('Console and Runner must contain identical '+$taskContract+'.')
    }
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskInputs=@($taskFixedFiles+(Get-ChildItem -LiteralPath $taskConsole,$taskRunnerDirectory,$taskShaders,$taskDevelopmentShaders -File -Recurse|ForEach-Object FullName)|Sort-Object -Unique)|ForEach-Object{
    [ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $_).Length}
}
[IO.File]::WriteAllText((Join-Path $taskOutput 'fixed-inputs.json'),($taskInputs|ConvertTo-Json -Depth 5))
$taskConsoleOutput=Join-Path $taskOutput 'console'
$taskInfo=[Diagnostics.ProcessStartInfo]::new((Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))
$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true;$taskInfo.WorkingDirectory=$taskRoot
foreach($taskArgument in @($taskDll,'--game-development','--render-thread-console-probe','--built-runner',$taskRunner,
    '--pipeline',(Resolve-ThreadConsole $Pipeline),'--root',$taskRoot,'--dotnet',(Join-Path $taskRoot '.tools/dotnet/dotnet.exe'),
    '--project',$taskProject,'--runtime','CoreCLR','--input',(Resolve-ThreadConsole $InputFile),'--shaders',$taskShaders,
    '--development-shaders',$taskDevelopmentShaders,'--output',$taskConsoleOutput)){$taskInfo.ArgumentList.Add($taskArgument)}
if($WaterConfiguration){$taskInfo.ArgumentList.Add('--water');$taskInfo.ArgumentList.Add((Resolve-ThreadConsole $WaterConfiguration))}
if($GpuPresentContexts-ne0){$taskInfo.ArgumentList.Add('--gpu-present-contexts');$taskInfo.ArgumentList.Add([string]$GpuPresentContexts)}
$taskInfo.Environment['DOTNET_CLI_HOME']=Join-Path $taskRoot '.cache/dotnet-home'
$taskInfo.Environment['NUGET_PACKAGES']=Join-Path $taskRoot '.cache/nuget/packages'
$taskInfo.Environment['NuGetAudit']='false'
$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary'
$taskInfo.Environment['ENGINE_DEVELOPMENT_RENDER_THREAD']='1'
if($AsyncGpu){$taskInfo.Environment['ENGINE_DEVELOPMENT_ASYNC_GPU']='1'}else{$taskInfo.Environment.Remove('ENGINE_DEVELOPMENT_ASYNC_GPU')|Out-Null}
foreach($taskName in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_GPU_PROFILE_LOCAL_BUFFERS','ENGINE_GPU_PROFILE_LEGACY_BUFFERS',
    'ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT')){$taskInfo.Environment.Remove($taskName)|Out-Null}
$taskProcess=[Diagnostics.Process]::Start($taskInfo)
try{
    $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
    if(-not$taskProcess.WaitForExit(300000)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw 'Focused Console verification timed out; evidence retained.'}
    [IO.File]::WriteAllText((Join-Path $taskOutput 'stdout.log'),$taskStdout.GetAwaiter().GetResult())
    [IO.File]::WriteAllText((Join-Path $taskOutput 'stderr.log'),$taskStderr.GetAwaiter().GetResult())
    if($taskProcess.ExitCode-ne0){throw 'Focused Console verification failed; original evidence retained.'}
    $taskReport=Get-Content -LiteralPath (Join-Path $taskConsoleOutput 'report.json') -Raw|ConvertFrom-Json
    if($taskReport.status-cne'passed'-or@($taskReport.checks|Where-Object passed -ne $true).Count-ne0){throw 'Focused Console checks did not pass.'}
    foreach($taskInput in $taskInputs){if((Get-FileHash -LiteralPath $taskInput.path).Hash.ToLowerInvariant()-cne$taskInput.sha256){throw ('Fixed input changed: '+$taskInput.path)}}
    [IO.File]::WriteAllText((Join-Path $taskOutput 'completion.json'),([ordered]@{
        status='passed';checks=@($taskReport.checks).Count;consoleProcessId=$taskReport.consoleProcessId;builds=@($taskReport.builds).Count
        sourceBuildClaim=$false;buildInvoked=$false;restoreInvoked=$false
        asyncGpu=[bool]$AsyncGpu;gpuFrameCapacity=$(if($AsyncGpu){2}else{1});gpuPresentContexts=$GpuPresentContexts
        scope=$(if($AsyncGpu){'Windows CoreCLR focused Console/Runner temporal sea GPU2: two admitted scenes, bounded capacity rejection, FIFO completed State/Frame, queued control drain, FFT/foam packet clocks, explicit diagnostic, failed Asset old retention, staged Reload/reconnect, two cold Restarts and exact display comparison, zero normal transfer and producer/consumer/NT recovery. One wire request at a time. Private fixed products; Source inventory is a mutation guard only. No stable60, NativeAOT, SDK or other Target certification.'}else{'Windows CoreCLR focused Console/Runner dedicated owner, one completed IPC request at a time and GPU capacity one. Private fixed-product copy; Source inventory is a mutation guard only. Six Play ticks, explicit diagnostic, failed Asset old retention, staged owned Reload/reconnect, two cold Restarts and exact display comparison, zero normal image transfer, producer/consumer/NT recovery and closed owner evidence. No stable60, arbitrary consumer termination, NativeAOT, SDK or other Target certification. Native observations can overlap; no independent lifetime sum.'})
    }|ConvertTo-Json -Depth 5))
    Write-Output ('Render-thread Console passed: '+$taskOutput)
}finally{$taskProcess.Dispose()}
