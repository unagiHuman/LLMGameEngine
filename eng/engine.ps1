#Requires -Version 7.0
# Usage: pwsh -File eng/engine.ps1 project create --name MyGame --path games/MyGame
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if($args.Count-ge1-and$args[0]-ceq'sdk'){
    & (Join-Path $PSScriptRoot 'sdk.ps1') @($args | Select-Object -Skip 1)
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'render'-and$args[1]-ceq'showcase'){
    $taskShowcaseArguments=@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'showcase.ps1') @taskShowcaseArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'physics'-and$args[1]-ceq'console'){
    $taskPhysicsArguments=@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'physics-console.ps1') @taskPhysicsArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'physics'-and$args[1]-ceq'game'){
    $taskPhysicsArguments=@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'physics-game.ps1') @taskPhysicsArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'physics'-and$args[1]-ceq'lab'){
    $taskPhysicsArguments=@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'physics-lab.ps1') @taskPhysicsArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'render'-and$args[1]-ceq'pipeline'){
    $taskPipelineArguments=@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'pipeline.ps1') @taskPipelineArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'render'-and$args[1]-ceq'probe'){
    $taskProbeArguments=@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'probe.ps1') @taskProbeArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'shader'){
    $taskShaderArguments=@($args|Select-Object -Skip 1)
    & (Join-Path $PSScriptRoot 'shader.ps1') @taskShaderArguments
    exit $LASTEXITCODE
}
if($args.Count-eq2-and$args[0]-ceq'render'-and$args[1]-ceq'capabilities'){
    & (Join-Path $PSScriptRoot 'shader.ps1') capabilities
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'render'-and$args[1]-ceq'inspect'){
    $taskInspectArguments=@('frame')+@($args|Select-Object -Skip 2)
    & (Join-Path $PSScriptRoot 'shader.ps1') @taskInspectArguments
    exit $LASTEXITCODE
}
if($args.Count-ge2-and$args[0]-ceq'render'-and$args[1]-cin@('capture','show')){
    $taskRenderArguments=@($args|Select-Object -Skip 2)
    if($args[1]-ceq'show'){$taskRenderArguments+=@('--show')}
    & (Join-Path $PSScriptRoot 'render.ps1') @taskRenderArguments
    exit $LASTEXITCODE
}
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProducts = Join-Path $taskRoot '.cache/engine-cli'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
function Invoke-EnginePreparation([string]$Executable, [string[]]$Arguments) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true; $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit()
        [Console]::Error.Write($taskStdout.GetAwaiter().GetResult()); [Console]::Error.Write($taskStderr.GetAwaiter().GetResult())
        if ($taskProcess.ExitCode -ne 0) { throw ('CLI preparation exited with code ' + $taskProcess.ExitCode) }
    } finally { $taskProcess.Dispose() }
}
try {
    if (-not (Test-Path -LiteralPath $taskDotnet -PathType Leaf)) { Invoke-EnginePreparation 'pwsh' @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap.ps1')) }
    $taskCli = Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj'
    . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
    $taskBuilt = Get-EngineCliProduct $taskRoot $taskCli 'engine-cli' 'Engine.Cli'
    $taskProducts = $taskBuilt.Products
    # Preserve the caller's cwd so relative --path values refer to their directory.
    # Project commands also find the checkout when invoked outside it.
    $taskCliArguments = @($args)
    if ($taskCliArguments.Count -gt 1 -and $taskCliArguments[0] -ceq 'project' -and $taskCliArguments[1] -in @('create', 'open') -and '--engine-root' -notin $taskCliArguments -and '--help' -notin $taskCliArguments) {
        $taskCliArguments += @('--engine-root', $taskRoot)
    }
    & $taskDotnet (Join-Path $taskProducts 'Engine.Cli.dll') @taskCliArguments
    exit $LASTEXITCODE
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
