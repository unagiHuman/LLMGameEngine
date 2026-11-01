#Requires -Version 7.3
# Preparation draft. Do not invoke until the reviewed production and Yaw Probe project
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
    Yaw = Join-Path $taskRoot 'tests/Engine.Physics.YawCarry.Probe/Engine.Physics.YawCarry.Probe.csproj'
}
$taskContracts = [ordered]@{
    Yaw = 'physics-yawboxcarry-only-absolutetick-nlerp-forwardanchor-norm8-guard20-cylinder-fullsave-v17'
}
$taskProduction = @(
    'src/Engine.Physics/YawBoxCarryWorld.cs',
    'src/Engine.Physics/YawBoxCarrySnapshot.cs'
)
$taskBaseDirectories = @('src/Engine.Core', 'src/Engine.Physics')
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskPrograms = @{}; $taskRuns = @{}
$taskSourcesBefore = @(); $taskLocksBefore = @(); $taskProductsBefore = @(); $taskRawBefore = @()
$taskSourcesAfter = @(); $taskLocksAfter = @(); $taskProductsAfter = @(); $taskRawAfter = @()
$taskSourceChanges = @(); $taskLockChanges = @(); $taskProductChanges = @(); $taskRawChanges = @()
$taskFailure = $null; $taskStage = 'preflight'

function Hash-Yaw([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Json-Yaw([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 100) + "`n", $taskUtf8)
}
function Check-Yaw([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw $Name }
}
function FileRow-Yaw([string]$Path, [string]$InventoryRoot) {
    $full = [IO.Path]::GetFullPath($Path)
    $exists = Test-Path -LiteralPath $full -PathType Leaf
    [ordered]@{
        path = $(if ($full.StartsWith($InventoryRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            [IO.Path]::GetRelativePath($InventoryRoot, $full).Replace('\', '/')
        } else { $full })
        exists = $exists
        bytes = $(if ($exists) { (Get-Item -LiteralPath $full).Length } else { $null })
        sha256 = $(if ($exists) { Hash-Yaw $full } else { $null })
    }
}
function Changes-Yaw($Before, $After) {
    $old = @($Before | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    $new = @($After | ForEach-Object { $_.path + ':' + $_.exists + ':' + $_.bytes + ':' + $_.sha256 } | Sort-Object -CaseSensitive)
    if ($old.Count -eq 0 -and $new.Count -eq 0) { return }
    if ($old.Count -eq 0 -or $new.Count -eq 0) { return [ordered]@{ before = $old; after = $new } }
    Compare-Object $old $new -CaseSensitive
}
function Dependencies-Yaw {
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
function Directories-Yaw {
    @($taskBaseDirectories + @(Dependencies-Yaw | ForEach-Object {
        [IO.Path]::GetRelativePath($taskRoot, (Split-Path $_ -Parent)).Replace('\', '/')
    }) | Sort-Object -Unique)
}
function Sources-Yaw {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in @($taskProps, $taskTargets, $taskNuget, $taskGlobal, $taskDotnet, $taskHelperPath,
        (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj'))) { $null = $paths.Add([IO.Path]::GetFullPath($path)) }
    foreach ($directory in @(Directories-Yaw)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse) {
            if ($file.FullName -match '[\\/](bin|obj|\.engine)[\\/]') { continue }
            if ($file.Extension -in @('.cs', '.csproj', '.props', '.targets', '.json') -or
                ($directory.StartsWith('tests/', [StringComparison]::Ordinal) -and $file.Extension -eq '.md')) {
                $null = $paths.Add($file.FullName)
            }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-Yaw $path $taskRoot }
}
function Locks-Yaw {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($directory in @(@(Directories-Yaw) + 'eng/WindowsSdk' | Sort-Object -Unique)) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot $directory) -File -Recurse -Filter 'packages*.lock.json') {
            if ($file.FullName -notmatch '[\\/](bin|obj|\.engine)[\\/]') { $null = $paths.Add($file.FullName) }
        }
    }
    foreach ($path in @($paths | Sort-Object -CaseSensitive)) { FileRow-Yaw $path $taskRoot }
}
function Products-Yaw {
    # Only the two private output roots and their resolved package graphs are owned here.
    foreach ($build in $taskBuilds) {
        if (Test-Path -LiteralPath $build.products -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.products -File -Recurse | Sort-Object FullName) {
                FileRow-Yaw $file.FullName $taskOutput
            }
        }
        if (Test-Path -LiteralPath $build.artifacts -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $build.artifacts -File -Recurse | Sort-Object FullName) {
                if ($file.Name -ceq 'project.assets.json' -or $file.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                    FileRow-Yaw $file.FullName $taskOutput
                }
            }
        }
    }
}
function Guard-Yaw([string]$Name, [switch]$Products) {
    $sources = @(Sources-Yaw); $locks = @(Locks-Yaw)
    Json-Yaw (Join-Path $taskOutput ($Name + '-sources.json')) $sources
    Json-Yaw (Join-Path $taskOutput ($Name + '-locks.json')) $locks
    Check-Yaw ($Name + '-source-project-tool-shape-fixed') (@(Changes-Yaw $taskSourcesBefore $sources).Count -eq 0)
    Check-Yaw ($Name + '-shared-lock-shape-fixed') (@(Changes-Yaw $taskLocksBefore $locks).Count -eq 0)
    if ($Products) {
        Check-Yaw ($Name + '-private-products-resolved-graphs-fixed') (@(Changes-Yaw $taskProductsBefore @(Products-Yaw)).Count -eq 0)
    }
}
function Invoke-Yaw([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running yaw carry ' + $Name)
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
        executableSha256 = $(if (Test-Path -LiteralPath $Executable -PathType Leaf) { Hash-Yaw $Executable } else { $null })
        arguments = $Arguments; exitCode = $code; failure = $failure; timedOut = $timedOut
        executionDeadlineMilliseconds = $taskCommandTimeoutMilliseconds; elapsedMilliseconds = $watch.Elapsed.TotalMilliseconds
        log = [IO.Path]::GetRelativePath($taskOutput, $log).Replace('\', '/'); logSha256 = Hash-Yaw $log }
    $taskCommands.Add($entry)
    return $entry
}
function Build-Yaw([string]$Kind, [string]$Runtime) {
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
    $restore = Invoke-Yaw ('restore-' + $label) $taskDotnet (@('restore') + $common + @('--source', $taskCache))
    Check-Yaw ('restore-' + $label + '-exit-zero') ($restore.exitCode -eq 0 -and $null -eq $restore.failure)
    $build = Invoke-Yaw ('build-' + $label) $taskDotnet (@($(if ($native) { 'publish' } else { 'build' })) + $common +
        @('-c', 'Release', '--no-restore', '-o', $products))
    Check-Yaw ('build-' + $label + '-exit-zero') ($build.exitCode -eq 0 -and $null -eq $build.failure)
    $program = Join-Path $products ([IO.Path]::GetFileNameWithoutExtension($taskProjects[$Kind]) + $(if ($native) { '.exe' } else { '.dll' }))
    Check-Yaw ($label + '-product-exists') (Test-Path -LiteralPath $program -PathType Leaf)
    return $program
}
function Run-Yaw([string]$Name, [string]$Kind, [string]$Runtime, [string[]]$Arguments, [string]$Mode) {
    Guard-Yaw ($Name + '-start') -Products
    $program = $taskPrograms[$Kind + '-' + $Runtime]
    $executable = $(if ($Runtime -ceq 'CoreCLR') { $taskDotnet } else { $program })
    $commandArgs = $(if ($Runtime -ceq 'CoreCLR') { @($program) + $Arguments } else { $Arguments })
    $directory = Join-Path $taskOutput $Name; $reportPath = Join-Path $directory 'report.json'
    $record = [ordered]@{ name = $Name; kind = $Kind; runtime = $Runtime; processId = $null
        directory = $directory; raw = $null; program = $program; programSha256 = Hash-Yaw $program }
    $taskRuns[$Name] = $record
    $command = Invoke-Yaw $Name $executable $commandArgs
    $record.processId = $command.processId
    # Retain failed raw reports before stopping; never turn a failed case into an accepted baseline.
    if (Test-Path -LiteralPath $reportPath -PathType Leaf) {
        $raw = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json -Depth 100
        $record.raw = $raw
        $count = $(if ($raw.checks -is [array]) { @($raw.checks).Count } else { [int]$raw.checks })
        $taskReports.Add([ordered]@{ name = $Name; kind = $Kind; runtime = $Runtime; processId = $raw.processId
            status = $raw.status; mode = $Mode; checks = $count; failures = $raw.failures
            report = [IO.Path]::GetRelativePath($taskOutput, $reportPath).Replace('\', '/'); reportSha256 = Hash-Yaw $reportPath })
    } else { Check-Yaw ($Name + '-raw-report-exists') $false }
    Check-Yaw ($Name + '-os-exit-zero') ($command.exitCode -eq 0 -and $null -eq $command.failure)
    Check-Yaw ($Name + '-raw-success-identity') ($raw.status -ceq 'passed' -and $raw.runtime -ceq $Runtime -and
        $raw.processId -eq $command.processId -and $raw.contract -ceq $taskContracts[$Kind] -and
        @($raw.failures).Count -eq 0 -and $null -eq $raw.failure -and $count -gt 0)
    Check-Yaw ($Name + '-yaw-all-checks-mode') ($Kind -ceq 'Yaw' -and $raw.mode -ceq $Mode -and $null -eq $raw.selectedCase -and
        $raw.architecture -ceq 'X64' -and $raw.checks -is [array] -and
        @($raw.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -eq 0)
    if ($Mode -ceq 'producer') {
        Check-Yaw ($Name + '-producer-no-resume-input') ($null -eq $raw.resumeInputSha256)
        foreach ($caseName in @('identity', 'quarter', 'sampler', 'schedule', 'boundaries', 'orbit', 'ownership', 'snapshot', 'resume')) {
            # The public case selector is plural; the fixed raw fixture names
            # use singular "boundary-". Keep the named case gate unchanged.
            $casePrefix = $(if ($caseName -ceq 'boundaries') { 'boundary' } else { $caseName })
            Check-Yaw ($Name + '-case-' + $caseName + '-executed') (@($raw.checks | Where-Object {
                $_.name.StartsWith($casePrefix + '-', [StringComparison]::Ordinal)
            }).Count -gt 0)
        }
    }
    return $record
}
function Raw-Yaw([string]$Directory) {
    # Every canonical raw file is compared. Clock/PID/resource receipts stay in JSON.
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse | Sort-Object FullName) {
        if ($file.Extension -in @('.bin', '.tsv')) { FileRow-Yaw $file.FullName $Directory }
    }
}
function Equal-Yaw([string]$Name, [string]$Expected, [string]$Actual) {
    $a = [IO.File]::ReadAllBytes($Expected); $b = [IO.File]::ReadAllBytes($Actual)
    $same = [Linq.Enumerable]::SequenceEqual[byte]($a, $b)
    $taskComparisons.Add([ordered]@{ name = $Name; passed = $same; bytes = $a.Length
        expected = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/')
        actual = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/')
        expectedSha256 = Hash-Yaw $Expected; actualSha256 = Hash-Yaw $Actual })
    Check-Yaw $Name $same
}
function CompareRaw-Yaw([string]$Name, [string]$ExpectedDirectory, [string]$ActualDirectory) {
    $a = @(Raw-Yaw $ExpectedDirectory); $b = @(Raw-Yaw $ActualDirectory)
    Check-Yaw ($Name + '-raw-path-shape') ($a.Count -gt 0 -and $a.Count -eq $b.Count -and
        @(Compare-Object @($a | ForEach-Object { $_.path }) @($b | ForEach-Object { $_.path }) -CaseSensitive).Count -eq 0)
    foreach ($row in $a) { Equal-Yaw ($Name + '-' + $row.path) (Join-Path $ExpectedDirectory $row.path) (Join-Path $ActualDirectory $row.path) }
}
function Ticks128-Yaw([string]$Name, [string]$States, [long]$StartTick, [long]$EndTick) {
    $lines = [IO.File]::ReadAllLines($States)
    Check-Yaw ($Name + '-128-full-state-rows') ($lines.Length -eq 128 -and $EndTick - $StartTick -eq 128)
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $fields = $lines[$i].Split("`t")
        Check-Yaw ($Name + '-row-' + $i + '-full-save-query-shape') ($fields.Length -eq 9)
        $tick = [long]::Parse($fields[0], [Globalization.CultureInfo]::InvariantCulture)
        Check-Yaw ($Name + '-row-' + $i + '-absolute-tick') ($tick -eq $StartTick + 1 + $i -and $tick -le $EndTick)
        $saved = [Convert]::FromBase64String($fields[2]); $query = [Convert]::FromBase64String($fields[4])
        Check-Yaw ($Name + '-row-' + $i + '-full-save-query-hashes') (
            $fields[1] -ceq [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($saved)).ToLowerInvariant() -and
            $fields[3] -ceq [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($query)).ToLowerInvariant())
        Check-Yaw ($Name + '-row-' + $i + '-yaw-clock-full-save') ($saved.Length -gt 238 -and
            [Text.Encoding]::ASCII.GetString($saved, 0, 8) -ceq 'YAWCTL17' -and [BitConverter]::ToInt64($saved, 116) -eq $tick)
        if ($i -eq $lines.Length - 1) {
            $final = Join-Path (Split-Path $States -Parent) 'final.bin'
            Check-Yaw ($Name + '-last-row-full-final-bytes') ([Linq.Enumerable]::SequenceEqual[byte]($saved, [IO.File]::ReadAllBytes($final)))
        }
    }
    Check-Yaw ($Name + '-128-consecutive-ticks') $true
}
function ProducerReceipt-Yaw($Main, [string]$Phase) {
    $name = $Main.name + '-' + $Phase; $producerDirectory = Join-Path $Main.directory $Phase
    $producerPath = Join-Path $producerDirectory 'producer.json'; $producer = Get-Content -LiteralPath $producerPath -Raw | ConvertFrom-Json -Depth 100
    $snapshot = Join-Path $producerDirectory 'pending.bin'; $saved = [IO.File]::ReadAllBytes($snapshot)
    $start = $(if ($Phase -ceq 'pending') { 0L } elseif ($Phase -ceq 'mid') { 64L } else { throw 'Unknown resume phase.' })
    Check-Yaw ($name + '-producer-passed-parent-identity-input') ($Main.raw.status -ceq 'passed' -and $Main.raw.mode -ceq 'producer' -and
        $Main.raw.runtime -ceq $Main.runtime -and $Main.raw.processId -eq $Main.processId -and
        $producer.pid -eq $Main.processId -and $producer.runtime -ceq $Main.runtime -and $producer.mode -ceq 'producer' -and
        $null -eq $producer.producerPid -and $producer.ticks -eq 128 -and $producer.startTick -eq $start -and $producer.endTick -eq $start + 128 -and
        $producer.inputSha256 -ceq (Hash-Yaw $snapshot) -and $producer.finalSha256 -ceq (Hash-Yaw (Join-Path $producerDirectory 'final.bin')))
    Check-Yaw ($name + '-full-input-clock-phase') ($saved.Length -gt 238 -and
        [Text.Encoding]::ASCII.GetString($saved, 0, 8) -ceq 'YAWCTL17' -and [BitConverter]::ToInt64($saved, 116) -eq $start -and
        $(if ($Phase -ceq 'pending') { $saved[232] -eq 1 -and $saved[269] -eq 0 } else { $saved[232] -eq 0 -and $saved[233] -eq 1 }))
    Ticks128-Yaw $name (Join-Path $producerDirectory 'states.tsv') $start ($start + 128)
    foreach ($extension in @('states.tsv', 'events.bin')) {
        Equal-Yaw ($name + '-local-replay-' + $extension) (Join-Path $producerDirectory $extension) (Join-Path $Main.directory ('resume-' + $Phase + '-local.' + $extension))
    }
    return $producer
}
function Resume-Yaw([string]$Runtime, [string]$Phase) {
    $main = $taskRuns['Yaw-' + $Runtime]; $producerDirectory = Join-Path $main.directory $Phase
    $producer = ProducerReceipt-Yaw $main $Phase
    $producerPath = Join-Path $producerDirectory 'producer.json'; $snapshot = Join-Path $producerDirectory 'pending.bin'
    $name = 'Yaw-' + $Runtime + '-resume-' + $Phase; $directory = Join-Path $taskOutput $name
    $resumed = Run-Yaw $name 'Yaw' $Runtime @('--output', $directory, '--resume', $snapshot) 'consumer'
    $consumerPath = Join-Path $directory 'consumer.json'; $consumer = Get-Content -LiteralPath $consumerPath -Raw | ConvertFrom-Json -Depth 100
    Check-Yaw ($name + '-separate-pid128-receipts') ($resumed.processId -ne $main.processId -and $consumer.pid -eq $resumed.processId -and
        $consumer.producerPid -eq $main.processId -and $consumer.runtime -ceq $Runtime -and $consumer.mode -ceq 'consumer' -and
        $consumer.ticks -eq 128 -and $consumer.startTick -eq $producer.startTick -and $consumer.endTick -eq $producer.endTick -and
        $consumer.inputSha256 -ceq (Hash-Yaw $snapshot) -and $resumed.raw.resumeInputSha256 -ceq (Hash-Yaw $snapshot) -and
        $consumer.finalSha256 -ceq (Hash-Yaw (Join-Path $directory 'final.bin')))
    $expectedRaw = @('events.bin', 'final.bin', 'states.tsv')
    $expectedShape = @($expectedRaw | ForEach-Object { [ordered]@{ path = $_; exists = $true; bytes = $null; sha256 = $null } })
    $actualShape = @(Raw-Yaw $directory | ForEach-Object { [ordered]@{ path = $_.path; exists = $true; bytes = $null; sha256 = $null } })
    Check-Yaw ($name + '-consumer-full-raw-path-shape') (@(Changes-Yaw $expectedShape $actualShape).Count -eq 0)
    foreach ($file in $expectedRaw) { Equal-Yaw ($name + '-full-' + $file) (Join-Path $producerDirectory $file) (Join-Path $directory $file) }
    Ticks128-Yaw $name (Join-Path $directory 'states.tsv') $producer.startTick $producer.endTick
    $taskResumes.Add([ordered]@{ kind = 'Yaw'; runtime = $Runtime; phase = $Phase; producerPid = $main.processId
        consumerPid = $resumed.processId; startTick = $producer.startTick; endTick = $producer.endTick; ticks = 128; inputSha256 = Hash-Yaw $snapshot
        parentReportSha256 = Hash-Yaw (Join-Path $main.directory 'report.json')
        producerReportSha256 = Hash-Yaw $producerPath; consumerReportSha256 = Hash-Yaw $consumerPath })
}
function RawRuns-Yaw($Runs = $taskRuns.Values) {
    foreach ($run in $Runs | Sort-Object { $_.name }) {
        if (-not (Test-Path -LiteralPath $run.directory -PathType Container)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $run.directory -File -Recurse | Sort-Object FullName) {
            if ($file.Extension -in @('.bin', '.tsv') -or $file.Name -in @('report.json', 'producer.json', 'consumer.json')) {
                FileRow-Yaw $file.FullName $taskOutput
            }
        }
    }
}

try {
    Check-Yaw 'windows-x64-host' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    foreach ($directory in @($taskRoot, $taskCache)) { Check-Yaw ('preflight-directory-' + $directory) (Test-Path -LiteralPath $directory -PathType Container) }
    foreach ($path in @($taskDotnet, $taskProps, $taskNuget, $taskGlobal, (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj')) +
        @($taskProjects.Values) + @($taskProduction | ForEach-Object { Join-Path $taskRoot $_ })) {
        Check-Yaw ('preflight-file-' + $path) (Test-Path -LiteralPath $path -PathType Leaf)
    }
    $taskSourcesBefore = @(Sources-Yaw); $taskLocksBefore = @(Locks-Yaw)
    Json-Yaw (Join-Path $taskOutput 'sources-before.json') $taskSourcesBefore
    Json-Yaw (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
    Json-Yaw (Join-Path $taskOutput 'declared-project-dependencies-before.json') @(Dependencies-Yaw)
    Json-Yaw (Join-Path $taskOutput 'explicit-build-inputs.json') ([ordered]@{
        props = $taskProps; targets = $taskTargets; targetsExist = Test-Path -LiteralPath $taskTargets
        restoreConfigFile = $taskNuget; sdkSelectionGlobalJson = $taskGlobal; workingDirectory = $taskRoot; dotnet = $taskDotnet
        scope = 'Identical explicit imports in both private restore/build commands; existing shared locks remain untouched. Missing root targets stay explicitly selected and absent.'
    })
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'; $env:NUGET_PACKAGES = $taskCache
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $taskStage = 'private-offline-build'
    foreach ($runtime in @('CoreCLR', 'NativeAOT')) { $taskPrograms['Yaw-' + $runtime] = Build-Yaw 'Yaw' $runtime }
    $taskProductsBefore = @(Products-Yaw)
    Json-Yaw (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    Check-Yaw 'private-products-and-resolved-graphs-recorded' ($taskProductsBefore.Count -gt 0 -and
        @($taskProductsBefore | Where-Object { $_.path.EndsWith('project.assets.json', [StringComparison]::Ordinal) }).Count -ge 2)
    Guard-Yaw 'after-build' -Products
    $taskStage = 'yaw-main-repeat-crossruntime'
    foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
        $name = 'Yaw-' + $runtime
        $null = Run-Yaw $name 'Yaw' $runtime @('--output', (Join-Path $taskOutput $name)) 'producer'
    }
    $repeatName = 'Yaw-CoreCLR-repeat'
    $null = Run-Yaw $repeatName 'Yaw' 'CoreCLR' @('--output', (Join-Path $taskOutput $repeatName)) 'producer'
    CompareRaw-Yaw 'Yaw-crossruntime' $taskRuns['Yaw-CoreCLR'].directory $taskRuns['Yaw-NativeAOT'].directory
    CompareRaw-Yaw 'Yaw-coreclr-repeat' $taskRuns['Yaw-CoreCLR'].directory $taskRuns[$repeatName].directory
    $producerRuns = @($taskRuns.Values)
    foreach ($main in $producerRuns) {
        foreach ($phase in @('pending', 'mid')) { $null = ProducerReceipt-Yaw $main $phase }
    }
    Check-Yaw 'three-distinct-main-pids' (@($producerRuns.processId | Sort-Object -Unique).Count -eq 3)
    $taskStage = 'four-separate-pid128-resumes'
    $producerRows = @(RawRuns-Yaw $producerRuns)
    Json-Yaw (Join-Path $taskOutput 'producer-raw-before-resumes.json') $producerRows
    foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
        foreach ($phase in @('pending', 'mid')) { Resume-Yaw $runtime $phase }
    }
    foreach ($phase in @('pending', 'mid')) {
        CompareRaw-Yaw ('Yaw-consumer-' + $phase + '-crossruntime') $taskRuns['Yaw-CoreCLR-resume-' + $phase].directory $taskRuns['Yaw-NativeAOT-resume-' + $phase].directory
    }
    $producerRowsAfter = @(RawRuns-Yaw $producerRuns)
    Json-Yaw (Join-Path $taskOutput 'producer-raw-after-resumes.json') $producerRowsAfter
    Check-Yaw 'accepted-producer-raw-remained-fixed' (@(Changes-Yaw $producerRows $producerRowsAfter).Count -eq 0)
    Check-Yaw 'new-four-separate-pid128-suffixes' ($taskResumes.Count -eq 4 -and
        @($taskResumes.consumerPid | Sort-Object -Unique).Count -eq 4 -and
        @($taskResumes | Where-Object { $_.consumerPid -in $producerRuns.processId }).Count -eq 0)
    Check-Yaw 'new-seven-passed-raw-reports' ($taskReports.Count -eq 7 -and
        @($taskReports | Where-Object { $_.status -cne 'passed' -or @($_.failures).Count -gt 0 }).Count -eq 0)
    $taskRawBefore = @(RawRuns-Yaw); Json-Yaw (Join-Path $taskOutput 'raw-before-final-guard.json') $taskRawBefore
    $taskStage = 'final-guards'; Guard-Yaw 'complete' -Products
    $taskStage = 'complete'
} catch { $taskFailure = $_.Exception.ToString() }
# Preserve failed raw output and partial Build/receipt data. No retry, source copy, expectation
# rewrite, golden adoption, cleanup or automatic restore occurs in this acceptance helper.
try {
    $taskSourcesAfter = @(Sources-Yaw); $taskLocksAfter = @(Locks-Yaw); $taskProductsAfter = @(Products-Yaw)
    $taskRawAfter = @(RawRuns-Yaw)
    Json-Yaw (Join-Path $taskOutput 'sources-after.json') $taskSourcesAfter
    Json-Yaw (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
    Json-Yaw (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
    Json-Yaw (Join-Path $taskOutput 'raw-after.json') $taskRawAfter
    Json-Yaw (Join-Path $taskOutput 'declared-project-dependencies-after.json') @(Dependencies-Yaw)
    if ($taskSourcesBefore.Count -gt 0) { $taskSourceChanges = @(Changes-Yaw $taskSourcesBefore $taskSourcesAfter) }
    if ($taskLocksBefore.Count -gt 0) { $taskLockChanges = @(Changes-Yaw $taskLocksBefore $taskLocksAfter) }
    if ($taskProductsBefore.Count -gt 0) { $taskProductChanges = @(Changes-Yaw $taskProductsBefore $taskProductsAfter) }
    if ($taskRawBefore.Count -gt 0) { $taskRawChanges = @(Changes-Yaw $taskRawBefore $taskRawAfter) }
    if (@($taskSourceChanges + $taskLockChanges + $taskProductChanges + $taskRawChanges).Count -gt 0 -and -not $taskFailure) {
        $taskFailure = 'Declared source/project/tool, lock, private product/resolved graph or accepted raw input changed.'
    }
} catch { if (-not $taskFailure) { $taskFailure = $_.Exception.ToString() } }
[long]$taskComparedBytes = 0
foreach ($comparison in $taskComparisons) { if ($comparison.passed) { $taskComparedBytes += [long]$comparison.bytes } }
Json-Yaw (Join-Path $taskOutput 'report.json') ([ordered]@{
    schemaVersion = 1; status = $(if ($taskFailure) { 'failed' } else { 'passed' }); failure = $taskFailure; stage = $taskStage
    sourceRoot = $taskRoot; gpu = $false; projects = $taskProjects; contracts = $taskContracts
    sourceCount = $taskSourcesBefore.Count; sourceChanges = $taskSourceChanges; sharedLockChanges = $taskLockChanges
    productCount = $taskProductsBefore.Count; productChanges = $taskProductChanges; rawChanges = $taskRawChanges
    checks = $taskChecks.ToArray(); commands = $taskCommands.ToArray(); builds = $taskBuilds.ToArray(); reports = $taskReports.ToArray()
    resumes = $taskResumes.ToArray(); comparisonCount = $taskComparisons.Count; comparedBytes = $taskComparedBytes; byteComparisons = $taskComparisons.ToArray()
    rawRuns = $taskRawAfter
    scope = 'First scoped Windows x64 static geometric YawBoxCarry acceptance: upright Capsule with an immutable local anchor on a prescribed solid yaw Box floor, absolute-tick normalized linear interpolation, exact raw endpoints and constant targets, conservative filled-cylinder whole-orbit refusal. Nine public-fixture groups in CoreCLR/NativeAOT and one CoreCLR repeat; four new distinct-PID128Tick suffixes from pending/mid snapshots in both runtimes, complete owned/query Save plus full poses/support/events raw bin/tsv path shapes and bytes. JSON PID/timing receipts are separately bound to actual launched processes, expected runtimes and passed producer reports. Source/project-reference closure/config/tool and shared locks are re-enumerated; private products/resolved package graphs are pinned before execution. Partial failure raw is retained. No new Session/ECS/Game/Lab/SDK/Console/GPU, dynamic/Joint/rotating-rigid integration, old full-suite regression, latency/performance, other targets/ARM64, G5/CI or formal checkpoint certification.'
})
if ($taskFailure) { Write-Error $taskFailure; exit 1 }
Write-Host ('Yaw carry verification passed: ' + $taskOutput)
