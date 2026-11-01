#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$Gpu)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskRun = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $taskRun) { throw 'Choose a new verification directory.' }
$null = New-Item -ItemType Directory -Path $taskRun
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_UI_LANGUAGE='en'; $env:DOTNET_NOLOGO='1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskSummary = [Collections.Generic.List[object]]::new()
function Invoke-StartupCacheCase([string]$Name, [string]$Executable, [string[]]$Arguments) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new($Executable)
    $taskInfo.WorkingDirectory=$taskRoot; $taskInfo.UseShellExecute=$false; $taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardOutput=$true; $taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskClock = [Diagnostics.Stopwatch]::StartNew(); $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskOut=$taskProcess.StandardOutput.ReadToEndAsync(); $taskError=$taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskClock.Stop()
        [IO.File]::WriteAllText((Join-Path $taskRun ($Name+'.stdout.log')),$taskOut.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskRun ($Name+'.stderr.log')),$taskError.GetAwaiter().GetResult())
        $taskSummary.Add([pscustomobject]@{ Name=$Name; ExitCode=$taskProcess.ExitCode; WallMs=$taskClock.Elapsed.TotalMilliseconds })
        if($taskProcess.ExitCode -ne 0) { throw ('Startup cache case failed: ' + $Name) }
    } finally { $taskProcess.Dispose() }
}
try {
    $taskProbe = Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe'
    $taskShowcase = Get-EngineCliProduct $taskRoot 'src/Engine.GraphicsShowcase/Engine.GraphicsShowcase.csproj' 'graphics-showcase' 'Engine.GraphicsShowcase'
    $taskWarm = Get-EngineCliProduct $taskRoot 'src/Engine.GraphicsShowcase/Engine.GraphicsShowcase.csproj' 'graphics-showcase' 'Engine.GraphicsShowcase'
    if (-not $taskWarm.CacheHit -or $taskWarm.BuildMs -ne 0 -or $taskWarm.RestoreMs -ne 0) { throw 'Expected build reuse.' }
    $taskWarm | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskRun 'build-reuse.json') -Encoding utf8
    $taskFixture = Join-Path $taskRun 'input-fixture'; $null = New-Item -ItemType Directory -Path $taskFixture
    [IO.File]::WriteAllText((Join-Path $taskFixture 'fixture.csproj'),'<Project Sdk="Microsoft.NET.Sdk" />')
    $taskSource = Join-Path $taskFixture 'source.cs'; [IO.File]::WriteAllText($taskSource,'class A {}')
    $taskBefore = Get-EngineCliInputKey $taskRoot (Join-Path $taskFixture 'fixture.csproj') $taskDotnet
    $taskTime = [IO.File]::GetLastWriteTimeUtc($taskSource); [IO.File]::WriteAllText($taskSource,'class B {}'); [IO.File]::SetLastWriteTimeUtc($taskSource,$taskTime)
    $taskAfter = Get-EngineCliInputKey $taskRoot (Join-Path $taskFixture 'fixture.csproj') $taskDotnet
    if ($taskBefore -ceq $taskAfter) { throw 'Source bytes changed without input-key invalidation.' }
    # Corrupt this cache-owned runtimeconfig while preserving timestamp and length. No engine source is modified.
    $taskRuntime = Join-Path $taskShowcase.Products 'Engine.GraphicsShowcase.runtimeconfig.json'
    $taskOriginal = [IO.File]::ReadAllBytes($taskRuntime); $taskTime = [IO.File]::GetLastWriteTimeUtc($taskRuntime)
    $taskBroken = $taskOriginal.Clone(); $taskBroken[0] = $taskBroken[0] -bxor 1
    [IO.File]::WriteAllBytes($taskRuntime,$taskBroken); [IO.File]::SetLastWriteTimeUtc($taskRuntime,$taskTime)
    $taskRecovered = Get-EngineCliProduct $taskRoot 'src/Engine.GraphicsShowcase/Engine.GraphicsShowcase.csproj' 'graphics-showcase' 'Engine.GraphicsShowcase'
    $taskRecoveredRuntime = Join-Path $taskRecovered.Products 'Engine.GraphicsShowcase.runtimeconfig.json'
    if ($taskRecovered.CacheHit -or -not [Linq.Enumerable]::SequenceEqual[byte]($taskOriginal,[IO.File]::ReadAllBytes($taskRecoveredRuntime)) -or -not [Linq.Enumerable]::SequenceEqual[byte]($taskBroken,[IO.File]::ReadAllBytes($taskRuntime))) { throw 'Product recovery must publish a valid generation and preserve the previous directory.' }
    $taskRecovered | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskRun 'build-recovery.json') -Encoding utf8
    $taskCache = Join-Path $taskRun 'shader-cache'; $taskSeed = Join-Path $taskRun 'seed/report.json'
    foreach ($taskMode in @('seed','warm','repair','malformed','final')) {
        $taskArguments = @((Join-Path $taskProbe.Products 'Engine.Rendering.PipelineProbe.dll'),'shader-cache-probe','--engine-root',$taskRoot,'--cache',$taskCache,'--mode',$taskMode,'--output',(Join-Path $taskRun $taskMode))
        if ($taskMode -cne 'seed') { $taskArguments += @('--seed-report',$taskSeed) }
        Invoke-StartupCacheCase $taskMode $taskDotnet $taskArguments
    }
    Invoke-StartupCacheCase 'shader-cli' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'engine.ps1'),'shader','catalog')
    Invoke-StartupCacheCase 'pipeline-cli' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'engine.ps1'),'render','pipeline','target','catalog')
    if ($Gpu) {
        $taskGpuCache = Join-Path $taskRun 'gpu-shader-cache'
        foreach ($taskCase in @('uncached','cold','cached')) {
            $taskCacheArgument = if ($taskCase -ceq 'uncached') { 'off' } else { $taskGpuCache }
            Invoke-StartupCacheCase ('gpu-'+$taskCase) 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'engine.ps1'),'render','showcase','--output',(Join-Path $taskRun ('gpu-'+$taskCase)),'--frames','8','--fixed-time','0','--cook-cache',$taskCacheArgument)
            $taskReport = Get-Content -LiteralPath (Join-Path $taskRun ('gpu-'+$taskCase+'/scene.json')) -Raw | ConvertFrom-Json
            if ($taskReport.status -cne 'closed' -or $taskReport.frames -ne 8 -or $taskReport.producerTeardown.live -ne 0 -or $taskReport.consumerTeardown.live -ne 0 -or $taskReport.producerTeardown.allocationBytes -ne 0 -or $taskReport.consumerTeardown.allocationBytes -ne 0 -or $taskReport.present.imageReadbackBytes -ne 0 -or $taskReport.present.cpuImageTransferBytes -ne 0) { throw 'GPU Present or teardown failed.' }
            if ($taskCase -ceq 'uncached' -and ($taskReport.compilerVerifications -ne 19 -or $taskReport.compilerStarts -ne 29)) { throw 'Expected legacy compilation baseline.' }
            if ($taskCase -ceq 'cold' -and ($taskReport.compilerVerifications -ne 1 -or $taskReport.compilerStarts -ne 29)) { throw 'Expected one Job verification.' }
            if ($taskCase -ceq 'cached' -and ($taskReport.cookCount -ne 0 -or $taskReport.compilerStarts -ne 0 -or $taskReport.persistentCacheHits -ne 19)) { throw 'Expected all 19 disk hits.' }
        }
        $taskImageHashes = @('uncached','cold','cached') | ForEach-Object { (Get-FileHash -LiteralPath (Join-Path $taskRun ('gpu-'+$_+'/consumer/aureole-8.png'))).Hash }
        if (@($taskImageHashes | Select-Object -Unique).Count -ne 1) { throw 'GPU output changed across cache states.' }
    }
    [pscustomobject]@{ status='passed'; gpu=[bool]$Gpu; cases=$taskSummary } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskRun 'report.json') -Encoding utf8
} catch {
    [pscustomobject]@{ status='failed'; failure=$_.Exception.Message; gpu=[bool]$Gpu; cases=$taskSummary } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskRun 'report.json') -Encoding utf8
    throw
}
