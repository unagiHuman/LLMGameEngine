#Requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$UpdateLocks,
    [switch]$Gpu,
    [string]$OutputDirectory = ('artifacts/windows-foundation/run-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
)

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskSafeGitRoot = $taskRoot.Replace('\', '/')
$taskOutput = [System.IO.Path]::GetFullPath($(if ([System.IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Verification output must be inside the workspace.'
}
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) {
    throw 'Use an empty output directory so evidence from separate runs cannot be mixed.'
}
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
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
$taskFixture = Join-Path $taskRoot 'tests/numerics/vectors-q32.32-v1.json'
$taskFixtureData = Get-Content -LiteralPath $taskFixture -Raw | ConvertFrom-Json
$taskFixtureHash = (Get-FileHash -LiteralPath $taskFixture -Algorithm SHA256).Hash.ToLowerInvariant()
. (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
$taskNativeBuildEnvironment = $null

function Invoke-RecordedCommand {
    param([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$ExpectedExitCode = 0)
    $taskLog = Join-Path $taskOutput ($Name + '.log')
    Write-Host ('Running ' + $Name)
    $taskClock = [System.Diagnostics.Stopwatch]::StartNew()
    $taskSharedNativeEnvironment = $null -ne $taskNativeBuildEnvironment -and
        ($Name -eq 'nativeaot-publish' -or ([IO.Path]::GetFileName($Executable) -ieq 'pwsh.exe'))
    if ($taskSharedNativeEnvironment) {
        # The parent holds checked tool read-locks across each nested suite. Its
        # NativeAOT publishes inherit PATH/LIB and the environmental-tools property.
        $taskCommand = Invoke-EngineNativeBuildCommand -Environment $taskNativeBuildEnvironment -Executable $Executable -Arguments $Arguments -WorkingDirectory $taskRoot
        $taskLines = @(($taskCommand.StandardOutput + $taskCommand.StandardError) -split '\r?\n')
        $taskExit = $taskCommand.ExitCode
    } else {
        $taskLines = @(& $Executable @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        $taskExit = $LASTEXITCODE
    }
    $taskClock.Stop()
    $taskLines | Set-Content -LiteralPath $taskLog -Encoding utf8
    $taskSteps.Add([ordered]@{
        name = $Name; executable = $Executable; arguments = $Arguments
        exitCode = $taskExit; expectedExitCode = $ExpectedExitCode
        passed = ($taskExit -eq $ExpectedExitCode); log = ($Name + '.log')
        wallClockMilliseconds = $taskClock.Elapsed.TotalMilliseconds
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

function Confirm-Numeric {
    param([string]$Name, [string]$Json, [string]$ExpectedMode)
    $taskNumeric = $Json | ConvertFrom-Json
    $taskMinimumObservations = @($taskFixtureData.cases).Count + 5 * $taskFixtureData.randomPairs +
        $taskFixtureData.roundTripSamples + $taskFixtureData.decimalSamples + 1
    $taskPassed = $taskNumeric.event -eq 'engine.numeric.probe' -and
        $taskNumeric.suiteVersion -eq 'w2-numeric-probe-v1' -and
        $taskNumeric.status -eq 'passed' -and $taskNumeric.failedCases -eq 0 -and
        $taskNumeric.contractId -eq $taskFixtureData.contractId -and
        $taskNumeric.fixtureSha256 -eq $taskFixtureHash -and
        $taskNumeric.mode -eq $ExpectedMode -and $taskNumeric.architecture -eq 'X64' -and
        $taskNumeric.runtimeIdentifier -eq 'win-x64' -and $taskNumeric.runtimeVersion -eq $taskExpectedRuntime -and
        @($taskNumeric.observations).Count -ge $taskMinimumObservations -and
        @($taskNumeric.motions).Count -eq @($taskFixtureData.motions).Count -and
        @($taskNumeric.observations | Where-Object { -not $_.passed }).Count -eq 0
    $taskChecks.Add([ordered]@{
        name = $Name; passed = $taskPassed
        observed = [ordered]@{
            mode = $taskNumeric.mode; runtimeVersion = $taskNumeric.runtimeVersion
            status = $taskNumeric.status; passedCases = $taskNumeric.passedCases; failedCases = $taskNumeric.failedCases
            observationCount = @($taskNumeric.observations).Count; motionCount = @($taskNumeric.motions).Count
            fixtureSha256 = $taskNumeric.fixtureSha256; rawFingerprint = $taskNumeric.rawFingerprint
        }
    })
    if (-not $taskPassed) { throw ($Name + ' numeric evidence did not match the requested suite/runtime.') }
}

Push-Location $taskRoot
try {
    $taskDevelopmentFixture='tests/development-loop/tasks-v1.json'
    $taskFrozenHash=(Get-FileHash -LiteralPath $taskDevelopmentFixture -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($taskFrozenHash -cne '07a2368ff9fafd6d9bb674a3b7066738edf1fcf12c8e939f699fbb35da58141e' -or
        (Get-FileHash -LiteralPath 'spec/w12-w20-windows-acceptance.md' -Algorithm SHA256).Hash.ToLowerInvariant() -cne 'b4b47d63d711aa667a4377db7a537055e2f2a03bad6e08b34010995722b54b87') {
        throw 'The W12 task set or W12-W20 pre-implementation acceptance bytes changed.'
    }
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
    $taskNativePreparation = [Diagnostics.Stopwatch]::StartNew()
    $taskNativeBuildEnvironment = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskNativePreparation.Stop()
    $taskSteps.Add([ordered]@{
        name = 'nativeaot-tool-environment'; passed = $true
        origin = $taskNativeBuildEnvironment.Origin
        wallClockMilliseconds = $taskNativePreparation.Elapsed.TotalMilliseconds
        toolPreparationMilliseconds = $taskNativeBuildEnvironment.PreparationMilliseconds
    })
    $null = Invoke-RecordedCommand 'nativeaot-publish' $taskDotnet @(
        'publish', $taskRunner, '-c', 'Release', '-r', 'win-x64', '--no-restore',
        '-p:PublishAot=true', '-o', $taskNativeDirectory)
    $taskNativeExe = Join-Path $taskNativeDirectory 'Engine.Runner.exe'
    $taskNativeJson = Invoke-RecordedCommand 'nativeaot-startup' $taskNativeExe @('--smoke')
    Confirm-Startup 'nativeaot-startup-metadata' $taskNativeJson 'NativeAOT'
    $null = Invoke-RecordedCommand 'nativeaot-invalid-argument' $taskNativeExe @('--invalid') 2
    $taskCoreClrNumeric = Invoke-RecordedCommand 'coreclr-numeric-probe' $taskDotnet @($taskManagedDll, '--numeric-probe', $taskFixture)
    $taskCoreClrNumeric | Set-Content -LiteralPath (Join-Path $taskOutput 'numeric-coreclr.json') -Encoding utf8
    Confirm-Numeric 'coreclr-numeric-metadata' $taskCoreClrNumeric 'CoreCLR'
    $taskNativeNumeric = Invoke-RecordedCommand 'nativeaot-numeric-probe' $taskNativeExe @('--numeric-probe', $taskFixture)
    $taskNativeNumeric | Set-Content -LiteralPath (Join-Path $taskOutput 'numeric-nativeaot.json') -Encoding utf8
    Confirm-Numeric 'nativeaot-numeric-metadata' $taskNativeNumeric 'NativeAOT'
    $taskMissingFixture = Join-Path $taskOutput 'missing-fixture.json'
    $null = Invoke-RecordedCommand 'coreclr-missing-numeric-fixture' $taskDotnet @($taskManagedDll, '--numeric-probe', $taskMissingFixture) 1
    $null = Invoke-RecordedCommand 'nativeaot-missing-numeric-fixture' $taskNativeExe @('--numeric-probe', $taskMissingFixture) 1
    $taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
    $null = Invoke-RecordedCommand 'numeric-payload-comparison' $taskPwsh @(
        '-NoProfile', '-File', (Join-Path $PSScriptRoot 'compare-numeric.ps1'),
        '-LeftReport', (Join-Path $taskOutput 'numeric-coreclr.json'),
        '-RightReport', (Join-Path $taskOutput 'numeric-nativeaot.json'),
        '-OutputPath', (Join-Path $taskOutput 'numeric-comparison.json'))
    $taskNegativeRoot = Join-Path $taskOutput 'negative-controls'
    New-Item -ItemType Directory -Path $taskNegativeRoot | Out-Null
    foreach ($taskControl in @('invalid-fingerprint', 'different-payload')) {
        $taskTamperedProbe = $taskNativeNumeric | ConvertFrom-Json
        $taskTamperedProbe | Add-Member -NotePropertyName testControl -NotePropertyValue 'Synthetic invalid evidence; expected rejection, not an execution result.'
        $taskTamperedProbe.rawPayload += "negative-control`n"
        if ($taskControl -eq 'different-payload') {
            $taskTamperedProbe.rawFingerprint = [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData(
                [System.Text.Encoding]::UTF8.GetBytes($taskTamperedProbe.rawPayload))).ToLowerInvariant()
        }
        $taskTamperedPath = Join-Path $taskNegativeRoot ($taskControl + '.json')
        $taskTamperedProbe | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $taskTamperedPath -Encoding utf8
        $null = Invoke-RecordedCommand ('numeric-reject-' + $taskControl) $taskPwsh @(
            '-NoProfile', '-File', (Join-Path $PSScriptRoot 'compare-numeric.ps1'),
            '-LeftReport', (Join-Path $taskOutput 'numeric-coreclr.json'), '-RightReport', $taskTamperedPath,
            '-OutputPath', (Join-Path $taskNegativeRoot ($taskControl + '-comparison.json'))) 1
    }
    $taskW3Arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'verify-w3.ps1'),
        '-OutputDirectory', (Join-Path $taskOutput 'w3'))
    if ($Gpu) { $taskW3Arguments += '-Gpu' }
    if ($UpdateLocks) { $taskW3Arguments += '-UpdateLocks' }
    $null = Invoke-RecordedCommand 'w3-feasibility' $taskPwsh $taskW3Arguments
    $taskW3Report = Get-Content -LiteralPath (Join-Path $taskOutput 'w3/report.json') -Raw | ConvertFrom-Json
    if ($taskW3Report.status -ne 'passed' -or ($Gpu -and ($taskW3Report.gpuStatus -ne 'passed' -or $taskW3Report.computeGpuStatus -ne 'passed'))) { throw 'W3/W4 verification did not meet the requested scope.' }
    $taskChecks.Add([ordered]@{ name='w3-w4-feasibility'; passed=$true; observed=@{ gpuStatus=$taskW3Report.gpuStatus; computeGpuStatus=$taskW3Report.computeGpuStatus; checks=@($taskW3Report.checks).Count; commands=@($taskW3Report.commands).Count } })
    $taskComponentArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-components.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'components'))
    if ($UpdateLocks) {$taskComponentArguments += '-UpdateLocks'}
    $null=Invoke-RecordedCommand 'component-generation' $taskPwsh $taskComponentArguments
    $taskComponentReport=Get-Content -LiteralPath (Join-Path $taskOutput 'components/report.json') -Raw | ConvertFrom-Json
    if ($taskComponentReport.status -ne 'passed' -or -not $taskComponentReport.checkedInBytesEqual -or -not $taskComponentReport.driftRejected) {throw 'Component generation verification failed.'}
    $taskChecks.Add([ordered]@{name='component-generation';passed=$true;observed=@{productCount=@($taskComponentReport.products).Count;checkedInBytesEqual=$taskComponentReport.checkedInBytesEqual;driftRejected=$taskComponentReport.driftRejected}})
    $taskFoundationArguments = @('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-foundation.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'foundation'))
    if ($UpdateLocks) { $taskFoundationArguments += '-UpdateLocks' }
    $null = Invoke-RecordedCommand 'windows-foundation' $taskPwsh $taskFoundationArguments
    $taskFoundationReport = Get-Content -LiteralPath (Join-Path $taskOutput 'foundation/report.json') -Raw | ConvertFrom-Json
    if ($taskFoundationReport.status -ne 'passed') { throw 'Foundation verification failed.' }
    $taskChecks.Add([ordered]@{name='windows-foundation';passed=$true;observed=@{suiteVersion=$taskFoundationReport.suiteVersion;commands=@($taskFoundationReport.commands).Count;checks=@($taskFoundationReport.checks).Count}})
    $taskGameViewArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-gameview.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'gameview'),
        '-ShaderDirectory',(Join-Path $taskOutput 'w3/shaders/a'),'-CliExecutable',(Join-Path $taskOutput 'foundation/cli-native/Engine.Cli.exe'))
    if ($UpdateLocks) {$taskGameViewArguments += '-UpdateLocks'}
    if ($Gpu) {$taskGameViewArguments += '-Gpu'}
    $null=Invoke-RecordedCommand 'gameview' $taskPwsh $taskGameViewArguments
    $taskGameViewReport=Get-Content -LiteralPath (Join-Path $taskOutput 'gameview/report.json') -Raw | ConvertFrom-Json
    if ($taskGameViewReport.status -ne 'passed' -or ($Gpu -and $taskGameViewReport.gpuStatus -ne 'passed')) {throw 'GameView verification failed.'}
    $taskChecks.Add([ordered]@{name='gameview';passed=$true;observed=@{gpuStatus=$taskGameViewReport.gpuStatus;checks=@($taskGameViewReport.checks).Count}})
    $taskCourseArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-course.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'course'),
        '-ShaderDirectory',(Join-Path $taskOutput 'w3/shaders/a'),'-CliCoreClrDirectory',(Join-Path $taskOutput 'foundation/cli-coreclr'),
        '-CliExecutable',(Join-Path $taskOutput 'foundation/cli-native/Engine.Cli.exe'),
        '-ConsoleCoreClrDirectory',(Join-Path $taskOutput 'gameview/coreclr'),'-ConsoleNativeExecutable',(Join-Path $taskOutput 'gameview/native/Engine.DebugConsole.exe'))
    if ($Gpu) {$taskCourseArguments += '-Gpu'}
    $null=Invoke-RecordedCommand 'course' $taskPwsh $taskCourseArguments
    $taskCourseReport=Get-Content -LiteralPath (Join-Path $taskOutput 'course/report.json') -Raw | ConvertFrom-Json
    if ($taskCourseReport.status -cne 'passed' -or ($Gpu -and $taskCourseReport.gpuStatus -cne 'passed')) {throw 'W11 Course verification failed.'}
    $taskChecks.Add([ordered]@{name='w11-course';passed=$true;observed=@{gpuStatus=$taskCourseReport.gpuStatus;checks=@($taskCourseReport.checks).Count}})
    $taskRepositoryArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-repository.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'repository'),
        '-CliCoreClrDirectory',(Join-Path $taskOutput 'foundation/cli-coreclr'),'-CliExecutable',(Join-Path $taskOutput 'foundation/cli-native/Engine.Cli.exe'))
    if ($UpdateLocks) { $taskRepositoryArguments += '-UpdateLocks' }
    $null=Invoke-RecordedCommand 'repository' $taskPwsh $taskRepositoryArguments
    $taskRepositoryReport=Get-Content -LiteralPath (Join-Path $taskOutput 'repository/report.json') -Raw | ConvertFrom-Json
    if ($taskRepositoryReport.status -cne 'passed') { throw 'W13-W16 Repository verification failed.' }
    $taskChecks.Add([ordered]@{name='w13-w16-repository';passed=$true;observed=@{checks=@($taskRepositoryReport.checks).Count;performanceStatus=$taskRepositoryReport.performanceStatus}})
    $taskDiagnosticArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-diagnostics.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'diagnostics'),
        '-ShaderDirectory',(Join-Path $taskOutput 'w3/shaders/a'),'-ConsoleCoreClrDirectory',(Join-Path $taskOutput 'gameview/coreclr'),
        '-ConsoleNativeExecutable',(Join-Path $taskOutput 'gameview/native/Engine.DebugConsole.exe'),'-RepositoryDirectory',(Join-Path $taskOutput 'repository'))
    if ($UpdateLocks) { $taskDiagnosticArguments += '-UpdateLocks' }
    if ($Gpu) { $taskDiagnosticArguments += '-Gpu' }
    $null=Invoke-RecordedCommand 'diagnostics' $taskPwsh $taskDiagnosticArguments
    $taskDiagnosticReport=Get-Content -LiteralPath (Join-Path $taskOutput 'diagnostics/report.json') -Raw | ConvertFrom-Json
    if ($taskDiagnosticReport.status -cne 'passed' -or ($Gpu -and $taskDiagnosticReport.gpuStatus -cne 'passed')) { throw 'W17-W20 diagnostics verification failed.' }
    $taskChecks.Add([ordered]@{name='w17-w20-diagnostics';passed=$true;observed=@{gpuStatus=$taskDiagnosticReport.gpuStatus;checks=@($taskDiagnosticReport.checks).Count;performanceStatus=$taskDiagnosticReport.performanceStatus}})
    $taskReloadArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-reload.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'reload'),'-ShaderDirectory',(Join-Path $taskOutput 'w3/shaders/a'))
    if ($UpdateLocks) {$taskReloadArguments += '-UpdateLocks'}
    if ($Gpu) {$taskReloadArguments += '-Gpu'}
    $null=Invoke-RecordedCommand 'reload-alpha' $taskPwsh $taskReloadArguments
    $taskReloadReport=Get-Content -LiteralPath (Join-Path $taskOutput 'reload/report.json') -Raw | ConvertFrom-Json
    if ($taskReloadReport.status -cne 'passed' -or ($Gpu -and $taskReloadReport.gpuStatus -cne 'passed')) {throw 'W21-W28 Reload Alpha verification failed.'}
    $taskChecks.Add([ordered]@{name='w21-w28-reload-alpha';passed=$true;observed=@{gpuStatus=$taskReloadReport.gpuStatus;checks=@($taskReloadReport.checks).Count}})
    $taskP6Arguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-p6.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'p6'))
    if ($UpdateLocks) {$taskP6Arguments += '-UpdateLocks'}
    if ($Gpu) {$taskP6Arguments += '-Gpu'}
    $null=Invoke-RecordedCommand 'p6-production-foundation' $taskPwsh $taskP6Arguments
    $taskP6Report=Get-Content -LiteralPath (Join-Path $taskOutput 'p6/report.json') -Raw | ConvertFrom-Json
    if ($taskP6Report.status -cne 'passed' -or ($Gpu -and $taskP6Report.gpuStatus -cne 'passed')) {throw 'P6 Windows production-foundation verification failed.'}
    $taskChecks.Add([ordered]@{name='p6-windows-production-foundation';passed=$true;observed=@{gpuStatus=$taskP6Report.gpuStatus;checks=@($taskP6Report.checks).Count;gameStatus=$taskP6Report.gameStatus;performanceStatus=$taskP6Report.performanceStatus}})
    $taskGameDevelopmentArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-development.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'game-development'))
    if ($UpdateLocks) {$taskGameDevelopmentArguments += '-UpdateLocks'}
    if ($Gpu) {$taskGameDevelopmentArguments += '-Gpu'}
    $null=Invoke-RecordedCommand 'p6-game-development-integration' $taskPwsh $taskGameDevelopmentArguments
    $taskGameDevelopmentReport=Get-Content -LiteralPath (Join-Path $taskOutput 'game-development/report.json') -Raw | ConvertFrom-Json
    if ($taskGameDevelopmentReport.status -cne 'passed' -or ($Gpu -and $taskGameDevelopmentReport.gpuStatus -cne 'passed')) {throw 'P6 Windows game development integration verification failed.'}
    $taskChecks.Add([ordered]@{name='p6-windows-game-development-integration';passed=$true;observed=@{gpuStatus=$taskGameDevelopmentReport.gpuStatus;checks=@($taskGameDevelopmentReport.checks).Count;cases=@($taskGameDevelopmentReport.cases).Count;validatedOperationCount=$taskGameDevelopmentReport.validatedOperationCount;performanceStatus=$taskGameDevelopmentReport.performanceStatus}})
    $taskFrozenTasks=Get-Content -LiteralPath $taskDevelopmentFixture -Raw | ConvertFrom-Json
    $taskOperationEvidence=@(
        @{id='scene-legal-fix-and-restore';commands=@('course');reports=@('course/report.json')},
        @{id='code-limited-asset-importer';commands=@('diagnostics');reports=@('diagnostics/report.json')},
        @{id='diagnose-closed-door';commands=@('repository','diagnostics');reports=@('repository/report.json','diagnostics/report.json')}
    )
    $taskOperationTrials=@(foreach($taskOperation in $taskOperationEvidence) {
        $taskMeasuredCommands=@($taskSteps | Where-Object {$_.name -in $taskOperation.commands})
        if ($taskMeasuredCommands.Count -ne $taskOperation.commands.Count) { throw 'Missing measured development-loop operation.' }
        [ordered]@{id=$taskOperation.id;status='passed';measurementKind='one integrated command invocation, not an independent LLM trial';
            measuredCommands=$taskMeasuredCommands;reports=@(foreach($taskRelativeReport in $taskOperation.reports) {
                [ordered]@{path=$taskRelativeReport;sha256=(Get-FileHash -LiteralPath (Join-Path $taskOutput $taskRelativeReport) -Algorithm SHA256).Hash.ToLowerInvariant()}
            })}
    })
    [ordered]@{schemaVersion=1;suiteVersion=$taskFrozenTasks.suiteVersion;frozenTaskSha256=$taskFrozenHash;baselineSourceRevision=$taskFrozenTasks.baselineSourceRevision;
        operations=$taskOperationTrials;gpuRequested=[bool]$Gpu;actualModelId=$null;actualLlmTokens=$null;humanInterventionSeconds=$null;timeToFirstCauseSeconds=$null;llmTaskFailureRate=$null;
        unavailableReason='The execution API does not expose actual model/token metadata, human intervention and first-cause time were not measured, and complete independent LLM trial records are unavailable.';
        g2Status='partial';scope='Three frozen public smoke operations. Command wall times can overlap across operations and are not LLM work time. Unit-check counts are not task success rates. No unseen-task or model-comparison benchmark.'
    } | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath (Join-Path $taskOutput 'development-loop.json') -Encoding utf8
    $taskStatus = 'passed'
} catch {
    $taskFailure = $_.Exception.Message
} finally {
    $taskSourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -File -Recurse |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    $taskSourceFiles += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'eng') -File -Recurse |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    $taskSourceFiles += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'tests') -File -Recurse)
    $taskSourceFiles += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets') -File -Recurse)
    $taskSourceFiles += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'spec') -File -Recurse)
    $taskSourceFiles += @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'third_party') -File -Recurse)
    $taskSourceFiles += @('global.json', 'Directory.Build.props', 'NuGet.Config', 'LLMGameEngine.slnx', '.gitattributes', '.github/workflows/windows-core.yml') |
        ForEach-Object { Get-Item -LiteralPath (Join-Path $taskRoot $_) }
    $taskSourceHashes = @($taskSourceFiles | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = [System.IO.Path]::GetRelativePath($taskRoot, $_.FullName).Replace('\', '/')
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    })
    $taskArtifactHashes = @(Get-ChildItem -LiteralPath $taskOutput -Recurse -File |
        Sort-Object FullName | ForEach-Object {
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
        schemaVersion = 9; task = 'Windows-engine-foundation'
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
        gpuRequested = [bool]$Gpu
        scope = 'Windows x64 W1-W28 plus P6 production foundation and opt-in game development integration: startup/numerics, shader/render/compute, authoring/ECS/CLI, course rollback, repository/diagnostics, limited reload and real restart/restore, forward Graph/PBR/shadow/skin/instancing/Color-Depth-ObjectId, limited sphere gameplay/input/save/content/SDK/template; separate Runner Console, Tick-boundary typed Data/Undo, CoreCLR real method update, actual rebuild/full-state restore, public SDK v2. GPU, hidden native UI, native asset exchange and audio adapter only with -Gpu. Performance goals are reported separately. W29-W64 general Physics/G5 and other Hosts/G6, all-target G7, G2 actual LLM metrics, ARM64/mobile/other GPUs and human usability remain unverified.'
    }
    $taskReport | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('Verification passed. Report: ' + (Join-Path $taskOutput 'report.json'))
