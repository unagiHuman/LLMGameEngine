#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Gpu)

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskSafeGitRoot = $taskRoot.Replace('\', '/')
$taskGit = (Get-Command git -ErrorAction Stop).Source
$taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
$taskGitOptions = @('-c', ('safe.directory=' + $taskSafeGitRoot), '-C', $taskRoot)
$taskRevision = & $taskGit @taskGitOptions rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0) { throw 'Create a source commit before the isolated reproduction check.' }
$taskChanges = @(& $taskGit @taskGitOptions status --porcelain)
if ($LASTEXITCODE -ne 0 -or $taskChanges.Count -ne 0) {
    throw 'The parent checkout must be clean so the source commit matches the intended files.'
}
$taskRunName = 'clean-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
$taskCloneRoot = Join-Path $taskRoot ('.cache/repro/' + $taskRunName)
$taskEvidenceRoot = Join-Path $taskRoot ('artifacts/windows-foundation/' + $taskRunName)
$taskBundle = Join-Path $taskEvidenceRoot 'source.bundle'
if ((Test-Path -LiteralPath $taskCloneRoot) -or (Test-Path -LiteralPath $taskEvidenceRoot)) {
    throw 'Use a fresh clone and evidence directory for each reproduction check.'
}
New-Item -ItemType Directory -Path (Split-Path $taskCloneRoot -Parent), $taskEvidenceRoot -Force | Out-Null
$taskStatus = 'failed'
$taskFailure = $null
$taskSeededSdkArchive = $false
$taskSdkHashVerified = $false
$taskSeededShaderArchive = $false
$taskShaderHashVerified = $false
$taskGeneratedStateCarriedOver = $null
$taskNugetCacheCarriedOver = $null
try {
    $taskBundleOutput = @(& $taskGit @taskGitOptions bundle create $taskBundle --all 2>&1 | ForEach-Object { $_.ToString() })
    $taskBundleOutput | Set-Content -LiteralPath (Join-Path $taskEvidenceRoot 'bundle.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw 'Creating the source bundle failed.' }
    $taskCloneOutput = @(& $taskGit clone --config core.autocrlf=false $taskBundle $taskCloneRoot 2>&1 |
        ForEach-Object { $_.ToString() })
    $taskCloneOutput | Set-Content -LiteralPath (Join-Path $taskEvidenceRoot 'clone.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw 'Local source clone failed.' }
    $taskGeneratedStateCarriedOver = $false
    $taskNugetCacheCarriedOver = (Test-Path -LiteralPath (Join-Path $taskCloneRoot '.cache/nuget'))
    foreach ($taskForbiddenPath in @('.tools', '.cache', 'src/Engine.Core/bin', 'src/Engine.Core/obj', 'src/Engine.Runner/bin', 'src/Engine.Runner/obj',
        'src/Engine.Rendering.Vulkan/bin', 'src/Engine.Rendering.Vulkan/obj', 'src/Engine.Rendering.Probe/bin', 'src/Engine.Rendering.Probe/obj',
        'src/Engine.Reload.Probe/bin', 'src/Engine.Reload.Probe/obj',
        'src/Engine.Contracts/bin', 'src/Engine.Contracts/obj', 'src/Engine.Authoring/bin', 'src/Engine.Authoring/obj',
        'src/Engine.Foundation.Probe/bin', 'src/Engine.Foundation.Probe/obj', 'src/Engine.Simulation/bin', 'src/Engine.Simulation/obj',
        'src/Engine.Commands/bin', 'src/Engine.Commands/obj', 'src/Engine.Cli/bin', 'src/Engine.Cli/obj',
        'src/Engine.Generators/bin', 'src/Engine.Generators/obj', 'src/Engine.DebugConsole/bin', 'src/Engine.DebugConsole/obj',
        'src/Engine.Course/bin', 'src/Engine.Course/obj',
        'src/Engine.Repository/bin', 'src/Engine.Repository/obj', 'src/Engine.Repository.Indexer/bin', 'src/Engine.Repository.Indexer/obj',
        'src/Engine.Diagnostics/bin', 'src/Engine.Diagnostics/obj', 'src/Engine.Diagnostics.Runner/bin', 'src/Engine.Diagnostics.Runner/obj',
        'src/Engine.Reload/bin', 'src/Engine.Reload/obj', 'src/Engine.Reload.CoreClr/bin', 'src/Engine.Reload.CoreClr/obj',
        'src/Engine.Reload.Runner/bin', 'src/Engine.Reload.Runner/obj', 'src/Engine.Reload.AssetProbe/bin', 'src/Engine.Reload.AssetProbe/obj',
        'src/Engine.Rendering/bin', 'src/Engine.Rendering/obj', 'src/Engine.Rendering.ForwardProbe/bin', 'src/Engine.Rendering.ForwardProbe/obj',
        'src/Engine.Gameplay/bin', 'src/Engine.Gameplay/obj', 'src/Engine.Gameplay.Windows/bin', 'src/Engine.Gameplay.Windows/obj',
        'src/Engine.Gameplay.Probe/bin', 'src/Engine.Gameplay.Probe/obj', 'src/Engine.Gameplay.SdkGenerator/bin', 'src/Engine.Gameplay.SdkGenerator/obj',
        'src/Samples.GravityGate/bin', 'src/Samples.GravityGate/obj')) {
        if (Test-Path -LiteralPath (Join-Path $taskCloneRoot $taskForbiddenPath)) {
            $taskGeneratedStateCarriedOver = $true
            throw ('Generated state was carried into the new clone: ' + $taskForbiddenPath)
        }
    }
    $taskLock = Get-Content -LiteralPath (Join-Path $taskCloneRoot 'eng/dependencies.json') -Raw | ConvertFrom-Json
    $taskArchiveName = 'dotnet-sdk-' + $taskLock.sdk.version + '-win-x64.zip'
    $taskParentArchive = Join-Path $taskRoot ('.tools/downloads/' + $taskArchiveName)
    if (Test-Path -LiteralPath $taskParentArchive) {
        $taskDownloadRoot = Join-Path $taskCloneRoot '.tools/downloads'
        New-Item -ItemType Directory -Path $taskDownloadRoot -Force | Out-Null
        Copy-Item -LiteralPath $taskParentArchive -Destination (Join-Path $taskDownloadRoot $taskArchiveName)
        $taskSeededSdkArchive = $true
    }
    $taskBootstrapOutput = @(& $taskPwsh -NoProfile -File (Join-Path $taskCloneRoot 'eng/bootstrap.ps1') 2>&1 |
        ForEach-Object { $_.ToString() })
    $taskBootstrapOutput | Set-Content -LiteralPath (Join-Path $taskEvidenceRoot 'bootstrap.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw 'Bootstrap in the new clone failed.' }
    $taskSdkHashVerified = $true
    $taskShaderLock = Get-Content -LiteralPath (Join-Path $taskCloneRoot 'eng/shader-toolchain.json') -Raw | ConvertFrom-Json
    $taskParentShaderArchive = Join-Path $taskRoot ('.tools/downloads/' + $taskShaderLock.archive)
    if (Test-Path -LiteralPath $taskParentShaderArchive) {
        $taskDownloadRoot = Join-Path $taskCloneRoot '.tools/downloads'
        New-Item -ItemType Directory -Path $taskDownloadRoot -Force | Out-Null
        Copy-Item -LiteralPath $taskParentShaderArchive -Destination (Join-Path $taskDownloadRoot $taskShaderLock.archive)
        $taskSeededShaderArchive = $true
    }
    $taskShaderBootstrapOutput = @(& $taskPwsh -NoProfile -File (Join-Path $taskCloneRoot 'eng/bootstrap-shaders.ps1') 2>&1 |
        ForEach-Object { $_.ToString() })
    $taskShaderBootstrapOutput | Set-Content -LiteralPath (Join-Path $taskEvidenceRoot 'bootstrap-shaders.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw 'Shader bootstrap in the new clone failed.' }
    $taskShaderHashVerified = $true
    $taskVerifyArguments = @('-NoProfile', '-File', (Join-Path $taskCloneRoot 'eng/verify.ps1'), '-OutputDirectory', 'artifacts/reproduction')
    if ($Gpu) { $taskVerifyArguments += '-Gpu' }
    $taskVerifyOutput = @(& $taskPwsh @taskVerifyArguments 2>&1 |
        ForEach-Object { $_.ToString() })
    $taskVerifyOutput | Set-Content -LiteralPath (Join-Path $taskEvidenceRoot 'verify.log') -Encoding utf8
    $taskVerifyExit = $LASTEXITCODE
    $taskCloneEvidence = Join-Path $taskCloneRoot 'artifacts/reproduction'
    if (Test-Path -LiteralPath $taskCloneEvidence) {
        Copy-Item -LiteralPath $taskCloneEvidence -Destination (Join-Path $taskEvidenceRoot 'execution') -Recurse
    }
    if ($taskVerifyExit -ne 0) { throw 'The locked build/run verification in the new clone failed.' }
    $taskExecution = Get-Content -LiteralPath (Join-Path $taskEvidenceRoot 'execution/report.json') -Raw | ConvertFrom-Json
    if ($taskExecution.status -ne 'passed' -or $taskExecution.sourceRevision -ne $taskRevision.Trim()) {
        throw 'Execution evidence does not match the source commit.'
    }
    $taskStatus = 'passed'
} catch {
    $taskFailure = $_.Exception.Message
} finally {
    [ordered]@{
        schemaVersion = 5; task = 'Windows-foundation-isolated-source-reproduction'
        observedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        status = $taskStatus; sourceRevision = $taskRevision.Trim()
        sourceBundle = 'source.bundle'
        sourceBundleSha256 = $(if (Test-Path -LiteralPath $taskBundle) { (Get-FileHash -LiteralPath $taskBundle -Algorithm SHA256).Hash.ToLowerInvariant() } else { $null })
        cloneRoot = $taskCloneRoot; executionReport = 'execution/report.json'
        sdkArchiveSeededFromLocalDownload = $taskSeededSdkArchive
        sdkArchiveHashCheckedByBootstrap = $taskSdkHashVerified
        shaderArchiveSeededFromLocalDownload = $taskSeededShaderArchive
        shaderArchiveHashCheckedByBootstrap = $taskShaderHashVerified
        gpuRequested = [bool]$Gpu
        generatedBuildStateCarriedOver = $taskGeneratedStateCarriedOver; nugetCacheCarriedOver = $taskNugetCacheCarriedOver
        sameMachineNativeToolchain = $true
        scope = 'Fresh source clone, freshly extracted pinned SDK/Slang and empty NuGet cache on the same Windows PC; GPU only with -Gpu, not a second PC or hosted CI.'
        failure = $taskFailure
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskEvidenceRoot 'reproduction.json') -Encoding utf8
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('Isolated reproduction passed. Evidence: ' + $taskEvidenceRoot)
