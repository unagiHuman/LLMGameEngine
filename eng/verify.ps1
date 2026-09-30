#Requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$UpdateLocks,
    [string]$OutputDirectory = ('artifacts/w1/run-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
)

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskSafeGitRoot = $taskRoot.Replace('\', '/')
$taskOutput = [System.IO.Path]::GetFullPath((Join-Path $taskRoot $OutputDirectory))
if (-not $taskOutput.StartsWith($taskRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Verification output must be inside the workspace.'
}
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) {
    throw 'Use an empty output directory so evidence from separate runs cannot be mixed.'
}
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskSteps = [System.Collections.Generic.List[object]]::new()
$taskChecks = [System.Collections.Generic.List[object]]::new()
$taskStatus = 'failed'
$taskFailure = $null
$taskSdk = $null
$taskRunner = 'src/Engine.Runner/Engine.Runner.csproj'
$taskExpectedRuntime = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw | ConvertFrom-Json).sdk.runtimeVersion

function Invoke-RecordedCommand {
    param([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$ExpectedExitCode = 0)
    $taskLog = Join-Path $taskOutput ($Name + '.log')
    Write-Host ('Running ' + $Name)
    $taskLines = @(& $Executable @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    $taskExit = $LASTEXITCODE
    $taskLines | Set-Content -LiteralPath $taskLog -Encoding utf8
    $taskSteps.Add([ordered]@{
        name = $Name; executable = $Executable; arguments = $Arguments
        exitCode = $taskExit; expectedExitCode = $ExpectedExitCode
        passed = ($taskExit -eq $ExpectedExitCode); log = ($Name + '.log')
    })
    if ($taskExit -ne $ExpectedExitCode) {
        throw ($Name + ' exited ' + $taskExit + '. See ' + $taskLog)
    }
    return ($taskLines -join [Environment]::NewLine)
}

function Confirm-Startup {
    param([string]$Name, [string]$Json, [string]$ExpectedMode)
    $taskStartup = $Json | ConvertFrom-Json
    $taskPassed = $taskStartup.event -eq 'engine.core.started' -and
        $taskStartup.engine -eq 'CSharpLlmFirstEngine' -and
        $taskStartup.stage -eq 'bootstrap' -and
        $taskStartup.mode -eq $ExpectedMode -and
        $taskStartup.runtimeIdentifier -eq 'win-x64' -and
        $taskStartup.architecture -eq 'X64' -and
        $taskStartup.runtimeVersion -eq $taskExpectedRuntime -and
        $taskStartup.dynamicCodeSupported -eq ($ExpectedMode -eq 'CoreCLR')
    $taskChecks.Add([ordered]@{ name = $Name; passed = $taskPassed; observed = $taskStartup })
    if (-not $taskPassed) { throw ($Name + ' startup metadata did not match the requested runtime.') }
}

Push-Location $taskRoot
try {
    $taskSdk = Invoke-RecordedCommand 'sdk-version' $taskDotnet @('--version')
    $taskExpectedSdk = (Get-Content -LiteralPath 'global.json' -Raw | ConvertFrom-Json).sdk.version
    if ($taskSdk.Trim() -ne $taskExpectedSdk) { throw 'SDK does not match global.json.' }
    $null = Invoke-RecordedCommand 'sdk-info' $taskDotnet @('--info')
    $taskToolRestoreArguments = @('restore', 'eng/WindowsSdk/WindowsSdk.csproj')
    if ($UpdateLocks) { $taskToolRestoreArguments += '--force-evaluate' }
    else { $taskToolRestoreArguments += '--locked-mode' }
    $null = Invoke-RecordedCommand 'windows-sdk-restore' $taskDotnet $taskToolRestoreArguments
    $taskRestoreArguments = @('restore', $taskRunner, '-r', 'win-x64', '-p:PublishAot=true')
    if ($UpdateLocks) { $taskRestoreArguments += '--force-evaluate' }
    else { $taskRestoreArguments += '--locked-mode' }
    $null = Invoke-RecordedCommand 'restore' $taskDotnet $taskRestoreArguments
    $null = Invoke-RecordedCommand 'coreclr-build' $taskDotnet @(
        'build', $taskRunner, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=false')
    $taskManagedDirectory = Join-Path $taskOutput 'coreclr'
    New-Item -ItemType Directory -Path $taskManagedDirectory -Force | Out-Null
    Get-ChildItem -LiteralPath 'src/Engine.Runner/bin/Release/net10.0/win-x64' -File |
        Where-Object { $_.Extension -in @('.dll', '.json', '.pdb') } |
        Copy-Item -Destination $taskManagedDirectory
    $taskManagedDll = Join-Path $taskManagedDirectory 'Engine.Runner.dll'
    $taskCoreClrJson = Invoke-RecordedCommand 'coreclr-startup' $taskDotnet @($taskManagedDll, '--smoke')
    Confirm-Startup 'coreclr-startup-metadata' $taskCoreClrJson 'CoreCLR'
    $null = Invoke-RecordedCommand 'coreclr-invalid-argument' $taskDotnet @($taskManagedDll, '--invalid') 2
    $taskNativeDirectory = Join-Path $taskOutput 'native'
    $null = Invoke-RecordedCommand 'nativeaot-publish' $taskDotnet @(
        'publish', $taskRunner, '-c', 'Release', '-r', 'win-x64', '--no-restore',
        '-p:PublishAot=true', '-o', $taskNativeDirectory)
    $taskNativeExe = Join-Path $taskNativeDirectory 'Engine.Runner.exe'
    $taskNativeJson = Invoke-RecordedCommand 'nativeaot-startup' $taskNativeExe @('--smoke')
    Confirm-Startup 'nativeaot-startup-metadata' $taskNativeJson 'NativeAOT'
    $null = Invoke-RecordedCommand 'nativeaot-invalid-argument' $taskNativeExe @('--invalid') 2
    $taskStatus = 'passed'
} catch {
    $taskFailure = $_.Exception.Message
} finally {
    $taskSourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -File -Recurse |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    $taskSourceFiles += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'eng') -File -Recurse |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    $taskSourceFiles += @('global.json', 'Directory.Build.props', 'NuGet.Config', 'LLMGameEngine.slnx') |
        ForEach-Object { Get-Item -LiteralPath (Join-Path $taskRoot $_) }
    $taskSourceHashes = @($taskSourceFiles | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = [System.IO.Path]::GetRelativePath($taskRoot, $_.FullName).Replace('\', '/')
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    })
    $taskArtifactHashes = @(Get-ChildItem -LiteralPath $taskOutput -Recurse -File |
        Where-Object { $_.Extension -in @('.dll', '.exe', '.pdb', '.json') } | Sort-Object FullName | ForEach-Object {
            [ordered]@{
                path = [System.IO.Path]::GetRelativePath($taskOutput, $_.FullName).Replace('\', '/')
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        })
    $taskRevision = $null
    $taskWorkingTree = $null
    if (Get-Command git -ErrorAction SilentlyContinue) {
        try {
            $taskGitHead = & git -c ('safe.directory=' + $taskSafeGitRoot) -C $taskRoot rev-parse --verify HEAD 2>$null
            if ($LASTEXITCODE -eq 0) { $taskRevision = $taskGitHead.Trim() }
            $taskWorkingTree = @(& git -c ('safe.directory=' + $taskSafeGitRoot) -C $taskRoot status --porcelain 2>$null)
        } catch { $taskRevision = $null }
    }
    $taskReport = [ordered]@{
        schemaVersion = 1; task = 'W1-Windows-Core-startup'
        generatedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        host = [ordered]@{
            os = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
            processArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
            powershellVersion = $PSVersionTable.PSVersion.ToString()
        }
        nugetCaches = [ordered]@{
            packages = $env:NUGET_PACKAGES; http = $env:NUGET_HTTP_CACHE_PATH
            scratch = $env:NUGET_SCRATCH; plugins = $env:NUGET_PLUGINS_CACHE_PATH
        }
        status = $taskStatus; sdkVersion = $taskSdk; runtimeIdentifier = 'win-x64'
        sourceRevision = $taskRevision
        sourceRevisionReason = $(if ($null -eq $taskRevision) { 'No source commit is available; use the source file hashes.' } else { $null })
        workingTreeChanges = $taskWorkingTree
        sourceFiles = $taskSourceHashes; artifacts = $taskArtifactHashes
        commands = @($taskSteps.ToArray()); checks = @($taskChecks.ToArray()); failure = $taskFailure
        scope = 'Empty Core startup only; no ECS, rendering, physics or cross-platform validation.'
    }
    $taskReport | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('Verification passed. Report: ' + (Join-Path $taskOutput 'report.json'))
