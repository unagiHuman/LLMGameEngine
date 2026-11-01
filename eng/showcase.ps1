#Requires -Version 7.0
# Public rendering showcase: engine.ps1 render showcase --output <new-directory> [--frames <bounded-count>]
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments = @($args)
$taskLive = '--watch' -cin $taskArguments
$taskArguments = @($taskArguments | Where-Object { $_ -cne '--watch' })
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
function Invoke-ShowcasePreparation([string]$Executable, [string[]]$Arguments) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArg in $Arguments) { $taskInfo.ArgumentList.Add($taskArg) }
    $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit()
        [Console]::Error.Write($taskStdout.GetAwaiter().GetResult()); [Console]::Error.Write($taskStderr.GetAwaiter().GetResult())
        if ($taskProcess.ExitCode -ne 0) { throw 'Showcase preparation failed.' }
    } finally { $taskProcess.Dispose() }
}
try {
    if ($taskArguments.Count -lt 2 -or $taskArguments.Count % 2 -ne 0 -or '--output' -cnotin $taskArguments) {
        throw 'Usage: render showcase --output <new-directory> [--watch] [--live-source <manifest.json>] [--frames <bounded-count>] [--cook-cache <directory|off>] [--pipeline-cache <directory|off>] [--fixed-time <seconds>] [--free-camera <true|false>].'
    }
    $taskSeen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    for ($taskIndex = 0; $taskIndex -lt $taskArguments.Count; $taskIndex += 2) {
        if ($taskArguments[$taskIndex] -cnotin @('--output', '--frames','--cook-cache','--pipeline-cache','--fixed-time','--live-source','--animation-step','--save-pipeline','--save-size','--free-camera') -or -not $taskSeen.Add($taskArguments[$taskIndex])) {
            throw 'Unknown or duplicate showcase argument.'
        }
        if ($taskArguments[$taskIndex] -ceq '--output' -and (Test-Path -LiteralPath $taskArguments[$taskIndex + 1])) {
            throw 'Choose a new output directory.'
        }
        if ($taskArguments[$taskIndex] -ceq '--frames') {
            $taskFrameCount = 0
            if (-not [int]::TryParse($taskArguments[$taskIndex + 1], [ref]$taskFrameCount) -or $taskFrameCount -lt 1 -or $taskFrameCount -gt 4096) {
                throw '--frames must be between 1 and 4096.'
            }
        }
        if ($taskArguments[$taskIndex] -ceq '--animation-step') {
            $taskStep = 0.0
            if (-not [double]::TryParse($taskArguments[$taskIndex + 1], [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$taskStep) -or -not [double]::IsFinite($taskStep) -or $taskStep -le 0 -or $taskStep -gt .1) {
                throw '--animation-step must be finite and between 0 (exclusive) and .1 seconds.'
            }
        }
        if ($taskArguments[$taskIndex] -ceq '--save-pipeline' -and $taskArguments[$taskIndex + 1] -cnotin @('true','false')) { throw '--save-pipeline expects true or false.' }
        if ($taskArguments[$taskIndex] -ceq '--free-camera' -and $taskArguments[$taskIndex + 1] -cnotin @('true','false')) { throw '--free-camera expects true or false.' }
    }
    if (@('--live-source','--animation-step','--save-pipeline','--save-size').Where({ $_ -cin $taskArguments }).Count -gt 0 -and -not $taskLive) { throw 'Live source, animation steps and pipeline save require --watch.' }
    $taskSourcePaths = @('eng/shader-toolchain.json', 'assets/shaders/w66-forward/forward.slang', 'assets/shaders/w66-forward/ui.slang',
        'assets/shaders/pipeline/hdr.slang', 'assets/shaders/pipeline/effects.slang', 'assets/shaders/pipeline/neural.slang', 'assets/shaders/pipeline/finite-validation.slang', 'assets/shaders/pipeline/resource-pack.slang')
    $taskKey = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(
        ($taskSourcePaths | ForEach-Object { (Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash }) -join "`n"))).ToLowerInvariant()
    $taskShaders = Join-Path $taskRoot ('.cache/render-cli/shaders-' + $taskKey.Substring(0, 16))
    if (-not (Test-Path -LiteralPath (Join-Path $taskShaders 'pipeline-report.json'))) {
        Invoke-ShowcasePreparation 'pwsh' @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'), '-OutputDirectory', $taskShaders)
    }
    $taskAssembly = if ($taskLive) { 'Engine.GraphicsShowcase.Live' } else { 'Engine.GraphicsShowcase' }
    $taskIdentity = if ($taskLive) { 'graphics-showcase-live' } else { 'graphics-showcase' }
    $taskProduct = Get-EngineCliProduct $taskRoot ('src/' + $taskAssembly + '/' + $taskAssembly + '.csproj') $taskIdentity $taskAssembly
    [Console]::Error.WriteLine(('[startup] CoreCLR preparation: {0:F1} ms (cache={1})' -f $taskProduct.TotalMs,$taskProduct.CacheHit))
    $taskOutputIndex = [Array]::IndexOf($taskArguments,'--output')
    & $taskDotnet (Join-Path $taskProduct.Products ($taskAssembly + '.dll')) graphics-showcase --engine-root $taskRoot --shaders (Join-Path $taskShaders 'a') @taskArguments
    $taskExitCode = $LASTEXITCODE
    $taskOutput = [IO.Path]::GetFullPath($taskArguments[$taskOutputIndex + 1])
    if (Test-Path -LiteralPath $taskOutput -PathType Container) {
        $taskProduct | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $taskOutput 'cli-preparation.json') -Encoding utf8
    }
    exit $taskExitCode
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
