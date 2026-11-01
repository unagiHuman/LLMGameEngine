#Requires -Version 7.3
# OUTER preparation only. The root executor must finish old regressions, copy
# exact reviewed metadata/Probe bytes, then run this diagnostic in a fresh output.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceRoot,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ScopeManifest,
    [Parameter(Mandatory)][string]$DraftManifest
)
$ErrorActionPreference = 'Stop'
foreach ($taskPath in @($SourceRoot, $OutputDirectory, $ScopeManifest, $DraftManifest)) {
    if (-not [IO.Path]::IsPathFullyQualified($taskPath)) { throw 'All paths must be absolute.' }
}
$taskRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SourceRoot))
$taskOutput = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory))
$taskScopePath = [IO.Path]::GetFullPath($ScopeManifest)
$taskDraftPath = [IO.Path]::GetFullPath($DraftManifest)
$taskDraftRoot = Split-Path $taskDraftPath -Parent
$taskMetadataRoot = Join-Path $taskRoot 'eng/fixtures/physics-g5'
$taskAllowed = Join-Path $taskRoot 'artifacts'
if (-not $taskOutput.StartsWith($taskAllowed + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $taskOutput)) { throw 'Use a fresh output below SourceRoot/artifacts, preferably a short name.' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$taskHelperPath = [IO.Path]::GetFullPath($PSCommandPath)
$taskCanonicalHelperPath = Join-Path $taskRoot 'eng/verify-physics-g5-numeric.ps1'
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProps = Join-Path $taskRoot 'Directory.Build.props'
$taskTargets = Join-Path $taskRoot 'Directory.Build.targets'
$taskNuget = Join-Path $taskRoot 'NuGet.Config'
$taskGlobal = Join-Path $taskRoot 'global.json'
$taskCache = Join-Path $taskRoot '.cache/nuget/packages'
$taskProjects = [ordered]@{ Numeric = Join-Path $taskRoot 'tests/Engine.Physics.G5.Probe/Engine.Physics.G5.Probe.csproj' }
$taskBaseDirectories = @('src/Engine.Core', 'src/Engine.Physics', 'tests/Engine.Physics.G5.Probe')
$taskRequiredSpecs = @('spec/physics-dynamics-v1.md', 'spec/physics-dynamic-controller-v16.md',
    'spec/physics-yaw-carry-v17.md', 'spec/physics-joint-controller-v18.md', 'spec/physics-joint-ccd-v4.md')
$taskProfile = 'physics-g5-first-numeric-win-x64-single-v1-draft'
$taskContract = 'physics-g5-numeric-r-d16-y17-j18-fixed4seed-fullraw-checkpoint128-v1'
$taskManifestSha256 = 'b112d8009f2fa844f361b7f5ea8ee9799c004c0ea065367e421160f59d1cc07b'
$taskDraftManifestSha256 = '2fa32636a319a8d3fcd174cb85b3538988956048885ca4d9ba28275eb50ed5d6'
$taskExecutionContract = 'physics-dynamics-warm-joint-sphereccd-sub4-iter12-pos16-v1|physics-dynamics-capsule-compound-angularpose-coldwarm-fullsave-v2|physics-shape-private-iter12-final-omega16-substep-v2|physics-island-minid-sleep-tick64-wake-component-limitcache-atomic-v3|physics-kinematic-translation-target64-infinitemass-delta1over8-fixedq-pending-fullsave-v8|physics-layer1bit-mask32-disabled4560-trigger-tickend-pairs-enterstayexit-atomic-fullsave-v7|physics-contact-normal-angular-sub4-iter8-pos16-v0|physics-friction-disk2-rne-v1|physics-shape-gjk64-ca64-bisect32-guard1024-band4096-qnorm8-numericalpredicate-certifiedexit-v3|physics-dynamiccontroller-infinite-unitY-plane-support-horizontal-straighttarget-kinematicccd-primitive-explicitccd-fullsave-v16|physics-yawboxcarry-only-absolutetick-nlerp-forwardanchor-norm8-guard20-cylinder-fullsave-v17|physics-jointcontroller-infinite-unitY-plane-support-horizontal-straighttarget-primitive-explicitccd-ballhinge32-jointcontactclosure-fullsave-v18|controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1|controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5|physics-joint18-friction-jointnormal-batchschur32-cone64-alpha32-reset-counterlambda-relativework-atomic-v1|physics-jointccd-closure-schur32-contact32-toi12-motoronce-pospath4096-atomic-v4|physics-joint-ball-hinge-cordic-gauss-q32.32-v1|physics-shape-joint-nullspace-row32-ldl64-inv4096-fullprojection-commoncap025-q32.32-v2|physics-q32.32-rotation-rne-checked-v0|physics-q32.32-vector-rne-checked-v0|fix64-q32.32-rne-checked-v1-prototype'
$taskLanes = @('R', 'D16', 'Y17', 'J18')
$taskSeeds = @([uint32]1, [uint32]324508639, [uint32]610839777, [uint32]3237998081)
$taskCommandTimeoutMilliseconds = 30 * 60 * 1000 # Owned-command liveness only; no performance acceptance.
$taskChecks = [Collections.Generic.List[object]]::new()
$taskCommands = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskDiagnosticFailures = [Collections.Generic.List[object]]::new()
$taskRuns = @{}
$taskInputPaths = @(); $taskSourcesBefore = @(); $taskLocksBefore = @(); $taskProductsBefore = @(); $taskRawBefore = @()
$taskSourcesAfter = @(); $taskLocksAfter = @(); $taskProductsAfter = @(); $taskRawAfter = @()
$taskSourceChanges = @(); $taskLockChanges = @(); $taskProductChanges = @(); $taskRawChanges = @()
$taskFailure = $null; $taskStage = 'preflight'

function Hash-G5([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Json-G5([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 100) + "`n", $taskUtf8)
}

function Check-G5([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw $Name }
}

function FileRow-G5([string]$Path, [string]$InventoryRoot) {
    $full = [IO.Path]::GetFullPath($Path)
    $exists = Test-Path -LiteralPath $full -PathType Leaf
    [ordered]@{
        path = $(if ($full.StartsWith($InventoryRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            [IO.Path]::GetRelativePath($InventoryRoot, $full).Replace('\', '/')
        } else { $full })
        exists = $exists
        bytes = $(if ($exists) { (Get-Item -LiteralPath $full).Length } else { $null })
        sha256 = $(if ($exists) { Hash-G5 $full } else { $null })
    }
}

function Changes-G5($Before, $After) {
    $old = @($Before | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    $new = @($After | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    if ($old.Count -eq 0 -and $new.Count -eq 0) { return }
    if ($old.Count -eq 0 -or $new.Count -eq 0) { return [ordered]@{ before = $old; after = $new } }
    Compare-Object $old $new -CaseSensitive
}

function Dependencies-G5 {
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

function Directories-G5 {
    @($taskBaseDirectories + @(Dependencies-G5 | ForEach-Object {
        [IO.Path]::GetRelativePath($taskRoot, (Split-Path $_ -Parent)).Replace('\', '/')
    }) | Sort-Object -Unique)
}

function ReviewedInput-G5([string]$RelativePath) {
    # The unchanged reviewed ledger directly pins the six compiled test inputs.
    # Only README/scope live beside the canonical ledger; no duplicate source copy.
    if ($RelativePath.StartsWith('tests/', [StringComparison]::Ordinal)) { return [IO.Path]::GetFullPath($RelativePath, $taskRoot) }
    if ($RelativePath -cin @('README.md', 'scope-manifest.json')) { return [IO.Path]::GetFullPath($RelativePath, $taskMetadataRoot) }
    throw 'Unknown reviewed G5 input path.'
}

function Sources-G5 {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in @($taskProps, $taskTargets, $taskNuget, $taskGlobal, $taskDotnet, $taskHelperPath, $taskCanonicalHelperPath,
        (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj'), $taskScopePath, $taskDraftPath) + @($taskInputPaths)) { $null = $paths.Add([IO.Path]::GetFullPath($path)) }
    foreach ($path in $taskRequiredSpecs) { $null = $paths.Add((Join-Path $taskRoot $path)) }
    # Re-enumerate canonical metadata as well as the compiled input scopes, so
    # an added metadata/source/project file is visible without duplicate sources.
    foreach ($file in Get-ChildItem -LiteralPath $taskDraftRoot -File -Recurse) {
        if ($file.FullName -match '[\\/](bin|obj|\.engine)[\\/]') { continue }
        if ($file.Extension -in @('.cs', '.csproj', '.props', '.targets', '.json', '.md')) { $null = $paths.Add($file.FullName) }
    }
    # Re-enumerate the declared Physics specification namespace as well as code/project directories.
    # A newly added specification/source/import/lock must not become an unpinned dependency.
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'spec') -File -Filter 'physics*.md') {
        $null = $paths.Add($file.FullName)
    }
    foreach ($directory in @(Directories-G5)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse) {
            if ($file.FullName -match '[\\/](bin|obj|\.engine)[\\/]') { continue }
            if ($file.Extension -in @('.cs', '.csproj', '.props', '.targets', '.json') -or
                ($directory.StartsWith('tests/', [StringComparison]::Ordinal) -and $file.Extension -eq '.md')) {
                $null = $paths.Add($file.FullName)
            }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-G5 $path $taskRoot }
}

function Locks-G5 {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($directory in @(@(Directories-G5) + 'eng/WindowsSdk' | Sort-Object -Unique)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse -Filter 'packages*.lock.json') {
            if ($file.FullName -notmatch '[\\/](bin|obj|\.engine)[\\/]') { $null = $paths.Add($file.FullName) }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-G5 $path $taskRoot }
}

function Products-G5 {
    # Only the two private output roots and their resolved package graphs are owned here.
    foreach ($build in $taskBuilds) {
        if (Test-Path -LiteralPath $build.products -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.products -File -Recurse | Sort-Object FullName) {
                FileRow-G5 $file.FullName $taskOutput
            }
        }
        if (Test-Path -LiteralPath $build.artifacts -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.artifacts -File -Recurse | Sort-Object FullName) {
                if ($file.Name -ceq 'project.assets.json' -or $file.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                    FileRow-G5 $file.FullName $taskOutput
                }
            }
        }
    }
}

function Guard-G5([string]$Name, [switch]$Products) {
    $sources = @(Sources-G5); $locks = @(Locks-G5)
    Json-G5 (Join-Path $taskOutput ($Name + '-sources.json')) $sources
    Json-G5 (Join-Path $taskOutput ($Name + '-locks.json')) $locks
    Check-G5 ($Name + '-source-project-tool-shape-fixed') (@(Changes-G5 $taskSourcesBefore $sources).Count -eq 0)
    Check-G5 ($Name + '-shared-lock-shape-fixed') (@(Changes-G5 $taskLocksBefore $locks).Count -eq 0)
    if ($Products) {
        Check-G5 ($Name + '-private-products-resolved-graphs-fixed') (@(Changes-G5 $taskProductsBefore @(Products-G5)).Count -eq 0)
    }
}

function Invoke-G5([string]$Name, [string]$Executable, [string[]]$Arguments,
    [int]$DeadlineMilliseconds = $taskCommandTimeoutMilliseconds) {
    Write-Host ('Running G5 numeric ' + $Name)
    $info = [Diagnostics.ProcessStartInfo]::new($Executable)
    $info.WorkingDirectory = $taskRoot; $info.UseShellExecute = $false; $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new(); $process.StartInfo = $info
    $watch = [Diagnostics.Stopwatch]::StartNew(); $actualPid = $null; $code = $null; $failure = $null; $contents = ''; $timedOut = $false
    try {
        if (-not $process.Start()) { throw 'Process start failed.' }
        $actualPid = $process.Id
        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($DeadlineMilliseconds)) {
            $timedOut = $true; $failure = 'Owned command exceeded its liveness deadline; partial evidence is retained.'
            $process.Kill($true)
            if (-not $process.WaitForExit(10000)) { throw 'Owned command did not exit after its process-tree kill.' }
        }
        $code = $process.ExitCode
        if (-not $stdout.Wait(10000) -or -not $stderr.Wait(10000)) { throw 'Owned command output pipes did not complete after exit.' }
        $contents = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
    } catch {
        $failure = $(if ($failure) { $failure + "`n" + $_.Exception.ToString() } else { $_.Exception.ToString() })
        try {
            if ($null -ne $actualPid -and -not $process.HasExited) {
                $process.Kill($true)
                if ($process.WaitForExit(10000)) { $code = $process.ExitCode }
                else { $failure += "`nOwned command did not exit during exception cleanup." }
            }
        } catch { $failure += "`n" + $_.Exception.ToString() }
    }
    finally { $watch.Stop(); $process.Dispose() }
    if ($failure) { $contents += "`n" + $failure }
    $log = Join-Path $taskOutput ($Name + '.log'); [IO.File]::WriteAllText($log, $contents, $taskUtf8)
    $entry = [ordered]@{ name = $Name; processId = $actualPid; executable = $Executable
        executableSha256 = $(if (Test-Path -LiteralPath $Executable -PathType Leaf) { Hash-G5 $Executable } else { $null })
        arguments = $Arguments; exitCode = $code; failure = $failure; timedOut = $timedOut
        executionDeadlineMilliseconds = $DeadlineMilliseconds; elapsedMilliseconds = $watch.Elapsed.TotalMilliseconds
        log = [IO.Path]::GetRelativePath($taskOutput, $log).Replace('\', '/'); logSha256 = Hash-G5 $log }
    $taskCommands.Add($entry)
    return $entry
}

function Raw-G5([string]$Directory) {
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse | Sort-Object FullName) {
        if ($file.Extension -in @('.bin', '.tsv')) { FileRow-G5 $file.FullName $Directory }
    }
}

function RawShape-G5([string]$Name, [string]$Directory, [string[]]$Paths) {
    $actual = @(Raw-G5 $Directory | ForEach-Object { $_.path })
    Check-G5 ($Name + '-full-raw-shape') ($Paths.Count -eq $actual.Count -and
        @(Compare-Object @($Paths | Sort-Object -CaseSensitive) @($actual | Sort-Object -CaseSensitive) -CaseSensitive).Count -eq 0)
}

function RawRuns-G5($Runs = $taskRuns.Values) {
    foreach ($run in $Runs | Sort-Object { $_.name }) {
        if (-not (Test-Path -LiteralPath $run.directory -PathType Container)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $run.directory -File -Recurse | Sort-Object FullName) {
            if ($file.Extension -in @('.bin', '.tsv') -or $file.Name -in @('report.json', 'producer.json', 'consumer.json', 'step-performance.jsonl')) {
                FileRow-G5 $file.FullName $taskOutput
            }
        }
    }
}

function HashBytes-G5([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function Build-Smoke {
    Guard-G5 'before-private-build'
    # Keep private artifact/product root names short. Existing shared locks stay fixed.
    $artifacts = Join-Path $taskOutput 'a'; $products = Join-Path $taskOutput 'b'
    $taskBuilds.Add([ordered]@{ name = 'CoreCLR'; kind = 'Numeric'; runtime = 'CoreCLR'; project = $taskProjects.Numeric
        artifacts = $artifacts; products = $products })
    $properties = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false',
        ('-p:NuGetLockFilePath=' + (Join-Path $artifacts 'unused.lock.json')), '-p:NuGetAudit=false',
        '-p:EnableGameDevelopment=true', '-p:PublishAot=false', ('-p:DirectoryBuildPropsPath=' + $taskProps),
        ('-p:DirectoryBuildTargetsPath=' + $taskTargets), ('-p:RestoreConfigFile=' + $taskNuget),
        '-p:UseSharedCompilation=false', '-p:BuildInParallel=false', '-nodeReuse:false', '-m:1')
    $common = @($taskProjects.Numeric, '-r', 'win-x64', '--artifacts-path', $artifacts) + $properties
    $restore = Invoke-G5 'restore-core' $taskDotnet (@('restore') + $common + @('--source', $taskCache))
    Guard-G5 'after-private-restore'
    Check-G5 'private-restore-exit-zero' ($restore.exitCode -eq 0 -and $null -eq $restore.failure)
    $build = Invoke-G5 'build-core' $taskDotnet (@('build') + $common + @('-c', 'Release', '--no-restore', '-o', $products))
    Guard-G5 'after-private-build'
    Check-G5 'private-core-build-exit-zero' ($build.exitCode -eq 0 -and $null -eq $build.failure)
    $program = Join-Path $products 'Engine.Physics.G5.Probe.dll'
    Check-G5 'private-core-product-exists' (Test-Path -LiteralPath $program -PathType Leaf)
    return $program
}
function Run-Smoke([string]$Lane, [uint32]$Seed, [string]$Program) {
    $name = $Lane + '-' + $Seed.ToString('x8', [Globalization.CultureInfo]::InvariantCulture)
    Guard-G5 ($name + '-start') -Products
    $directory = Join-Path $taskOutput $name
    $record = [ordered]@{ name = $name; lane = $Lane; seed = $Seed; ticks = 32; directory = $directory
        processId = $null; runtime = 'CoreCLR'; passed = $false; failure = $null; reportSha256 = $null; raw = $null }
    $taskRuns[$name] = $record # Register failed prefixes before launch.
    $command = Invoke-G5 $name $taskDotnet @($Program, '--output', $directory, '--matrix-root', $taskOutput,
        '--manifest', $taskScopePath, '--lane', $Lane, '--seed', $Seed.ToString([Globalization.CultureInfo]::InvariantCulture), '--ticks', '32')
    $record.processId = $command.processId
    # Source/product changes stop the entire smoke; only numeric diagnostic failures continue.
    Guard-G5 ($name + '-end') -Products
    try {
        $reportPath = Join-Path $directory 'report.json'
        Check-G5 ($name + '-raw-report-exists') (Test-Path -LiteralPath $reportPath -PathType Leaf)
        $bytes = [IO.File]::ReadAllBytes($reportPath); $raw = $taskUtf8.GetString($bytes) | ConvertFrom-Json -Depth 100
        $record.raw = $raw; $record.reportSha256 = HashBytes-G5 $bytes
        $taskReports.Add([ordered]@{ name = $name; lane = $Lane; seed = $Seed; actualPid = $command.processId; status = $raw.status
            failures = $raw.failures; checks = @($raw.checks).Count; reportSha256 = $record.reportSha256; originalReport = $raw })
        Check-G5 ($name + '-actual-os-exit-zero') ($command.exitCode -eq 0 -and $null -eq $command.failure)
        Check-G5 ($name + '-passed-diagnostic-pid-runtime-contract') ($raw.schemaVersion -eq 1 -and $raw.status -ceq 'passed' -and
            $raw.mode -ceq 'producer' -and $raw.selectedCase -ceq $Lane -and $raw.processId -eq $command.processId -and
            $raw.runtime -ceq 'CoreCLR' -and $raw.architecture -ceq 'X64' -and $raw.profile -ceq $taskProfile -and
            $raw.contract -ceq $taskContract -and $raw.executionContract -ceq $taskExecutionContract -and
            $raw.manifestSha256 -ceq $taskManifestSha256 -and $null -eq $raw.resumeInputSha256 -and
            @($raw.failures).Count -eq 0 -and $raw.checks -is [array] -and @($raw.checks).Count -gt 0 -and
            @($raw.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed -or $_.name -isnot [string] }).Count -eq 0)
        Check-G5 ($name + '-exact-one-fixed-seed-32Ticks') (@($raw.lanes).Count -eq 1 -and
            $raw.lanes[0].lane -ceq $Lane -and $raw.lanes[0].seed -eq $Seed -and $raw.lanes[0].plannedTicks -eq 32 -and
            $raw.lanes[0].completedTicks -eq 32 -and $raw.lanes[0].completed -is [bool] -and $raw.lanes[0].completed)
        foreach ($flag in @('numericCoverageComplete', 'localDeterminismPassed', 'residualAndGeometricStabilityPassed', 'numericPerformancePassed', 'g5Certificate')) {
            Check-G5 ($name + '-no-certified-' + $flag) ($raw.$flag -is [bool] -and -not $raw.$flag)
        }
        Check-G5 ($name + '-unmeasured-formal-matrix-kernel') ($raw.kernelPerformanceStatus -ceq 'unmeasured' -and
            $raw.matrixDeterminismStatus -ceq 'unmeasured-until-independent-3producer-and-distinctPID-helper')
        $paths = @('events.bin', 'final.bin', 'initial.bin', 'snapshots.bin', 'states.tsv') | ForEach-Object { $name + '/' + $_ }
        RawShape-G5 $name $directory $paths
        $rows = @([IO.File]::ReadLines((Join-Path $directory ($name + '/states.tsv'))))
        Check-G5 ($name + '-32-actual-raw-index-rows') ($rows.Count -eq 32)
        for ($i = 0; $i -lt $rows.Count; $i++) {
            $fields = $rows[$i].Split("`t")
            Check-G5 ($name + '-actual-raw-index-tick-' + ($i + 1)) ($fields.Count -ge 4 -and $fields[0] -ceq $Lane -and
                $fields[1] -ceq $Seed.ToString([Globalization.CultureInfo]::InvariantCulture) -and
                $fields[2] -ceq ($i + 1).ToString([Globalization.CultureInfo]::InvariantCulture) -and $fields[3] -cmatch '^[0-9a-f]{64}$')
        }
        $record.passed = $true
    } catch {
        $record.failure = $_.Exception.ToString()
        $taskDiagnosticFailures.Add([ordered]@{ name = $name; lane = $Lane; seed = $Seed; processId = $command.processId; failure = $record.failure })
    }
}

try {
    Check-G5 'windows-x64-host' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    Check-G5 'canonical-metadata-parameters' ($taskDraftRoot -ieq $taskMetadataRoot -and
        $taskScopePath -ieq (Join-Path $taskMetadataRoot 'scope-manifest.json') -and
        $taskDraftPath -ieq (Join-Path $taskMetadataRoot 'draft-manifest.json'))
    foreach ($directory in @($taskRoot, $taskCache, $taskMetadataRoot)) { Check-G5 ('preflight-directory-' + $directory) (Test-Path -LiteralPath $directory -PathType Container) }
    foreach ($path in @($taskDotnet, $taskProps, $taskNuget, $taskGlobal, $taskCanonicalHelperPath, $taskScopePath, $taskDraftPath,
        (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj')) + @($taskProjects.Values) +
        @($taskRequiredSpecs | ForEach-Object { Join-Path $taskRoot $_ })) {
        Check-G5 ('preflight-file-' + $path) (Test-Path -LiteralPath $path -PathType Leaf)
    }
    Check-G5 'reviewed-fixed-manifest-bytes' ((Hash-G5 $taskScopePath) -ceq $taskManifestSha256)
    Check-G5 'reviewed-eight-input-ledger-bytes' ((Hash-G5 $taskDraftPath) -ceq $taskDraftManifestSha256)
    $draft = Get-Content -LiteralPath $taskDraftPath -Raw | ConvertFrom-Json -Depth 30
    $expectedInputs = @('README.md', 'scope-manifest.json', 'tests/Engine.Physics.G5.Probe/Engine.Physics.G5.Probe.csproj',
        'tests/Engine.Physics.G5.Probe/Fixtures.cs', 'tests/Engine.Physics.G5.Probe/Oracles.cs',
        'tests/Engine.Physics.G5.Probe/Performance.cs', 'tests/Engine.Physics.G5.Probe/Program.cs', 'tests/Engine.Physics.G5.Probe/Raw.cs')
    Check-G5 'reviewed-exact-eight-row-shape' ($draft.schemaVersion -eq 1 -and $draft.profile -ceq $taskProfile -and
        $draft.scopeManifestSha256 -ceq $taskManifestSha256 -and @($draft.files).Count -eq 8 -and
        @(Compare-Object $expectedInputs @($draft.files | ForEach-Object { $_.path }) -CaseSensitive).Count -eq 0)
    $inputs = [Collections.Generic.List[string]]::new()
    foreach ($row in $draft.files) {
        $candidate = ReviewedInput-G5 $row.path
        Check-G5 ('reviewed-input-within-source-root-' + $row.path) ($candidate.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))
        Check-G5 ('reviewed-input-bytes-' + $row.path) ((Test-Path -LiteralPath $candidate -PathType Leaf) -and
            (Get-Item -LiteralPath $candidate).Length -eq $row.bytes -and (Hash-G5 $candidate) -ceq $row.sha256)
        $inputs.Add($candidate)
    }
    $taskInputPaths = $inputs.ToArray()
    $dependencies = @(Dependencies-G5)
    $expectedDependencies = @('src/Engine.Core/Engine.Core.csproj', 'src/Engine.Physics/Engine.Physics.csproj', 'tests/Engine.Physics.G5.Probe/Engine.Physics.G5.Probe.csproj')
    $relative = @($dependencies | ForEach-Object { [IO.Path]::GetRelativePath($taskRoot, $_).Replace('\', '/') })
    Check-G5 'literal-three-project-closure' ($dependencies.Count -eq 3 -and @(Compare-Object $expectedDependencies $relative -CaseSensitive).Count -eq 0)
    foreach ($project in $dependencies) {
        [xml]$xml = [IO.File]::ReadAllText($project)
        Check-G5 ('no-undeclared-project-import-' + $project) ($xml.SelectNodes('//Import').Count -eq 0 -and [string]$xml.Project.Sdk -ceq 'Microsoft.NET.Sdk')
    }
    $taskSourcesBefore = @(Sources-G5); $taskLocksBefore = @(Locks-G5)
    Json-G5 (Join-Path $taskOutput 'sources-before.json') $taskSourcesBefore
    Json-G5 (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
    Json-G5 (Join-Path $taskOutput 'reviewed-input-locations.json') ([ordered]@{ metadataRoot = $taskMetadataRoot; compiledSourceRoot = $taskRoot
        manifestSha256 = $taskManifestSha256; draftManifestSha256 = $taskDraftManifestSha256; rows = $draft.files; resolvedInputs = $taskInputPaths
        duplicateSourceCopiesRequired = $false })
    Json-G5 (Join-Path $taskOutput 'explicit-build-inputs.json') ([ordered]@{ props = $taskProps; targets = $taskTargets
        targetsExist = Test-Path -LiteralPath $taskTargets; restoreConfigFile = $taskNuget; globalJson = $taskGlobal; dotnet = $taskDotnet
        packageSupply = $taskCache; packageSupplyFreshCloneCertified = $false; privateArtifacts = 'a'; privateProducts = 'b'; privateCliHome = 'h'
        scope = 'CoreCLR only; explicit root imports; absent targets stay absent; existing shared locks remain immutable. No GPU/environment side commands and no fresh-clone package certification.' })
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME = Join-Path $taskOutput 'h'; $env:NUGET_PACKAGES = $taskCache
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    $taskStage = 'private-core-build'; $program = Build-Smoke
    $taskProductsBefore = @(Products-G5); Json-G5 (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    Check-G5 'private-products-resolved-package-graph-recorded' ($taskProductsBefore.Count -gt 0 -and
        @($taskProductsBefore | Where-Object { $_.path.EndsWith('project.assets.json', [StringComparison]::Ordinal) }).Count -ge 1)
    Guard-G5 'after-build' -Products
    $taskStage = '16-fresh-child-diagnostics'
    foreach ($lane in $taskLanes) { foreach ($seed in $taskSeeds) { Run-Smoke $lane $seed $program } }
    Check-G5 '16-real-distinct-child-pids' ($taskRuns.Count -eq 16 -and @($taskRuns.Values.processId | Sort-Object -Unique).Count -eq 16 -and
        @($taskRuns.Values | Where-Object { $null -eq $_.processId }).Count -eq 0)
    $taskRawBefore = @(RawRuns-G5); Json-G5 (Join-Path $taskOutput 'raw-before-final-guard.json') $taskRawBefore
    $taskStage = 'final-guards'; Guard-G5 'complete' -Products
    foreach ($run in $taskRuns.Values) {
        if ($null -ne $run.reportSha256) { Check-G5 ($run.name + '-original-report-remained-fixed') ((Hash-G5 (Join-Path $run.directory 'report.json')) -ceq $run.reportSha256) }
    }
    $taskStage = 'complete'
} catch { $taskFailure = $_.Exception.ToString() }
# Include failed Build/diagnostic prefixes, even if report creation never completed.
try {
    $taskSourcesAfter = @(Sources-G5); $taskLocksAfter = @(Locks-G5); $taskProductsAfter = @(Products-G5); $taskRawAfter = @(RawRuns-G5)
    $taskSourceChanges = $(if ($taskSourcesBefore.Count -gt 0) { @(Changes-G5 $taskSourcesBefore $taskSourcesAfter) } else { @() })
    $taskLockChanges = $(if ($taskSourcesBefore.Count -gt 0) { @(Changes-G5 $taskLocksBefore $taskLocksAfter) } else { @() })
    $taskProductChanges = $(if ($taskProductsBefore.Count -gt 0) { @(Changes-G5 $taskProductsBefore $taskProductsAfter) } else { @() })
    $taskRawChanges = $(if ($taskRawBefore.Count -gt 0) { @(Changes-G5 $taskRawBefore $taskRawAfter) } else { @() })
    Json-G5 (Join-Path $taskOutput 'sources-after.json') $taskSourcesAfter
    Json-G5 (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
    Json-G5 (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
    Json-G5 (Join-Path $taskOutput 'raw-after.json') $taskRawAfter
    Check-G5 'final-source-lock-products-raw-fixed' ($taskSourceChanges.Count -eq 0 -and $taskLockChanges.Count -eq 0 -and
        @($taskProductChanges).Count -eq 0 -and @($taskRawChanges).Count -eq 0)
} catch { $taskFailure = $(if ($taskFailure) { $taskFailure + "`n" + $_.Exception.ToString() } else { $_.Exception.ToString() }) }
$diagnosticsPassed = -not $taskFailure -and $taskStage -ceq 'complete' -and $taskRuns.Count -eq 16 -and $taskReports.Count -eq 16 -and
    $taskDiagnosticFailures.Count -eq 0 -and @($taskRuns.Values | Where-Object { -not $_.passed }).Count -eq 0
Json-G5 (Join-Path $taskOutput 'report.json') ([ordered]@{ schemaVersion = 1; status = $(if ($diagnosticsPassed) { 'passed' } else { 'failed' })
    stage = $taskStage; failure = $taskFailure; diagnosticFailures = $taskDiagnosticFailures.ToArray(); diagnosticsAllPassed = $diagnosticsPassed
    sourceRoot = $taskRoot; profile = $taskProfile; contract = $taskContract; executionContract = $taskExecutionContract
    manifestSha256 = $taskManifestSha256; draftManifestSha256 = $taskDraftManifestSha256; runtime = 'CoreCLR'; plannedChildRuns = 16; ticksPerRun = 32
    g5Certificate = $false; numericCoverageComplete = $false; matrixDeterminismPassed = $false; numericPerformancePassed = $false
    numericBudgetPassed = $false; performanceEnvironmentQualified = $false; fullG5ScopeCoverage = $false
    performanceStatus = 'unmeasured-diagnostic-only'; newPidCheckpointResumeStatus = 'not-executed'; nativeAotStatus = 'not-executed'
    checks = $taskChecks.ToArray(); commands = $taskCommands.ToArray(); builds = $taskBuilds.ToArray(); reports = $taskReports.ToArray()
    diagnosticRuns = @($taskRuns.Values | Sort-Object name); sourceChanges = $taskSourceChanges; sharedLockChanges = $taskLockChanges
    productChanges = $taskProductChanges; rawChanges = $taskRawChanges; rawRuns = $taskRawAfter
    scope = 'CoreCLR diagnostic only: exact reviewed eight-input ledger, canonical metadata and six compiled sources, private offline Build and four frozen lanes/four frozen seeds at32Tick in sixteen fresh actual child processes. Probe numeric/canonical/oracle checks and32raw index rows are required. Fixed source/dependency/import/config/spec/tool/shared-lock/product/resolved-graph guards remain. Failed prefixes retained; numeric diagnostic failures continue the other fixed cases unless an infrastructure/source/product guard stops execution. No Runtime/repeat matrix, checkpoint resume, long stability, CPU environment, performance or G5 certification; fixtures/oracles/thresholds/goldens unchanged.' })
if (-not $diagnosticsPassed) { Write-Error $(if ($taskFailure) { $taskFailure } else { 'One or more fixed32Tick diagnostics failed; original raw/report retained.' }); exit 1 }
Write-Host ('All sixteen CoreCLR32Tick diagnostics passed; no G5/performance certification: ' + $taskOutput)
