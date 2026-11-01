#Requires -Version 7.3
# Preparation only. Run the reviewed, committed copy after all supplied parent runs passed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceRoot,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$AcceptanceManifest,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$AcceptanceManifestSha256,
    [Parameter(Mandatory)][string]$PassedYawReport,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$PassedYawReportSha256
)
$ErrorActionPreference = 'Stop'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
function Full-Repro([string]$Path) {
    if (-not [IO.Path]::IsPathFullyQualified($Path)) { throw 'Absolute paths required.' }
    [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Path))
}
$taskRoot = Full-Repro $SourceRoot; $taskOutput = Full-Repro $OutputDirectory
$taskConfigPath = Full-Repro $AcceptanceManifest
if ((Test-Path -LiteralPath $taskOutput) -or $taskRoot -eq $taskOutput -or
    $taskRoot.StartsWith($taskOutput + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use a fresh, short output; an existing failed run is immutable. Output cannot contain SourceRoot.'
}
$taskOutputCreated = $false
$taskChecks = [Collections.Generic.List[object]]::new(); $taskCommands = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new(); $taskConsumers = [Collections.Generic.List[object]]::new()
$taskConsumerAttempts = [Collections.Generic.List[object]]::new()
$taskConsumerHandles = [Collections.Generic.List[Diagnostics.Process]]::new()
$taskCapacity = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new(); $taskBridges = [Collections.Generic.List[object]]::new()
$taskInputPins = @{}; $taskPrograms = @{}; $taskParents = @{}; $taskParentPids = [Collections.Generic.HashSet[int]]::new()
$taskConsumerRawPins = @{}
$taskConsumerPids = [Collections.Generic.HashSet[int]]::new(); $taskFailure = $null; $taskStage = 'preflight'
$taskClone = Join-Path $taskOutput 'c'; $taskBundle = Join-Path $taskOutput 's.bundle'
$taskRawRoot = Join-Path $taskOutput 'r'; $taskDotnet = Join-Path $taskClone '.tools/dotnet/dotnet.exe'
$taskProducts = @(); $taskSeedBefore = @(); $taskToolBefore = @(); $taskNativeBefore = @(); $taskTracked = @()
$taskEnvironment = @{}; $taskConfig = $null; $taskCommit = $null; $taskTree = $null; $taskObjectFormat = $null
$taskProjects = [ordered]@{
    dn = 'tests/Engine.Physics.DynamicController.Probe/Engine.Physics.DynamicController.Probe.csproj'
    ds = 'tests/Engine.Physics.DynamicControllerSession.Probe/Engine.Physics.DynamicControllerSession.Probe.csproj'
    ya = 'tests/Engine.Physics.YawCarry.Probe/Engine.Physics.YawCarry.Probe.csproj'
    jn = 'tests/Engine.Physics.JointController.Probe/Engine.Physics.JointController.Probe.csproj'
    js = 'tests/Engine.Physics.JointControllerSession.Probe/Engine.Physics.JointControllerSession.Probe.csproj'
    g5 = 'tests/Engine.Physics.Stabilization.G5.Probe/Engine.Physics.Stabilization.G5.Probe.csproj'
}
function Check-Repro([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw $Name }
}
function Hash-Repro([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Json-Repro([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 100) + "`n", $taskUtf8)
}
function Read-Repro([string]$Path) { [IO.File]::ReadAllText($Path, $taskUtf8) | ConvertFrom-Json -Depth 100 }
function Count-Repro($Items) { if ($null -eq $Items) { return 0 }; @($Items).Count }
function Sorted-Repro([string[]]$Values) { [Array]::Sort($Values, [StringComparer]::Ordinal); $Values }
function Under-Repro([string]$Base, [string]$Relative) {
    if ([IO.Path]::IsPathRooted($Relative) -or $Relative.Contains("`n") -or $Relative.Contains("`r")) { throw 'Unsafe relative path.' }
    $full = [IO.Path]::GetFullPath($Relative, $Base)
    if (-not $full.StartsWith($Base + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Path escapes its owner.' }
    $full
}
function Disjoint-Repro([string]$Name, [string]$One, [string]$Two) {
    $onePrefix = $(if ([IO.Path]::EndsInDirectorySeparator($One)) { $One } else { $One + [IO.Path]::DirectorySeparatorChar })
    $twoPrefix = $(if ([IO.Path]::EndsInDirectorySeparator($Two)) { $Two } else { $Two + [IO.Path]::DirectorySeparatorChar })
    Check-Repro ($Name + '-disjoint-no-ancestor-either-direction') (-not $One.Equals($Two, [StringComparison]::OrdinalIgnoreCase) -and
        -not $One.StartsWith($twoPrefix, [StringComparison]::OrdinalIgnoreCase) -and
        -not $Two.StartsWith($onePrefix, [StringComparison]::OrdinalIgnoreCase))
}
function Regular-Repro([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Regular owned file required.' }
}
function Row-Repro([string]$Path, [string]$Base) {
    Regular-Repro $Path
    [ordered]@{ path = [IO.Path]::GetRelativePath($Base, $Path).Replace('\', '/'); bytes = (Get-Item -LiteralPath $Path).Length; sha256 = Hash-Repro $Path }
}
function Files-Repro([string]$Base) {
    if ((Get-Item -LiteralPath $Base -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Reparse input directory is unsupported.' }
    $all = @(Get-ChildItem -LiteralPath $Base -Force -Recurse)
    if (@($all | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Reparse points are unsupported supplied inputs.' }
    foreach ($path in @(Sorted-Repro @($all | Where-Object { -not $_.PSIsContainer } | ForEach-Object { $_.FullName }))) { Row-Repro $path $Base }
}
function Same-Rows-Repro($Before, $After) {
    $a = @($Before | ForEach-Object { $_.path + '|' + $_.bytes + '|' + $_.sha256 })
    $b = @($After | ForEach-Object { $_.path + '|' + $_.bytes + '|' + $_.sha256 })
    $a = @(Sorted-Repro $a); $b = @(Sorted-Repro $b)
    $a.Count -eq $b.Count -and [string]::Join("`n", $a) -ceq [string]::Join("`n", $b)
}
function Pin-Repro([string]$Path, [string]$Expected = '') {
    Regular-Repro $Path; $hash = Hash-Repro $Path
    if ($Expected) { Check-Repro ('input-sha-' + [IO.Path]::GetFileName($Path)) ($Expected -cmatch '^[0-9a-f]{64}$' -and $hash -ceq $Expected) }
    if ($taskInputPins.ContainsKey($Path)) { Check-Repro 'reused-input-sha-fixed' ($taskInputPins[$Path].sha256 -ceq $hash) }
    $taskInputPins[$Path] = [ordered]@{ path = $Path; bytes = (Get-Item -LiteralPath $Path).Length; sha256 = $hash }
}
function Sum-Bytes-Repro($Rows, [long]$Reserve = 0) {
    if ($Reserve -lt 0) { throw 'Negative byte reserve.' }
    [long]$sum = $Reserve
    foreach ($row in $Rows) {
        if ($null -eq $row.bytes) { throw 'Missing byte length.' }
        [long]$bytes = $row.bytes
        if ($bytes -lt 0 -or $bytes -gt [long]::MaxValue - $sum) { throw 'Byte sum overflow or negative length.' }
        $sum += $bytes
    }
    $sum
}
function Capacity-Repro([string]$Name, [long]$Required = 4294967296) {
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($taskOutput))
    $taskCapacity.Add([ordered]@{ name = $Name; availableBytes = $drive.AvailableFreeSpace; requiredBytes = $Required })
    Check-Repro ($Name + '-free-disk-headroom') ($drive.AvailableFreeSpace -ge $Required)
}
function Start-Repro([string]$Executable, [string[]]$Arguments, [string]$WorkingDirectory) {
    $info = [Diagnostics.ProcessStartInfo]::new($Executable); $info.UseShellExecute = $false; $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true; $info.WorkingDirectory = $WorkingDirectory
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    [Diagnostics.Process]::Start($info)
}
function Invoke-Repro([string]$Name, [string]$Executable, [string[]]$Arguments, [string]$WorkingDirectory = $taskRoot) {
    $watch = [Diagnostics.Stopwatch]::StartNew(); $process = Start-Repro $Executable $Arguments $WorkingDirectory
    $pidValue = $process.Id; $osStartedUtc = $process.StartTime.ToUniversalTime().ToString('o')
    $stdoutTask = $process.StandardOutput.ReadToEndAsync(); $stderrTask = $process.StandardError.ReadToEndAsync()
    $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromMinutes(30)); $timedOut = $false
    try { $process.WaitForExitAsync($timeout.Token).GetAwaiter().GetResult() }
    catch { $timedOut = $true; try { $process.Kill($true); $process.WaitForExit() } catch { }; }
    $stdout = $stdoutTask.GetAwaiter().GetResult(); $stderr = $stderrTask.GetAwaiter().GetResult()
    $record = [ordered]@{ name = $Name; executable = $Executable; arguments = $Arguments; processId = $pidValue
        exitCode = $process.ExitCode; timedOut = $timedOut; elapsedMilliseconds = $watch.Elapsed.TotalMilliseconds
        osStartedUtc = $osStartedUtc; osExitedUtc = $process.ExitTime.ToUniversalTime().ToString('o') }
    [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.log')), $stdout + "`n" + $stderr, $taskUtf8)
    $taskCommands.Add($record); $timeout.Dispose()
    # Hold these at most 18 exited-process handles until closure so Windows
    # cannot recycle a numeric PID within this consumer matrix.
    if ($Name.StartsWith('consume-', [StringComparison]::Ordinal)) { $taskConsumerHandles.Add($process) }
    else { $process.Dispose() }
    if ($record.exitCode -ne 0 -or $timedOut) { throw ('Command failed: ' + $Name) }
    [pscustomobject]@{ stdout = $stdout; processId = $pidValue; record = $record }
}
function Git-Bytes-Repro([string]$Root, [string[]]$Arguments) {
    $process = Start-Repro 'git' (@('-c', ('safe.directory=' + $Root.Replace('\', '/'))) + $Arguments) $Root
    $memory = [IO.MemoryStream]::new(); $errorTask = $process.StandardError.ReadToEndAsync()
    try {
        $process.StandardOutput.BaseStream.CopyTo($memory); $process.WaitForExit(); $errorText = $errorTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw ('Git read failed: ' + $errorText) }
        return ,$memory.ToArray()
    } finally { $memory.Dispose(); $process.Dispose() }
}
function Git-Text-Repro([string]$Root, [string[]]$Arguments) { $taskUtf8.GetString((Git-Bytes-Repro $Root $Arguments)).Trim() }
function Tracked-Repro([string]$Root, [string]$Commit) {
    $text = $taskUtf8.GetString((Git-Bytes-Repro $Root @('ls-tree', '-rz', '--full-tree', $Commit)))
    $rows = @{}; $casePaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($record in $text.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
        if ($record -cnotmatch '^(100644|100755) blob ([0-9a-f]+)\t(.+)$') { throw 'Submodules, symlinks and nonregular tree entries are unsupported.' }
        $mode = $Matches[1]; $blob = $Matches[2]; $path = $Matches[3]
        $null = Under-Repro $Root $path
        if (-not $casePaths.Add($path) -or $path -match '(^|/)(bin|obj|\.tools|\.cache|\.engine|\.git)(/|$)') { throw 'Tracked generated/colliding path is not a clean source input.' }
        $rows[$path] = [ordered]@{ path = $path; mode = $mode; blobOid = $blob }
    }
    foreach ($path in @(Sorted-Repro @($rows.Keys))) { $rows[$path] }
}
function Blob-Manifest-Repro([string]$Root, $Rows) {
    # A single raw cat-file process. No PowerShell text pipeline touches blob bytes.
    $info = [Diagnostics.ProcessStartInfo]::new('git'); $info.UseShellExecute = $false; $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true; $info.WorkingDirectory = $Root
    foreach ($arg in @('-c', ('safe.directory=' + $Root.Replace('\', '/')), 'cat-file', '--batch')) { $info.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($info); $errors = $process.StandardError.ReadToEndAsync(); $stream = $process.StandardOutput.BaseStream
    $buffer = [byte[]]::new(1024 * 1024)
    try {
        foreach ($row in $Rows) {
            $process.StandardInput.WriteLine($row.blobOid); $process.StandardInput.Flush(); $header = [Text.StringBuilder]::new()
            while ($true) { $value = $stream.ReadByte(); if ($value -lt 0) { throw 'Truncated Git blob header.' }; if ($value -eq 10) { break }; $null = $header.Append([char]$value) }
            if ($header.ToString() -cnotmatch '^([0-9a-f]+) blob ([0-9]+)$' -or $Matches[1] -cne $row.blobOid) { throw 'Git blob identity mismatch.' }
            $length = [long]$Matches[2]; $left = $length
            $sha = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
            $oidHash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::new($(if ($taskObjectFormat -ceq 'sha1') { 'SHA1' } else { 'SHA256' })))
            try {
                $oidHash.AppendData([Text.Encoding]::ASCII.GetBytes('blob ' + $length.ToString([Globalization.CultureInfo]::InvariantCulture) + [char]0))
                while ($left -gt 0) {
                    $n = $stream.Read($buffer, 0, [int][Math]::Min($left, $buffer.Length)); if ($n -le 0) { throw 'Truncated Git blob.' }
                    $sha.AppendData($buffer, 0, $n); $oidHash.AppendData($buffer, 0, $n); $left -= $n
                }
                if ($stream.ReadByte() -ne 10) { throw 'Git blob framing mismatch.' }
                $hash = [Convert]::ToHexString($sha.GetHashAndReset()).ToLowerInvariant()
                $objectHash = [Convert]::ToHexString($oidHash.GetHashAndReset()).ToLowerInvariant()
                Check-Repro ('blob-object-integrity-' + $row.path) ($objectHash -ceq $row.blobOid)
                [ordered]@{ path = $row.path; mode = $row.mode; blobOid = $row.blobOid; bytes = $length; sha256 = $hash }
            } finally { $sha.Dispose(); $oidHash.Dispose() }
        }
        $process.StandardInput.Close(); $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw $errors.GetAwaiter().GetResult() }
    } finally { if (-not $process.HasExited) { $process.Kill($true) }; $process.Dispose() }
}
function Source-Guard-Repro([string]$Name, [string]$Root) {
    Check-Repro ($Name + '-commit-tree') ((Git-Text-Repro $Root @('rev-parse', 'HEAD')) -ceq $taskCommit -and
        (Git-Text-Repro $Root @('rev-parse', 'HEAD^{tree}')) -ceq $taskTree)
    Check-Repro ($Name + '-clean-index-working-untracked') ((Git-Bytes-Repro $Root @('status', '--porcelain=v1', '-z', '--untracked-files=all')).Length -eq 0)
    $tree = @(Tracked-Repro $Root $taskCommit)
    Check-Repro ($Name + '-whole-tracked-shape') ([string]::Join("`n", @($tree.path)) -ceq [string]::Join("`n", @($taskTracked.path)))
    foreach ($row in $taskTracked) {
        $file = Under-Repro $Root $row.path; Regular-Repro $file
        Check-Repro ($Name + '-tracked-bytes-' + $row.path) ((Get-Item -LiteralPath $file).Length -eq $row.bytes -and (Hash-Repro $file) -ceq $row.sha256)
    }
}
function Equal-Repro([string]$Name, [string]$Expected, [string]$Actual) {
    Regular-Repro $Expected; Regular-Repro $Actual
    $size = (Get-Item -LiteralPath $Expected).Length
    Check-Repro ($Name + '-length') ($size -eq (Get-Item -LiteralPath $Actual).Length)
    $a = [IO.BinaryReader]::new([IO.File]::OpenRead($Expected)); $b = [IO.BinaryReader]::new([IO.File]::OpenRead($Actual))
    try {
        while ($true) { $one = $a.ReadBytes(1024 * 1024); if ($one.Length -eq 0) { break }; $two = $b.ReadBytes($one.Length)
            if (-not [Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($one, $two)) { throw ('Full-byte mismatch: ' + $Name) }
        }
    } finally { $a.Dispose(); $b.Dispose() }
    $taskComparisons.Add([ordered]@{ name = $Name; expected = $Expected; actual = $Actual; bytes = $size; sha256 = Hash-Repro $Actual })
}
function Parent-Repro([string]$Family, $Pin) {
    $root = Full-Repro $Pin.directory
    if ($Family -ceq 'Yaw') {
        Check-Repro 'explicit-latest-passed-Yaw-report-parameter' ((Full-Repro $PassedYawReport) -ceq (Join-Path $root 'report.json') -and $PassedYawReportSha256 -ceq $Pin.reportSha256)
    }
    Disjoint-Repro ($Family + '-accepted-original-parent-vs-output') $root $taskOutput
    foreach ($item in @(@('report.json', $Pin.reportSha256), @('sources-before.json', $Pin.sourceLedgerSha256),
        @('products-before.json', $Pin.productLedgerSha256), @('raw-after.json', $Pin.rawLedgerSha256))) {
        Check-Repro 'required-accepted-ledger-sha' ($item[1] -cmatch '^[0-9a-f]{64}$'); Pin-Repro (Under-Repro $root $item[0]) $item[1]
    }
    $report = Read-Repro (Join-Path $root 'report.json'); $sources = @(Read-Repro (Join-Path $root 'sources-before.json'))
    Check-Repro ($Family + '-formal-passed-complete') ($report.status -ceq 'passed' -and $report.stage -ceq 'complete' -and -not $report.failure -and (Count-Repro $report.reports) -ge 3)
    foreach ($name in @('sourceChanges', 'sharedLockChanges', 'productChanges', 'rawChanges')) { Check-Repro ($Family + '-' + $name + '-empty') ((Count-Repro $report.$name) -eq 0) }
    Check-Repro ($Family + '-source-ledger-count') ($sources.Count -eq $report.sourceCount)
    $expectedCounts = switch ($Family) { 'D16' { @(12, 6) }; 'Yaw' { @(7, 4) }; 'Joint' { @(14, 8) }; 'G5' { @(99, 96) } }
    Check-Repro ($Family + '-formal-report-resume-shape-not-smoke') ((Count-Repro $report.reports) -eq $expectedCounts[0] -and (Count-Repro $report.resumes) -eq $expectedCounts[1])
    if ($Family -ceq 'G5') { Check-Repro 'G5-formal-numeric-matrix-not-smoke' ($report.matrixDeterminismPassed -eq $true -and $report.scopedNumericStabilityPassed -eq $true) }
    foreach ($entry in $report.reports) {
        Check-Repro 'accepted-child-report-passed-and-pinned' ($entry.status -ceq 'passed' -and $entry.reportSha256 -cmatch '^[0-9a-f]{64}$')
        $pidValue = $(if ($Family -ceq 'G5') { $entry.actualPid } else { $entry.processId })
        Check-Repro 'accepted-child-os-PID-recorded' ($pidValue -gt 0); $null = $taskParentPids.Add([int]$pidValue)
    }
    $raw = @{}; foreach ($row in @(Read-Repro (Join-Path $root 'raw-after.json'))) { if ($raw.ContainsKey($row.path)) { throw 'Duplicate accepted raw path.' }; $raw[$row.path] = $row }
    $products = @{}; foreach ($row in @(Read-Repro (Join-Path $root 'products-before.json'))) { if ($products.ContainsKey($row.path)) { throw 'Duplicate accepted product path.' }; $products[$row.path] = $row }
    Check-Repro ($Family + '-product-ledger-count') ($products.Count -eq $report.productCount)
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($row in $sources) { $null = Under-Repro $taskRoot $row.path; if (-not $paths.Add($row.path)) { throw 'Duplicate accepted source path.' } }
    $value = [pscustomobject]@{ root = $root; report = $report; sources = $sources; raw = $raw; products = $products }; $taskParents[$Family] = $value; $value
}
function Baseline-File-Repro($Parent, [string]$Relative) {
    if (-not $Parent.raw.ContainsKey($Relative)) { throw ('Expected raw absent from sealed ledger: ' + $Relative) }
    $row = $Parent.raw[$Relative]; $file = Under-Repro $Parent.root $Relative
    Check-Repro 'accepted-raw-length' ($row.exists -eq $true -and (Get-Item -LiteralPath $file).Length -eq $row.bytes)
    Pin-Repro $file $row.sha256; $file
}
function Baseline-Code-Repro {
    # G5 is the final accepted shared Physics/Core authority; per-profile fixtures remain tied to their own accepted parents.
    Code-Shape-Repro 'final-G5' $taskParents.G5 @('src/Engine.Core/', 'src/Engine.Physics/', 'tests/Engine.Physics.Stabilization.G5.Probe/')
    foreach ($row in $taskParents.G5.sources) {
        if ($row.path -match '^(src/(Engine\.Core|Engine\.Physics)/.*\.(cs|csproj|props|targets)|tests/Engine\.Physics\.Stabilization\.G5\.Probe/.*\.(cs|csproj)|Directory\.Build\.(props|targets)|global\.json|NuGet\.Config)$') {
            Code-Row-Repro 'final-G5' $row
        }
    }
    foreach ($family in @('D16', 'Yaw', 'Joint')) {
        $prefixes = @(switch ($family) {
            'D16' { 'src/Engine.Contracts/'; 'src/Engine.Core/'; 'src/Engine.Physics/'; 'src/Engine.Physics.Session/'; 'src/Engine.Simulation/'; 'tests/Engine.Physics.DynamicController.Probe/'; 'tests/Engine.Physics.DynamicControllerSession.Probe/' }
            'Yaw' { 'src/Engine.Core/'; 'src/Engine.Physics/'; 'tests/Engine.Physics.YawCarry.Probe/' }
            'Joint' { 'src/Engine.Contracts/'; 'src/Engine.Core/'; 'src/Engine.Physics/'; 'src/Engine.Physics.Session/'; 'src/Engine.Simulation/'; 'tests/Engine.Physics.JointController.Probe/'; 'tests/Engine.Physics.JointControllerSession.Probe/' }
        })
        Code-Shape-Repro $family $taskParents[$family] $prefixes
        foreach ($row in $taskParents[$family].sources) {
            if ($row.path -notmatch '^(src/.*\.(cs|csproj|props|targets)|tests/.*\.(cs|csproj|props|targets)|Directory\.Build\.(props|targets)|global\.json|NuGet\.Config)$') { continue }
            Code-Row-Repro $family $row
        }
    }
    Check-Repro 'old-Yaw-source-bridge-not-accepted-use-current-passed-parent' ((Count-Repro $taskConfig.yawSharedCodeBridge) -eq 0)
}
function Code-Shape-Repro([string]$Name, $Parent, [string[]]$Prefixes) {
    $accepted = @($Parent.sources | Where-Object { $_.exists -eq $true -and $_.path -cmatch '\.(cs|csproj|props|targets)$' } | ForEach-Object {
        $row = $_; if (@($Prefixes | Where-Object { $row.path.StartsWith($_, [StringComparison]::Ordinal) }).Count) { $row.path }
    })
    $current = @($taskTracked | Where-Object { $_.path -cmatch '\.(cs|csproj|props|targets)$' } | ForEach-Object {
        $row = $_; if (@($Prefixes | Where-Object { $row.path.StartsWith($_, [StringComparison]::Ordinal) }).Count) { $row.path }
    })
    foreach ($path in $accepted) { Check-Repro ($Name + '-accepted-code-still-present-' + $path) ($path -cin $current) }
    foreach ($path in $current) {
        Check-Repro ($Name + '-no-unaccepted-added-code-use-current-parent-' + $path) ($path -cin $accepted)
    }
}
function Code-Row-Repro([string]$Name, $Row) {
    $file = Under-Repro $taskRoot $Row.path; $exists = Test-Path -LiteralPath $file -PathType Leaf
    Check-Repro ($Name + '-code-pin-' + $Row.path) ($exists -eq $Row.exists -and (-not $exists -or
        ((Get-Item -LiteralPath $file).Length -eq $Row.bytes -and (Hash-Repro $file) -ceq $Row.sha256)))
}
function Tool-Guard-Repro([string]$Name) {
    Check-Repro ($Name + '-SDK-tree') (Same-Rows-Repro $taskToolBefore @(Files-Repro (Join-Path $taskClone '.tools/dotnet')))
    Check-Repro ($Name + '-private-package-supply') (Same-Rows-Repro $taskSeedBefore @(Files-Repro (Join-Path $taskClone '.cache/nuget/packages')))
    Check-Repro ($Name + '-external-MSVC-bin-lib') (Same-Rows-Repro $taskNativeBefore @(Native-Rows-Repro))
    foreach ($row in $taskInputPins.Values) { Check-Repro ($Name + '-accepted-input') ((Get-Item -LiteralPath $row.path).Length -eq $row.bytes -and (Hash-Repro $row.path) -ceq $row.sha256) }
}
function Raw-Guard-Repro([string]$Name) {
    foreach ($directory in $taskConsumerRawPins.Keys) {
        Check-Repro ($Name + '-completed-consumer-raw-report-receipt-fixed') (Same-Rows-Repro $taskConsumerRawPins[$directory] @(Files-Repro $directory))
    }
}
function Native-Rows-Repro {
    foreach ($relative in @('bin/Hostx64/x64', 'lib/x64')) {
        $root = Under-Repro $taskNativeRoot $relative
        foreach ($row in @(Files-Repro $root)) { [ordered]@{ path = $relative + '/' + $row.path; bytes = $row.bytes; sha256 = $row.sha256 } }
    }
}
function Package-Receipts-Repro {
    $cache = Join-Path $taskClone '.cache/nuget/packages'; $lock = Read-Repro (Join-Path $taskClone 'eng/WindowsSdk/packages.lock.json')
    foreach ($id in @('microsoft.windows.sdk.cpp.x64', 'microsoft.windows.sdk.cpp')) {
        $version = '10.0.26100.9169'; $root = Under-Repro $cache ($id + '/' + $version); $package = Join-Path $root ($id + '.' + $version + '.nupkg')
        $metadata = Read-Repro (Join-Path $root '.nupkg.metadata'); $property = @($lock.dependencies.'net10.0'.PSObject.Properties | Where-Object { $_.Name.ToLowerInvariant() -ceq $id })
        Check-Repro 'locked-WindowsSDK-contentHash' ($property.Count -eq 1 -and $property[0].Value.resolved -ceq $version -and $metadata.contentHash -ceq $property[0].Value.contentHash)
        $sha512 = (Get-FileHash -LiteralPath $package -Algorithm SHA512).Hash.ToLowerInvariant()
        $fileBase64 = [Convert]::ToBase64String([Convert]::FromHexString($sha512))
        Check-Repro 'nupkg-file-sha512-sidecar' ([IO.File]::ReadAllText($package + '.sha512', $taskUtf8).Trim() -ceq $fileBase64)
        [ordered]@{ package = $id; version = $version; bytes = (Get-Item -LiteralPath $package).Length; rawFileSha256 = Hash-Repro $package
            rawFileSha512 = $sha512; nugetMetadataContentHash = $metadata.contentHash; lockContentHash = $property[0].Value.contentHash
            hashDomainsAreSeparate = $true; libs = $(if ($id.EndsWith('.x64')) { @(Files-Repro (Join-Path $root 'c/um/x64')) + @(Files-Repro (Join-Path $root 'c/ucrt/x64')) } else { @() }) }
    }
}
function Build-Repro([string]$Key, [string]$Runtime) {
    $label = $Key + $(if ($Runtime -ceq 'CoreCLR') { 'c' } else { 'a' }); $aot = $Runtime -ceq 'NativeAOT'
    $artifacts = Join-Path $taskOutput ('b/' + $label); $products = Join-Path $taskOutput ('p/' + $label)
    $project = Under-Repro $taskClone $taskProjects[$Key]; $name = [IO.Path]::GetFileNameWithoutExtension($project)
    $nativeCandidate = Join-Path $artifacts ('bin/' + $name + '/release_win-x64/native/' + $name + '.exe')
    Check-Repro ($label + '-short-native-output-path') ($nativeCandidate.Length -lt 250)
    $properties = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false', '-p:NuGetAudit=false', '-p:EnableGameDevelopment=true',
        ('-p:NuGetLockFilePath=' + (Join-Path $artifacts 'unused.lock.json')), ('-p:PublishAot=' + $aot.ToString().ToLowerInvariant()),
        ('-p:DirectoryBuildPropsPath=' + (Join-Path $taskClone 'Directory.Build.props')),
        ('-p:DirectoryBuildTargetsPath=' + (Join-Path $taskClone 'Directory.Build.targets')),
        ('-p:RestoreConfigFile=' + (Join-Path $taskClone 'NuGet.Config')), '-p:RestoreFallbackFolders=', '-p:RestoreAdditionalProjectSources=',
        '-p:UseSharedCompilation=false', '-nodeReuse:false')
    if ($aot) { $properties += @('-p:IlcUseEnvironmentalTools=true', ('-p:CppLinker=' + $taskLinker), ('-p:CppLibCreator=' + $taskLibCreator)) }
    $common = @($project, '-r', 'win-x64', '--artifacts-path', $artifacts) + $properties
    Capacity-Repro ($label + '-before'); Source-Guard-Repro ($label + '-before') $taskClone; Tool-Guard-Repro ($label + '-before')
    $null = Invoke-Repro ('restore-' + $label) $taskDotnet (@('restore') + $common + @('--source', $taskCache, '--no-http-cache')) $taskClone
    $null = Invoke-Repro ('build-' + $label) $taskDotnet (@($(if ($aot) { 'publish' } else { 'build' })) + $common + @('-c', 'Release', '--no-restore', '-o', $products)) $taskClone
    $program = Join-Path $products ($name + $(if ($aot) { '.exe' } else { '.dll' }))
    Regular-Repro $program
    $taskBuilds.Add([ordered]@{ label = $label; key = $Key; project = $taskProjects[$Key]; runtime = $Runtime; privateArtifacts = $artifacts; products = $products; program = $program; cliCacheUsed = $false })
    $taskPrograms[$Key + '-' + $Runtime] = $program
    Source-Guard-Repro ($label + '-after') $taskClone; Tool-Guard-Repro ($label + '-after')
}
function Products-Repro {
    foreach ($build in $taskBuilds) {
        foreach ($row in @(Files-Repro $build.products)) { [ordered]@{ path = $build.label + '/products/' + $row.path; bytes = $row.bytes; sha256 = $row.sha256 } }
        foreach ($file in Get-ChildItem -LiteralPath $build.privateArtifacts -File -Recurse | Where-Object { $_.Name -eq 'project.assets.json' -or $_.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal) }) {
            [ordered]@{ path = $build.label + '/graphs/' + [IO.Path]::GetRelativePath($build.privateArtifacts, $file.FullName).Replace('\', '/'); bytes = $file.Length; sha256 = Hash-Repro $file.FullName }
            $graph = Read-Repro $file.FullName
            if ($file.Name -ceq 'project.assets.json') {
                Graph-Project-Repro $graph.project.restore.projectPath
                $folders = @($graph.packageFolders.PSObject.Properties); $sources = @($graph.project.restore.sources.PSObject.Properties)
                Check-Repro 'resolved-only-private-package-folder' ($folders.Count -eq 1 -and (Full-Repro $folders[0].Name) -ceq $taskCache)
                Check-Repro 'resolved-only-explicit-offline-source' ($sources.Count -eq 1 -and (Full-Repro $sources[0].Name) -ceq $taskCache)
                Accepted-Assets-Repro $build $graph
            } else {
                foreach ($entry in $graph.projects.PSObject.Properties) {
                    Graph-Project-Repro $entry.Name; Graph-Project-Repro $entry.Value.restore.projectPath
                    foreach ($framework in $entry.Value.restore.frameworks.PSObject.Properties) {
                        foreach ($reference in $framework.Value.projectReferences.PSObject.Properties) { Graph-Project-Repro $reference.Name; Graph-Project-Repro $reference.Value.projectPath }
                    }
                }
            }
        }
    }
}
function Package-Graph-Repro($Graph) {
    # Only root-dependent project identities/output paths are excluded. Every resolved package library, target and content hash remains compared.
    $rows = [Collections.Generic.List[string]]::new(); $packageNames = @{}
    foreach ($name in @(Sorted-Repro @($Graph.libraries.PSObject.Properties.Name))) {
        $library = $Graph.libraries.PSObject.Properties[$name].Value
        if ($library.type -cne 'package') { continue }; $packageNames[$name] = $true
        $rows.Add('library|' + $name + '|' + (ConvertTo-Json -InputObject $library -Compress -Depth 100))
    }
    foreach ($targetName in @(Sorted-Repro @($Graph.targets.PSObject.Properties.Name))) {
        $rows.Add('target|' + $targetName)
        $target = $Graph.targets.PSObject.Properties[$targetName].Value
        foreach ($name in @(Sorted-Repro @($target.PSObject.Properties.Name))) {
            if ($packageNames.ContainsKey($name)) { $rows.Add('package|' + $targetName + '|' + $name + '|' + (ConvertTo-Json -InputObject $target.PSObject.Properties[$name].Value -Compress -Depth 100)) }
        }
    }
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes([string]::Join("`n", $rows)))).ToLowerInvariant()
}
function Accepted-Assets-Repro($Build, $Graph) {
    $family = switch ($Build.key) { 'dn' { 'D16' }; 'ds' { 'D16' }; 'ya' { 'Yaw' }; 'jn' { 'Joint' }; 'js' { 'Joint' }; 'g5' { 'G5' } }
    $kind = switch ($Build.key) { 'ds' { 'Session' }; 'js' { 'Session' }; 'ya' { 'Yaw' }; default { 'Numeric' } }
    $parent = $taskParents[$family]; $projectName = [IO.Path]::GetFileNameWithoutExtension($Graph.project.restore.projectPath)
    $relative = 'private-' + $kind + '-' + $Build.runtime + '/obj/' + $projectName + '/project.assets.json'
    Check-Repro 'accepted-resolved-assets-present-in-pinned-product-ledger' ($parent.products.ContainsKey($relative))
    $row = $parent.products[$relative]; $file = Under-Repro $parent.root $relative
    Check-Repro 'accepted-resolved-assets-length' ($row.exists -eq $true -and (Get-Item -LiteralPath $file).Length -eq $row.bytes)
    Pin-Repro $file $row.sha256
    Check-Repro 'fresh-resolved-package-library-target-contenthash-exact-parent' ((Package-Graph-Repro $Graph) -ceq (Package-Graph-Repro (Read-Repro $file)))
}
function Graph-Project-Repro([string]$Path) {
    $full = Full-Repro $Path
    Check-Repro 'resolved-project-owned-by-fresh-clone' ($full.StartsWith($taskClone + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))
    $relative = [IO.Path]::GetRelativePath($taskClone, $full).Replace('\', '/')
    $declared = @($taskParents.Values | ForEach-Object { $_.sources } | Where-Object { $_.exists -eq $true -and $_.path -ceq $relative })
    Check-Repro 'resolved-project-accepted-and-tracked' ($relative.EndsWith('.csproj', [StringComparison]::Ordinal) -and $declared.Count -gt 0 -and
        @($taskTracked | Where-Object { $_.path -ceq $relative }).Count -eq 1)
}
function Main-Repro($Parent, [string]$Prefix, [string]$Runtime) {
    $relative = $Prefix + '/report.json'; $entry = @($Parent.report.reports | Where-Object { $_.report -ceq $relative })
    Check-Repro 'formal-main-bound-to-aggregate-report' ($entry.Count -eq 1 -and $entry[0].status -ceq 'passed' -and $entry[0].mode -ceq 'producer' -and $entry[0].runtime -ceq $Runtime)
    $file = Under-Repro $Parent.root $relative; Pin-Repro $file $entry[0].reportSha256; $main = Read-Repro $file
    $recordedPid = $(if ($Parent -eq $taskParents.G5) { $entry[0].actualPid } else { $entry[0].processId })
    Check-Repro 'accepted-main-actual-PID-runtime' ($main.status -ceq 'passed' -and $main.processId -eq $recordedPid -and $main.runtime -ceq $Runtime -and $main.processId -gt 0)
    $null = $taskParentPids.Add([int]$main.processId); $main
}
function Tsv-Repro([string]$Path, [int]$TickColumn, [long]$Start, [string]$FinalHash, [int]$HashColumn) {
    $lines = [IO.File]::ReadAllLines($Path, $taskUtf8); Check-Repro 'suffix-exact128-tsv-rows' ($lines.Count -eq 128)
    for ($i = 0; $i -lt $lines.Count; $i++) { $fields = $lines[$i].Split("`t"); Check-Repro 'suffix-absolute-clock' ([long]$fields[$TickColumn] -eq $Start + $i + 1) }
    Check-Repro 'suffix-final-tsv-owned-hash' ($lines[-1].Split("`t")[$HashColumn] -ceq $FinalHash)
}
function Consume-Repro([string]$Key, [string]$Runtime, $Parent, [string]$Prefix, [string]$InputRelative, [string]$Phase, [string]$Lane = '') {
    $g5 = $Key -ceq 'g5'; $main = Main-Repro $Parent $Prefix $(if ($g5) { 'CoreCLR' } else { $Runtime })
    $input = Baseline-File-Repro $Parent ($Prefix + '/' + $InputRelative); $parentDirectory = Split-Path $input -Parent
    $inputHash = Hash-Repro $input
    $kind = switch ($Key) { 'dn' { 'Numeric' }; 'ds' { 'Session' }; 'ya' { 'Yaw' }; 'jn' { 'Numeric' }; 'js' { 'Session' }; 'g5' { '' } }
    $bindings = @($Parent.report.resumes | Where-Object { $_.producerPid -eq $main.processId -and $_.runtime -ceq $Runtime -and $_.ticks -eq 128 -and $_.inputSha256 -ceq $inputHash -and
        $(if ($g5) { $_.lane -ceq $Lane -and $_.seed -eq 1 } else { $_.kind -ceq $kind -and $(if ($_.PSObject.Properties['phase']) { $_.phase } else { $_.mode }) -ceq $Phase }) })
    Check-Repro 'selected-input-bound-to-formal-passed-resume' ($bindings.Count -eq 1)
    $binding = $bindings[0]; $receipt = $null
    if ($binding.PSObject.Properties['parentReportSha256']) { Check-Repro 'selected-formal-resume-pins-same-main-report' ($binding.parentReportSha256 -ceq (Hash-Repro (Join-Path $Parent.root ($Prefix + '/report.json')))) }
    if ($Key -cne 'dn') {
        $receiptPath = Join-Path $parentDirectory 'producer.json'
        $receiptHash = $(if ($g5) { $binding.producerReceiptSha256 } else { $binding.producerReportSha256 })
        Check-Repro 'formal-producer-receipt-sha-required' ($receiptHash -cmatch '^[0-9a-f]{64}$'); Pin-Repro $receiptPath $receiptHash
        $receipt = Read-Repro $receiptPath
    }
    $expectedRoot = $(if ($g5) { Join-Path $parentDirectory 'expected' } else { $parentDirectory })
    $expectedNames = $(if ($Key -ceq 'dn') { @('resume.expected.states.tsv', 'resume.expected.events.bin', 'resume.expected.final.bin') }
        elseif ($g5) { @('states.tsv', 'events.bin', 'snapshots.bin', 'final.bin') } else { @('states.tsv', 'events.bin', 'final.bin') })
    $actualNames = $(if ($Key -ceq 'dn') { @('resume.states.tsv', 'resume.events.bin', 'final.bin') } else { $expectedNames })
    $expectedFiles = @(); foreach ($name in $expectedNames) { $relative = [IO.Path]::GetRelativePath($Parent.root, (Join-Path $expectedRoot $name)).Replace('\', '/'); $expectedFiles += Baseline-File-Repro $Parent $relative }
    $tickColumn = $(if ($g5) { 2 } else { 0 }); $hashColumn = $(if ($g5) { 3 } else { 1 })
    $first = [IO.File]::ReadLines($expectedFiles[0], $taskUtf8).GetEnumerator(); try { $null = $first.MoveNext(); $start = [long]$first.Current.Split("`t")[$tickColumn] - 1 } finally { $first.Dispose() }
    $finalHash = Hash-Repro $expectedFiles[-1]
    if ($receipt) {
        Check-Repro 'producer-receipt-current-input-clock-final-PID' ($receipt.pid -eq $main.processId -and $receipt.runtime -ceq $(if ($g5) { 'CoreCLR' } else { $Runtime }) -and
            $receipt.inputSha256 -ceq (Hash-Repro $input) -and $receipt.finalSha256 -ceq $finalHash -and $receipt.startTick -eq $start -and $receipt.endTick -eq $start + 128 -and $receipt.ticks -eq 128)
        if ($Key -ceq 'ds') { Check-Repro 'D16-Session-producer-phase' ($receipt.mode -ceq 'mixed') }
        else {
            Check-Repro 'producer-role' ($receipt.mode -ceq 'producer')
            if ($receipt.PSObject.Properties['phase']) { Check-Repro 'producer-receipt-phase' ($receipt.phase -ceq $Phase) }
        }
        if ($g5) { Check-Repro 'G5-producer-frozen-scope-seed-lane-contract' ($receipt.seed -eq 1 -and $receipt.lane -ceq $Lane -and $receipt.manifestSha256 -ceq $Parent.report.manifestSha256 -and
            $receipt.contract -ceq $Parent.report.contract -and $receipt.executionContract -ceq $Parent.report.executionContract -and $receipt.architecture -ceq 'X64' -and
            $receipt.startTick -eq 1024 -and $receipt.producerPid -eq $null -and $receipt.producerRuntime -eq $null -and
            $receipt.pendingInputOrTarget -is [bool] -and $receipt.pendingInputOrTarget -eq ($Lane -cne 'R')) }
    }
    $extraNames = @(); $extraExpected = @()
    if ($Key -in @('ds', 'js')) {
        $extraNames = @('partial.states.tsv', 'partial.events.bin', 'checks.tsv')
        $extraExpected = @($expectedFiles[0], $expectedFiles[1])
        $acceptedChild = @($Parent.report.reports | Where-Object { $_.mode -ceq 'consumer' -and $_.runtime -ceq $Runtime -and $_.processId -eq $binding.consumerPid })
        Check-Repro 'accepted-session-consumer-exact-one-report' ($acceptedChild.Count -eq 1 -and $acceptedChild[0].status -ceq 'passed')
        $childReport = Under-Repro $Parent.root $acceptedChild[0].report; Pin-Repro $childReport $acceptedChild[0].reportSha256
        $child = Read-Repro $childReport
        Check-Repro 'accepted-session-consumer-report-identity-and-contract' ($child.status -ceq 'passed' -and $child.processId -eq $binding.consumerPid -and $child.runtime -ceq $Runtime -and $child.contract -ceq $main.contract)
        $checksRelative = [IO.Path]::GetRelativePath($Parent.root, (Join-Path (Split-Path $childReport -Parent) 'checks.tsv')).Replace('\', '/')
        $extraExpected += Baseline-File-Repro $Parent $checksRelative
    }
    $label = $Key + '-' + $(if ($Lane) { $Lane + '-' } else { '' }) + $Runtime; $directory = Join-Path $taskRawRoot $label
    $args = @('--output', $directory, '--resume', $input)
    if ($g5) { $args += @('--matrix-root', $taskRawRoot, '--manifest', $taskScope) }
    $program = $taskPrograms[$Key + '-' + $Runtime]; $exe = $(if ($Runtime -ceq 'CoreCLR') { $taskDotnet } else { $program })
    $argv = $(if ($Runtime -ceq 'CoreCLR') { @($program) + $args } else { $args })
    $attempt = [ordered]@{ name = $label; directory = $directory; runtime = $Runtime; parentPid = $main.processId; input = $input
        inputSha256 = $inputHash; startTick = $start; endTick = $start + 128; processId = $null; status = 'registered'; failure = $null }
    $taskConsumerAttempts.Add($attempt)
    Capacity-Repro ($label + '-start'); Source-Guard-Repro ($label + '-start') $taskClone; Tool-Guard-Repro ($label + '-start'); Raw-Guard-Repro ($label + '-start')
    Check-Repro 'private-products-fixed-before-consumer' (Same-Rows-Repro $taskProducts @(Products-Repro))
    try { $run = Invoke-Repro ('consume-' + $label) $exe $argv $taskClone; $attempt.processId = $run.processId; $attempt.status = 'os-exit-zero' }
    catch {
        $command = @($taskCommands | Where-Object { $_.name -ceq ('consume-' + $label) })
        if ($command.Count) { $attempt.processId = $command[-1].processId }
        $attempt.status = 'failed'; $attempt.failure = $_.Exception.ToString(); throw
    }
    $report = Read-Repro (Join-Path $directory 'report.json')
    $reportedChecks = $report.checks
    if ($Key -ceq 'ds') {
        # D16 Session reports a scalar tally and the explicit results separately.
        Check-Repro 'D16-session-check-count-matches-results' (($report.checks -is [int] -or $report.checks -is [long]) -and
            $report.checks -gt 0 -and $report.checks -eq (Count-Repro $report.results))
        $reportedChecks = $report.results
    }
    Check-Repro 'actual-consumer-runtime-PID-status-contract' ($report.status -ceq 'passed' -and $report.processId -eq $run.processId -and $report.runtime -ceq $Runtime -and
        $report.contract -ceq $main.contract -and (Count-Repro $report.failures) -eq 0 -and (Count-Repro $reportedChecks) -gt 0 -and
        @($reportedChecks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -eq 0)
    if ($report.PSObject.Properties['mode']) { Check-Repro 'consumer-report-role' ($report.mode -ceq 'consumer') }
    if ($report.PSObject.Properties['architecture']) { Check-Repro 'consumer-x64' ($report.architecture -ceq 'X64') }
    if ($report.PSObject.Properties['resumeInputSha256']) { Check-Repro 'consumer-report-input-sha' ($report.resumeInputSha256 -ceq (Hash-Repro $input)) }
    if ($Key -in @('jn', 'js', 'g5')) { Check-Repro 'consumer-execution-contract' ($report.executionContract -ceq $Parent.report.executionContract) }
    # A PID from an unrelated, completed historical run can be recycled.
    # Bind this report to the actual new process lifetime instead.
    # ConvertFrom-Json can return a DateTime; parsing its culture string would
    # discard its UTC kind and fractional seconds. Preserve either representation.
    $consumerStartedUtc = $(if ($report.startedUtc -is [DateTime]) { [DateTimeOffset]$report.startedUtc }
        else { [DateTimeOffset]::Parse($report.startedUtc) })
    Check-Repro 'actual-consumer-report-within-process-lifetime' ($consumerStartedUtc -ge [DateTimeOffset]::Parse($run.record.osStartedUtc) -and
        $consumerStartedUtc -le [DateTimeOffset]::Parse($run.record.osExitedUtc))
    Check-Repro 'distinct-actual-consumer-PID' ($run.processId -ne $main.processId -and $taskConsumerPids.Add($run.processId))
    for ($i = 0; $i -lt $expectedNames.Count; $i++) { Equal-Repro ($label + '-' + $actualNames[$i]) $expectedFiles[$i] (Join-Path $directory $actualNames[$i]) }
    for ($i = 0; $i -lt $extraNames.Count; $i++) { Equal-Repro ($label + '-' + $extraNames[$i]) $extraExpected[$i] (Join-Path $directory $extraNames[$i]) }
    $found = @(Get-ChildItem -LiteralPath $directory -File -Recurse | Where-Object { $_.Extension -in @('.bin', '.tsv') } |
        ForEach-Object { [IO.Path]::GetRelativePath($directory, $_.FullName).Replace('\', '/') })
    Check-Repro 'consumer-all-bin-tsv-exact-shape' ([string]::Join('|', @(Sorted-Repro $found)) -ceq [string]::Join('|', @(Sorted-Repro (@($actualNames) + $extraNames))))
    Tsv-Repro (Join-Path $directory $actualNames[0]) $tickColumn $start $finalHash $hashColumn
    if ($Key -cne 'dn') {
        $consumer = Read-Repro (Join-Path $directory 'consumer.json')
        Check-Repro 'consumer-receipt-PID-runtime-128-input-final' ($consumer.pid -eq $run.processId -and $consumer.producerPid -eq $main.processId -and $consumer.runtime -ceq $Runtime -and
            $consumer.startTick -eq $start -and $consumer.endTick -eq $start + 128 -and $consumer.ticks -eq 128 -and $consumer.inputSha256 -ceq (Hash-Repro $input) -and $consumer.finalSha256 -ceq $finalHash)
        if ($Key -ceq 'ds') { Check-Repro 'D16-consumer-receipt-mode' ($consumer.mode -ceq 'mixed') } else { Check-Repro 'consumer-receipt-role' ($consumer.mode -ceq 'consumer') }
        if ($consumer.PSObject.Properties['phase']) { Check-Repro 'consumer-receipt-phase' ($consumer.phase -ceq $Phase) }
        if ($consumer.PSObject.Properties['architecture']) { Check-Repro 'consumer-receipt-x64' ($consumer.architecture -ceq 'X64') }
        if ($g5) { Check-Repro 'G5-consumer-manifest-contract-lane-seed' ($consumer.manifestSha256 -ceq $Parent.report.manifestSha256 -and $consumer.contract -ceq $Parent.report.contract -and
            $consumer.executionContract -ceq $Parent.report.executionContract -and $consumer.lane -ceq $Lane -and $consumer.seed -eq 1 -and $consumer.architecture -ceq 'X64' -and
            $consumer.producerRuntime -ceq 'CoreCLR' -and $consumer.pendingInputOrTarget -is [bool] -and $consumer.pendingInputOrTarget -eq $receipt.pendingInputOrTarget) }
    }
    $taskConsumers.Add([ordered]@{ name = $label; runtime = $Runtime; actualPid = $run.processId; parentPid = $main.processId; input = $input; inputSha256 = Hash-Repro $input
        finalSha256 = $finalHash; startTick = $start; endTick = $start + 128; ticks = 128; reportSha256 = Hash-Repro (Join-Path $directory 'report.json')
        osStartedUtc = $run.record.osStartedUtc; osExitedUtc = $run.record.osExitedUtc; reportStartedUtc = $report.startedUtc
        startup = 'fresh built product and public full Load' })
    $taskConsumerRawPins[$directory] = @(Files-Repro $directory)
    Source-Guard-Repro ($label + '-end') $taskClone; Tool-Guard-Repro ($label + '-end'); Raw-Guard-Repro ($label + '-end')
    Check-Repro 'private-products-fixed-after-consumer' (Same-Rows-Repro $taskProducts @(Products-Repro))
    $attempt.status = 'passed'
}
try {
    Check-Repro 'Windows-x64-host' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    Pin-Repro $taskConfigPath $AcceptanceManifestSha256; $taskConfig = Read-Repro $taskConfigPath
    Check-Repro 'manifest-schema-and-complete-final-parent-parameters' ($taskConfig.schemaVersion -eq 1 -and $taskConfig.sourceCommit -cmatch '^[0-9a-f]{40}([0-9a-f]{24})?$')
    foreach ($family in @('D16', 'Yaw', 'Joint', 'G5')) { Disjoint-Repro ($family + '-parent-vs-output-pre-mutation') (Full-Repro $taskConfig.parents.$family.directory) $taskOutput }
    Disjoint-Repro 'NuGet-supply-vs-output-pre-mutation' (Full-Repro $taskConfig.nugetSupply) $taskOutput
    Disjoint-Repro 'external-native-tools-vs-output-pre-mutation' (Full-Repro $taskConfig.nativeToolchainRoot) $taskOutput
    Disjoint-Repro 'SDK-archive-file-vs-output-pre-mutation' (Full-Repro $taskConfig.sdkArchive) $taskOutput
    Disjoint-Repro 'manifest-file-vs-output-pre-mutation' $taskConfigPath $taskOutput
    $null = New-Item -ItemType Directory -Path $taskOutput; $taskOutputCreated = $true
    $taskCommit = Git-Text-Repro $taskRoot @('rev-parse', 'HEAD'); $taskTree = Git-Text-Repro $taskRoot @('rev-parse', 'HEAD^{tree}')
    $taskObjectFormat = Git-Text-Repro $taskRoot @('rev-parse', '--show-object-format')
    Check-Repro 'clean-exact-committed-HEAD' ($taskCommit -ceq $taskConfig.sourceCommit -and (Git-Bytes-Repro $taskRoot @('status', '--porcelain=v1', '-z', '--untracked-files=all')).Length -eq 0)
    Check-Repro 'supported-Git-object-format' ($taskObjectFormat -in @('sha1', 'sha256'))
    $taskTracked = @(Blob-Manifest-Repro $taskRoot @(Tracked-Repro $taskRoot $taskCommit))
    Json-Repro (Join-Path $taskOutput 'tracked-source.json') $taskTracked
    Source-Guard-Repro 'original-before' $taskRoot
    $helperRelative = 'eng/verify-physics-source-repro.ps1'; $helperRow = @($taskTracked | Where-Object { $_.path -ceq $helperRelative })
    Check-Repro 'executing-committed-canonical-helper' ($helperRow.Count -eq 1 -and (Full-Repro $PSCommandPath) -ceq (Under-Repro $taskRoot $helperRelative) -and (Hash-Repro $PSCommandPath) -ceq $helperRow[0].sha256)
    $taskStage = 'accepted-parent-input-pins'
    foreach ($family in @('D16', 'Yaw', 'Joint', 'G5')) { $null = Parent-Repro $family $taskConfig.parents.$family }
    Baseline-Code-Repro
    $taskScope = Under-Repro $taskRoot 'eng/fixtures/physics-stabilization-g5-v19/scope-manifest.json'
    Pin-Repro $taskScope $taskParents.G5.report.manifestSha256
    $taskStage = 'bundle-clone-whole-source-proof'
    $null = Invoke-Repro 'bundle' 'git' @('-c', ('safe.directory=' + $taskRoot.Replace('\', '/')), 'bundle', 'create', $taskBundle, 'HEAD')
    Pin-Repro $taskBundle
    $null = Invoke-Repro 'clone' 'git' @('clone', '--config', 'core.autocrlf=false', '--no-checkout', '--no-local', '--no-hardlinks', $taskBundle, $taskClone)
    $null = Invoke-Repro 'checkout' 'git' @('-c', ('safe.directory=' + $taskClone.Replace('\', '/')), '-c', 'core.autocrlf=false', 'checkout', '--detach', $taskCommit) $taskClone
    Check-Repro 'clone-core-autocrlf-false' ((Git-Text-Repro $taskClone @('config', '--get', 'core.autocrlf')) -ceq 'false')
    Source-Guard-Repro 'clone-before-tools' $taskClone
    $cloneBlobs = @(Blob-Manifest-Repro $taskClone @(Tracked-Repro $taskClone $taskCommit))
    Json-Repro (Join-Path $taskOutput 'clone-blob-source.json') $cloneBlobs
    Check-Repro 'clone-whole-blob-length-rawsha-proof' (Same-Rows-Repro $taskTracked $cloneBlobs)
    foreach ($item in @(Get-ChildItem -LiteralPath $taskClone -Force -Recurse | Where-Object { $_.FullName -notmatch '[\\/]\.git([\\/]|$)' })) {
        Check-Repro 'no-generated-carryover-before-tools' ($item.FullName -notmatch '[\\/](bin|obj|\.tools|\.cache|\.engine)([\\/]|$)')
    }
    $taskStage = 'explicit-supplied-tools'
    $resolverOverrides = @('MSBuildSDKsPath', 'MSBUILD_EXE_PATH', 'MSBuildExtensionsPath', 'MSBuildExtensionsPath32', 'MSBuildExtensionsPath64',
        'DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR', 'DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR', 'DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER',
        'DOTNET_ROLL_FORWARD', 'DOTNET_ROLL_FORWARD_TO_PRERELEASE', 'NUGET_FALLBACK_PACKAGES')
    foreach ($name in (@('DOTNET_ROOT', 'DOTNET_ROOT_X64', 'DOTNET_CLI_HOME', 'NUGET_PACKAGES', 'NUGET_HTTP_CACHE_PATH', 'LIB', 'DOTNET_CLI_TELEMETRY_OPTOUT',
        'DOTNET_NOLOGO', 'DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER', 'DOTNET_MULTILEVEL_LOOKUP', 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE') + $resolverOverrides)) {
        $taskEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    }
    # PowerShell converts a null string argument to an empty environment value.
    # An empty MSBuildSDKsPath overrides SDK discovery, so remove the entry.
    foreach ($name in $resolverOverrides) { Remove-Item -LiteralPath ('Env:' + $name) -ErrorAction SilentlyContinue }
    $taskCache = Join-Path $taskClone '.cache/nuget/packages'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_ROOT = Join-Path $taskClone '.tools/dotnet'; $env:DOTNET_CLI_HOME = Join-Path $taskOutput 'h'; $env:NUGET_PACKAGES = $taskCache
    $env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $taskOutput 'h/http'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $archive = Full-Repro $taskConfig.sdkArchive; Pin-Repro $archive
    $sdkLock = Read-Repro (Join-Path $taskClone 'eng/dependencies.json')
    Check-Repro 'locked-SDK-archive-SHA512' ((Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash.ToLowerInvariant() -ceq $sdkLock.sdk.sha512)
    Capacity-Repro 'before-fresh-SDK' (4294967296 + (Get-Item -LiteralPath $archive).Length + 2147483648)
    $download = Join-Path $taskClone '.tools/downloads'; $null = New-Item -ItemType Directory -Path $download
    Copy-Item -LiteralPath $archive -Destination (Join-Path $download ('dotnet-sdk-' + $sdkLock.sdk.version + '-win-x64.zip'))
    Check-Repro 'SDK-placement-empty-before-bootstrap' (-not (Test-Path -LiteralPath (Join-Path $taskClone '.tools/dotnet')))
    $pwsh = (Get-Process -Id $PID).Path
    $null = Invoke-Repro 'bootstrap-fresh-SDK' $pwsh @('-NoProfile', '-NonInteractive', '-File', (Join-Path $taskClone 'eng/bootstrap.ps1')) $taskClone
    $sdkVersion = Invoke-Repro 'SDK-version' $taskDotnet @('--version') $taskClone
    Check-Repro 'fresh-SDK-exact-version' ($sdkVersion.stdout.Trim() -ceq $sdkLock.sdk.version)
    $null = Invoke-Repro 'SDK-info' $taskDotnet @('--info') $taskClone
    $taskToolBefore = @(Files-Repro (Join-Path $taskClone '.tools/dotnet')); Json-Repro (Join-Path $taskOutput 'fresh-SDK-tree.json') $taskToolBefore
    $supply = Full-Repro $taskConfig.nugetSupply; $supplyRows = @(Files-Repro $supply)
    Disjoint-Repro 'NuGet-supply-vs-output' $supply $taskOutput
    Check-Repro 'explicit-package-supply-not-empty' ($supplyRows.Count -gt 0)
    Capacity-Repro 'before-private-package-copy' (Sum-Bytes-Repro $supplyRows 4294967296)
    Json-Repro (Join-Path $taskOutput 'supplied-package-files.json') $supplyRows
    $null = New-Item -ItemType Directory -Path $taskCache -Force
    foreach ($item in @(Get-ChildItem -LiteralPath $supply -Force)) { Copy-Item -LiteralPath $item.FullName -Destination $taskCache -Recurse }
    $taskSeedBefore = @(Files-Repro $taskCache)
    Check-Repro 'private-package-copy-all-shape-bytes' (Same-Rows-Repro $supplyRows $taskSeedBefore)
    Json-Repro (Join-Path $taskOutput 'private-package-seed.json') $taskSeedBefore
    Json-Repro (Join-Path $taskOutput 'WindowsSDK-package-hash-domains.json') @(Package-Receipts-Repro)
    $taskNativeRoot = Full-Repro $taskConfig.nativeToolchainRoot; $taskLinker = Under-Repro $taskNativeRoot 'bin/Hostx64/x64/link.exe'; $taskLibCreator = Under-Repro $taskNativeRoot 'bin/Hostx64/x64/lib.exe'
    Regular-Repro $taskLinker; Regular-Repro $taskLibCreator
    $taskNativeBefore = @(Native-Rows-Repro); Json-Repro (Join-Path $taskOutput 'external-MSVC-bin-lib.json') $taskNativeBefore
    $sdkPackageRoot = Join-Path $taskCache 'microsoft.windows.sdk.cpp.x64/10.0.26100.9169/c'
    $env:LIB = [string]::Join(';', @((Join-Path $taskNativeRoot 'lib/x64'), (Join-Path $sdkPackageRoot 'um/x64'), (Join-Path $sdkPackageRoot 'ucrt/x64')))
    $null = Invoke-Repro 'restore-WindowsSDK-locked-offline' $taskDotnet @('restore', (Join-Path $taskClone 'eng/WindowsSdk/WindowsSdk.csproj'), '--locked-mode', '--source', $taskCache, '--no-http-cache',
        '--artifacts-path', (Join-Path $taskOutput 'w'), '-p:NuGetAudit=false', '-p:RestoreFallbackFolders=', '-p:RestoreAdditionalProjectSources=',
        ('-p:RestoreConfigFile=' + (Join-Path $taskClone 'NuGet.Config'))) $taskClone
    Source-Guard-Repro 'after-WindowsSDK-locked-restore' $taskClone; Tool-Guard-Repro 'after-WindowsSDK-locked-restore'
    $taskStage = 'twelve-fresh-private-builds'
    foreach ($key in $taskProjects.Keys) { foreach ($runtime in @('CoreCLR', 'NativeAOT')) { Build-Repro $key $runtime } }
    Check-Repro 'twelve-independent-fresh-products' ($taskBuilds.Count -eq 12)
    $taskProducts = @(Products-Repro); Json-Repro (Join-Path $taskOutput 'private-products-and-graphs-before.json') $taskProducts
    Check-Repro 'resolved-private-graphs-present' (@($taskProducts | Where-Object { $_.path.EndsWith('project.assets.json', [StringComparison]::Ordinal) }).Count -ge 12)
    $taskStage = 'eighteen-fresh-PID-full128-consumers'
    $null = New-Item -ItemType Directory -Path $taskRawRoot
    foreach ($runtime in @('CoreCLR', 'NativeAOT')) {
        Consume-Repro 'dn' $runtime $taskParents.D16 ('Numeric-' + $runtime) 'resume.snapshot.bin' 'mixed'
        Consume-Repro 'ds' $runtime $taskParents.D16 ('Session-' + $runtime) 'mixed/pending.bin' 'mixed'
        Consume-Repro 'ya' $runtime $taskParents.Yaw ('Yaw-' + $runtime) 'mid/pending.bin' 'mid'
        Consume-Repro 'jn' $runtime $taskParents.Joint ('Numeric-' + $runtime) 'pending/pending.bin' 'pending'
        Consume-Repro 'js' $runtime $taskParents.Joint ('Session-' + $runtime) 'mixed/pending.bin' 'mixed'
        foreach ($lane in @('R', 'D16', 'Y17', 'J18')) { Consume-Repro 'g5' $runtime $taskParents.G5 'CoreCLR' ($lane + '-00000001/checkpoints/tick-1024/checkpoint.bin') 'checkpoint' $lane }
    }
    Check-Repro 'exact18-new-PID128-suffixes' ($taskConsumers.Count -eq 18 -and $taskConsumerPids.Count -eq 18)
    Check-Repro 'exact74-all-bin-tsv-full-comparisons' ($taskComparisons.Count -eq 74)
    $taskStage = 'final-closure'
    Source-Guard-Repro 'original-after' $taskRoot; Source-Guard-Repro 'clone-after' $taskClone; Tool-Guard-Repro 'final'; Raw-Guard-Repro 'final'
    Check-Repro 'package-supply-original-unchanged' (Same-Rows-Repro $supplyRows @(Files-Repro $supply))
    $afterProducts = @(Products-Repro); Json-Repro (Join-Path $taskOutput 'private-products-and-graphs-after.json') $afterProducts
    Check-Repro 'all-private-products-graphs-immutable' (Same-Rows-Repro $taskProducts $afterProducts)
    Json-Repro (Join-Path $taskOutput 'accepted-input-pins.json') @($taskInputPins.Values)
    Json-Repro (Join-Path $taskOutput 'consumer-raw-files.json') @(Files-Repro $taskRawRoot)
    $taskStage = 'complete'
} catch {
    $taskFailure = $_.Exception.ToString()
    foreach ($attempt in $taskConsumerAttempts) { if ($attempt.status -cne 'passed') { $attempt.status = 'failed'; $attempt.failure = $taskFailure } }
}
finally {
    foreach ($process in $taskConsumerHandles) { $process.Dispose() }
    foreach ($name in $taskEnvironment.Keys) {
        if ($null -eq $taskEnvironment[$name]) { Remove-Item -LiteralPath ('Env:' + $name) -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($name, $taskEnvironment[$name], 'Process') }
    }
    if ($taskOutputCreated) {
        Json-Repro (Join-Path $taskOutput 'accepted-input-pins.json') @($taskInputPins.Values)
        if (Test-Path -LiteralPath $taskRawRoot -PathType Container) { Json-Repro (Join-Path $taskOutput 'consumer-raw-files.json') @(Files-Repro $taskRawRoot) }
    }
}
$taskFinalReport = [ordered]@{
    schemaVersion = 1; status = $(if ($null -eq $taskFailure -and $taskStage -ceq 'complete') { 'passed' } else { 'failed' }); stage = $taskStage; failure = $taskFailure
    sourceRoot = $taskRoot; cloneRoot = $taskClone; sourceCommit = $taskCommit; sourceTree = $taskTree; gitObjectFormat = $taskObjectFormat
    trackedSourceCount = $taskTracked.Count; trackedSourceManifestSha256 = $(if (Test-Path -LiteralPath (Join-Path $taskOutput 'tracked-source.json')) { Hash-Repro (Join-Path $taskOutput 'tracked-source.json') } else { $null })
    acceptanceManifestSha256 = $AcceptanceManifestSha256; sourceBundleSha256 = $(if (Test-Path -LiteralPath $taskBundle) { Hash-Repro $taskBundle } else { $null })
    executingHost = [ordered]@{ machineName = [Environment]::MachineName; OS = [Runtime.InteropServices.RuntimeInformation]::OSDescription; architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString() }
    baselineSourceBridges = $taskBridges.ToArray(); commands = $taskCommands.ToArray(); builds = $taskBuilds.ToArray(); consumers = $taskConsumers.ToArray()
    consumerAttempts = $taskConsumerAttempts.ToArray(); capacity = $taskCapacity.ToArray(); checks = $taskChecks.ToArray()
    byteComparisons = $taskComparisons.ToArray(); comparisonCount = $taskComparisons.Count; comparedBytes = (Sum-Bytes-Repro $taskComparisons)
    cliProductCacheUsed = $false; emptyPackageCacheProof = $false; hostedCiExecuted = $false; arm64Executed = $false; gpu = $false; fullG5Certificate = $false
    scope = 'Committed whole-source binary Git blob/working/clone proof; fresh pinned SDK extraction and explicit same-host offline package/native tool supply; 12 fresh private builds and 18 selected new-PID full128 suffixes. Selected saved-parent compatibility, not repeated long matrices, performance, all foundation, GPU, ARM64 or hosted CI certification. Parent gaps and false performance flags remain unchanged.'
}
if ($taskOutputCreated) { Json-Repro (Join-Path $taskOutput 'report.json') $taskFinalReport }
else { ConvertTo-Json -InputObject $taskFinalReport -Depth 100 | Write-Output }
if ($taskFailure) { Write-Error $taskFailure; exit 1 }
