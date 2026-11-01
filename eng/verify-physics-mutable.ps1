#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$Joints)

$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = 'artifacts/physics-mutable/run-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
}
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) {
    throw 'Mutable physics verification requires a fresh directory inside the workspace.'
}
$null = New-Item -ItemType Directory -Path $taskOutput
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject = Join-Path $taskRoot 'src/Engine.Physics.Probe/Engine.Physics.Probe.csproj'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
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

$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskBefore = @(); $taskAfter = @(); $taskSourceChanges = @()
$taskProductsBefore = @(); $taskProductsAfter = @(); $taskProductChanges = @()
$taskLocksBefore = @(); $taskLocksAfter = @(); $taskLockChanges = @()
$taskSourceDirectories = @('src/Engine.Core', 'src/Engine.Contracts', 'src/Engine.Simulation', 'src/Engine.Gameplay', 'src/Engine.Physics', 'src/Engine.Physics.Session', 'src/Engine.Physics.Probe')
$taskToolchain = $null
$taskFailure = $null
$taskEcsGolden = '524c0344069dbac5df08ea43d98fa95d07a4d722dc6c9ac467718cc8883c6f22'
$taskMutableContract = 'rigid-ecs-mutablebody64-fifo64-generation-trigger-boundary-wake-fullsave-v12'
if ($Joints) { $taskMutableContract = 'rigid-ecs-mutablejoint64-monotonic-lifetime-endpoint-generation-fifo-fullsave-v13' }

function Get-MutableHash([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Write-MutableJson([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 40) + "`n", $taskUtf8)
}
function Confirm-Mutable([string]$Name, [bool]$Passed, $Observed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed; observed = $Observed })
    if (-not $Passed) { throw ('Mutable physics verification failed: ' + $Name) }
}
function Get-MutableSources {
    $taskPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($taskPath in @('Directory.Build.props', 'global.json', 'NuGet.Config', 'eng/verify-physics-mutable.ps1', 'spec/physics-mutable-session-v12.md')) {
        $null = $taskPaths.Add($taskPath)
    }
    if ($Joints) { $null = $taskPaths.Add('spec/physics-mutable-joints-v13.md') }
    # Gameplay is a Probe project dependency, even though the new profile lives in Physics.Session.
    foreach ($taskDirectory in $taskSourceDirectories) {
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -Recurse -File) {
            if ($taskFile.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $taskFile.Extension -in @('.cs', '.csproj')) {
                $null = $taskPaths.Add([IO.Path]::GetRelativePath($taskRoot, $taskFile.FullName).Replace('\', '/'))
            }
        }
    }
    $taskSorted = [string[]]@($taskPaths)
    [Array]::Sort($taskSorted, [StringComparer]::Ordinal)
    foreach ($taskPath in $taskSorted) {
        $taskAbsolute = Join-Path $taskRoot $taskPath
        if (Test-Path -LiteralPath $taskAbsolute -PathType Leaf) {
            $taskFile = Get-Item -LiteralPath $taskAbsolute
            [ordered]@{ path = $taskPath; exists = $true; bytes = $taskFile.Length; sha256 = Get-MutableHash $taskAbsolute }
        } else {
            [ordered]@{ path = $taskPath; exists = $false; bytes = $null; sha256 = $null }
        }
    }
}
function Get-MutableSharedLocks {
    foreach ($taskDirectory in $taskSourceDirectories) {
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -Recurse -File -Filter 'packages*.lock.json' | Sort-Object FullName) {
            if ($taskFile.FullName -notmatch '[\\/](bin|obj)[\\/]') {
                [ordered]@{ path = [IO.Path]::GetRelativePath($taskRoot, $taskFile.FullName).Replace('\', '/'); bytes = $taskFile.Length; sha256 = Get-MutableHash $taskFile.FullName }
            }
        }
    }
}
function Get-MutableProducts {
    foreach ($taskBuild in $taskBuilds) {
        $taskDirectory = Join-Path $taskOutput $taskBuild.directory
        foreach ($taskFile in Get-ChildItem -LiteralPath $taskDirectory -Recurse -File | Sort-Object FullName) {
            [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $taskFile.FullName).Replace('\', '/'); category = 'built-product'; bytes = $taskFile.Length; sha256 = Get-MutableHash $taskFile.FullName }
        }
        $taskArtifacts = Join-Path $taskOutput $taskBuild.artifactsDirectory
        foreach ($taskFile in Get-ChildItem -LiteralPath $taskArtifacts -Recurse -File | Sort-Object FullName) {
            if ($taskFile.Name -ceq 'project.assets.json' -or $taskFile.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $taskFile.FullName).Replace('\', '/'); category = 'private-resolved-package-graph'; bytes = $taskFile.Length; sha256 = Get-MutableHash $taskFile.FullName }
            }
        }
    }
}
function Compare-MutableInventory($Before, $After) {
    $taskBeforeKeys = @($Before | ForEach-Object { $_.path + ':' + $_.bytes + ':' + $_.sha256 })
    $taskAfterKeys = @($After | ForEach-Object { $_.path + ':' + $_.bytes + ':' + $_.sha256 })
    @(Compare-Object $taskBeforeKeys $taskAfterKeys -CaseSensitive)
}
function Invoke-Mutable([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running mutable physics ' + $Name)
    $taskInfo = [Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskInfo
    $taskChildPid = $null; $taskExit = $null; $taskStartFailure = $null; $taskText = ''
    try {
        if (-not $taskProcess.Start()) { throw ('Unable to start ' + $Name) }
        $taskChildPid = $taskProcess.Id
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskExit = $taskProcess.ExitCode
        $taskText = $taskStdout.GetAwaiter().GetResult() + $taskStderr.GetAwaiter().GetResult()
    } catch {
        $taskStartFailure = $_.Exception.ToString(); $taskText += "`n" + $taskStartFailure
    } finally {
        $taskWatch.Stop(); $taskProcess.Dispose()
    }
    $taskLog = Join-Path $taskOutput ($Name + '.log')
    [IO.File]::WriteAllText($taskLog, $taskText, $taskUtf8)
    $taskCommand = [ordered]@{
        name = $Name; executable = $Executable
        executableSha256 = $(if (Test-Path -LiteralPath $Executable -PathType Leaf) { Get-MutableHash $Executable } else { $null })
        arguments = $Arguments; processId = $taskChildPid; exitCode = $taskExit; failure = $taskStartFailure
        wallMilliseconds = $taskWatch.Elapsed.TotalMilliseconds
        log = [IO.Path]::GetRelativePath($taskOutput, $taskLog).Replace('\', '/'); logSha256 = Get-MutableHash $taskLog
    }
    $taskCommands.Add($taskCommand)
    if ($null -ne $taskStartFailure -or $taskExit -ne 0) { throw ($Name + ' failed; see ' + $taskLog) }
    return $taskCommand
}
function Run-Mutable([string]$Name, [string]$Program, [string[]]$Arguments) {
    if ($Program.EndsWith('.dll', [StringComparison]::OrdinalIgnoreCase)) {
        Invoke-Mutable $Name $taskDotnet (@($Program) + $Arguments)
    } else {
        Invoke-Mutable $Name $Program $Arguments
    }
}
function Read-MutableReport([string]$Name, [string]$Directory, [string]$Runtime, $Command) {
    $taskReportPath = Join-Path $Directory 'report.json'
    $taskReport = Get-Content -LiteralPath $taskReportPath -Raw | ConvertFrom-Json
    $taskRawChecks = @($taskReport.checks)
    $taskFailedChecks = @($taskRawChecks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed })
    $taskPayload = Join-Path $Directory 'payload.tsv'
    $taskPayloadBytes = [IO.File]::ReadAllBytes($taskPayload)
    $taskRows = @($taskUtf8.GetString($taskPayloadBytes).Split([char]10) | Where-Object { $_.Length -gt 0 }).Count
    $taskPayloadHash = Get-MutableHash $taskPayload
    # Preserve raw checks and report identity before checking, including a rejected report.
    $taskReports.Add([ordered]@{
        name = $Name; runtime = $taskReport.runtime; rid = $taskReport.rid; architecture = $taskReport.architecture
        status = $taskReport.status; processId = $taskReport.processId; checks = $taskRawChecks.Count; rawChecks = $taskRawChecks
        report = [IO.Path]::GetRelativePath($taskOutput, $taskReportPath).Replace('\', '/'); reportSha256 = Get-MutableHash $taskReportPath
        payloadRows = $taskRows; payloadBytes = $taskPayloadBytes.Length; payloadSha256 = $taskPayloadHash
        physicsContract = $taskReport.physicsContract
        mutableSessionContract = $taskReport.mutableSessionContract; mutableTopologyContract = $taskReport.mutableTopologyContract
    })
    Confirm-Mutable ($Name + '-report-status') ($taskReport.status -ceq 'passed' -and $taskRawChecks.Count -gt 0 -and $taskFailedChecks.Count -eq 0) @{ status = $taskReport.status; checks = $taskRawChecks.Count; failedChecks = $taskFailedChecks }
    Confirm-Mutable ($Name + '-actual-runtime-pid') ($taskReport.runtime -ceq $Runtime -and $taskReport.rid -ceq 'win-x64' -and $taskReport.architecture -ceq 'X64' -and $taskReport.processId -eq $Command.processId -and $Command.processId -gt 0) @{ runtime = $taskReport.runtime; rid = $taskReport.rid; architecture = $taskReport.architecture; reportedPid = $taskReport.processId; actualPid = $Command.processId }
    Confirm-Mutable ($Name + '-payload-identity') ($taskRows -gt 0 -and $taskReport.payloadRows -eq $taskRows -and $taskReport.payloadSha256 -ceq $taskPayloadHash) @{ declaredRows = $taskReport.payloadRows; actualRows = $taskRows; declaredSha256 = $taskReport.payloadSha256; actualSha256 = $taskPayloadHash }
    if ($Name.StartsWith('Mutable-', [StringComparison]::Ordinal)) {
        Confirm-Mutable ($Name + '-mutable-profile-contract') ($taskReport.physicsContract -ceq $taskMutableContract) @{ expected = $taskMutableContract; actual = $taskReport.physicsContract }
    }
    return $taskReport
}
function Compare-MutableBytes([string]$Name, [string]$Expected, [string]$Actual) {
    $taskLeft = [IO.File]::ReadAllBytes($Expected); $taskRight = [IO.File]::ReadAllBytes($Actual)
    $taskEqual = [Linq.Enumerable]::SequenceEqual[byte]($taskLeft, $taskRight)
    $taskFirstDifference = $null
    if (-not $taskEqual) {
        for ($taskIndex = 0; $taskIndex -lt [Math]::Max($taskLeft.Length, $taskRight.Length); $taskIndex++) {
            if ($taskIndex -ge $taskLeft.Length -or $taskIndex -ge $taskRight.Length -or $taskLeft[$taskIndex] -ne $taskRight[$taskIndex]) { $taskFirstDifference = $taskIndex; break }
        }
    }
    $taskComparison = [ordered]@{
        name = $Name; passed = $taskEqual; method = 'SequenceEqual<byte>; all bytes compared'
        left = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/'); right = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/')
        leftBytes = $taskLeft.Length; rightBytes = $taskRight.Length
        leftSha256 = Get-MutableHash $Expected; rightSha256 = Get-MutableHash $Actual; firstDifferenceByteOffset = $taskFirstDifference
    }
    $taskComparisons.Add($taskComparison)
    Confirm-Mutable $Name $taskEqual $taskComparison
}

try {
    $taskBefore = @(Get-MutableSources)
    Write-MutableJson (Join-Path $taskOutput 'source-before.json') $taskBefore
    $taskLocksBefore = @(Get-MutableSharedLocks)
    Write-MutableJson (Join-Path $taskOutput 'shared-locks-before.json') $taskLocksBefore
    Confirm-Mutable 'declared-source-files-exist' (@($taskBefore | Where-Object { -not $_.exists }).Count -eq 0) @($taskBefore | Where-Object { -not $_.exists })
    Confirm-Mutable 'bundled-dotnet-and-offline-cache-exist' ((Test-Path -LiteralPath $taskDotnet -PathType Leaf) -and (Test-Path -LiteralPath $env:NUGET_PACKAGES -PathType Container)) @{ dotnet = $taskDotnet; packageCache = $env:NUGET_PACKAGES }
    $taskGlobalSdk = Get-Content -LiteralPath (Join-Path $taskRoot 'global.json') -Raw | ConvertFrom-Json
    $taskWindowsSdk = ([xml](Get-Content -LiteralPath (Join-Path $taskRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.WindowsSdkPackageVersion
    $taskToolchain = [ordered]@{ dotnet = $taskDotnet; dotnetSha256 = Get-MutableHash $taskDotnet; sdkVersion = $taskGlobalSdk.sdk.version; sdkRollForward = $taskGlobalSdk.sdk.rollForward; windowsSdkPackageVersion = [string]$taskWindowsSdk; offlinePackageCache = $env:NUGET_PACKAGES; packageSource = $env:NUGET_PACKAGES; nugetAudit = $false; restoreLockedMode = $false; restorePackagesWithLockFile = $false }
    Write-MutableJson (Join-Path $taskOutput 'toolchain.json') $taskToolchain
    $taskPrograms = @{}
    # Both builds and restores are serial and each runtime has a private artifacts path.
    foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
        $taskArtifacts = Join-Path $taskOutput ('obj-' + $taskMode)
        $taskBuild = Join-Path $taskOutput ('products-' + $taskMode)
        # Shared locks can belong to another concurrently prepared build graph. Never read or rewrite them.
        # Lock creation is disabled; the explicit private path also prevents a default shared-lock lookup.
        $taskPrivateLock = Join-Path $taskArtifacts 'unused-private.lock.json'
        $taskRestoreProperties = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false', ('-p:NuGetLockFilePath=' + $taskPrivateLock))
        $null = Invoke-Mutable ('restore-' + $taskMode) $taskDotnet (@('restore', $taskProject, '-r', 'win-x64', '-p:PublishAot=true', '-p:NuGetAudit=false', '--source', $env:NUGET_PACKAGES, '--artifacts-path', $taskArtifacts) + $taskRestoreProperties)
        $taskNative = $taskMode -ceq 'NativeAOT'
        $null = Invoke-Mutable ('build-' + $taskMode) $taskDotnet (@($(if ($taskNative) { 'publish' } else { 'build' }), $taskProject, '-c', 'Release', '-r', 'win-x64', '--no-restore', ('-p:PublishAot=' + $taskNative.ToString().ToLowerInvariant()), '-p:NuGetAudit=false', '--artifacts-path', $taskArtifacts, '-o', $taskBuild) + $taskRestoreProperties)
        Confirm-Mutable ($taskMode + '-private-lock-not-created') (-not (Test-Path -LiteralPath $taskPrivateLock)) $taskPrivateLock
        $taskPrograms[$taskMode] = Join-Path $taskBuild ('Engine.Physics.Probe' + $(if ($taskNative) { '.exe' } else { '.dll' }))
        Confirm-Mutable ($taskMode + '-built-program-exists') (Test-Path -LiteralPath $taskPrograms[$taskMode] -PathType Leaf) $taskPrograms[$taskMode]
        $taskBuilds.Add([ordered]@{ runtime = $taskMode; directory = [IO.Path]::GetRelativePath($taskOutput, $taskBuild).Replace('\', '/'); artifactsDirectory = [IO.Path]::GetRelativePath($taskOutput, $taskArtifacts).Replace('\', '/'); restoreProperties = $taskRestoreProperties; privateLockPath = $taskPrivateLock })
    }
    $taskProductsBefore = @(Get-MutableProducts)
    Write-MutableJson (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
        $taskPrivateGraphs = @($taskProductsBefore | Where-Object { $_.category -ceq 'private-resolved-package-graph' -and $_.path.StartsWith('obj-' + $taskMode + '/', [StringComparison]::Ordinal) })
        Confirm-Mutable ($taskMode + '-private-package-graphs-recorded') (@($taskPrivateGraphs | Where-Object { $_.path.EndsWith('/project.assets.json', [StringComparison]::Ordinal) }).Count -gt 0 -and @($taskPrivateGraphs | Where-Object { $_.path.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal) }).Count -gt 0) $taskPrivateGraphs
    }
    $taskMutableFiles = @('payload.tsv', 'mutable-resume.bin', 'mutable-resume-expected.tsv', 'mutable-resume-final.bin', 'mutable-resume-events-expected.bin')
    $taskOnlyArgument = '--mutable-session-only'; $taskResumeArgument = '--resume-mutable-session'
    if ($Joints) {
        $taskMutableFiles = @('payload.tsv', 'joint-resume.bin', 'joint-resume-expected.tsv', 'joint-resume-final.bin', 'joint-resume-events.bin')
        $taskOnlyArgument = '--mutable-joint-only'; $taskResumeArgument = '--resume-mutable-joint'
    }
    foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
        $taskMain = Join-Path $taskOutput ('Mutable-' + $taskMode)
        $taskMainCommand = Run-Mutable ('mutable-' + $taskMode) $taskPrograms[$taskMode] @($taskOnlyArgument, '--output', $taskMain)
        $taskMainReport = Read-MutableReport ('Mutable-' + $taskMode) $taskMain $taskMode $taskMainCommand
        $taskRepeat = Join-Path $taskOutput ('Mutable-' + $taskMode + '-repeat')
        $taskRepeatCommand = Run-Mutable ('mutable-repeat-' + $taskMode) $taskPrograms[$taskMode] @($taskOnlyArgument, '--output', $taskRepeat)
        $taskRepeatReport = Read-MutableReport ('Mutable-' + $taskMode + '-repeat') $taskRepeat $taskMode $taskRepeatCommand
        Confirm-Mutable ($taskMode + '-separate-repeat-pid') ($taskMainReport.processId -ne $taskRepeatReport.processId) @{ mainPid = $taskMainReport.processId; repeatPid = $taskRepeatReport.processId }
        Confirm-Mutable ($taskMode + '-repeat-check-count') (@($taskMainReport.checks).Count -eq @($taskRepeatReport.checks).Count) @{ main = @($taskMainReport.checks).Count; repeat = @($taskRepeatReport.checks).Count }
        foreach ($taskFile in $taskMutableFiles) { Compare-MutableBytes ($taskMode + '-repeat-' + $taskFile) (Join-Path $taskMain $taskFile) (Join-Path $taskRepeat $taskFile) }
        $taskResume = Join-Path $taskOutput ('Mutable-' + $taskMode + '-resume')
        $taskResumeCommand = Run-Mutable ('mutable-resume-' + $taskMode) $taskPrograms[$taskMode] @($taskResumeArgument, (Join-Path $taskMain $taskMutableFiles[1]), '--output', $taskResume)
        $taskResumeReport = Read-MutableReport ('Mutable-' + $taskMode + '-resume') $taskResume $taskMode $taskResumeCommand
        Confirm-Mutable ($taskMode + '-separate-mutable-resume-pid') ($taskMainReport.processId -ne $taskResumeReport.processId) @{ mainPid = $taskMainReport.processId; resumePid = $taskResumeReport.processId }
        Confirm-Mutable ($taskMode + '-mutable-resume-128-state-rows') ($taskResumeReport.payloadRows -eq 128) $taskResumeReport.payloadRows
        Compare-MutableBytes ($taskMode + '-mutable-resume-states') (Join-Path $taskMain $taskMutableFiles[2]) (Join-Path $taskResume 'payload.tsv')
        Compare-MutableBytes ($taskMode + '-mutable-resume-final') (Join-Path $taskMain $taskMutableFiles[3]) (Join-Path $taskResume 'final.bin')
        Compare-MutableBytes ($taskMode + '-mutable-resume-events') (Join-Path $taskMain $taskMutableFiles[4]) (Join-Path $taskResume 'events.bin')
        $taskResumes.Add([ordered]@{ domain = $(if ($Joints) { 'mutable-joint-session' } else { 'mutable-session' }); runtime = $taskMode; mainPid = $taskMainReport.processId; resumePid = $taskResumeReport.processId; ticks = 128; compared = @('states', 'full-final-save', 'raw-events') })
        if ($taskMode -ceq 'NativeAOT') {
            foreach ($taskFile in $taskMutableFiles) { Compare-MutableBytes ('mutable-runtime-' + $taskFile) (Join-Path $taskOutput ('Mutable-CoreCLR/' + $taskFile)) (Join-Path $taskMain $taskFile) }
        }
        if ($Joints) {
            $taskOldMutable = Join-Path $taskOutput ('Body-v12-' + $taskMode)
            $taskOldCommand = Run-Mutable ('body-v12-' + $taskMode) $taskPrograms[$taskMode] @('--mutable-session-only', '--output', $taskOldMutable)
            $taskOldReport = Read-MutableReport ('Body-v12-' + $taskMode) $taskOldMutable $taskMode $taskOldCommand
            Confirm-Mutable ($taskMode + '-v12-body-golden') ($taskOldReport.payloadSha256 -ceq 'd43ae2ef4a7d50c2201077adce978cc6eabba805ea6dae9bcad563f41151c27c') $taskOldReport.payloadSha256
        }

        $taskEcs = Join-Path $taskOutput ('Ecs-' + $taskMode)
        $taskEcsCommand = Run-Mutable ('ecs-' + $taskMode) $taskPrograms[$taskMode] @('--ecs-only', '--output', $taskEcs)
        $taskEcsReport = Read-MutableReport ('Ecs-' + $taskMode) $taskEcs $taskMode $taskEcsCommand
        Confirm-Mutable ($taskMode + '-legacy-ecs-v6-golden') ($taskEcsReport.payloadSha256 -ceq $taskEcsGolden) @{ expectedSha256 = $taskEcsGolden; actualSha256 = $taskEcsReport.payloadSha256 }
        $taskEcsResume = Join-Path $taskOutput ('Ecs-' + $taskMode + '-resume')
        $taskEcsResumeCommand = Run-Mutable ('ecs-resume-' + $taskMode) $taskPrograms[$taskMode] @('--resume-ecs', (Join-Path $taskEcs 'ecs-resume.bin'), '--output', $taskEcsResume)
        $taskEcsResumeReport = Read-MutableReport ('Ecs-' + $taskMode + '-resume') $taskEcsResume $taskMode $taskEcsResumeCommand
        Confirm-Mutable ($taskMode + '-separate-ecs-resume-pid') ($taskEcsReport.processId -ne $taskEcsResumeReport.processId) @{ mainPid = $taskEcsReport.processId; resumePid = $taskEcsResumeReport.processId }
        Confirm-Mutable ($taskMode + '-ecs-resume-128-state-rows') ($taskEcsResumeReport.payloadRows -eq 128) $taskEcsResumeReport.payloadRows
        Compare-MutableBytes ($taskMode + '-ecs-resume-states') (Join-Path $taskEcs 'ecs-resume-expected.tsv') (Join-Path $taskEcsResume 'payload.tsv')
        Compare-MutableBytes ($taskMode + '-ecs-resume-final') (Join-Path $taskEcs 'ecs-resume-final.bin') (Join-Path $taskEcsResume 'final.bin')
        $taskResumes.Add([ordered]@{ domain = 'legacy-fixed-ecs'; runtime = $taskMode; mainPid = $taskEcsReport.processId; resumePid = $taskEcsResumeReport.processId; ticks = 128; compared = @('states', 'full-final-save') })
        if ($taskMode -ceq 'NativeAOT') { Compare-MutableBytes 'legacy-ecs-runtime-payload' (Join-Path $taskOutput 'Ecs-CoreCLR/payload.tsv') (Join-Path $taskEcs 'payload.tsv') }
    }
} catch {
    $taskFailure = $_.Exception.ToString()
}
try {
    $taskLocksAfter = @(Get-MutableSharedLocks)
    Write-MutableJson (Join-Path $taskOutput 'shared-locks-after.json') $taskLocksAfter
    $taskLockChanges = @(Compare-MutableInventory $taskLocksBefore $taskLocksAfter)
    Write-MutableJson (Join-Path $taskOutput 'shared-locks-ledger.json') ([ordered]@{ status = 'not-certified'; policy = 'Shared package locks were not used or rewritten by this verifier. Their concurrent changes are observations, outside the source freeze. Private project.assets.json and nuget.dgspec.json are product evidence.'; beforeCount = $taskLocksBefore.Count; afterCount = $taskLocksAfter.Count; changes = $taskLockChanges })
    $taskAfter = @(Get-MutableSources)
    Write-MutableJson (Join-Path $taskOutput 'source-after.json') $taskAfter
    $taskSourceChanges = @(Compare-MutableInventory $taskBefore $taskAfter)
    Confirm-Mutable 'related-source-unchanged' ($taskSourceChanges.Count -eq 0) $taskSourceChanges
    if ($taskProductsBefore.Count -gt 0) {
        $taskProductsAfter = @(Get-MutableProducts)
        Write-MutableJson (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
        $taskProductChanges = @(Compare-MutableInventory $taskProductsBefore $taskProductsAfter)
        Confirm-Mutable 'built-products-unchanged' ($taskProductChanges.Count -eq 0) $taskProductChanges
    }
} catch {
    if ($taskFailure) { $taskFailure += "`nPost-run audit: " + $_.Exception.ToString() } else { $taskFailure = $_.Exception.ToString() }
}
$taskComparedBytes = [long]0
foreach ($taskComparison in $taskComparisons) { $taskComparedBytes += [long]$taskComparison.leftBytes }
Write-MutableJson (Join-Path $taskOutput 'report.json') ([ordered]@{
    status = $(if ($taskFailure) { 'failed' } else { 'passed' }); failure = $taskFailure; target = 'win-x64'; gpu = $false; jointTopology = [bool]$Joints
    sourceCount = $taskBefore.Count; sourceChanges = $taskSourceChanges
    sourceScope = 'C#/csproj under Engine.Core, Contracts, Simulation, Gameplay, Physics, Physics.Session and Physics.Probe; Directory.Build.props/global.json/NuGet.Config; this verifier, v12 mutable-session contract and, with -Joints, v13 Joint contract. Shared package locks are separately observed, unused and outside this freeze. Rendering/Console/SDK inputs are outside this CPU scope.'
    toolchain = $taskToolchain; sharedLockCertification = 'not-certified'; sharedLockChanges = $taskLockChanges
    productFileCount = $taskProductsBefore.Count; productChanges = $taskProductChanges; builds = $taskBuilds.ToArray()
    commands = $taskCommands.ToArray(); reports = $taskReports.ToArray(); checks = $taskChecks.ToArray(); resumes = $taskResumes.ToArray()
    byteComparisons = $taskComparisons.ToArray(); comparisonCount = $taskComparisons.Count
    comparedBytes = $taskComparedBytes
    legacyEcsV6GoldenSha256 = $taskEcsGolden
    scope = 'Windows x64 mutable rigidbody/ECS and optional v13 Joint session CPU fixtures, both CoreCLR and NativeAOT with same-runtime repeat and separate-PID 128Tick State/event/full-Save resumes, plus old fixed-ECS golden/resumes and, with -Joints, old v12 Body golden. Offline resolved package graphs are private product evidence; a repository-wide package-lock checkpoint is not certified. No GPU, SDK/Console/Reload integration, parallel ECS, other Target/ARM64, long-term performance, full old suite, G5, clone/CI or formal checkpoint certification.'
})
if ($taskFailure) { Write-Error $taskFailure; exit 1 }
Write-Host ('Mutable physics verification passed: ' + $taskOutput)
