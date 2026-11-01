#Requires -Version 7.3
# Preparation draft. Do not invoke until the reviewed Joint18 production, specification and both Probe projects
# have been placed in SourceRoot and the preceding frozen verification has completed.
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
    Numeric = Join-Path $taskRoot 'tests/Engine.Physics.JointController.Probe/Engine.Physics.JointController.Probe.csproj'
    Session = Join-Path $taskRoot 'tests/Engine.Physics.JointControllerSession.Probe/Engine.Physics.JointControllerSession.Probe.csproj'
}
$taskContracts = [ordered]@{
    Numeric = 'physics-jointcontroller-infinite-unitY-plane-support-horizontal-straighttarget-primitive-explicitccd-ballhinge32-jointcontactclosure-fullsave-v18'
    Session = 'mutable-jointcontroller-pinned-fullhandle-planeowner-bodyjointfifo64-jointrows32-single-rigses14-atomic-fullsave-v18'
}
$taskExecutionContract = 'controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1|controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5|physics-joint18-friction-jointnormal-batchschur32-cone64-alpha32-reset-counterlambda-relativework-atomic-v1|physics-jointccd-closure-schur32-contact32-toi12-motoronce-pospath4096-atomic-v4|physics-joint-ball-hinge-cordic-gauss-q32.32-v1|physics-shape-joint-nullspace-row32-ldl64-inv4096-fullprojection-commoncap025-q32.32-v2'
$taskExpectedNumericGaps = @(
    'J09: a separately authored fixture that reaches exactly the existing 8-impact-batch limit is not present.',
    'J09: a separately authored fixture that reaches exactly the existing 12-velocity-iteration residual refusal is not present.',
    'J09: a separately authored fixture that reaches the cumulative JOINT_CCD_POSITION_PATH refusal is not present.'
)
$taskProduction = @(
    'src/Engine.Physics/JointCapsuleControllerWorld.cs',
    'src/Engine.Physics/JointCapsuleControllerSnapshot.cs',
    'src/Engine.Physics/RigidControllerCcd.cs',
    'src/Engine.Physics/RigidJointShapeDrift.cs',
    'src/Engine.Physics.Session/MutableJointControllerSession.cs',
    'src/Engine.Physics.Session/MutableJointControllerSnapshot.cs',
    'src/Engine.Physics.Session/MutableRigidJointController.cs'
)
$taskRequiredSpecs = @(
    'spec/physics-joint-controller-v18.md',
    'spec/physics-joint-ccd-v4.md',
    'spec/physics-dynamic-controller-v16.md',
    'spec/physics-mutable-joints-v13.md',
    'spec/physics-mutable-authoring-v14.md',
    'spec/physics-mutable-controller-v15.md'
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

function Hash-Joint([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Json-Joint([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 100) + "`n", $taskUtf8)
}
function Check-Joint([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw $Name }
}
function FileRow-Joint([string]$Path, [string]$InventoryRoot) {
    $full = [IO.Path]::GetFullPath($Path)
    $exists = Test-Path -LiteralPath $full -PathType Leaf
    [ordered]@{
        path = $(if ($full.StartsWith($InventoryRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            [IO.Path]::GetRelativePath($InventoryRoot, $full).Replace('\', '/')
        } else { $full })
        exists = $exists
        bytes = $(if ($exists) { (Get-Item -LiteralPath $full).Length } else { $null })
        sha256 = $(if ($exists) { Hash-Joint $full } else { $null })
    }
}
function Changes-Joint($Before, $After) {
    $old = @($Before | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    $new = @($After | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    if ($old.Count -eq 0 -and $new.Count -eq 0) { return }
    if ($old.Count -eq 0 -or $new.Count -eq 0) { return [ordered]@{ before = $old; after = $new } }
    Compare-Object $old $new -CaseSensitive
}
function Dependencies-Joint {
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
function Directories-Joint {
    @($taskBaseDirectories + @(Dependencies-Joint | ForEach-Object {
        [IO.Path]::GetRelativePath($taskRoot, (Split-Path $_ -Parent)).Replace('\', '/')
    }) | Sort-Object -Unique)
}
function Sources-Joint {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in @($taskProps, $taskTargets, $taskNuget, $taskGlobal, $taskDotnet, $taskHelperPath,
        (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj'))) { $null = $paths.Add([IO.Path]::GetFullPath($path)) }
    foreach ($path in $taskRequiredSpecs) { $null = $paths.Add((Join-Path $taskRoot $path)) }
    # Re-enumerate the declared Physics specification namespace as well as code/project directories.
    # A newly added specification/source/import/lock must not become an unpinned dependency.
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'spec') -File -Filter 'physics*.md') {
        $null = $paths.Add($file.FullName)
    }
    foreach ($directory in @(Directories-Joint)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse) {
            if ($file.FullName -match '[\\/](bin|obj|\.engine)[\\/]') { continue }
            if ($file.Extension -in @('.cs', '.csproj', '.props', '.targets', '.json') -or
                ($directory.StartsWith('tests/', [StringComparison]::Ordinal) -and $file.Extension -eq '.md')) {
                $null = $paths.Add($file.FullName)
            }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-Joint $path $taskRoot }
}
function Locks-Joint {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($directory in @(@(Directories-Joint) + 'eng/WindowsSdk' | Sort-Object -Unique)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse -Filter 'packages*.lock.json') {
            if ($file.FullName -notmatch '[\\/](bin|obj|\.engine)[\\/]') { $null = $paths.Add($file.FullName) }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-Joint $path $taskRoot }
}
function Products-Joint {
    # Only the two private output roots and their resolved package graphs are owned here.
    foreach ($build in $taskBuilds) {
        if (Test-Path -LiteralPath $build.products -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.products -File -Recurse | Sort-Object FullName) {
                FileRow-Joint $file.FullName $taskOutput
            }
        }
        if (Test-Path -LiteralPath $build.artifacts -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.artifacts -File -Recurse | Sort-Object FullName) {
                if ($file.Name -ceq 'project.assets.json' -or $file.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                    FileRow-Joint $file.FullName $taskOutput
                }
            }
        }
    }
}
function Guard-Joint([string]$Name, [switch]$Products) {
    $sources = @(Sources-Joint); $locks = @(Locks-Joint)
    Json-Joint (Join-Path $taskOutput ($Name + '-sources.json')) $sources
    Json-Joint (Join-Path $taskOutput ($Name + '-locks.json')) $locks
    Check-Joint ($Name + '-source-project-tool-shape-fixed') (@(Changes-Joint $taskSourcesBefore $sources).Count -eq 0)
    Check-Joint ($Name + '-shared-lock-shape-fixed') (@(Changes-Joint $taskLocksBefore $locks).Count -eq 0)
    if ($Products) {
        Check-Joint ($Name + '-private-products-resolved-graphs-fixed') (@(Changes-Joint $taskProductsBefore @(Products-Joint)).Count -eq 0)
    }
}
function Invoke-Joint([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running Joint Controller ' + $Name)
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
        executableSha256 = $(if (Test-Path -LiteralPath $Executable -PathType Leaf) { Hash-Joint $Executable } else { $null })
        arguments = $Arguments; exitCode = $code; failure = $failure; timedOut = $timedOut
        executionDeadlineMilliseconds = $taskCommandTimeoutMilliseconds; elapsedMilliseconds = $watch.Elapsed.TotalMilliseconds
        log = [IO.Path]::GetRelativePath($taskOutput, $log).Replace('\', '/'); logSha256 = Hash-Joint $log }
    $taskCommands.Add($entry)
    return $entry
}
function Build-Joint([string]$Kind, [string]$Runtime) {
    $label = $Kind + '-' + $Runtime; $native = $Runtime -ceq 'NativeAOT'
    Guard-Joint ('before-build-' + $label)
    $artifacts = Join-Path $taskOutput ('private-' + $label); $products = Join-Path $taskOutput ('products-' + $label)
    $taskBuilds.Add([ordered]@{ name = $label; kind = $Kind; runtime = $Runtime; project = $taskProjects[$Kind]
        artifacts = $artifacts; products = $products })
    $properties = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false',
        ('-p:NuGetLockFilePath=' + (Join-Path $artifacts 'unused-private.lock.json')), '-p:NuGetAudit=false',
        '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $native.ToString().ToLowerInvariant()),
        ('-p:DirectoryBuildPropsPath=' + $taskProps), ('-p:DirectoryBuildTargetsPath=' + $taskTargets),
        ('-p:RestoreConfigFile=' + $taskNuget))
    $common = @($taskProjects[$Kind], '-r', 'win-x64', '--artifacts-path', $artifacts) + $properties
    $restore = Invoke-Joint ('restore-' + $label) $taskDotnet (@('restore') + $common + @('--source', $taskCache))
    Guard-Joint ('after-restore-' + $label)
    Check-Joint ('restore-' + $label + '-exit-zero') ($restore.exitCode -eq 0 -and $null -eq $restore.failure)
    $build = Invoke-Joint ('build-' + $label) $taskDotnet (@($(if ($native) { 'publish' } else { 'build' })) + $common +
        @('-c', 'Release', '--no-restore', '-o', $products))
    Guard-Joint ('after-build-' + $label)
    Check-Joint ('build-' + $label + '-exit-zero') ($build.exitCode -eq 0 -and $null -eq $build.failure)
    $program = Join-Path $products ([IO.Path]::GetFileNameWithoutExtension($taskProjects[$Kind]) + $(if ($native) { '.exe' } else { '.dll' }))
    Check-Joint ($label + '-product-exists') (Test-Path -LiteralPath $program -PathType Leaf)
    return $program
}
function Run-Joint([string]$Name, [string]$Kind, [string]$Runtime, [string[]]$Arguments, [string]$Mode) {
    Guard-Joint ($Name + '-start') -Products
    $program = $taskPrograms[$Kind + '-' + $Runtime]
    $executable = $(if ($Runtime -ceq 'CoreCLR') { $taskDotnet } else { $program })
    $commandArgs = $(if ($Runtime -ceq 'CoreCLR') { @($program) + $Arguments } else { $Arguments })
    $directory = Join-Path $taskOutput $Name; $reportPath = Join-Path $directory 'report.json'
    $record = [ordered]@{ name = $Name; kind = $Kind; runtime = $Runtime; processId = $null
        directory = $directory; raw = $null; program = $program; programSha256 = Hash-Joint $program }
    $taskRuns[$Name] = $record
    $command = Invoke-Joint $Name $executable $commandArgs
    $record.processId = $command.processId
    # Retain failed raw reports before stopping; never turn a failed case into an accepted baseline.
    if (Test-Path -LiteralPath $reportPath -PathType Leaf) {
        $raw = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json -Depth 100
        $record.raw = $raw
        $count = @($raw.checks).Count
        $taskReports.Add([ordered]@{ name = $Name; kind = $Kind; runtime = $Runtime; processId = $raw.processId
            status = $raw.status; mode = $Mode; checks = $count; failures = $raw.failures
            executionContract = $raw.executionContract; coverageComplete = $raw.coverageComplete; coverageGaps = $raw.coverageGaps
            report = [IO.Path]::GetRelativePath($taskOutput, $reportPath).Replace('\', '/'); reportSha256 = Hash-Joint $reportPath })
    } else { Check-Joint ($Name + '-raw-report-exists') $false }
    Guard-Joint ($Name + '-end') -Products
    Check-Joint ($Name + '-os-exit-zero') ($command.exitCode -eq 0 -and $null -eq $command.failure)
    Check-Joint ($Name + '-raw-success-identity') ($raw.schemaVersion -eq 1 -and $raw.status -ceq 'passed' -and $raw.runtime -ceq $Runtime -and
        $raw.processId -eq $command.processId -and $raw.contract -ceq $taskContracts[$Kind] -and
        $raw.executionContract -ceq $taskExecutionContract -and
        @($raw.failures).Count -eq 0 -and $null -eq $raw.failure -and $count -gt 0)
    Check-Joint ($Name + '-all-checks-mode') ($Kind -in @('Numeric', 'Session') -and $raw.mode -ceq $Mode -and $null -eq $raw.selectedCase -and
        $raw.architecture -ceq 'X64' -and $raw.checks -is [array] -and
        @($raw.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed -or $_.name -isnot [string] }).Count -eq 0)
    if ($Kind -ceq 'Session') {
        Check-Joint ($Name + '-session-check-count') ($raw.checkCount -eq $count)
        $checkText = [string]::Join("`n", @($raw.checks | ForEach-Object { $_.name + "`tpassed" })) + "`n"
        Check-Joint ($Name + '-session-checks-tsv-bound-to-report') (
            [IO.File]::ReadAllText((Join-Path $directory 'checks.tsv'), $taskUtf8) -ceq $checkText)
    }
    # A consumer covers one suffix, so its coverageComplete must stay false even with no gaps.
    # Numeric main intentionally exposes three not-yet-authored budget fixtures.
    $expectedGaps = @()
    if ($Kind -ceq 'Numeric' -and $Mode -ceq 'producer') { $expectedGaps = @($taskExpectedNumericGaps) }
    $actualGaps = @($raw.coverageGaps)
    $sameGaps = $actualGaps.Count -eq @($expectedGaps).Count
    if ($sameGaps) {
        for ($i = 0; $i -lt $actualGaps.Count; $i++) { if ($actualGaps[$i] -cne $expectedGaps[$i]) { $sameGaps = $false } }
    }
    Check-Joint ($Name + '-fixed-coverage-gaps') $sameGaps
    Check-Joint ($Name + '-coverage-claim') ($raw.coverageComplete -is [bool] -and
        $raw.coverageComplete -eq ($Mode -ceq 'producer' -and $actualGaps.Count -eq 0))
    foreach ($gap in $actualGaps) { $taskCoverageGaps.Add([ordered]@{ run = $Name; kind = $Kind; detail = $gap }) }
    if ($Mode -ceq 'producer') {
        Check-Joint ($Name + '-producer-no-resume-input') ($null -eq $raw.resumeInputSha256)
        $prefixes = $(if ($Kind -ceq 'Numeric') {
            @('J01-', 'J02-', 'J03-', 'J04-', 'J05-', 'J06-', 'J07-', 'J08-', 'J09-', 'ownership-', 'snapshot-', 'resume-')
        } else {
            @((1..15 | ForEach-Object { 'DS{0:D2}-' -f $_ }) + (1..8 | ForEach-Object { 'S{0:D2}-' -f $_ }))
        })
        foreach ($prefix in $prefixes) {
            Check-Joint ($Name + '-public-group-' + $prefix + '-executed') (@($raw.checks | Where-Object {
                $_.name.StartsWith($prefix, [StringComparison]::Ordinal)
            }).Count -gt 0)
        }
    }
    return $record
}
function Raw-Joint([string]$Directory) {
    # Every canonical raw file is compared. Clock/PID/resource receipts stay in JSON.
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse | Sort-Object FullName) {
        if ($file.Extension -in @('.bin', '.tsv')) { FileRow-Joint $file.FullName $Directory }
    }
}
function Equal-Joint([string]$Name, [string]$Expected, [string]$Actual) {
    $a = [IO.File]::ReadAllBytes($Expected); $b = [IO.File]::ReadAllBytes($Actual)
    $same = [Linq.Enumerable]::SequenceEqual[byte]($a, $b)
    $taskComparisons.Add([ordered]@{ name = $Name; passed = $same; bytes = $a.Length
        expected = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/')
        actual = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/')
        expectedSha256 = Hash-Joint $Expected; actualSha256 = Hash-Joint $Actual })
    Check-Joint $Name $same
}
function CompareRaw-Joint([string]$Name, [string]$ExpectedDirectory, [string]$ActualDirectory) {
    $a = @(Raw-Joint $ExpectedDirectory); $b = @(Raw-Joint $ActualDirectory)
    Check-Joint ($Name + '-raw-path-shape') ($a.Count -gt 0 -and $a.Count -eq $b.Count -and
        @(Compare-Object @($a | ForEach-Object { $_.path }) @($b | ForEach-Object { $_.path }) -CaseSensitive).Count -eq 0)
    foreach ($row in $a) { Equal-Joint ($Name + '-' + $row.path) (Join-Path $ExpectedDirectory $row.path) (Join-Path $ActualDirectory $row.path) }
}
function HashBytes-Joint([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}
function Slice-Joint([byte[]]$Bytes, [int]$Start, [int]$Length) {
    if ($Start -lt 0 -or $Length -lt 0 -or [long]$Start + $Length -gt $Bytes.Length) { throw 'Snapshot slice is outside full input.' }
    $result = [byte[]]::new($Length); [Array]::Copy($Bytes, $Start, $result, 0, $Length)
    return ,$result
}
function Envelope-Joint([string]$Name, [byte[]]$Bytes, [string]$Magic, [uint32]$Version) {
    Check-Joint ($Name + '-envelope-full-header') ($Bytes.Length -ge 76 -and
        [Text.Encoding]::ASCII.GetString($Bytes, 0, 8) -ceq $Magic -and [BitConverter]::ToUInt32($Bytes, 8) -eq $Version)
    $payload = Slice-Joint $Bytes 0 ($Bytes.Length - 32); $digest = Slice-Joint $Bytes ($Bytes.Length - 32) 32
    Check-Joint ($Name + '-envelope-full-sha') ((HashBytes-Joint $payload) -ceq [Convert]::ToHexString($digest).ToLowerInvariant())
}
function PhysicsTick-Joint([string]$Name, [byte[]]$Physics) {
    # Decode only the already-declared primitive fixture envelopes, using length fields.
    # Searching for a magic substring could mistake authored payload bytes for authority.
    $bytes = $Physics
    for ($depth = 0; $depth -lt 8; $depth++) {
        $magic = [Text.Encoding]::ASCII.GetString($bytes, 0, 8)
        $version = switch -CaseSensitive ($magic) {
            'PHYPAT13' { 13u }; 'PHYKIN08' { 8u }; 'PHYQRY07' { 7u }
            'PHYCCD04' { 4u }; 'PHYACT03' { 3u }; 'PHYSHAP2' { 2u }; 'PHYDYN01' { 1u }
            default { throw ('Unexpected fixture Physics envelope: ' + $magic) }
        }
        Envelope-Joint ($Name + '-layer-' + $depth) $bytes $magic $version
        if ($magic -cin @('PHYSHAP2', 'PHYDYN01')) { return [BitConverter]::ToInt64($bytes, 44) }
        $length = [BitConverter]::ToInt32($bytes, 44); $start = 48
        if ($magic -ceq 'PHYKIN08') {
            $modes = [BitConverter]::ToInt32($bytes, 44); $targets = [BitConverter]::ToInt32($bytes, 48)
            Check-Joint ($Name + '-kinematic-declared-counts') ($modes -ge 1 -and $modes -le 64 -and $targets -ge 0 -and $targets -le 64)
            $length = [BitConverter]::ToInt32($bytes, 52); $start = 56 + 36 * $modes + 60 * $targets
        } elseif ($magic -ceq 'PHYQRY07') {
            $filters = [BitConverter]::ToInt32($bytes, 44); $disabled = [BitConverter]::ToInt32($bytes, 48); $pairs = [BitConverter]::ToInt32($bytes, 52)
            Check-Joint ($Name + '-collision-declared-counts') ($filters -ge 0 -and $filters -le 96 -and
                $disabled -ge 0 -and $disabled -le 4560 -and $pairs -ge 0 -and $pairs -le 4560)
            $length = [BitConverter]::ToInt32($bytes, 56); $start = 60 + 13 * $filters + 8 * ($disabled + $pairs)
        } elseif ($magic -cin @('PHYCCD04', 'PHYACT03')) { $start = 52 }
        Check-Joint ($Name + '-layer-' + $depth + '-nested-full-length') ($length -ge 76 -and [long]$start + $length -le $bytes.Length - 32)
        if ($magic -cin @('PHYPAT13', 'PHYKIN08', 'PHYQRY07')) {
            Check-Joint ($Name + '-layer-' + $depth + '-no-unbound-tail') ([long]$start + $length -eq $bytes.Length - 32)
        }
        $bytes = Slice-Joint $bytes $start $length
    }
    throw 'Declared fixture Physics envelope depth exceeded.'
}
function Snapshot-Joint([string]$Name, [string]$Kind, [byte[]]$Bytes) {
    if ($Kind -ceq 'Numeric') {
        Envelope-Joint $Name $Bytes 'DYNJNT18' 18
        Check-Joint ($Name + '-numeric-minimum-input-flag') ($Bytes.Length -ge 145 -and $Bytes[108] -in @(0, 1))
        $pending = $Bytes[108] -eq 1; $countOffset = $(if ($pending) { 134 } else { 109 }); $start = $countOffset + 4
        $length = [BitConverter]::ToInt32($Bytes, $countOffset)
        Check-Joint ($Name + '-numeric-full-nested-length') ($length -ge 80 -and [long]$start + $length + 32 -eq $Bytes.Length)
        $physics = Slice-Joint $Bytes $start $length
        Check-Joint ($Name + '-numeric-manifold-authority') ([Text.Encoding]::ASCII.GetString($physics, 0, 8) -ceq 'PHYPAT13')
        return [ordered]@{ tick = PhysicsTick-Joint $Name $physics; pending = $pending; pendingCount = 0; physics = $physics }
    }
    if ($Kind -cne 'Session') { throw 'Unknown Probe kind.' }
    Envelope-Joint $Name $Bytes 'MUTJNT18' 18
    Check-Joint ($Name + '-session-minimum-input-flag') ($Bytes.Length -ge 305 -and $Bytes[184] -in @(0, 1))
    $pending = $Bytes[184] -eq 1; $countOffset = $(if ($pending) { 294 } else { 269 }); $start = $countOffset + 4
    $length = [BitConverter]::ToInt32($Bytes, $countOffset)
    Check-Joint ($Name + '-session-full-nested-length') ($length -ge 124 -and [long]$start + $length + 32 -eq $Bytes.Length)
    $authority = Slice-Joint $Bytes $start $length; Envelope-Joint ($Name + '-unique-rigid-session') $authority 'RIGSES14' 14
    $fixed = [BitConverter]::ToInt32($authority, 76); $ecsLength = [BitConverter]::ToInt32($authority, 80)
    $physicsLength = [BitConverter]::ToInt32($authority, 84); $fifo = [BitConverter]::ToInt32($authority, 88)
    Check-Joint ($Name + '-session-unique-authority-counts') ($fixed -ge 0 -and $fixed -le 96 -and $ecsLength -ge 76 -and
        $physicsLength -ge 80 -and $fifo -ge 0 -and $fifo -le 64)
    $ecsStart = 92 + 40 * $fixed; $ecs = Slice-Joint $authority $ecsStart $ecsLength
    Envelope-Joint ($Name + '-ecs-authority') $ecs 'ECSWRL01' 1
    $physics = Slice-Joint $authority ($ecsStart + $ecsLength) $physicsLength
    Check-Joint ($Name + '-session-manifold-authority') ([Text.Encoding]::ASCII.GetString($physics, 0, 8) -ceq 'PHYPAT13')
    $tick = PhysicsTick-Joint $Name $physics
    Check-Joint ($Name + '-ecs-and-physics-single-clock') ([BitConverter]::ToInt64($ecs, 48) -eq $tick)
    return [ordered]@{ tick = $tick; pending = $pending; pendingCount = $fifo; physics = $physics }
}
function Ticks128-Joint([string]$Name, [string]$Kind, [string]$States, [long]$StartTick, [long]$EndTick) {
    $lines = [IO.File]::ReadAllLines($States)
    Check-Joint ($Name + '-128-full-state-rows') ($lines.Length -eq 128 -and $EndTick - $StartTick -eq 128)
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $fields = $lines[$i].Split("`t"); $rowName = $Name + '-row-' + $i
        Check-Joint ($rowName + '-full-save-shape') ($fields.Length -eq $(if ($Kind -ceq 'Numeric') { 8 } else { 4 }))
        $tick = [long]::Parse($fields[0], [Globalization.CultureInfo]::InvariantCulture)
        Check-Joint ($rowName + '-absolute-tick') ($tick -eq $StartTick + 1 + $i -and $tick -le $EndTick)
        $saved = [Convert]::FromBase64String($fields[2]); $info = Snapshot-Joint $rowName $Kind $saved
        Check-Joint ($rowName + '-full-save-hash-authoritative-clock') ($fields[1] -ceq (HashBytes-Joint $saved) -and
            $info.tick -eq $tick -and -not $info.pending -and $info.pendingCount -eq 0)
        if ($Kind -ceq 'Numeric') {
            $physics = [Convert]::FromBase64String($fields[4])
            Check-Joint ($rowName + '-full-current-physics-bound-to-owner') ($fields[3] -ceq (HashBytes-Joint $physics) -and
                [Linq.Enumerable]::SequenceEqual[byte]($physics, $info.physics))
        } else {
            $eventBytes = [Convert]::FromBase64String($fields[3])
            Check-Joint ($rowName + '-full-current-owned-event-bytes-present') ($eventBytes.Length -gt 0)
        }
        if ($i -eq $lines.Length - 1) {
            $final = Join-Path (Split-Path $States -Parent) 'final.bin'
            Check-Joint ($Name + '-last-row-full-final-bytes') ([Linq.Enumerable]::SequenceEqual[byte]($saved, [IO.File]::ReadAllBytes($final)))
        }
    }
}
function RawShape-Joint([string]$Name, [string]$Directory, [string[]]$Paths) {
    $expected = @($Paths | ForEach-Object { [ordered]@{ path = $_; exists = $true; bytes = $null; sha256 = $null } })
    $actual = @(Raw-Joint $Directory | ForEach-Object { [ordered]@{ path = $_.path; exists = $true; bytes = $null; sha256 = $null } })
    Check-Joint ($Name + '-complete-raw-path-shape') (@(Changes-Joint $expected $actual).Count -eq 0)
}
function ProducerReceipt-Joint($Main, [string]$Phase) {
    $name = $Main.name + '-' + $Phase; $producerDirectory = Join-Path $Main.directory $Phase
    $producerPath = Join-Path $producerDirectory 'producer.json'; $producer = Get-Content -LiteralPath $producerPath -Raw | ConvertFrom-Json -Depth 100
    $snapshot = Join-Path $producerDirectory 'pending.bin'; $saved = [IO.File]::ReadAllBytes($snapshot)
    if ($Phase -cnotin @('pending', 'mixed')) { throw 'Unknown resume phase.' }
    $start = $(if ($Main.kind -ceq 'Numeric') { if ($Phase -ceq 'pending') { 0L } else { 4L } } else { 24L })
    Check-Joint ($name + '-producer-passed-parent-identity-input') ($Main.raw.status -ceq 'passed' -and $Main.raw.mode -ceq 'producer' -and
        $Main.raw.runtime -ceq $Main.runtime -and $Main.raw.processId -eq $Main.processId -and
        $Main.raw.contract -ceq $taskContracts[$Main.kind] -and $Main.raw.executionContract -ceq $taskExecutionContract -and
        $producer.pid -eq $Main.processId -and $producer.runtime -ceq $Main.runtime -and $producer.mode -ceq 'producer' -and
        $producer.phase -ceq $Phase -and $null -eq $producer.producerPid -and $producer.ticks -eq 128 -and
        $producer.startTick -eq $start -and $producer.endTick -eq $start + 128 -and
        $producer.inputSha256 -ceq (Hash-Joint $snapshot) -and $producer.finalSha256 -ceq (Hash-Joint (Join-Path $producerDirectory 'final.bin')))
    if ($Main.kind -ceq 'Session') { Check-Joint ($name + '-session-producer-architecture') ($producer.architecture -ceq 'X64') }
    $input = Snapshot-Joint ($name + '-input') $Main.kind $saved
    $expectedFifo = $(if ($Main.kind -ceq 'Session' -and $Phase -ceq 'mixed') { 6 } else { 0 })
    Check-Joint ($name + '-full-input-clock-pending-phase') ($input.tick -eq $start -and $input.pending -and $input.pendingCount -eq $expectedFifo)
    $rawPaths = @('pending.bin', 'states.tsv', 'events.bin', 'final.bin')
    if ($Main.kind -ceq 'Session') { $rawPaths += @('partial.states.tsv', 'partial.events.bin') }
    RawShape-Joint $name $producerDirectory $rawPaths
    Ticks128-Joint $name $Main.kind (Join-Path $producerDirectory 'states.tsv') $start ($start + 128)
    foreach ($extension in @('states.tsv', 'events.bin')) {
        Equal-Joint ($name + '-local-replay-' + $extension) (Join-Path $producerDirectory $extension) (Join-Path $Main.directory ('resume-' + $Phase + '-local.' + $extension))
        if ($Main.kind -ceq 'Session') {
            Equal-Joint ($name + '-incremental-raw-' + $extension) (Join-Path $producerDirectory $extension) (Join-Path $producerDirectory ('partial.' + $extension))
        }
    }
    if ($Main.kind -ceq 'Session') {
        Equal-Joint ($name + '-local-replay-final') (Join-Path $producerDirectory 'final.bin') (Join-Path $Main.directory ('resume-' + $Phase + '-local.final.bin'))
    }
    return $producer
}
function Resume-Joint([string]$Kind, [string]$Runtime, [string]$Phase) {
    $main = $taskRuns[$Kind + '-' + $Runtime]; $producerDirectory = Join-Path $main.directory $Phase
    $producer = ProducerReceipt-Joint $main $Phase
    $producerPath = Join-Path $producerDirectory 'producer.json'; $snapshot = Join-Path $producerDirectory 'pending.bin'
    $name = $Kind + '-' + $Runtime + '-resume-' + $Phase; $directory = Join-Path $taskOutput $name
    $resumed = Run-Joint $name $Kind $Runtime @('--output', $directory, '--resume', $snapshot) 'consumer'
    $consumerPath = Join-Path $directory 'consumer.json'; $consumer = Get-Content -LiteralPath $consumerPath -Raw | ConvertFrom-Json -Depth 100
    Check-Joint ($name + '-separate-pid128-receipts') ($resumed.processId -ne $main.processId -and $consumer.pid -eq $resumed.processId -and
        $consumer.producerPid -eq $main.processId -and $consumer.runtime -ceq $Runtime -and $consumer.mode -ceq 'consumer' -and
        $consumer.phase -ceq $Phase -and $consumer.ticks -eq 128 -and $consumer.startTick -eq $producer.startTick -and $consumer.endTick -eq $producer.endTick -and
        $consumer.inputSha256 -ceq (Hash-Joint $snapshot) -and $resumed.raw.resumeInputSha256 -ceq (Hash-Joint $snapshot) -and
        $consumer.finalSha256 -ceq (Hash-Joint (Join-Path $directory 'final.bin')))
    if ($Kind -ceq 'Session') { Check-Joint ($name + '-session-consumer-architecture') ($consumer.architecture -ceq 'X64') }
    $canonical = @('events.bin', 'final.bin', 'states.tsv'); $rawPaths = @($canonical)
    if ($Kind -ceq 'Session') { $rawPaths += @('partial.states.tsv', 'partial.events.bin', 'checks.tsv'); $canonical += @('partial.states.tsv', 'partial.events.bin') }
    RawShape-Joint $name $directory $rawPaths
    foreach ($file in $canonical) { Equal-Joint ($name + '-full-' + $file) (Join-Path $producerDirectory $file) (Join-Path $directory $file) }
    Ticks128-Joint $name $Kind (Join-Path $directory 'states.tsv') $producer.startTick $producer.endTick
    $taskResumes.Add([ordered]@{ kind = $Kind; runtime = $Runtime; phase = $Phase; producerPid = $main.processId
        consumerPid = $resumed.processId; startTick = $producer.startTick; endTick = $producer.endTick; ticks = 128; inputSha256 = Hash-Joint $snapshot
        parentReportSha256 = Hash-Joint (Join-Path $main.directory 'report.json'); executionContract = $resumed.raw.executionContract
        producerReportSha256 = Hash-Joint $producerPath; consumerReportSha256 = Hash-Joint $consumerPath })
}
function RawRuns-Joint($Runs = $taskRuns.Values) {
    foreach ($run in $Runs | Sort-Object { $_.name }) {
        if (-not (Test-Path -LiteralPath $run.directory -PathType Container)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $run.directory -File -Recurse | Sort-Object FullName) {
            if ($file.Extension -in @('.bin', '.tsv') -or $file.Name -in @('report.json', 'producer.json', 'consumer.json')) {
                FileRow-Joint $file.FullName $taskOutput
            }
        }
    }
}

try {
    Check-Joint 'windows-x64-host' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    foreach ($directory in @($taskRoot, $taskCache)) { Check-Joint ('preflight-directory-' + $directory) (Test-Path -LiteralPath $directory -PathType Container) }
    foreach ($path in @($taskDotnet, $taskProps, $taskNuget, $taskGlobal, (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj')) +
        @($taskProjects.Values) + @($taskProduction | ForEach-Object { Join-Path $taskRoot $_ }) +
        @($taskRequiredSpecs | ForEach-Object { Join-Path $taskRoot $_ })) {
        Check-Joint ('preflight-file-' + $path) (Test-Path -LiteralPath $path -PathType Leaf)
    }
    $dependencies = @(Dependencies-Joint)
    $expectedDependencies = @(
        'src/Engine.Core/Engine.Core.csproj', 'src/Engine.Contracts/Engine.Contracts.csproj',
        'src/Engine.Simulation/Engine.Simulation.csproj', 'src/Engine.Physics/Engine.Physics.csproj',
        'src/Engine.Physics.Session/Engine.Physics.Session.csproj',
        'tests/Engine.Physics.JointController.Probe/Engine.Physics.JointController.Probe.csproj',
        'tests/Engine.Physics.JointControllerSession.Probe/Engine.Physics.JointControllerSession.Probe.csproj'
    )
    $relativeDependencies = @($dependencies | ForEach-Object { [IO.Path]::GetRelativePath($taskRoot, $_).Replace('\', '/') })
    Check-Joint 'declared-seven-project-literal-closure' ($dependencies.Count -eq 7 -and
        @(Compare-Object $expectedDependencies $relativeDependencies -CaseSensitive).Count -eq 0)
    $taskSourcesBefore = @(Sources-Joint); $taskLocksBefore = @(Locks-Joint)
    Json-Joint (Join-Path $taskOutput 'sources-before.json') $taskSourcesBefore
    Json-Joint (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
    Json-Joint (Join-Path $taskOutput 'declared-project-dependencies-before.json') @(Dependencies-Joint)
    Json-Joint (Join-Path $taskOutput 'explicit-build-inputs.json') ([ordered]@{
        props = $taskProps; targets = $taskTargets; targetsExist = Test-Path -LiteralPath $taskTargets
        restoreConfigFile = $taskNuget; sdkSelectionGlobalJson = $taskGlobal; workingDirectory = $taskRoot; dotnet = $taskDotnet
        scope = 'Identical explicit imports in both private restore/build commands; existing shared locks remain untouched. Missing root targets stay explicitly selected and absent.'
    })
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'; $env:NUGET_PACKAGES = $taskCache
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $taskStage = 'private-offline-build'
    foreach ($kind in @('Numeric', 'Session')) {
        foreach ($runtime in @('CoreCLR', 'NativeAOT')) { $taskPrograms[$kind + '-' + $runtime] = Build-Joint $kind $runtime }
    }
    $taskProductsBefore = @(Products-Joint)
    Json-Joint (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    Check-Joint 'private-products-and-resolved-graphs-recorded' ($taskProductsBefore.Count -gt 0 -and
        @($taskProductsBefore | Where-Object { $_.path.EndsWith('project.assets.json', [StringComparison]::Ordinal) }).Count -ge 4)
    Guard-Joint 'after-build' -Products
    foreach ($kind in @('Numeric', 'Session')) {
        $taskStage = $kind + '-main-repeat-crossruntime'
        foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
            $name = $kind + '-' + $runtime
            $null = Run-Joint $name $kind $runtime @('--output', (Join-Path $taskOutput $name)) 'producer'
        }
        $repeatName = $kind + '-CoreCLR-repeat'
        $null = Run-Joint $repeatName $kind 'CoreCLR' @('--output', (Join-Path $taskOutput $repeatName)) 'producer'
        CompareRaw-Joint ($kind + '-crossruntime') $taskRuns[$kind + '-CoreCLR'].directory $taskRuns[$kind + '-NativeAOT'].directory
        CompareRaw-Joint ($kind + '-coreclr-repeat') $taskRuns[$kind + '-CoreCLR'].directory $taskRuns[$repeatName].directory
    }
    $producerRuns = @($taskRuns.Values)
    foreach ($main in $producerRuns) {
        foreach ($phase in @('pending', 'mixed')) { $null = ProducerReceipt-Joint $main $phase }
    }
    Check-Joint 'six-distinct-main-pids' (@($producerRuns.processId | Sort-Object -Unique).Count -eq 6)
    $taskStage = 'eight-separate-pid128-resumes'
    $producerRows = @(RawRuns-Joint $producerRuns)
    Json-Joint (Join-Path $taskOutput 'producer-raw-before-resumes.json') $producerRows
    foreach ($kind in @('Numeric', 'Session')) {
        foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
            foreach ($phase in @('pending', 'mixed')) { Resume-Joint $kind $runtime $phase }
        }
    }
    foreach ($kind in @('Numeric', 'Session')) {
        foreach ($phase in @('pending', 'mixed')) {
            CompareRaw-Joint ($kind + '-consumer-' + $phase + '-crossruntime') $taskRuns[$kind + '-CoreCLR-resume-' + $phase].directory $taskRuns[$kind + '-NativeAOT-resume-' + $phase].directory
        }
    }
    $producerRowsAfter = @(RawRuns-Joint $producerRuns)
    Json-Joint (Join-Path $taskOutput 'producer-raw-after-resumes.json') $producerRowsAfter
    Check-Joint 'accepted-producer-raw-remained-fixed' (@(Changes-Joint $producerRows $producerRowsAfter).Count -eq 0)
    Check-Joint 'new-eight-separate-pid128-suffixes' ($taskResumes.Count -eq 8 -and
        @($taskResumes.consumerPid | Sort-Object -Unique).Count -eq 8 -and
        @($taskResumes | Where-Object { $_.consumerPid -in $producerRuns.processId }).Count -eq 0)
    Check-Joint 'new-fourteen-passed-raw-reports' ($taskReports.Count -eq 14 -and
        @($taskReports | Where-Object { $_.status -cne 'passed' -or @($_.failures).Count -gt 0 }).Count -eq 0)
    $taskRawBefore = @(RawRuns-Joint); Json-Joint (Join-Path $taskOutput 'raw-before-final-guard.json') $taskRawBefore
    $taskStage = 'final-guards'; Guard-Joint 'complete' -Products
    $taskStage = 'complete'
} catch { $taskFailure = $_.Exception.ToString() }
# Preserve failed raw output and partial Build/receipt data. No retry, source copy, expectation
# rewrite, golden adoption, cleanup or automatic restore occurs in this acceptance helper.
try {
    $taskSourcesAfter = @(Sources-Joint); $taskLocksAfter = @(Locks-Joint); $taskProductsAfter = @(Products-Joint)
    $taskRawAfter = @(RawRuns-Joint)
    Json-Joint (Join-Path $taskOutput 'sources-after.json') $taskSourcesAfter
    Json-Joint (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
    Json-Joint (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
    Json-Joint (Join-Path $taskOutput 'raw-after.json') $taskRawAfter
    Json-Joint (Join-Path $taskOutput 'declared-project-dependencies-after.json') @(Dependencies-Joint)
    if ($taskSourcesBefore.Count -gt 0) { $taskSourceChanges = @(Changes-Joint $taskSourcesBefore $taskSourcesAfter) }
    if ($taskLocksBefore.Count -gt 0) { $taskLockChanges = @(Changes-Joint $taskLocksBefore $taskLocksAfter) }
    if ($taskProductsBefore.Count -gt 0) { $taskProductChanges = @(Changes-Joint $taskProductsBefore $taskProductsAfter) }
    if ($taskRawBefore.Count -gt 0) { $taskRawChanges = @(Changes-Joint $taskRawBefore $taskRawAfter) }
    if (@($taskSourceChanges + $taskLockChanges + $taskProductChanges + $taskRawChanges).Count -gt 0 -and -not $taskFailure) {
        $taskFailure = 'Declared source/project/tool, lock, private product/resolved graph or accepted raw input changed.'
    }
} catch { if (-not $taskFailure) { $taskFailure = $_.Exception.ToString() } }
[long]$taskComparedBytes = 0
foreach ($comparison in $taskComparisons) { if ($comparison.passed) { $taskComparedBytes += [long]$comparison.bytes } }
$taskFullCoverage = @{}
foreach ($kind in @('Numeric', 'Session')) {
    $mains = @($taskReports | Where-Object { $_.kind -ceq $kind -and $_.mode -ceq 'producer' })
    $taskFullCoverage[$kind] = -not $taskFailure -and $mains.Count -eq 3 -and
        @($mains | Where-Object { $_.status -cne 'passed' -or -not $_.coverageComplete -or
            @($_.coverageGaps).Count -gt 0 -or @($_.failures).Count -gt 0 }).Count -eq 0
}
Json-Joint (Join-Path $taskOutput 'report.json') ([ordered]@{
    schemaVersion = 1; status = $(if ($taskFailure) { 'failed' } else { 'passed' }); failure = $taskFailure; stage = $taskStage
    sourceRoot = $taskRoot; gpu = $false; projects = $taskProjects; contracts = $taskContracts; executionContract = $taskExecutionContract
    requiredSpecifications = $taskRequiredSpecs
    sourceCount = $taskSourcesBefore.Count; sourceChanges = $taskSourceChanges; sharedLockChanges = $taskLockChanges
    productCount = $taskProductsBefore.Count; productChanges = $taskProductChanges; rawChanges = $taskRawChanges
    checks = $taskChecks.ToArray(); commands = $taskCommands.ToArray(); builds = $taskBuilds.ToArray(); reports = $taskReports.ToArray()
    resumes = $taskResumes.ToArray(); comparisonCount = $taskComparisons.Count; comparedBytes = $taskComparedBytes; byteComparisons = $taskComparisons.ToArray()
    coverageComplete = $taskFullCoverage.Numeric -and $taskFullCoverage.Session
    fullNumericFixtureCoverage = $taskFullCoverage.Numeric; fullSessionFixtureCoverage = $taskFullCoverage.Session
    coverageGaps = $taskCoverageGaps.ToArray()
    rawRuns = $taskRawAfter
    scope = 'First scoped Windows x64 Joint18 numeric/Session acceptance. Numeric J01..J09, snapshot/ownership and pending/mixed continuation fixtures; Session DS01..DS15 and S01..S08. CoreCLR/NativeAOT mains and one CoreCLR repeat for each Probe; eight new distinct-PID128Tick pending/mixed suffixes across both Probes/runtimes. All bin/tsv path shapes and bytes are compared across runtime/repeat; each suffix matches its passed producer and same-PID local replay, with full owned/Physics/ECS saves and current poses/Joint definitions/lifetimes/diagnostics/cache/sleep/query/events. JSON PID/timing receipts are bound to actual launched processes, expected runtimes, input/final hashes, contract and execution contract. Source/project-reference closure/config/tool/Physics specifications and shared locks are re-enumerated; four private products and resolved package graphs are pinned before execution. Partial failure raw is retained. Numeric three exact-budget fixtures remain explicit gaps, so a passed scoped report is not full coverage. No Game/Lab/SDK/Console/GPU, rotating-rigid integration, old full-suite regression, latency/performance, other targets/ARM64, general ragdoll/G5/CI or formal checkpoint certification.'
})
if ($taskFailure) { Write-Error $taskFailure; exit 1 }
Write-Host ('Joint Controller verification passed: ' + $taskOutput)
