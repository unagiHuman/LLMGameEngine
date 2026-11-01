#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$EngineToolRoot,
    [string]$ShaderDirectory,
    [switch]$NativeTargetTool,
    [switch]$Resources
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) {
    throw 'Use a new workspace output directory.'
}
$taskTools = if ($EngineToolRoot) { [IO.Path]::GetFullPath($EngineToolRoot, $taskRoot) } else { $taskRoot }
$taskDotnet = Join-Path $taskTools '.tools/dotnet/dotnet.exe'
while (-not (Test-Path -LiteralPath $taskDotnet -PathType Leaf)) {
    $taskTools = [IO.Path]::GetDirectoryName($taskTools)
    if (-not $taskTools) { throw 'Fixed .NET SDK missing. Run eng/engine.ps1 sdk setup.' }
    $taskDotnet = Join-Path $taskTools '.tools/dotnet/dotnet.exe'
}
$taskShaders = if ($ShaderDirectory) { [IO.Path]::GetFullPath($ShaderDirectory, $taskRoot) } else { $null }
if ($taskShaders -and -not (Test-Path -LiteralPath (Join-Path $taskShaders 'effects.comp.spv'))) { throw 'Fixed pipeline shaders are required.' }
[IO.Directory]::CreateDirectory($taskOutput) | Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
if (-not $env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $taskTools '.cache/nuget/packages' }
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskFailure = $null
function Invoke-CommonAuthoring([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$Expected = 0) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new($Executable)
    $taskInfo.WorkingDirectory = $taskRoot; $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArg in $Arguments) { $taskInfo.ArgumentList.Add($taskArg) }
    $taskClock = [Diagnostics.Stopwatch]::StartNew(); $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskPid = $taskProcess.Id; $taskOut = $taskProcess.StandardOutput.ReadToEndAsync(); $taskError = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskCode = $taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.json')), $taskOut.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $taskError.GetAwaiter().GetResult())
    } finally { $taskProcess.Dispose() }
    $taskCommands.Add([ordered]@{ name = $Name; processId = $taskPid; exitCode = $taskCode; expected = $Expected; milliseconds = $taskClock.Elapsed.TotalMilliseconds })
    if ($taskCode -ne $Expected) { throw ($Name + ' failed; see its output.') }
}
try {
    . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
    $taskProbe = Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.AuthoringProbe/Engine.Rendering.AuthoringProbe.csproj' 'render-authoring-common-probe' 'Engine.Rendering.AuthoringProbe' -Dotnet $taskDotnet -SingleProcess -EvidenceDirectory (Join-Path $taskOutput 'probe-build')
    $taskProbe | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'probe-product.json') -Encoding utf8
    $taskRun = Join-Path $taskOutput 'run-CoreCLR'
    $taskArgs = @((Join-Path $taskProbe.Products 'Engine.Rendering.AuthoringProbe.dll'), '--output', $taskRun, '--engine-root', $taskTools)
    if ($Resources) { $taskArgs += @('--resources', 'true', '--schema1', (Join-Path $taskRoot 'assets/showcase/render-authoring-common/schema1-baseline.json')) }
    if ($taskShaders) { $taskArgs += @('--shaders', $taskShaders) }
    Invoke-CommonAuthoring 'probe-CoreCLR' $taskDotnet $taskArgs
    $taskReport = Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw | ConvertFrom-Json
    if ($taskReport.status -cne 'passed' -or @($taskReport.checks | Where-Object { -not $_.passed }).Count -or @($taskReport.teardowns | Where-Object { $_.live -ne 0 -or $_.allocationBytes -ne 0 }).Count) { throw 'Probe report rejected.' }
    $taskModes = @('CoreCLR'); if ($NativeTargetTool) { $taskModes += 'NativeAOT' }
    foreach ($taskMode in $taskModes) {
        $taskTool = Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.TargetTool/Engine.Rendering.TargetTool.csproj' 'render-target-tool' 'Engine.Rendering.TargetTool' -Dotnet $taskDotnet -SingleProcess -Runtime $taskMode
        $taskHost = if ($taskMode -ceq 'CoreCLR') { $taskDotnet } else { Join-Path $taskTool.Products 'Engine.Rendering.TargetTool.exe' }
        [string[]]$taskPrefix = @()
        if ($taskMode -ceq 'CoreCLR') { $taskPrefix = @((Join-Path $taskTool.Products 'Engine.Rendering.TargetTool.dll')) }
        foreach ($taskTarget in @('windows', 'webgpu', 'android')) {
            Invoke-CommonAuthoring ('check-' + $taskMode + '-' + $taskTarget) $taskHost ($taskPrefix + @('check', '--plan', (Join-Path $taskRun 'authoring-plan.json'), '--target', $taskTarget)) $(if ($taskTarget -ceq 'windows') { 0 } else { 2 })
        }
        Invoke-CommonAuthoring ('invalid-' + $taskMode) $taskHost ($taskPrefix + @('check', '--target', 'windows')) 1
        Invoke-CommonAuthoring ('targets-' + $taskMode) $taskHost ($taskPrefix + @('targets'))
    }
    if ($NativeTargetTool) {
        foreach ($taskTarget in @('windows', 'webgpu', 'android')) {
            if ([IO.File]::ReadAllText((Join-Path $taskOutput ('check-CoreCLR-' + $taskTarget + '.json'))) -cne [IO.File]::ReadAllText((Join-Path $taskOutput ('check-NativeAOT-' + $taskTarget + '.json')))) { throw 'Target report differs between CoreCLR and NativeAOT.' }
        }
    }
} catch { $taskFailure = $_.Exception.Message }
[ordered]@{ status = $(if ($taskFailure) { 'failed' } else { 'passed' }); failure = $taskFailure; gpu = [bool]$taskShaders; resourceDeclarations = $Resources.IsPresent; nativeTargetTool = $NativeTargetTool.IsPresent; commands = $taskCommands.ToArray(); scope = 'Common authoring declarations, static Target diagnostics and additive Windows Vulkan adapter. Optional NativeAOT checks the common CLI; Vulkan GPU execution is CoreCLR. No complete Scene/material closure or target/device certification.' } | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if ($taskFailure) { throw $taskFailure }
Write-Host ('Common authoring verification passed: ' + $taskOutput)
