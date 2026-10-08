#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Midpoint,
    [Parameter(Mandatory)][string]$BaselineReport,
    [string]$Dotnet,
    [string]$OutputDirectory,
    [ValidateSet(0, 4)][int]$Workers = 0,
    [switch]$FullMixed,
    [switch]$Converged
)
$ErrorActionPreference = 'Stop'
$taskRepoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskArtifactRoot = [IO.Path]::GetFullPath((Join-Path $taskRepoRoot 'artifacts'))
if (!$Dotnet) { $Dotnet = Join-Path $taskRepoRoot '.tools/dotnet/dotnet.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $taskArtifactRoot ('ragdoll-64hz/run-' + [Guid]::NewGuid().ToString('N')) }
$taskOutputRoot = [IO.Path]::GetFullPath($OutputDirectory, $taskRepoRoot)
$taskMidpoint = [IO.Path]::GetFullPath($Midpoint, $taskRepoRoot)
$taskBaseline = [IO.Path]::GetFullPath($BaselineReport, $taskRepoRoot)
if (!$taskOutputRoot.StartsWith($taskArtifactRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Use a new artifact directory inside this checkout.' }
if (Test-Path -LiteralPath $taskOutputRoot) { throw 'Output directory must be new.' }
foreach ($taskInput in @($taskMidpoint, $taskBaseline)) {
    if (!(Test-Path -LiteralPath $taskInput -PathType Leaf) -or (Get-Item -LiteralPath $taskInput).Length -lt 1) { throw "Missing accepted input: $taskInput" }
}
if (!(Test-Path -LiteralPath $Dotnet -PathType Leaf)) { throw 'A configured dotnet executable is required.' }

function Assert-TaskAncestors([string]$Path) {
    $taskAncestor = [IO.Path]::GetFullPath($Path)
    while ($true) {
        if (Test-Path -LiteralPath $taskAncestor) {
            if ((Get-Item -LiteralPath $taskAncestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected task reparse point: $taskAncestor" }
        }
        if ($taskAncestor.Equals($taskRepoRoot, [StringComparison]::OrdinalIgnoreCase)) { break }
        if (!$taskAncestor.StartsWith($taskRepoRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Task path escaped this checkout.' }
        $taskAncestor = [IO.Path]::GetDirectoryName($taskAncestor)
    }
}
function Write-TaskJson([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 8 -Compress), [Text.UTF8Encoding]::new($false))
}
function Assert-TaskReport([string]$Directory) {
    $taskReport = Get-Content -LiteralPath (Join-Path $Directory 'report.json') -Raw | ConvertFrom-Json
    if ($taskReport.status -ne 'passed') { throw "Probe report was not passed: $Directory" }
}

Assert-TaskAncestors $taskOutputRoot
[IO.Directory]::CreateDirectory($taskOutputRoot) | Out-Null
$taskWorkRoot = Join-Path $taskOutputRoot ('.work-' + [Guid]::NewGuid().ToString('N'))
$taskBuildRoot = Join-Path $taskWorkRoot 'build'
[IO.Directory]::CreateDirectory($taskWorkRoot) | Out-Null
$taskEnvironment = @{}
foreach ($taskName in @('DOTNET_CLI_HOME', 'NUGET_PACKAGES', 'DOTNET_NOLOGO', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH', 'DOTNET_TieredCompilation', 'ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION')) {
    $taskEnvironment[$taskName] = [Environment]::GetEnvironmentVariable($taskName, 'Process')
}
$taskSucceeded = $false
$taskFailure = $null
try {
    $env:DOTNET_CLI_HOME = Join-Path $taskWorkRoot 'cli'
    $env:NUGET_PACKAGES = Join-Path $taskRepoRoot '.cache/nuget/packages'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $taskProject = Join-Path $taskRepoRoot 'src/Samples.PhysicsController/Samples.PhysicsController.csproj'
    & $Dotnet build $taskProject --configuration Release --artifacts-path $taskBuildRoot -p:EnableGameDevelopment=true `
        -p:UseSharedCompilation=false -m:1 -nodeReuse:false -p:RestorePackagesWithLockFile=false `
        "-p:NuGetLockFilePath=$(Join-Path $taskWorkRoot ('unused-' + [Guid]::NewGuid().ToString('N') + '.lock.json'))" `
        -p:RestoreLockedMode=false -p:NuGetAudit=false --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Ragdoll CPU Sample Release build failed.' }
    $taskSample = Join-Path $taskBuildRoot 'bin/Samples.PhysicsController/release/Samples.PhysicsController.dll'
    if (!(Test-Path -LiteralPath $taskSample -PathType Leaf)) { throw 'Sample Release product is missing.' }
    $taskProducts = @(Get-ChildItem -LiteralPath (Split-Path $taskSample) -Filter '*.dll' -File | Sort-Object Name | ForEach-Object {
        [ordered]@{ file=$_.Name; bytes=$_.Length; sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    Write-TaskJson (Join-Path $taskOutputRoot 'products.json') $taskProducts
    # Fixed tiering is a short comparison condition, not a production runtime setting.
    $env:DOTNET_TieredCompilation = '0'
    foreach ($taskComparison in @('legacy', 'current')) {
        $taskLegacyValue = if ($taskComparison -eq 'legacy') { '1' } else { $null }
        [Environment]::SetEnvironmentVariable('ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION', $taskLegacyValue, 'Process')
        $taskComparisonOutput = Join-Path $taskOutputRoot ('comparison-' + $taskComparison)
        & $Dotnet $taskSample --benchmark-cost --midpoint $taskMidpoint --baseline-report $taskBaseline `
            --workers $Workers --output $taskComparisonOutput
        if ($LASTEXITCODE -ne 0) { throw "Ragdoll $taskComparison short comparison failed." }
        Assert-TaskReport $taskComparisonOutput
    }
    [Environment]::SetEnvironmentVariable('ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION', $null, 'Process')
    $taskNumericOutput = Join-Path $taskOutputRoot 'numeric'
    & $Dotnet $taskSample --verify-dense-numerics --output $taskNumericOutput
    if ($LASTEXITCODE -ne 0) { throw 'Independent dense numeric checks failed.' }
    Assert-TaskReport $taskNumericOutput
    if ($FullMixed) {
        # The complete scene uses the caller's normal tiering setting; the
        # short old/current comparison above deliberately fixes tiering only there.
        [Environment]::SetEnvironmentVariable('DOTNET_TieredCompilation', $taskEnvironment['DOTNET_TieredCompilation'], 'Process')
        $taskMixedOutput = Join-Path $taskOutputRoot 'full-mixed'
        $taskMixedMode = if ($Converged) { '--verify-ragdoll-mixed-converged' } else { '--verify-ragdoll-mixed' }
        & $Dotnet $taskSample $taskMixedMode --output $taskMixedOutput
        if ($LASTEXITCODE -ne 0) { throw 'Explicit full mixed CPU checks failed.' }
        Assert-TaskReport $taskMixedOutput
    }
    $taskSucceeded = $true
    Write-Output "Ragdoll short CPU checks passed: $taskOutputRoot"
}
catch {
    $taskFailure = $_.Exception.Message
    throw
}
finally {
    foreach ($taskName in $taskEnvironment.Keys) { [Environment]::SetEnvironmentVariable($taskName, $taskEnvironment[$taskName], 'Process') }
    $taskResolvedWork = [IO.Path]::GetFullPath($taskWorkRoot)
    if (!$taskResolvedWork.StartsWith($taskOutputRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid task cleanup path.' }
    Assert-TaskAncestors $taskResolvedWork
    if (Test-Path -LiteralPath $taskResolvedWork) {
        $taskCleanupItems = @(Get-ChildItem -LiteralPath $taskResolvedWork -Recurse -Force)
        if (@($taskCleanupItems | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Task cleanup contains an unexpected reparse point.' }
        $taskCleanupFiles = @($taskCleanupItems | Where-Object { !$_.PSIsContainer })
        $taskCleanup = [ordered]@{ scope='task-only Sample build, obj, CLI and lockfile'; files=$taskCleanupFiles.Count; bytes=[long](($taskCleanupFiles | Measure-Object -Property Length -Sum).Sum); path=$taskResolvedWork }
        Remove-Item -LiteralPath $taskResolvedWork -Recurse -Force
        $taskCleanup['deleted'] = !(Test-Path -LiteralPath $taskResolvedWork)
        Write-TaskJson (Join-Path $taskOutputRoot 'build-cleanup.json') $taskCleanup
    }
    Write-TaskJson (Join-Path $taskOutputRoot 'helper-summary.json') ([ordered]@{
        status=$(if ($taskSucceeded) { 'passed' } else { 'failed' }); error=$taskFailure; workers=$Workers; fullMixed=[bool]$FullMixed; converged=[bool]$Converged
        midpoint=$taskMidpoint; midpointSha256=(Get-FileHash -LiteralPath $taskMidpoint -Algorithm SHA256).Hash.ToLowerInvariant()
        baselineReport=$taskBaseline; baselineReportSha256=(Get-FileHash -LiteralPath $taskBaseline -Algorithm SHA256).Hash.ToLowerInvariant()
        scope='Release CoreCLR CPU only; existing Tick64; two warm plus eight timed; no GPU, Lab, Console or CI'
    })
}
