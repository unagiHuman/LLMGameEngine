#Requires -Version 7.3
# Scoped numeric/Session verification. Use a fresh output and keep source fixed during execution.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceRoot,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathFullyQualified($SourceRoot) -or -not [IO.Path]::IsPathFullyQualified($OutputDirectory)) {
    throw 'SourceRoot and OutputDirectory must be absolute paths.'
}
$taskRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SourceRoot))
$taskOutput = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory))
$taskAllowed = Join-Path $taskRoot 'artifacts'
if (-not $taskOutput.StartsWith($taskAllowed + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $taskOutput)) { throw 'Use a fresh output below SourceRoot/artifacts.' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$taskHelperPath = [IO.Path]::GetFullPath($PSCommandPath)
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProps = Join-Path $taskRoot 'Directory.Build.props'
$taskTargets = Join-Path $taskRoot 'Directory.Build.targets'
$taskNuget = Join-Path $taskRoot 'NuGet.Config'
$taskGlobal = Join-Path $taskRoot 'global.json'
$taskCache = Join-Path $taskRoot '.cache/nuget/packages'
# An execution deadline for failure receipts, not a latency/performance acceptance budget.
$taskCommandTimeoutMilliseconds = 30 * 60 * 1000
$taskProjects = [ordered]@{
    Numeric = Join-Path $taskRoot 'tests/Engine.Physics.DynamicController.Probe/Engine.Physics.DynamicController.Probe.csproj'
    Session = Join-Path $taskRoot 'tests/Engine.Physics.DynamicControllerSession.Probe/Engine.Physics.DynamicControllerSession.Probe.csproj'
}
$taskContracts = [ordered]@{
    Numeric = 'physics-dynamiccontroller-infinite-unitY-plane-support-horizontal-straighttarget-kinematicccd-primitive-explicitccd-fullsave-v16'
    Session = 'mutable-dynamiccontroller-pinned-fullhandle-planeowner-bodyfifo64-single-rigses14-atomic-fullsave-v16'
}
$taskProduction = @(
    'src/Engine.Physics/DynamicCapsuleControllerWorld.cs',
    'src/Engine.Physics/DynamicCapsuleControllerSnapshot.cs',
    'src/Engine.Physics.Session/MutableDynamicControllerSession.cs',
    'src/Engine.Physics.Session/MutableDynamicControllerSnapshot.cs',
    'src/Engine.Physics.Session/MutableRigidDynamicController.cs'
)
$taskBaseDirectories = @('src/Engine.Core', 'src/Engine.Contracts', 'src/Engine.Simulation', 'src/Engine.Physics', 'src/Engine.Physics.Session')
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskCoverageGaps = [Collections.Generic.List[object]]::new()
$taskPrograms = @{}; $taskRuns = @{}
$taskSourcesBefore = @(); $taskLocksBefore = @(); $taskProductsBefore = @(); $taskRawBefore = @()
$taskSourcesAfter = @(); $taskLocksAfter = @(); $taskProductsAfter = @(); $taskRawAfter = @()
$taskSourceChanges = @(); $taskLockChanges = @(); $taskProductChanges = @(); $taskRawChanges = @()
$taskFailure = $null; $taskStage = 'preflight'

function Hash-Dynamic([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Json-Dynamic([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 100) + "`n", $taskUtf8)
}
function Check-Dynamic([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw $Name }
}
function FileRow-Dynamic([string]$Path, [string]$InventoryRoot) {
    $full = [IO.Path]::GetFullPath($Path)
    $exists = Test-Path -LiteralPath $full -PathType Leaf
    [ordered]@{
        path = $(if ($full.StartsWith($InventoryRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            [IO.Path]::GetRelativePath($InventoryRoot, $full).Replace('\', '/')
        } else { $full })
        exists = $exists
        bytes = $(if ($exists) { (Get-Item -LiteralPath $full).Length } else { $null })
        sha256 = $(if ($exists) { Hash-Dynamic $full } else { $null })
    }
}
function Changes-Dynamic($Before, $After) {
    $old = @($Before | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    $new = @($After | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    if ($old.Count -eq 0 -and $new.Count -eq 0) { return }
    if ($old.Count -eq 0 -or $new.Count -eq 0) { return [ordered]@{ before = $old; after = $new } }
    Compare-Object $old $new -CaseSensitive
}
function Dependencies-Dynamic {
    # Recomputed on every inventory, rather than adopting a new dependency after Build.
    $visited = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $queue = [Collections.Generic.Queue[string]]::new()
    foreach ($project in $taskProjects.Values) { $queue.Enqueue($project) }
    while ($queue.Count -gt 0) {
        $project = [IO.Path]::GetFullPath($queue.Dequeue())
        if (-not $project.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'A declared ProjectReference escapes SourceRoot.'
        }
        if (-not $visited.Add($project)) { continue }
        [xml]$xml = [IO.File]::ReadAllText($project)
        foreach ($reference in $xml.SelectNodes('//ProjectReference')) {
            $include = [string]$reference.Include
            if (-not $include -or $include.Contains('$(') -or $include.Contains('@(')) {
                throw 'This scoped verifier requires literal, readable ProjectReferences.'
            }
            $queue.Enqueue([IO.Path]::GetFullPath($include, (Split-Path $project -Parent)))
        }
    }
    @($visited | Sort-Object -CaseSensitive)
}
function Directories-Dynamic {
    @($taskBaseDirectories + @(Dependencies-Dynamic | ForEach-Object {
        [IO.Path]::GetRelativePath($taskRoot, (Split-Path $_ -Parent)).Replace('\', '/')
    }) | Sort-Object -Unique)
}
function Sources-Dynamic {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in @($taskProps, $taskTargets, $taskNuget, $taskGlobal, $taskDotnet, $taskHelperPath,
        (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj'))) { $null = $paths.Add([IO.Path]::GetFullPath($path)) }
    foreach ($directory in @(Directories-Dynamic)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse) {
            if ($file.FullName -match '[\\/](bin|obj|\.engine)[\\/]') { continue }
            if ($file.Extension -in @('.cs', '.csproj', '.props', '.targets', '.json') -or
                ($directory.StartsWith('tests/', [StringComparison]::Ordinal) -and $file.Extension -eq '.md')) {
                $null = $paths.Add($file.FullName)
            }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-Dynamic $path $taskRoot }
}
function Locks-Dynamic {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($directory in @(@(Directories-Dynamic) + 'eng/WindowsSdk' | Sort-Object -Unique)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse -Filter 'packages*.lock.json') {
            if ($file.FullName -notmatch '[\\/](bin|obj|\.engine)[\\/]') { $null = $paths.Add($file.FullName) }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-Dynamic $path $taskRoot }
}
function Products-Dynamic {
    # Only these four private output roots and their resolved package graphs are owned here.
    foreach ($build in $taskBuilds) {
        if (Test-Path -LiteralPath $build.products -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.products -File -Recurse | Sort-Object FullName) {
                FileRow-Dynamic $file.FullName $taskOutput
            }
        }
        if (Test-Path -LiteralPath $build.artifacts -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.artifacts -File -Recurse | Sort-Object FullName) {
                if ($file.Name -ceq 'project.assets.json' -or $file.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                    FileRow-Dynamic $file.FullName $taskOutput
                }
            }
        }
    }
}
function Guard-Dynamic([string]$Name, [switch]$Products) {
    $sources = @(Sources-Dynamic); $locks = @(Locks-Dynamic)
    Json-Dynamic (Join-Path $taskOutput ($Name + '-sources.json')) $sources
    Json-Dynamic (Join-Path $taskOutput ($Name + '-locks.json')) $locks
    Check-Dynamic ($Name + '-source-project-tool-shape-fixed') (@(Changes-Dynamic $taskSourcesBefore $sources).Count -eq 0)
    Check-Dynamic ($Name + '-shared-lock-shape-fixed') (@(Changes-Dynamic $taskLocksBefore $locks).Count -eq 0)
    if ($Products) {
        Check-Dynamic ($Name + '-private-products-resolved-graphs-fixed') (@(Changes-Dynamic $taskProductsBefore @(Products-Dynamic)).Count -eq 0)
    }
}
function Invoke-Dynamic([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running dynamic Controller ' + $Name)
    $info = [Diagnostics.ProcessStartInfo]::new($Executable)
    $info.WorkingDirectory = $taskRoot; $info.UseShellExecute = $false; $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new(); $process.StartInfo = $info
    $watch = [Diagnostics.Stopwatch]::StartNew(); $taskProcessId = $null; $code = $null; $failure = $null; $contents = ''; $timedOut = $false
    try {
        if (-not $process.Start()) { throw 'Process start failed.' }
        $taskProcessId = $process.Id
        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($taskCommandTimeoutMilliseconds)) {
            $timedOut = $true; $failure = 'Owned command exceeded the 30-minute execution deadline.'
            $process.Kill($true)
            if (-not $process.WaitForExit(10000)) { throw 'Owned command did not exit after its timeout process-tree kill.' }
        }
        $code = $process.ExitCode
        if (-not $stdout.Wait(10000) -or -not $stderr.Wait(10000)) { throw 'Owned command output pipes did not complete after exit.' }
        $contents = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
    } catch {
        $failure = $(if ($failure) { $failure + "`n" + $_.Exception.ToString() } else { $_.Exception.ToString() })
        try {
            if ($null -ne $taskProcessId -and -not $process.HasExited) {
                $process.Kill($true)
                if ($process.WaitForExit(10000)) { $code = $process.ExitCode }
                else { $failure += "`nOwned command did not exit during exception cleanup." }
            }
        } catch { $failure += "`n" + $_.Exception.ToString() }
    }
    finally { $watch.Stop(); $process.Dispose() }
    if ($failure) { $contents += "`n" + $failure }
    $log = Join-Path $taskOutput ($Name + '.log'); [IO.File]::WriteAllText($log, $contents, $taskUtf8)
    $entry = [ordered]@{ name = $Name; processId = $taskProcessId; executable = $Executable
        executableSha256 = $(if (Test-Path -LiteralPath $Executable -PathType Leaf) { Hash-Dynamic $Executable } else { $null })
        arguments = $Arguments; exitCode = $code; failure = $failure; timedOut = $timedOut
        executionDeadlineMilliseconds = $taskCommandTimeoutMilliseconds; elapsedMilliseconds = $watch.Elapsed.TotalMilliseconds
        log = [IO.Path]::GetRelativePath($taskOutput, $log).Replace('\', '/'); logSha256 = Hash-Dynamic $log }
    $taskCommands.Add($entry)
    return $entry
}
function Build-Dynamic([string]$Kind, [string]$Runtime) {
    $label = $Kind + '-' + $Runtime; $native = $Runtime -ceq 'NativeAOT'
    $artifacts = Join-Path $taskOutput ('private-' + $label); $products = Join-Path $taskOutput ('products-' + $label)
    $taskBuilds.Add([ordered]@{ name = $label; kind = $Kind; runtime = $Runtime; project = $taskProjects[$Kind]
        artifacts = $artifacts; products = $products })
    $properties = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false',
        ('-p:NuGetLockFilePath=' + (Join-Path $artifacts 'unused-private.lock.json')), '-p:NuGetAudit=false',
        '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $native.ToString().ToLowerInvariant()),
        ('-p:DirectoryBuildPropsPath=' + $taskProps), ('-p:DirectoryBuildTargetsPath=' + $taskTargets),
        ('-p:RestoreConfigFile=' + $taskNuget))
    $common = @($taskProjects[$Kind], '-r', 'win-x64', '--artifacts-path', $artifacts) + $properties
    $restore = Invoke-Dynamic ('restore-' + $label) $taskDotnet (@('restore') + $common + @('--source', $taskCache))
    Check-Dynamic ('restore-' + $label + '-exit-zero') ($restore.exitCode -eq 0 -and $null -eq $restore.failure)
    $build = Invoke-Dynamic ('build-' + $label) $taskDotnet (@($(if ($native) { 'publish' } else { 'build' })) + $common +
        @('-c', 'Release', '--no-restore', '-o', $products))
    Check-Dynamic ('build-' + $label + '-exit-zero') ($build.exitCode -eq 0 -and $null -eq $build.failure)
    $program = Join-Path $products ([IO.Path]::GetFileNameWithoutExtension($taskProjects[$Kind]) + $(if ($native) { '.exe' } else { '.dll' }))
    Check-Dynamic ($label + '-product-exists') (Test-Path -LiteralPath $program -PathType Leaf)
    return $program
}
function Run-Dynamic([string]$Name, [string]$Kind, [string]$Runtime, [string[]]$Arguments, [string]$Mode) {
    Guard-Dynamic ($Name + '-start') -Products
    $program = $taskPrograms[$Kind + '-' + $Runtime]
    $executable = $(if ($Runtime -ceq 'CoreCLR') { $taskDotnet } else { $program })
    $commandArgs = $(if ($Runtime -ceq 'CoreCLR') { @($program) + $Arguments } else { $Arguments })
    $command = Invoke-Dynamic $Name $executable $commandArgs
    $directory = Join-Path $taskOutput $Name; $reportPath = Join-Path $directory 'report.json'
    $record = [ordered]@{ name = $Name; kind = $Kind; runtime = $Runtime; processId = $command.processId
        directory = $directory; raw = $null; program = $program; programSha256 = Hash-Dynamic $program }
    $taskRuns[$Name] = $record
    # Retain failed raw reports before stopping; never turn a failed case into an accepted baseline.
    if (Test-Path -LiteralPath $reportPath -PathType Leaf) {
        $raw = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json -Depth 100
        $record.raw = $raw
        $count = $(if ($raw.checks -is [array]) { @($raw.checks).Count } else { [int]$raw.checks })
        $taskReports.Add([ordered]@{ name = $Name; kind = $Kind; runtime = $Runtime; processId = $raw.processId
            status = $raw.status; mode = $Mode; checks = $count; failures = $raw.failures
            coverageComplete = $raw.coverageComplete; coverageGaps = $raw.coverageGaps
            report = [IO.Path]::GetRelativePath($taskOutput, $reportPath).Replace('\', '/'); reportSha256 = Hash-Dynamic $reportPath })
    } else { Check-Dynamic ($Name + '-raw-report-exists') $false }
    Check-Dynamic ($Name + '-os-exit-zero') ($command.exitCode -eq 0 -and $null -eq $command.failure)
    Check-Dynamic ($Name + '-raw-success-identity') ($raw.status -ceq 'passed' -and $raw.runtime -ceq $Runtime -and
        $raw.processId -eq $command.processId -and $raw.contract -ceq $taskContracts[$Kind] -and
        @($raw.failures).Count -eq 0 -and $null -eq $raw.failure -and $count -gt 0)
    if ($Kind -ceq 'Numeric') {
        Check-Dynamic ($Name + '-numeric-all-checks-mode') ($raw.mode -ceq $Mode -and $null -eq $raw.selectedCase -and
            $raw.architecture -ceq 'X64' -and @($raw.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -eq 0)
        if ($Mode -ceq 'producer') {
            foreach ($caseName in @('sphere', 'angular', 'friction', 'sleep', 'chain', 'wall', 'jam', 'filter', 'ownership', 'resume')) {
                Check-Dynamic ($Name + '-case-' + $caseName + '-executed') (@($raw.checks | Where-Object { $_.name.StartsWith($caseName + '-', [StringComparison]::Ordinal) }).Count -gt 0)
            }
        }
    } else {
        Check-Dynamic ($Name + '-session-complete-results') ($raw.schemaVersion -eq 1 -and @($raw.results).Count -eq $count -and
            $null -eq $raw.selectedCase -and @($raw.results | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -eq 0)
        Check-Dynamic ($Name + '-session-coverage-receipt') ($raw.coverageComplete -is [bool] -and
            $raw.coverageComplete -eq ($Mode -ceq 'producer' -and @($raw.coverageGaps).Count -eq 0))
        if ($Mode -ceq 'producer') {
            foreach ($prefix in @('DS01-', 'DS02-', 'DS04-', 'DS12-', 'DS07-', 'DS09-', 'DS14-', 'DS15-')) {
                $executed = @($raw.results | Where-Object { $_.name.StartsWith($prefix, [StringComparison]::Ordinal) }).Count -gt 0
                Check-Dynamic ($Name + '-session-public-group-' + $prefix + '-executed') $executed
            }
        }
        foreach ($gap in $raw.coverageGaps) { $taskCoverageGaps.Add([ordered]@{ run = $Name; detail = $gap }) }
    }
    return $record
}
function Raw-Dynamic([string]$Directory) {
    # Every canonical raw file is compared. Clock/PID/resource receipts stay in JSON.
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse | Sort-Object FullName) {
        if ($file.Extension -in @('.bin', '.tsv')) { FileRow-Dynamic $file.FullName $Directory }
    }
}
function Equal-Dynamic([string]$Name, [string]$Expected, [string]$Actual) {
    $a = [IO.File]::ReadAllBytes($Expected); $b = [IO.File]::ReadAllBytes($Actual)
    $same = [Linq.Enumerable]::SequenceEqual[byte]($a, $b)
    $taskComparisons.Add([ordered]@{ name = $Name; passed = $same; bytes = $a.Length
        expected = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/')
        actual = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/')
        expectedSha256 = Hash-Dynamic $Expected; actualSha256 = Hash-Dynamic $Actual })
    Check-Dynamic $Name $same
}
function CompareRaw-Dynamic([string]$Name, [string]$ExpectedDirectory, [string]$ActualDirectory) {
    $a = @(Raw-Dynamic $ExpectedDirectory); $b = @(Raw-Dynamic $ActualDirectory)
    Check-Dynamic ($Name + '-raw-path-shape') ($a.Count -gt 0 -and $a.Count -eq $b.Count -and
        @(Compare-Object @($a | ForEach-Object { $_.path }) @($b | ForEach-Object { $_.path }) -CaseSensitive).Count -eq 0)
    foreach ($row in $a) { Equal-Dynamic ($Name + '-' + $row.path) (Join-Path $ExpectedDirectory $row.path) (Join-Path $ActualDirectory $row.path) }
}
function Ticks128-Dynamic([string]$Name, [string]$States) {
    $lines = [IO.File]::ReadAllLines($States)
    Check-Dynamic ($Name + '-128-full-state-rows') ($lines.Length -eq 128)
    $first = [long]::Parse($lines[0].Split("`t")[0], [Globalization.CultureInfo]::InvariantCulture)
    for ($i = 0; $i -lt $lines.Length; $i++) {
        if ([long]::Parse($lines[$i].Split("`t")[0], [Globalization.CultureInfo]::InvariantCulture) -ne $first + $i) {
            Check-Dynamic ($Name + '-128-consecutive-ticks') $false
        }
    }
    Check-Dynamic ($Name + '-128-consecutive-ticks') $true
}
function NumericResume-Dynamic([string]$Runtime) {
    $producer = $taskRuns['Numeric-' + $Runtime]; $name = 'Numeric-' + $Runtime + '-resume'
    $snapshot = Join-Path $producer.directory 'resume.snapshot.bin'; $directory = Join-Path $taskOutput $name
    $consumer = Run-Dynamic $name 'Numeric' $Runtime @('--output', $directory, '--resume', $snapshot) 'consumer'
    Check-Dynamic ($name + '-separate-pid-input') ($consumer.processId -ne $producer.processId -and
        $consumer.raw.resumeInputSha256 -ceq (Hash-Dynamic $snapshot))
    foreach ($pair in @(@('resume.expected.states.tsv', 'resume.states.tsv'), @('resume.expected.events.bin', 'resume.events.bin'), @('resume.expected.final.bin', 'final.bin'))) {
        Equal-Dynamic ($name + '-full-' + $pair[1]) (Join-Path $producer.directory $pair[0]) (Join-Path $directory $pair[1])
    }
    Ticks128-Dynamic $name (Join-Path $directory 'resume.states.tsv')
    $taskResumes.Add([ordered]@{ kind = 'Numeric'; runtime = $Runtime; mode = 'mixed'; producerPid = $producer.processId
        consumerPid = $consumer.processId; ticks = 128; inputSha256 = Hash-Dynamic $snapshot })
}
function SessionResume-Dynamic([string]$Runtime, [string]$Mode) {
    $main = $taskRuns['Session-' + $Runtime]; $producerDirectory = Join-Path $main.directory $Mode
    $producerPath = Join-Path $producerDirectory 'producer.json'; $producer = Get-Content -LiteralPath $producerPath -Raw | ConvertFrom-Json -Depth 100
    $snapshot = Join-Path $producerDirectory 'pending.bin'; $name = 'Session-' + $Runtime + '-resume-' + $Mode
    $directory = Join-Path $taskOutput $name
    Check-Dynamic ($name + '-producer-identity-input') ($producer.pid -eq $main.processId -and $producer.runtime -ceq $Runtime -and
        $producer.mode -ceq $Mode -and $producer.ticks -eq 128 -and $producer.endTick - $producer.startTick -eq 128 -and
        $producer.inputSha256 -ceq (Hash-Dynamic $snapshot) -and $producer.finalSha256 -ceq (Hash-Dynamic (Join-Path $producerDirectory 'final.bin')))
    $resumed = Run-Dynamic $name 'Session' $Runtime @('--output', $directory, '--resume', $snapshot) 'consumer'
    $consumerPath = Join-Path $directory 'consumer.json'; $consumer = Get-Content -LiteralPath $consumerPath -Raw | ConvertFrom-Json -Depth 100
    Check-Dynamic ($name + '-separate-pid128-receipts') ($resumed.processId -ne $main.processId -and $consumer.pid -eq $resumed.processId -and
        $consumer.producerPid -eq $main.processId -and $consumer.runtime -ceq $Runtime -and $consumer.mode -ceq $Mode -and
        $consumer.ticks -eq 128 -and $consumer.startTick -eq $producer.startTick -and $consumer.endTick -eq $producer.endTick -and
        $consumer.inputSha256 -ceq (Hash-Dynamic $snapshot) -and $consumer.finalSha256 -ceq (Hash-Dynamic (Join-Path $directory 'final.bin')))
    foreach ($file in @('states.tsv', 'events.bin', 'final.bin')) { Equal-Dynamic ($name + '-full-' + $file) (Join-Path $producerDirectory $file) (Join-Path $directory $file) }
    Ticks128-Dynamic $name (Join-Path $directory 'states.tsv')
    $taskResumes.Add([ordered]@{ kind = 'Session'; runtime = $Runtime; mode = $Mode; producerPid = $main.processId
        consumerPid = $resumed.processId; ticks = 128; inputSha256 = Hash-Dynamic $snapshot
        producerReportSha256 = Hash-Dynamic $producerPath; consumerReportSha256 = Hash-Dynamic $consumerPath })
}
function RawRuns-Dynamic($Runs = $taskRuns.Values) {
    foreach ($run in $Runs | Sort-Object { $_.name }) {
        if (-not (Test-Path -LiteralPath $run.directory -PathType Container)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $run.directory -File -Recurse | Sort-Object FullName) {
            if ($file.Extension -in @('.bin', '.tsv') -or $file.Name -in @('report.json', 'producer.json', 'consumer.json')) {
                FileRow-Dynamic $file.FullName $taskOutput
            }
        }
    }
}

try {
    Check-Dynamic 'windows-x64-host' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    foreach ($directory in @($taskRoot, $taskCache)) { Check-Dynamic ('preflight-directory-' + $directory) (Test-Path -LiteralPath $directory -PathType Container) }
    foreach ($path in @($taskDotnet, $taskProps, $taskNuget, $taskGlobal) + @($taskProjects.Values) + @($taskProduction | ForEach-Object { Join-Path $taskRoot $_ })) {
        Check-Dynamic ('preflight-file-' + $path) (Test-Path -LiteralPath $path -PathType Leaf)
    }
    $taskSourcesBefore = @(Sources-Dynamic); $taskLocksBefore = @(Locks-Dynamic)
    Json-Dynamic (Join-Path $taskOutput 'sources-before.json') $taskSourcesBefore
    Json-Dynamic (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
    Json-Dynamic (Join-Path $taskOutput 'declared-project-dependencies-before.json') @(Dependencies-Dynamic)
    Json-Dynamic (Join-Path $taskOutput 'explicit-build-inputs.json') ([ordered]@{
        props = $taskProps; targets = $taskTargets; targetsExist = Test-Path -LiteralPath $taskTargets
        restoreConfigFile = $taskNuget; sdkSelectionGlobalJson = $taskGlobal; workingDirectory = $taskRoot; dotnet = $taskDotnet
        scope = 'Identical explicit imports in both private restore/build commands; existing shared locks remain untouched. Missing root targets stay explicitly selected and absent.'
    })
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'; $env:NUGET_PACKAGES = $taskCache
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $taskStage = 'private-offline-build'
    foreach ($kind in @('Numeric', 'Session')) {
        foreach ($runtime in @('CoreCLR', 'NativeAOT')) { $taskPrograms[$kind + '-' + $runtime] = Build-Dynamic $kind $runtime }
    }
    $taskProductsBefore = @(Products-Dynamic)
    Json-Dynamic (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    Check-Dynamic 'private-products-and-resolved-graphs-recorded' ($taskProductsBefore.Count -gt 0 -and
        @($taskProductsBefore | Where-Object { $_.path.EndsWith('project.assets.json', [StringComparison]::Ordinal) }).Count -ge 4)
    Guard-Dynamic 'after-build' -Products
    foreach ($kind in @('Numeric', 'Session')) {
        $taskStage = $kind + '-main-repeat-crossruntime'
        foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
            $name = $kind + '-' + $runtime
            $null = Run-Dynamic $name $kind $runtime @('--output', (Join-Path $taskOutput $name)) 'producer'
        }
        $repeatName = $kind + '-CoreCLR-repeat'
        $null = Run-Dynamic $repeatName $kind 'CoreCLR' @('--output', (Join-Path $taskOutput $repeatName)) 'producer'
        CompareRaw-Dynamic ($kind + '-crossruntime') $taskRuns[$kind + '-CoreCLR'].directory $taskRuns[$kind + '-NativeAOT'].directory
        CompareRaw-Dynamic ($kind + '-coreclr-repeat') $taskRuns[$kind + '-CoreCLR'].directory $taskRuns[$repeatName].directory
        if ($kind -ceq 'Numeric') {
            foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
                foreach ($extension in @('states.tsv', 'events.bin')) {
                    $expected = Join-Path $taskRuns[$kind + '-' + $runtime].directory ('resume.expected.' + $extension)
                    $actual = Join-Path $taskRuns[$kind + '-' + $runtime].directory ('resume.local-replay.' + $extension)
                    Equal-Dynamic ($kind + '-' + $runtime + '-local-replay-' + $extension) $expected $actual
                }
                Ticks128-Dynamic ($kind + '-' + $runtime + '-producer') (Join-Path $taskRuns[$kind + '-' + $runtime].directory 'resume.expected.states.tsv')
            }
        }
    }
    $taskStage = 'six-separate-pid128-resumes'
    $producerRuns = @($taskRuns.Values)
    $producerRows = @(RawRuns-Dynamic $producerRuns)
    Json-Dynamic (Join-Path $taskOutput 'producer-raw-before-resumes.json') $producerRows
    foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
        NumericResume-Dynamic $runtime
        foreach ($mode in @('pending', 'mixed')) { SessionResume-Dynamic $runtime $mode }
    }
    CompareRaw-Dynamic 'Numeric-consumer-crossruntime' $taskRuns['Numeric-CoreCLR-resume'].directory $taskRuns['Numeric-NativeAOT-resume'].directory
    foreach ($mode in @('pending', 'mixed')) {
        CompareRaw-Dynamic ('Session-consumer-' + $mode + '-crossruntime') $taskRuns['Session-CoreCLR-resume-' + $mode].directory $taskRuns['Session-NativeAOT-resume-' + $mode].directory
    }
    $producerRowsAfter = @(RawRuns-Dynamic $producerRuns)
    Check-Dynamic 'accepted-producer-raw-remained-fixed' (@(Changes-Dynamic $producerRows $producerRowsAfter).Count -eq 0)
    Check-Dynamic 'new-six-separate-pid128-suffixes' ($taskResumes.Count -eq 6)
    Check-Dynamic 'new-twelve-raw-reports' ($taskReports.Count -eq 12)
    $taskRawBefore = @(RawRuns-Dynamic); Json-Dynamic (Join-Path $taskOutput 'raw-before-final-guard.json') $taskRawBefore
    $taskStage = 'final-guards'; Guard-Dynamic 'complete' -Products
    $taskStage = 'complete'
} catch { $taskFailure = $_.Exception.ToString() }
# Preserve failed raw output and partial Build/receipt data. No retry, source copy, expectation
# rewrite, golden adoption, cleanup or automatic restore occurs in this acceptance helper.
try {
    $taskSourcesAfter = @(Sources-Dynamic); $taskLocksAfter = @(Locks-Dynamic); $taskProductsAfter = @(Products-Dynamic)
    $taskRawAfter = @(RawRuns-Dynamic)
    Json-Dynamic (Join-Path $taskOutput 'sources-after.json') $taskSourcesAfter
    Json-Dynamic (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
    Json-Dynamic (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
    Json-Dynamic (Join-Path $taskOutput 'raw-after.json') $taskRawAfter
    Json-Dynamic (Join-Path $taskOutput 'declared-project-dependencies-after.json') @(Dependencies-Dynamic)
    if ($taskSourcesBefore.Count -gt 0) { $taskSourceChanges = @(Changes-Dynamic $taskSourcesBefore $taskSourcesAfter) }
    if ($taskLocksBefore.Count -gt 0) { $taskLockChanges = @(Changes-Dynamic $taskLocksBefore $taskLocksAfter) }
    if ($taskProductsBefore.Count -gt 0) { $taskProductChanges = @(Changes-Dynamic $taskProductsBefore $taskProductsAfter) }
    if ($taskRawBefore.Count -gt 0) { $taskRawChanges = @(Changes-Dynamic $taskRawBefore $taskRawAfter) }
    if (@($taskSourceChanges + $taskLockChanges + $taskProductChanges + $taskRawChanges).Count -gt 0 -and -not $taskFailure) {
        $taskFailure = 'Declared source/project/tool, lock, private product/resolved graph or accepted raw input changed.'
    }
} catch { if (-not $taskFailure) { $taskFailure = $_.Exception.ToString() } }
[long]$taskComparedBytes = 0
foreach ($comparison in $taskComparisons) { if ($comparison.passed) { $taskComparedBytes += [long]$comparison.bytes } }
$taskSessionProducers = @($taskReports | Where-Object { $_.kind -ceq 'Session' -and $_.mode -ceq 'producer' })
$taskFullSessionCoverage = -not $taskFailure -and $taskSessionProducers.Count -eq 3 -and
    @($taskSessionProducers | Where-Object { $_.status -cne 'passed' -or -not $_.coverageComplete -or
        @($_.coverageGaps).Count -ne 0 -or @($_.failures).Count -ne 0 }).Count -eq 0
Json-Dynamic (Join-Path $taskOutput 'report.json') ([ordered]@{
    schemaVersion = 1; status = $(if ($taskFailure) { 'failed' } else { 'passed' }); failure = $taskFailure; stage = $taskStage
    sourceRoot = $taskRoot; gpu = $false; projects = $taskProjects; contracts = $taskContracts
    sourceCount = $taskSourcesBefore.Count; sourceChanges = $taskSourceChanges; sharedLockChanges = $taskLockChanges
    productCount = $taskProductsBefore.Count; productChanges = $taskProductChanges; rawChanges = $taskRawChanges
    checks = $taskChecks.ToArray(); commands = $taskCommands.ToArray(); builds = $taskBuilds.ToArray(); reports = $taskReports.ToArray()
    resumes = $taskResumes.ToArray(); comparisonCount = $taskComparisons.Count; comparedBytes = $taskComparedBytes; byteComparisons = $taskComparisons.ToArray()
    coverageGaps = $taskCoverageGaps.ToArray(); fullSessionFixtureCoverage = $taskFullSessionCoverage
    scope = 'First scoped Windows x64 numeric/Session acceptance for a single prescribed upright Capsule, horizontal straight targets on an infinite UnitY plane, primitive explicit CCD push. Numeric ten-case and Session public-case mains in CoreCLR/NativeAOT, one CoreCLR repeat each, six new separate-PID128Tick suffixes (Numeric both runtimes; Session pending/mixed both runtimes), all canonical bin/tsv raw shape and complete bytes. Source/project-reference closure/config/tool and shared locks re-enumerated; private products and resolved package graphs pinned before execution. Coverage gaps are retained and do not certify missing adversarial fixtures. No new Game/Lab/SDK/Console/GPU, old full-suite regression, rotating floors/Joint/general controllers, performance, other targets/ARM64, G5/CI or formal checkpoint certification.'
})
if ($taskFailure) { Write-Error $taskFailure; exit 1 }
Write-Host ('Dynamic Controller numeric/Session verification passed: ' + $taskOutput)
