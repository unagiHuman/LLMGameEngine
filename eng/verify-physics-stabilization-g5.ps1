#Requires -Version 7.3
# OUTER v19 preparation only. The root executor must freeze the explicit stabilization source,
# copy this separate reviewed G5 v2 Probe, and finish verification before invocation.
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
$taskMetadataRoot = Join-Path $taskRoot 'eng/fixtures/physics-stabilization-g5-v19'
$taskAllowed = Join-Path $taskRoot 'artifacts'
if (-not $taskOutput.StartsWith($taskAllowed + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $taskOutput)) { throw 'Use a fresh output below SourceRoot/artifacts.' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$taskHelperPath = [IO.Path]::GetFullPath($PSCommandPath)
$taskCanonicalHelperPath = Join-Path $taskRoot 'eng/verify-physics-stabilization-g5.ps1'
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProps = Join-Path $taskRoot 'Directory.Build.props'
$taskTargets = Join-Path $taskRoot 'Directory.Build.targets'
$taskNuget = Join-Path $taskRoot 'NuGet.Config'
$taskGlobal = Join-Path $taskRoot 'global.json'
$taskCache = Join-Path $taskRoot '.cache/nuget/packages'
$taskPowercfg = Join-Path $env:SystemRoot 'System32/powercfg.exe'
$taskCommandTimeoutMilliseconds = 30 * 60 * 1000
$taskProducerDeadlineMilliseconds = 7500 * 1000 # 7200-second Probe limit plus receipt/cleanup grace; liveness only.
$taskProjects = [ordered]@{
    Numeric = Join-Path $taskRoot 'tests/Engine.Physics.Stabilization.G5.Probe/Engine.Physics.Stabilization.G5.Probe.csproj'
}
$taskBaseDirectories = @('src/Engine.Core', 'src/Engine.Physics', 'tests/Engine.Physics.Stabilization.G5.Probe')
$taskRequiredSpecs = @('spec/physics-dynamics-v1.md', 'spec/physics-dynamic-controller-v16.md',
    'spec/physics-yaw-carry-v17.md', 'spec/physics-joint-controller-v18.md', 'spec/physics-joint-ccd-v4.md', 'spec/physics-stabilization-v19.md')
$taskProfile = 'physics-g5-stabilization-v19-numeric-win-x64-single-v2-draft'
$taskContract = 'physics-g5-stabilization-v19-r-d16-y17-j18-fixed4seed-fullraw-checkpoint128-v2'
$taskManifestSha256 = '210cb63925bcb1c76052df0670ca2588879134b11869b33059acd94c08ae8442'
$taskDraftManifestSha256 = '7097f3cca10e7ca0f8848b05659f326d888f0372fda86b40f6b18d08cf36a7b9'
$taskExecutionContract = 'physics-dynamics-warm-joint-sphereccd-sub4-iter12-pos16-v1|physics-dynamics-capsule-compound-angularpose-coldwarm-fullsave-v2|physics-shape-private-iter12-final-omega16-substep-v2|physics-island-minid-sleep-tick64-wake-component-limitcache-atomic-v3|physics-kinematic-translation-target64-infinitemass-delta1over8-fixedq-pending-fullsave-v8|physics-layer1bit-mask32-disabled4560-trigger-tickend-pairs-enterstayexit-atomic-fullsave-v7|physics-contact-normal-angular-sub4-iter8-pos16-v0|physics-friction-disk2-rne-v1|physics-shape-gjk64-ca64-bisect32-guard1024-band4096-qnorm8-numericalpredicate-certifiedexit-v3|physics-dynamiccontroller-infinite-unitY-plane-support-horizontal-straighttarget-kinematicccd-primitive-explicitccd-fullsave-v16|physics-yawboxcarry-only-absolutetick-nlerp-forwardanchor-norm8-guard20-cylinder-fullsave-v17|physics-jointcontroller-infinite-unitY-plane-support-horizontal-straighttarget-primitive-explicitccd-ballhinge32-jointcontactclosure-fullsave-v18|controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1|controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5|physics-joint18-friction-jointnormal-batchschur32-cone64-alpha32-reset-counterlambda-relativework-atomic-v1|physics-jointccd-closure-schur32-contact32-toi12-motoronce-pospath4096-atomic-v4|physics-joint-ball-hinge-cordic-gauss-q32.32-v1|physics-shape-joint-nullspace-row32-ldl64-inv4096-fullprojection-commoncap025-q32.32-v2|physics-q32.32-rotation-rne-checked-v0|physics-q32.32-vector-rne-checked-v0|fix64-q32.32-rne-checked-v1-prototype|physics-stabilization-explicitoptin-allnormal64-zero-prune-fullinequalities-normal32-friction32-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-originalquat4-degree6-bernstein32-midpointtol65536-sphereboxposition1024-quietplane1024-staticUnitY-supportwake-recoverednonPlane-oldwake-path1048576-sub16-tightnormSminus16-maxcomponent4SEoverRplus4-min8-oldfallback-v19-v6'
$taskLanes = @('R', 'D16', 'Y17', 'J18')
$taskSeeds = @([uint32]1, [uint32]324508639, [uint32]610839777, [uint32]3237998081)
$taskCanonical = @('events.bin', 'final.bin', 'snapshots.bin', 'states.tsv')
$taskScopeGaps = @(
    'Original 12-scenario/four-hour/200-GiB proposal remains unexecuted.',
    'Long Session/ECS/Game/SDK/GPU and general Alpha are not measured by this numeric harness.',
    'D16/J18 prescribed-kinematic external work and stabilization energy are unmeasured.',
    'Pure solver kernel timing is unmeasured; public Step timing cannot isolate it.',
    'Initial Joint fixture is Ball-only. Hinge axis/limit/Motor quality is not reached here.',
    'Repeated Actor input and trigger cycles do not certify repeated solid contact, all-Joint-island sleep, or general phase coverage.',
    'Cross-runtime/repeat/full-source/product/environment acceptance is pending the independent serial helper.',
    'Other CPU/ARM64/parallel/CI/fresh-clone/formal save point remains uncertified.'
)
$taskChecks = [Collections.Generic.List[object]]::new()
$taskCommands = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskRawValidation = [Collections.Generic.List[object]]::new()
$taskPerformance = [Collections.Generic.List[object]]::new()
$taskEnvironmentWindows = [Collections.Generic.List[object]]::new()
$taskEnvironmentQualifications = [Collections.Generic.List[object]]::new()
$taskPrograms = @{}; $taskRuns = @{}
$taskEventOffsets = @{}
$taskSourcesBefore = @(); $taskLocksBefore = @(); $taskProductsBefore = @(); $taskRawBefore = @()
$taskSourcesAfter = @(); $taskLocksAfter = @(); $taskProductsAfter = @(); $taskRawAfter = @()
$taskSourceChanges = @(); $taskLockChanges = @(); $taskProductChanges = @(); $taskRawChanges = @()
$taskInputRows = @(); $taskInputPaths = @(); $taskEnvironmentBefore = $null; $taskEnvironmentClosure = $null
$taskFailure = $null; $taskStage = 'preflight'; $taskComparedBytes = 0L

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
function Assert-G5([string]$Name, [bool]$Passed) { if (-not $Passed) { throw $Name } }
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
function ServerClass-G5([string]$Command, [string]$ExecutablePath) {
    # Exact known server launch forms only. Full command lines remain local and
    # never enter receipts, diagnostics or logs. Names alone never establish idle.
    if (-not $Command -or -not $ExecutablePath -or $Command.Length -gt 32768) { return 'unknown' }
    try {
        if ((Hash-G5 $ExecutablePath) -cne (Hash-G5 $taskDotnet)) { return 'unknown' }
        $sdkVersion = (Get-Content -LiteralPath $taskGlobal -Raw | ConvertFrom-Json).sdk.version
        $sdk = Join-Path (Split-Path $taskDotnet -Parent) ('sdk/' + $sdkVersion)
        $prefix = '^\s*"?' + [Regex]::Escape($ExecutablePath) + '"?\s+(?:exec\s+)?'
        $compiler = [Regex]::Match($Command, $prefix + '"?([^"\r\n]+[\\/]Roslyn[\\/]bincore[\\/]VBCSCompiler\.dll)"?\s+-pipename:[A-Za-z0-9_.+\-]+\s*$', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if ($compiler.Success -and (Hash-G5 $compiler.Groups[1].Value) -ceq (Hash-G5 (Join-Path $sdk 'Roslyn/bincore/VBCSCompiler.dll'))) {
            return 'known-compiler-server-candidate'
        }
        $node = [Regex]::Match($Command, $prefix + '"?([^"\r\n]+[\\/]MSBuild\.dll)"?\s+/nologo\s+/nodemode:1\s+/nodeReuse:true\s+/low:false\s*$', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if ($node.Success -and (Hash-G5 $node.Groups[1].Value) -ceq (Hash-G5 (Join-Path $sdk 'MSBuild.dll'))) {
            return 'known-msbuild-node-server-candidate'
        }
    } catch { return 'unknown' }
    return 'active-or-unclassified-tool'
}
function Environment-G5([string]$Name) {
    $issues = [Collections.Generic.List[object]]::new(); $cpuSource = 'cim'; $cpus = @()
    try {
        $cpus = @(Get-CimInstance -ClassName Win32_Processor -OperationTimeoutSec 5 -ErrorAction Stop | Sort-Object DeviceID | ForEach-Object {
            [ordered]@{ deviceId = $_.DeviceID; name = $_.Name; manufacturer = $_.Manufacturer; processorId = $_.ProcessorId
                architecture = $_.Architecture; cores = $_.NumberOfCores; logicalProcessors = $_.NumberOfLogicalProcessors }
        })
        if ($cpus.Count -eq 0 -or @($cpus | Where-Object { [string]::IsNullOrWhiteSpace($_.name) }).Count -gt 0) { throw 'CPU identity is incomplete.' }
    } catch {
        $issues.Add([ordered]@{ code = 'cpu-cim-unavailable'; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult })
        $cpuSource = 'registry-fallback'
        try {
            $cpus = @(Get-ChildItem -LiteralPath 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor' -ErrorAction Stop | Sort-Object PSChildName | ForEach-Object {
                $entry = Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction Stop
                [ordered]@{ logicalIndex = $_.PSChildName; name = $entry.ProcessorNameString; vendorIdentifier = $entry.VendorIdentifier; identifier = $entry.Identifier }
            })
            if ($cpus.Count -eq 0 -or @($cpus | Where-Object { [string]::IsNullOrWhiteSpace($_.name) }).Count -gt 0) { throw 'Registry CPU identity is incomplete.' }
        } catch {
            $issues.Add([ordered]@{ code = 'cpu-registry-unavailable'; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult })
            $cpus = @(); $cpuSource = 'unknown'
        }
    }
    # This utility is environment evidence, not a production/Build dependency.
    # Absence/read denial must remain unqualified evidence, not numeric failure.
    $powerTool = [ordered]@{ path = $taskPowercfg; exists = $null; bytes = $null; sha256 = $null }
    try {
        $powerTool.exists = Test-Path -LiteralPath $taskPowercfg -PathType Leaf -ErrorAction Stop
        if ($powerTool.exists) { $powerTool.bytes = (Get-Item -LiteralPath $taskPowercfg -ErrorAction Stop).Length; $powerTool.sha256 = Hash-G5 $taskPowercfg }
        else { $issues.Add([ordered]@{ code = 'power-tool-unavailable'; detail = 'Read-only power utility is absent.' }) }
    } catch { $issues.Add([ordered]@{ code = 'power-tool-unavailable'; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult }) }
    $power = [ordered]@{ name = $Name + '-power-settings'; exitCode = $null; failure = 'Power query/metadata unavailable.' }
    try { $power = Invoke-G5 ($Name + '-power-settings') $taskPowercfg @('/query') 30000 }
    catch { $issues.Add([ordered]@{ code = 'power-command-metadata-unavailable'; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult }) }
    $powerHash = $null
    if ($power.exitCode -eq 0 -and $null -eq $power.failure) { $powerHash = $power.logSha256 }
    else { $issues.Add([ordered]@{ code = 'power-settings-unavailable'; detail = 'Read-only power query did not exit successfully.' }) }
    $candidates = @(); $metadata = @()
    try { $candidates = @(Get-Process -ErrorAction Stop | Where-Object { $_.Id -ne $PID -and $_.ProcessName -match '^(dotnet|Engine\..*|MSBuild|VBCSCompiler|ilc|slangc)$' } | Sort-Object Id) }
    catch { $issues.Add([ordered]@{ code = 'process-inventory-unavailable'; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult }) }
    if ($candidates.Count -gt 0) {
        try { $metadata = @(Get-CimInstance -ClassName Win32_Process -OperationTimeoutSec 5 -ErrorAction Stop | Where-Object { $_.ProcessId -in $candidates.Id }) }
        catch { $issues.Add([ordered]@{ code = 'process-command-metadata-unavailable'; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult }) }
    }
    $observations = [Collections.Generic.List[object]]::new()
    foreach ($process in $candidates) {
        $class = 'unknown'; $commandHash = $null; $executableHash = $null; $startTicks = $null; $cpuTicks = $null
        try {
            $meta = @($metadata | Where-Object { $_.ProcessId -eq $process.Id })
            if ($meta.Count -eq 1 -and $meta[0].CommandLine -and $meta[0].ExecutablePath) {
                $command = [string]$meta[0].CommandLine
                $commandHash = HashBytes-G5 ($taskUtf8.GetBytes($command))
                $executableHash = Hash-G5 ([string]$meta[0].ExecutablePath)
                $class = ServerClass-G5 $command ([string]$meta[0].ExecutablePath)
                $command = $null
            }
            $startTicks = $process.StartTime.ToUniversalTime().Ticks; $cpuTicks = $process.TotalProcessorTime.Ticks
        } catch { $issues.Add([ordered]@{ code = 'process-observation-unavailable'; pid = $process.Id; detail = $_.Exception.GetType().Name; hResult = $_.Exception.HResult }) }
        $observations.Add([ordered]@{ pid = $process.Id; name = $process.ProcessName; class = $class; processStartedUtcTicks = $startTicks
            totalCpuTicks = $cpuTicks; commandLineSha256 = $commandHash; executableSha256 = $executableHash })
    }
    $identity = [ordered]@{ os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        hostArchitecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
        cpuSource = $cpuSource; cpu = $cpus; logicalProcessorCount = [Environment]::ProcessorCount
        processorIdentifier = $env:PROCESSOR_IDENTIFIER; powerSettingsSha256 = $powerHash; powerTool = $powerTool
        stopwatchFrequency = [Diagnostics.Stopwatch]::Frequency }
    $result = [ordered]@{ name = $Name; identity = $identity; unavailable = $issues.ToArray(); processes = $observations.ToArray()
        selectedPowerCommand = $power; capturedUtc = [DateTimeOffset]::UtcNow.ToString('O')
        scope = 'Read-only CPU/power and known tool process boundary observations. Unknown metadata is unqualified; no full command lines, shutdown or unrelated kill. CPU clocks/temperature/affinity and all OS scheduling are uncontrolled.' }
    $taskEnvironmentWindows.Add($result); Json-G5 (Join-Path $taskOutput ($Name + '-environment.json')) $result
    return $result
}
function QualifyEnvironment-G5([string]$Name, $Start, $End, [switch]$IdentityOnly) {
    $reasons = [Collections.Generic.List[object]]::new(); $idle = [Collections.Generic.List[object]]::new()
    foreach ($snapshot in @($taskEnvironmentBefore, $Start, $End)) {
        foreach ($unavailable in $snapshot.unavailable) { $reasons.Add([ordered]@{ snapshot = $snapshot.name; code = $unavailable.code; observation = $unavailable }) }
        if ((ConvertTo-Json -InputObject $snapshot.identity -Depth 30 -Compress) -cne
            (ConvertTo-Json -InputObject $taskEnvironmentBefore.identity -Depth 30 -Compress)) {
            $reasons.Add([ordered]@{ snapshot = $snapshot.name; code = 'fixed-host-power-identity-changed' })
        }
    }
    $ids = $(if ($IdentityOnly) { @() } else {
        @(@($Start.processes | ForEach-Object { $_.pid }) + @($End.processes | ForEach-Object { $_.pid }) | Sort-Object -Unique)
    })
    foreach ($id in $ids) {
        $a = @($Start.processes | Where-Object { $_.pid -eq $id }); $b = @($End.processes | Where-Object { $_.pid -eq $id })
        $sameIdle = $a.Count -eq 1 -and $b.Count -eq 1 -and
            $a[0].class -cin @('known-compiler-server-candidate', 'known-msbuild-node-server-candidate') -and $b[0].class -ceq $a[0].class -and
            $null -ne $a[0].processStartedUtcTicks -and $a[0].processStartedUtcTicks -eq $b[0].processStartedUtcTicks -and
            $a[0].commandLineSha256 -ceq $b[0].commandLineSha256 -and $a[0].executableSha256 -ceq $b[0].executableSha256 -and
            $null -ne $a[0].totalCpuTicks -and $a[0].totalCpuTicks -eq $b[0].totalCpuTicks
        if ($sameIdle) { $idle.Add([ordered]@{ pid = $id; class = $a[0].class; totalCpuTicks = $a[0].totalCpuTicks; unchangedCpuAcrossMeasuredWindow = $true }) }
        else { $reasons.Add([ordered]@{ pid = $id; code = 'active-unknown-or-changed-tool-process'; start = $a; end = $b }) }
    }
    $result = [ordered]@{ run = $Name; qualified = $reasons.Count -eq 0; reasons = $reasons.ToArray(); excludedKnownIdleServers = $idle.ToArray()
        start = $Start.name; end = $End.name
        identityOnly = [bool]$IdentityOnly
        scope = $(if ($IdentityOnly) { 'Fixed CPU/power identity and successful read-only query closure. Process CPU idle exclusion is evaluated across each measured run, not across the whole matrix.' }
            else { 'Only exact known server argv/binary identity with unchanged cumulative CPU at both boundaries is excluded. Transient unseen processes/unrelated OS work are not certified.' }) }
    $taskEnvironmentQualifications.Add($result)
    return $result
}
function Budget-G5([string]$Name) {
    $bytes = 0L
    foreach ($file in Get-ChildItem -LiteralPath $taskOutput -File -Recurse) { $bytes += $file.Length }
    Check-G5 ($Name + '-20GiB-shared-matrix-storage') ($bytes -le 21474836480L)
    return $bytes
}
function Build-G5([string]$Kind, [string]$Runtime) {
    $label = $Kind + '-' + $Runtime; $native = $Runtime -ceq 'NativeAOT'
    Guard-G5 ('before-build-' + $label)
    $artifacts = Join-Path $taskOutput ('private-' + $label); $products = Join-Path $taskOutput ('products-' + $label)
    $taskBuilds.Add([ordered]@{ name = $label; kind = $Kind; runtime = $Runtime; project = $taskProjects[$Kind]
        artifacts = $artifacts; products = $products })
    $properties = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false',
        ('-p:NuGetLockFilePath=' + (Join-Path $artifacts 'unused-private.lock.json')), '-p:NuGetAudit=false',
        '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $native.ToString().ToLowerInvariant()),
        ('-p:DirectoryBuildPropsPath=' + $taskProps), ('-p:DirectoryBuildTargetsPath=' + $taskTargets),
        ('-p:RestoreConfigFile=' + $taskNuget), '-p:UseSharedCompilation=false', '-p:BuildInParallel=false', '-nodeReuse:false', '-m:1')
    $common = @($taskProjects[$Kind], '-r', 'win-x64', '--artifacts-path', $artifacts) + $properties
    $restore = Invoke-G5 ('restore-' + $label) $taskDotnet (@('restore') + $common + @('--source', $taskCache))
    Guard-G5 ('after-restore-' + $label)
    Check-G5 ('restore-' + $label + '-exit-zero') ($restore.exitCode -eq 0 -and $null -eq $restore.failure)
    $build = Invoke-G5 ('build-' + $label) $taskDotnet (@($(if ($native) { 'publish' } else { 'build' })) + $common +
        @('-c', 'Release', '--no-restore', '-o', $products))
    Guard-G5 ('after-build-' + $label)
    Check-G5 ('build-' + $label + '-exit-zero') ($build.exitCode -eq 0 -and $null -eq $build.failure)
    $program = Join-Path $products ([IO.Path]::GetFileNameWithoutExtension($taskProjects[$Kind]) + $(if ($native) { '.exe' } else { '.dll' }))
    Check-G5 ($label + '-product-exists') (Test-Path -LiteralPath $program -PathType Leaf)
    return $program
}
function Run-G5([string]$Name, [string]$Runtime, [string]$Mode, [string]$Checkpoint = '') {
    Guard-G5 ($Name + '-start') -Products
    $environmentStart = Environment-G5 ($Name + '-start')
    $null = Budget-G5 ($Name + '-start')
    $program = $taskPrograms['Numeric-' + $Runtime]
    $directory = Join-Path $taskOutput $Name
    $arguments = @('--output', $directory, '--matrix-root', $taskOutput, '--manifest', $taskScopePath)
    if ($Mode -ceq 'consumer') { $arguments += @('--resume', $Checkpoint) }
    elseif ($Mode -cne 'producer') { throw 'Unknown execution mode.' }
    $executable = $(if ($Runtime -ceq 'CoreCLR') { $taskDotnet } else { $program })
    $commandArgs = $(if ($Runtime -ceq 'CoreCLR') { @($program) + $arguments } else { $arguments })
    $record = [ordered]@{ name = $Name; runtime = $Runtime; mode = $Mode; processId = $null
        directory = $directory; checkpoint = $Checkpoint; raw = $null; reportSha256 = $null; program = $program; programSha256 = Hash-G5 $program
        performanceVerified = $false; numericBudgetVerifiedPassed = $false
        environmentQualification = $null; performanceEnvironmentQualified = $false }
    $taskRuns[$Name] = $record # Register before launch: every failed prefix remains inventoried.
    $deadline = $(if ($Mode -ceq 'producer') { $taskProducerDeadlineMilliseconds } else { $taskCommandTimeoutMilliseconds })
    $command = Invoke-G5 $Name $executable $commandArgs $deadline
    $record.processId = $command.processId
    Guard-G5 ($Name + '-end') -Products
    $environmentEnd = Environment-G5 ($Name + '-end')
    $record.environmentQualification = QualifyEnvironment-G5 $Name $environmentStart $environmentEnd
    $record.performanceEnvironmentQualified = $record.environmentQualification.qualified
    $null = Budget-G5 ($Name + '-end')
    $reportPath = Join-Path $directory 'report.json'
    Check-G5 ($Name + '-raw-report-exists') (Test-Path -LiteralPath $reportPath -PathType Leaf)
    $reportBytes = [IO.File]::ReadAllBytes($reportPath)
    $raw = $taskUtf8.GetString($reportBytes) | ConvertFrom-Json -Depth 100
    $record.raw = $raw; $record.reportSha256 = HashBytes-G5 $reportBytes
    $taskReports.Add([ordered]@{ name = $Name; runtime = $Runtime; mode = $Mode; actualPid = $command.processId
        status = $raw.status; numericCoverageComplete = $raw.numericCoverageComplete
        localDeterminismPassed = $raw.localDeterminismPassed; residualAndGeometricStabilityPassed = $raw.residualAndGeometricStabilityPassed
        numericPerformancePassed = $raw.numericPerformancePassed; g5Certificate = $raw.g5Certificate
        scopeGaps = $raw.scopeGaps; failures = $raw.failures; checks = @($raw.checks).Count
        report = [IO.Path]::GetRelativePath($taskOutput, $reportPath).Replace('\', '/'); reportSha256 = $record.reportSha256 })
    Check-G5 ($Name + '-os-exit-zero') ($command.exitCode -eq 0 -and $null -eq $command.failure)
    Check-G5 ($Name + '-passed-runtime-pid-contract-identity') ($raw.schemaVersion -eq 1 -and $raw.status -ceq 'passed' -and
        $raw.mode -ceq $Mode -and $null -eq $raw.selectedCase -and $raw.runtime -ceq $Runtime -and $raw.architecture -ceq 'X64' -and
        $raw.processId -eq $command.processId -and $raw.profile -ceq $taskProfile -and $raw.contract -ceq $taskContract -and
        $raw.manifestSha256 -ceq $taskManifestSha256 -and $raw.executionContract -ceq $taskExecutionContract -and
        @($raw.failures).Count -eq 0 -and $raw.checks -is [array] -and @($raw.checks).Count -gt 0 -and
        @($raw.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed -or $_.name -isnot [string] }).Count -eq 0)
    Check-G5 ($Name + '-fixed-unmeasured-scope-and-no-G5-claim') ($raw.g5Certificate -is [bool] -and -not $raw.g5Certificate -and
        $raw.kernelPerformanceStatus -ceq 'unmeasured' -and
        $raw.matrixDeterminismStatus -ceq 'unmeasured-until-independent-3producer-and-distinctPID-helper' -and
        @($raw.scopeGaps).Count -eq $taskScopeGaps.Count -and
        [Linq.Enumerable]::SequenceEqual[string]([string[]]@($raw.scopeGaps), [string[]]$taskScopeGaps))
    $main = $Mode -ceq 'producer'
    Check-G5 ($Name + '-mode-coverage-local-stability-claims') ($raw.numericCoverageComplete -is [bool] -and
        $raw.numericCoverageComplete -eq $main -and $raw.localDeterminismPassed -is [bool] -and $raw.localDeterminismPassed -and
        $raw.residualAndGeometricStabilityPassed -is [bool] -and $raw.residualAndGeometricStabilityPassed -eq $main -and
        $raw.numericPerformancePassed -is [bool] -and ($main -or -not $raw.numericPerformancePassed))
    Check-G5 ($Name + '-bound-input-cpu-time-receipt') ($raw.elapsedMilliseconds -ge 0 -and $raw.elapsedMilliseconds -le 7200000 -and
        $raw.processAllocatedBytes -ge 0 -and $raw.processGeneration2Collections -ge 0 -and
        [string]$raw.cpu -ceq [string]$env:PROCESSOR_IDENTIFIER -and
        -not [string]::IsNullOrWhiteSpace($raw.framework) -and -not [string]::IsNullOrWhiteSpace($raw.os) -and
        $(if ($main) { $null -eq $raw.resumeInputSha256 } else { $raw.resumeInputSha256 -ceq (Hash-G5 $Checkpoint) }))
    if ($main) {
        Check-G5 ($Name + '-16-complete-fixed-lane-seed-groups') (@($raw.lanes).Count -eq 16 -and
            @($raw.lanes | Where-Object { $_.completed -isnot [bool] -or -not $_.completed }).Count -eq 0)
        foreach ($lane in $taskLanes) {
            foreach ($seed in $taskSeeds) {
                $entry = @($raw.lanes | Where-Object { $_.lane -ceq $lane -and $_.seed -eq $seed })
                $ticks = $(if ($lane -cin @('R', 'Y17')) { 8192 } else { 4096 })
                Check-G5 ($Name + '-' + $lane + '-' + $seed + '-actual-ticks-quality') ($entry.Count -eq 1 -and
                    $entry[0].plannedTicks -eq $ticks -and $entry[0].completedTicks -eq $ticks -and
                    $entry[0].quality.contactMaximumRaw -le 2097152 -and $entry[0].quality.independentPlaneMaximumRaw -le 2097152 -and
                    $entry[0].quality.independentActorSphereMaximumRaw -le 2097152 -and $entry[0].quality.jointAnchorMaximumRaw -le 4194304 -and
                    $entry[0].quality.jointAxisMaximumRaw -eq 0)
                $q = $entry[0].quality
                if ($lane -cin @('D16', 'J18')) {
                    Check-G5 ($Name + '-' + $lane + '-' + $seed + '-actual-contact-warm-sleep-trigger-witness') (
                        $q.firstActorContactTick -ge 1 -and $q.actorContactEvents -ge 1 -and $q.contactWarmTicks -ge 1 -and
                        $q.quietBoxQuietTicks -ge 1 -and $q.quietBoxSleepingTicks -ge 1 -and $q.actorSensorEnter -ge 1 -and $q.actorSensorExit -ge 1)
                }
                if ($lane -ceq 'J18') { Check-G5 ($Name + '-J18-' + $seed + '-actual-joint-warm') ($q.jointWarmTicks -ge 1) }
                if ($lane -ceq 'R') {
                    Check-G5 ($Name + '-R-' + $seed + '-free-and-supported-witness') ($q.freePositionMaximumErrorRaw -le 1048576 -and
                        $q.freeMomentumMaximumErrorRaw -le 1048576 -and $q.closedFreeEnergyInitialRaw -ge 0 -and
                        $q.closedFreeEnergyMaximumRaw -le $q.closedFreeEnergyInitialRaw + [Math]::Max(4194304, [Math]::Ceiling($q.closedFreeEnergyInitialRaw / 1000.0)) -and
                        $q.contactWarmTicks -ge 1 -and $q.quietBoxQuietTicks -ge 1 -and $q.quietBoxSleepingTicks -ge 1)
                }
                if ($lane -ceq 'Y17') {
                    Check-G5 ($Name + '-Y17-' + $seed + '-actual-exact-constant-signed-terminal') ($q.yawExactTicks -eq 8192 -and
                        $q.yawConstantRawTicks -ge 1 -and $q.yawSignedShortestTicks -ge 1 -and $q.yawTerminalTicks -ge 1)
                }
            }
        }
    } else {
        Check-G5 ($Name + '-one-complete-128-suffix-group') (@($raw.lanes).Count -eq 1 -and $raw.lanes[0].plannedTicks -eq 128 -and
            $raw.lanes[0].completedTicks -eq 128 -and $raw.lanes[0].completed -is [bool] -and $raw.lanes[0].completed)
    }
    Performance-G5 $record
    return $record
}
function Raw-G5([string]$Directory) {
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse | Sort-Object FullName) {
        if ($file.Extension -in @('.bin', '.tsv')) { FileRow-G5 $file.FullName $Directory }
    }
}
function Equal-G5([string]$Name, [string]$Expected, [string]$Actual) {
    # Stream comparisons bound verification memory independently of the 20-GiB matrix.
    $left = [IO.File]::OpenRead($Expected); $right = [IO.File]::OpenRead($Actual)
    $same = $left.Length -eq $right.Length; $bytes = $left.Length
    $a = [byte[]]::new(65536); $b = [byte[]]::new(65536)
    try {
        while ($same) {
            $n = $left.Read($a, 0, $a.Length)
            if ($n -eq 0) { break }
            $read = 0
            while ($read -lt $n) { $m = $right.Read($b, $read, $n - $read); if ($m -eq 0) { break }; $read += $m }
            if ($read -ne $n) { $same = $false; break }
            if ($n -lt $a.Length) { [Array]::Clear($a, $n, $a.Length - $n); [Array]::Clear($b, $n, $b.Length - $n) }
            $same = [Linq.Enumerable]::SequenceEqual[byte]($a, $b)
        }
    } finally { $left.Dispose(); $right.Dispose() }
    $taskComparisons.Add([ordered]@{ name = $Name; passed = $same; bytes = $bytes
        expected = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/')
        actual = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/')
        expectedSha256 = Hash-G5 $Expected; actualSha256 = Hash-G5 $Actual })
    Check-G5 $Name $same
    $script:taskComparedBytes += $bytes
}
function CompareRaw-G5([string]$Name, [string]$ExpectedDirectory, [string]$ActualDirectory) {
    $a = @(Raw-G5 $ExpectedDirectory); $b = @(Raw-G5 $ActualDirectory)
    Check-G5 ($Name + '-raw-path-shape') ($a.Count -gt 0 -and $a.Count -eq $b.Count -and
        @(Compare-Object @($a | ForEach-Object { $_.path }) @($b | ForEach-Object { $_.path }) -CaseSensitive).Count -eq 0)
    foreach ($row in $a) { Equal-G5 ($Name + '-' + $row.path) (Join-Path $ExpectedDirectory $row.path) (Join-Path $ActualDirectory $row.path) }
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
function Near-G5([double]$Actual, [double]$Expected) {
    [double]::IsFinite($Actual) -and [Math]::Abs($Actual - $Expected) -le [Math]::Max(1e-9, [Math]::Abs($Expected) * 1e-12)
}
function Performance-G5($Run) {
    $groups = [Collections.Generic.Dictionary[string, Collections.Generic.List[object]]]::new([StringComparer]::Ordinal)
    $path = Join-Path $Run.directory 'step-performance.jsonl'; $total = 0
    foreach ($line in [IO.File]::ReadLines($path)) {
        $sample = $line | ConvertFrom-Json -Depth 10
        Assert-G5 ($Run.name + '-performance-sample-identity') ($sample.lane -cin $taskLanes -and $sample.seed -in $taskSeeds -and
            $sample.role -cin @('R-free', 'R-support', 'D16', 'Y17', 'J18') -and $sample.tick -ge 1 -and
            $sample.stopwatchTicks -ge 0 -and $sample.allocatedBytes -ge 0 -and $sample.gen2Before -ge 0 -and $sample.gen2After -ge $sample.gen2Before -and
            $sample.warm -is [bool] -and $sample.warm -eq ($sample.tick -gt 128) -and
            (Near-G5 $sample.milliseconds ($sample.stopwatchTicks * 1000.0 / [Diagnostics.Stopwatch]::Frequency)))
        $key = $sample.lane + ':' + $sample.seed + ':' + $sample.role
        if (-not $groups.ContainsKey($key)) { $groups.Add($key, [Collections.Generic.List[object]]::new()) }
        $groups[$key].Add($sample); $total++
    }
    $expectedKeys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($Run.mode -ceq 'producer') {
        foreach ($lane in $taskLanes) {
            foreach ($seed in $taskSeeds) {
                foreach ($role in $(if ($lane -ceq 'R') { @('R-free', 'R-support') } else { @($lane) })) {
                    $null = $expectedKeys.Add($lane + ':' + $seed + ':' + $role)
                }
            }
        }
    } else {
        $cp = Checkpoint-G5 ($Run.name + '-performance-input') ([IO.File]::ReadAllBytes($Run.checkpoint))
        $roles = $(if ($cp.lane -ceq 'R') {
            if ($cp.tick -lt 4096) { @('R-free', 'R-support') } else { @('R-support') }
        } else { @($cp.lane) })
        foreach ($role in $roles) { $null = $expectedKeys.Add($cp.lane + ':' + $cp.seed + ':' + $role) }
    }
    Check-G5 ($Run.name + '-all-performance-group-shapes') ($groups.Count -eq $expectedKeys.Count -and
        @($groups.Keys | Where-Object { -not $expectedKeys.Contains($_) }).Count -eq 0 -and @($Run.raw.performance).Count -eq $groups.Count)
    $allPassed = $true
    foreach ($key in $groups.Keys | Sort-Object -CaseSensitive) {
        $all = $groups[$key]; $first = $all[0]
        $summary = @($Run.raw.performance | Where-Object { $_.lane -ceq $first.lane -and $_.seed -eq $first.seed -and $_.role -ceq $first.role })
        Assert-G5 ($Run.name + '-unique-performance-summary-' + $key) ($summary.Count -eq 1)
        $s = $summary[0]; $main = $Run.mode -ceq 'producer'
        $count = $(if ($main) { if ($first.role -cin @('R-support', 'Y17')) { 8192 } else { 4096 } } else { 128 })
        $start = $(if ($main) { 0 } else { $cp.tick })
        Assert-G5 ($Run.name + '-complete-Step-samples-' + $key) ($all.Count -eq $count)
        $warm = [Collections.Generic.List[object]]::new()
        for ($i = 0; $i -lt $all.Count; $i++) {
            Assert-G5 ($Run.name + '-performance-absolute-tick-' + $key + '-' + $i) ($all[$i].tick -eq $start + $i + 1)
            if ($all[$i].warm) { $warm.Add($all[$i]) }
        }
        [double[]]$ms = @($warm | ForEach-Object { [double]$_.milliseconds }); [Array]::Sort($ms)
        [double[]]$alloc = @($warm | ForEach-Object { [double]$_.allocatedBytes })
        $n = $ms.Length; Assert-G5 ($Run.name + '-nonempty-warm-group-' + $key) ($n -gt 0)
        $mean = [Linq.Enumerable]::Average($ms); $meanAlloc = [Linq.Enumerable]::Average($alloc)
        $p50 = $ms[[int][decimal]::Ceiling([decimal]0.50 * $n) - 1]
        $p95 = $ms[[int][decimal]::Ceiling([decimal]0.95 * $n) - 1]
        $p99 = $ms[[int][decimal]::Ceiling([decimal]0.99 * $n) - 1]; $maximum = $ms[-1]
        $maxAlloc = [Linq.Enumerable]::Max($alloc); $inCalls = 0L
        foreach ($sample in $warm) { $inCalls += [long]$sample.gen2After - [long]$sample.gen2Before }
        $across = [int]$warm[-1].gen2After - [int]$warm[0].gen2Before
        $passed = $p99 -le 15.625 -and $maximum -le 15.625 -and $meanAlloc -le 65536 -and $maxAlloc -le 131072 -and $inCalls -eq 0 -and $across -eq 0
        $allPassed = $allPassed -and $passed
        Check-G5 ($Run.name + '-performance-summary-bound-to-all-samples-' + $key) ($s.samples -eq $count -and $s.warmSamples -eq $n -and
            (Near-G5 $s.meanMilliseconds $mean) -and (Near-G5 $s.p50Milliseconds $p50) -and (Near-G5 $s.p95Milliseconds $p95) -and
            (Near-G5 $s.p99Milliseconds $p99) -and (Near-G5 $s.maximumMilliseconds $maximum) -and
            (Near-G5 $s.meanAllocatedBytes $meanAlloc) -and $s.maximumAllocatedBytes -eq $maxAlloc -and
            $s.generation2CollectionsInCalls -eq $inCalls -and $s.generation2CollectionsAcrossWarmWindow -eq $across -and
            $s.passed -is [bool] -and $s.passed -eq $passed)
        $taskPerformance.Add([ordered]@{ run = $Run.name; mode = $Run.mode; lane = $first.lane; seed = $first.seed; role = $first.role
            samples = $count; warmSamples = $n; passed = $passed; p50Milliseconds = $p50; p95Milliseconds = $p95
            p99Milliseconds = $p99; maximumMilliseconds = $maximum; meanMilliseconds = $mean; meanAllocatedBytes = $meanAlloc
            maximumAllocatedBytes = $maxAlloc; generation2CollectionsInCalls = $inCalls; generation2CollectionsAcrossWarmWindow = $across
            sampleFileSha256 = Hash-G5 $path
            scope = 'All actual Step samples, no outlier removal; first128 producer ticks excluded from warm stats only. Across-window Gen2 includes intervening Probe/IO work.' })
    }
    Check-G5 ($Run.name + '-numeric-performance-flag-is-separate-accurate') (
        $Run.raw.numericPerformancePassed -eq ($Run.mode -ceq 'producer' -and $groups.Count -eq 20 -and $allPassed -and
            -not [string]::IsNullOrWhiteSpace($Run.raw.cpu)))
    $Run.performanceVerified = $true
    $Run.numericBudgetVerifiedPassed = $Run.mode -ceq 'producer' -and $groups.Count -eq 20 -and $allPassed
}
function HashBytes-G5([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}
function Slice-G5([byte[]]$Bytes, [int]$Start, [int]$Length) {
    if ($Start -lt 0 -or $Length -lt 0 -or [long]$Start + $Length -gt $Bytes.Length) { throw 'Snapshot slice is outside full input.' }
    $result = [byte[]]::new($Length); [Array]::Copy($Bytes, $Start, $result, 0, $Length)
    return ,$result
}
function Envelope-G5([string]$Name, [byte[]]$Bytes, [string]$Magic, [uint32]$Version) {
    Assert-G5 ($Name + '-envelope-full-header') ($Bytes.Length -ge 76 -and
        [Text.Encoding]::ASCII.GetString($Bytes, 0, 8) -ceq $Magic -and [BitConverter]::ToUInt32($Bytes, 8) -eq $Version)
    $payload = Slice-G5 $Bytes 0 ($Bytes.Length - 32); $digest = Slice-G5 $Bytes ($Bytes.Length - 32) 32
    Assert-G5 ($Name + '-envelope-full-sha') ((HashBytes-G5 $payload) -ceq [Convert]::ToHexString($digest).ToLowerInvariant())
}
function PhysicsTick-G5([string]$Name, [byte[]]$Physics) {
    # Decode only the already-declared primitive fixture envelopes, using length fields.
    # Searching for a magic substring could mistake authored payload bytes for authority.
    $bytes = $Physics
    for ($depth = 0; $depth -lt 8; $depth++) {
        $magic = [Text.Encoding]::ASCII.GetString($bytes, 0, 8)
        $version = switch -CaseSensitive ($magic) {
            'PHYSTB19' { 19u }; 'PHYPAT13' { 13u }; 'PHYKIN08' { 8u }; 'PHYQRY07' { 7u }
            'PHYCCD04' { 4u }; 'PHYACT03' { 3u }; 'PHYSHAP2' { 2u }; 'PHYDYN01' { 1u }
            default { throw ('Unexpected fixture Physics envelope: ' + $magic) }
        }
        Envelope-G5 ($Name + '-layer-' + $depth) $bytes $magic $version
        if ($magic -cin @('PHYSHAP2', 'PHYDYN01')) { return [BitConverter]::ToInt64($bytes, 44) }
        $length = [BitConverter]::ToInt32($bytes, 44); $start = 48
        if ($magic -ceq 'PHYKIN08') {
            $modes = [BitConverter]::ToInt32($bytes, 44); $targets = [BitConverter]::ToInt32($bytes, 48)
            Assert-G5 ($Name + '-kinematic-declared-counts') ($modes -ge 1 -and $modes -le 64 -and $targets -ge 0 -and $targets -le 64)
            $length = [BitConverter]::ToInt32($bytes, 52); $start = 56 + 36 * $modes + 60 * $targets
        } elseif ($magic -ceq 'PHYQRY07') {
            $filters = [BitConverter]::ToInt32($bytes, 44); $disabled = [BitConverter]::ToInt32($bytes, 48); $pairs = [BitConverter]::ToInt32($bytes, 52)
            Assert-G5 ($Name + '-collision-declared-counts') ($filters -ge 0 -and $filters -le 96 -and
                $disabled -ge 0 -and $disabled -le 4560 -and $pairs -ge 0 -and $pairs -le 4560)
            $length = [BitConverter]::ToInt32($bytes, 56); $start = 60 + 13 * $filters + 8 * ($disabled + $pairs)
        } elseif ($magic -cin @('PHYCCD04', 'PHYACT03')) { $start = 52 }
        Assert-G5 ($Name + '-layer-' + $depth + '-nested-full-length') ($length -ge 76 -and [long]$start + $length -le $bytes.Length - 32)
        if ($magic -cin @('PHYSTB19', 'PHYPAT13', 'PHYKIN08', 'PHYQRY07')) {
            Assert-G5 ($Name + '-layer-' + $depth + '-no-unbound-tail') ([long]$start + $length -eq $bytes.Length - 32)
        }
        $bytes = Slice-G5 $bytes $start $length
        if ($magic -ceq 'PHYSTB19') {
            Assert-G5 ($Name + '-stabilized-fixed-manifold-child') ([Text.Encoding]::ASCII.GetString($bytes, 0, 8) -ceq 'PHYPAT13')
        }
    }
    throw 'Declared fixture Physics envelope depth exceeded.'
}
function Authority-G5([string]$Name, [string]$Lane, [byte[]]$Bytes, [int]$AuthorityIndex) {
    if ($Lane -ceq 'R') {
        Assert-G5 ($Name + '-rigid-free-support-explicit-mode') ($AuthorityIndex -in @(0, 1) -and
            [Text.Encoding]::ASCII.GetString($Bytes, 0, 8) -ceq $(if ($AuthorityIndex -eq 0) { 'PHYSHAP2' } else { 'PHYSTB19' }))
        return [ordered]@{ tick = PhysicsTick-G5 $Name $Bytes; pending = $false; physics = $Bytes }
    }
    $magic = $(if ($Lane -ceq 'D16') { 'DYNSTB19' } elseif ($Lane -ceq 'J18') { 'JNTSTB19' } elseif ($Lane -ceq 'Y17') { 'YAWCTL17' } else { throw 'Unexpected lane.' })
    $version = $(if ($Lane -cin @('D16', 'J18')) { 19 } else { 17 })
    Envelope-G5 $Name $Bytes $magic $version
    if ($Lane -ceq 'Y17') {
        Assert-G5 ($Name + '-yaw-full-settings-and-pending-flag') ($Bytes.Length -ge 270 -and $Bytes[232] -in @(0, 1))
        $pending = $Bytes[232] -eq 1; $planOffset = 233 + $(if ($pending) { 36 } else { 0 })
        Assert-G5 ($Name + '-yaw-plan-flag') ($planOffset -lt $Bytes.Length -and $Bytes[$planOffset] -in @(0, 1))
        $plan = $Bytes[$planOffset] -eq 1; $offset = $planOffset + 1 + $(if ($plan) { 76 } else { 0 })
        $tick = [BitConverter]::ToInt64($Bytes, 116)
    } else {
        Assert-G5 ($Name + '-controller-full-input-flag') ($Bytes.Length -ge 145 -and $Bytes[108] -in @(0, 1))
        $pending = $Bytes[108] -eq 1; $offset = $(if ($pending) { 134 } else { 109 })
        if ($pending) { Assert-G5 ($Name + '-controller-jump-flag') ($Bytes[133] -in @(0, 1)) }
    }
    $length = [BitConverter]::ToInt32($Bytes, $offset); $start = $offset + 4
    Assert-G5 ($Name + '-owner-full-nested-length') ($length -ge 76 -and [long]$start + $length + 32 -eq $Bytes.Length)
    $physics = Slice-G5 $Bytes $start $length
    Assert-G5 ($Name + '-owner-declared-authority') ([Text.Encoding]::ASCII.GetString($physics, 0, 8) -ceq
        $(if ($Lane -ceq 'Y17') { 'PHYSHAP2' } else { 'PHYSTB19' }))
    $physicsTick = PhysicsTick-G5 $Name $physics
    if ($Lane -ceq 'Y17') { Assert-G5 ($Name + '-yaw-query-clock-always-zero') ($physicsTick -eq 0) }
    else { $tick = $physicsTick }
    return [ordered]@{ tick = $tick; pending = $pending; physics = $physics }
}
function Checkpoint-G5([string]$Name, [byte[]]$Bytes) {
    Envelope-G5 $Name $Bytes 'G5NUM001' 1
    Assert-G5 ($Name + '-fixed-manifest-and-full-length') ($Bytes.Length -ge 100 -and $Bytes.Length -le 33554560 -and
        [Convert]::ToHexString((Slice-G5 $Bytes 12 32)).ToLowerInvariant() -ceq $taskManifestSha256)
    $laneIndex = [BitConverter]::ToInt32($Bytes, 44); $seed = [BitConverter]::ToUInt32($Bytes, 48)
    $tick = [BitConverter]::ToInt64($Bytes, 52); $count = [BitConverter]::ToInt32($Bytes, 60)
    Assert-G5 ($Name + '-lane-seed-clock-count') ($laneIndex -ge 0 -and $laneIndex -lt 4 -and $seed -in $taskSeeds -and
        $tick -ge 0 -and $tick -le $(if ($laneIndex -in @(0, 2)) { 8192 } else { 4096 }) -and
        $count -eq $(if ($laneIndex -eq 0) { 2 } else { 1 }))
    $lane = $taskLanes[$laneIndex]; $position = 64; $authorities = [Collections.Generic.List[object]]::new()
    for ($i = 0; $i -lt $count; $i++) {
        $length = [BitConverter]::ToInt32($Bytes, $position); $position += 4
        Assert-G5 ($Name + '-authority-' + $i + '-full-length') ($length -ge 76 -and $length -le 16777216 -and
            [long]$position + $length -le $Bytes.Length - 32)
        $authority = Authority-G5 ($Name + '-authority-' + $i) $lane (Slice-G5 $Bytes $position $length) $i
        Assert-G5 ($Name + '-authority-' + $i + '-absolute-clock') ($authority.tick -eq
            $(if ($lane -ceq 'R' -and $i -eq 0) { [Math]::Min($tick, 4096L) } else { $tick }))
        $authorities.Add($authority); $position += $length
    }
    Assert-G5 ($Name + '-no-unbound-envelope-tail') ($position -eq $Bytes.Length - 32)
    return [ordered]@{ lane = $lane; seed = $seed; tick = $tick; pending = $authorities[0].pending; authorities = $authorities.ToArray() }
}
function RawFrames-G5([string]$Name, [string]$Directory, [string]$Lane, [uint32]$Seed, [long]$StartTick, [int]$Count) {
    # Decode in lockstep and keep one bounded frame in memory. Clock/hash and full
    # snapshot binding are independent of the producer's own TSV index checks.
    $snap = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $Directory 'snapshots.bin')), $taskUtf8)
    $events = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $Directory 'events.bin')), $taskUtf8)
    $states = [IO.StreamReader]::new((Join-Path $Directory 'states.tsv'), $taskUtf8)
    $lastSnapshot = $null; $completed = 0; $failure = $null
    try {
        Assert-G5 ($Name + '-snapshots-header') ([Text.Encoding]::ASCII.GetString($snap.ReadBytes(8)) -ceq 'G5SAVE01' -and $snap.ReadUInt32() -eq 1)
        Assert-G5 ($Name + '-events-header') ([Text.Encoding]::ASCII.GetString($events.ReadBytes(8)) -ceq 'G5EVNT01' -and $events.ReadUInt32() -eq 1)
        for ($i = 0; $i -lt $Count; $i++) {
            $tick = $StartTick + $i + 1; $label = $Name + '-Tick-' + $tick
            Assert-G5 ($label + '-snapshot-clock') ($snap.ReadInt64() -eq $tick)
            $length = $snap.ReadInt32()
            Assert-G5 ($label + '-snapshot-length') ($length -ge 100 -and $length -le 1048576 -and $length -le $snap.BaseStream.Length - $snap.BaseStream.Position)
            $saved = $snap.ReadBytes($length); $info = Checkpoint-G5 $label $saved
            Assert-G5 ($label + '-owner-identity-and-no-pending') ($info.lane -ceq $Lane -and $info.seed -eq $Seed -and $info.tick -eq $tick -and -not $info.pending)
            $line = $states.ReadLine(); Assert-G5 ($label + '-state-row-present') ($null -ne $line)
            $fields = $line.Split("`t")
            Assert-G5 ($label + '-full-state-index') ($fields.Length -ge 5 -and $fields[0] -ceq $Lane -and
                [uint32]::Parse($fields[1], [Globalization.CultureInfo]::InvariantCulture) -eq $Seed -and
                [long]::Parse($fields[2], [Globalization.CultureInfo]::InvariantCulture) -eq $tick -and $fields[3] -ceq (HashBytes-G5 $saved))
            if ($tick -in @(1025, 3073, 6145, 7169)) { $taskEventOffsets[$Directory + ':' + ($tick - 1)] = $events.BaseStream.Position }
            $frameLength = $events.ReadInt32()
            Assert-G5 ($label + '-full-event-frame-length') ($frameLength -gt 0 -and $frameLength -le 1048576 -and
                $frameLength -le $events.BaseStream.Length - $events.BaseStream.Position)
            $frame = $events.ReadBytes($frameLength)
            $reader = [IO.BinaryReader]::new([IO.MemoryStream]::new($frame, $false), $taskUtf8)
            try {
                Assert-G5 ($label + '-event-frame-identity') ($reader.ReadString() -ceq $Lane -and $reader.ReadUInt32() -eq $Seed -and $reader.ReadInt64() -eq $tick)
                Assert-G5 ($label + '-event-frame-snapshot-length') ($reader.ReadInt32() -eq $saved.Length)
                Assert-G5 ($label + '-events-full-snapshot-bound') ([Linq.Enumerable]::SequenceEqual[byte]($reader.ReadBytes($saved.Length), $saved))
                Assert-G5 ($label + '-complete-observations-present') ($reader.BaseStream.Position -lt $reader.BaseStream.Length)
            } finally { $reader.Dispose() }
            $lastSnapshot = $saved; $completed++
        }
        Assert-G5 ($Name + '-exact-raw-count-no-tail') ($states.EndOfStream -and $snap.BaseStream.Position -eq $snap.BaseStream.Length -and
            $events.BaseStream.Position -eq $events.BaseStream.Length)
        Assert-G5 ($Name + '-last-snapshot-full-final') ($null -ne $lastSnapshot -and
            [Linq.Enumerable]::SequenceEqual[byte]($lastSnapshot, [IO.File]::ReadAllBytes((Join-Path $Directory 'final.bin'))))
    } catch { $failure = $_.Exception.ToString(); throw }
    finally {
        $snap.Dispose(); $events.Dispose(); $states.Dispose()
        $taskRawValidation.Add([ordered]@{ name = $Name; lane = $Lane; seed = $Seed; startTick = $StartTick
            expectedRows = $Count; completedRows = $completed; endTick = $StartTick + $Count; failure = $failure
            scope = 'All TSV/snapshot/event frame clocks and full authoritative saves; declared nested lengths/hash/canonical Probe Load and exact final snapshot. Complete raw files are independently byte-compared.' })
    }
    Check-G5 ($Name + '-all-complete-raw-frames-validated') ($completed -eq $Count)
}
function MainSuffix-G5([string]$Name, [string]$MainDirectory, [string]$ExpectedDirectory, [long]$StartTick) {
    $key = $MainDirectory + ':' + $StartTick
    Check-G5 ($Name + '-actual-main-suffix-offset') ($taskEventOffsets.ContainsKey($key))
    $main = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $MainDirectory 'events.bin')), $taskUtf8)
    $expected = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $ExpectedDirectory 'events.bin')), $taskUtf8)
    $bytes = 0L; $same = $true
    try {
        $main.BaseStream.Position = $taskEventOffsets[$key]
        Assert-G5 ($Name + '-expected-event-header') ([Text.Encoding]::ASCII.GetString($expected.ReadBytes(8)) -ceq 'G5EVNT01' -and $expected.ReadUInt32() -eq 1)
        for ($i = 0; $i -lt 128; $i++) {
            $a = $main.ReadInt32(); $b = $expected.ReadInt32()
            Assert-G5 ($Name + '-full-main-frame-length-' + $i) ($a -gt 0 -and $a -le 1048576 -and $a -eq $b)
            $left = $main.ReadBytes($a); $right = $expected.ReadBytes($b)
            Assert-G5 ($Name + '-full-main-frame-bytes-' + $i) ($left.Length -eq $a -and $right.Length -eq $b -and
                [Linq.Enumerable]::SequenceEqual[byte]($left, $right))
            $bytes += $a
        }
        Assert-G5 ($Name + '-exact128-expected-no-tail') ($expected.BaseStream.Position -eq $expected.BaseStream.Length)
    } catch { $same = $false; throw }
    finally {
        $main.Dispose(); $expected.Dispose()
        $taskComparisons.Add([ordered]@{ name = $Name; passed = $same; bytes = $bytes; startTick = $StartTick; endTick = $StartTick + 128
            expected = [IO.Path]::GetRelativePath($taskOutput, (Join-Path $MainDirectory 'events.bin')).Replace('\', '/')
            actual = [IO.Path]::GetRelativePath($taskOutput, (Join-Path $ExpectedDirectory 'events.bin')).Replace('\', '/')
            scope = '128 complete real main frames, including all snapshot/state/query/events, compared to checkpoint suffix; no main rewind.' })
        $script:taskComparedBytes += $bytes
    }
    Check-G5 ($Name + '-actual-main128-full-frames') $same
}
function Producer-G5($Main) {
    $allPaths = [Collections.Generic.List[string]]::new(); $checkpointCount = 0
    foreach ($lane in $taskLanes) {
        foreach ($seed in $taskSeeds) {
            $leaf = $lane + '-' + $seed.ToString('x8', [Globalization.CultureInfo]::InvariantCulture)
            $directory = Join-Path $Main.directory $leaf; $name = $Main.name + '-' + $leaf
            $ticks = $(if ($lane -cin @('R', 'Y17')) { 8192 } else { 4096 })
            foreach ($file in @('initial.bin') + $taskCanonical) { $allPaths.Add($leaf + '/' + $file) }
            $initial = Checkpoint-G5 ($name + '-initial') ([IO.File]::ReadAllBytes((Join-Path $directory 'initial.bin')))
            Check-G5 ($name + '-initial-owned-identity') ($initial.lane -ceq $lane -and $initial.seed -eq $seed -and $initial.tick -eq 0 -and -not $initial.pending)
            RawFrames-G5 $name $directory $lane $seed 0 $ticks
            $cpTicks = $(if ($lane -cin @('R', 'Y17')) { @(1024, 3072, 6144, 7168) } else { @(1024, 3072) })
            foreach ($tick in $cpTicks) {
                $relative = $leaf + '/checkpoints/tick-' + $tick
                $cpDirectory = Join-Path $Main.directory $relative; $label = $Main.name + '-' + $relative.Replace('/', '-')
                $allPaths.Add($relative + '/checkpoint.bin')
                foreach ($part in @('expected', 'local')) { foreach ($file in $taskCanonical) { $allPaths.Add($relative + '/' + $part + '/' + $file) } }
                $null = ProducerReceipt-G5 $Main $cpDirectory $lane $seed $tick
                RawShape-G5 ($label + '-expected') (Join-Path $cpDirectory 'expected') $taskCanonical
                RawShape-G5 ($label + '-local') (Join-Path $cpDirectory 'local') $taskCanonical
                RawFrames-G5 ($label + '-expected') (Join-Path $cpDirectory 'expected') $lane $seed $tick 128
                foreach ($file in $taskCanonical) {
                    Equal-G5 ($label + '-local-full-' + $file) (Join-Path $cpDirectory 'expected' $file) (Join-Path $cpDirectory 'local' $file)
                }
                MainSuffix-G5 ($label + '-real-main') $directory (Join-Path $cpDirectory 'expected') $tick
                $checkpointCount++
            }
        }
    }
    RawShape-G5 $Main.name $Main.directory $allPaths.ToArray()
    Check-G5 ($Main.name + '-48-fixed-checkpoints') ($checkpointCount -eq 48)
}
function ProducerReceipt-G5($Main, [string]$Directory, [string]$Lane, [uint32]$Seed, [long]$Tick) {
    $name = $Main.name + '-' + $Lane + '-' + $Seed + '-' + $Tick
    $receiptPath = Join-Path $Directory 'producer.json'; $snapshot = Join-Path $Directory 'checkpoint.bin'
    $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json -Depth 30
    $info = Checkpoint-G5 ($name + '-checkpoint') ([IO.File]::ReadAllBytes($snapshot))
    Check-G5 ($name + '-checkpoint-clock-identity-pending') ($info.lane -ceq $Lane -and $info.seed -eq $Seed -and $info.tick -eq $Tick -and
        $info.pending -eq ($Lane -cne 'R'))
    Check-G5 ($name + '-receipt-bound-to-passed-launched-parent') ($Main.raw.status -ceq 'passed' -and $Main.mode -ceq 'producer' -and
        (Hash-G5 (Join-Path $Main.directory 'report.json')) -ceq $Main.reportSha256 -and
        $Main.raw.processId -eq $Main.processId -and $receipt.pid -eq $Main.processId -and $receipt.runtime -ceq $Main.runtime -and
        $receipt.architecture -ceq 'X64' -and $receipt.mode -ceq 'producer' -and $null -eq $receipt.producerPid -and $null -eq $receipt.producerRuntime -and
        $receipt.lane -ceq $Lane -and $receipt.seed -eq $Seed -and $receipt.startTick -eq $Tick -and $receipt.endTick -eq $Tick + 128 -and
        $receipt.ticks -eq 128 -and $receipt.manifestSha256 -ceq $taskManifestSha256 -and $receipt.contract -ceq $taskContract -and
        $receipt.executionContract -ceq $taskExecutionContract -and $receipt.inputSha256 -ceq (Hash-G5 $snapshot) -and
        $receipt.finalSha256 -ceq (Hash-G5 (Join-Path $Directory 'expected/final.bin')) -and
        $receipt.pendingInputOrTarget -is [bool] -and $receipt.pendingInputOrTarget -eq $info.pending -and $receipt.elapsedMilliseconds -ge 0)
    return $receipt
}
function Resume-G5($Main, [string]$Runtime, [string]$Lane, [uint32]$Seed, [long]$Tick) {
    $leaf = $Lane + '-' + $Seed.ToString('x8', [Globalization.CultureInfo]::InvariantCulture)
    $cpDirectory = Join-Path $Main.directory ($leaf + '/checkpoints/tick-' + $Tick)
    $producer = ProducerReceipt-G5 $Main $cpDirectory $Lane $Seed $Tick
    $snapshot = Join-Path $cpDirectory 'checkpoint.bin'
    $name = 'resume-' + $Runtime + '-' + $leaf + '-tick-' + $Tick
    $run = Run-G5 $name $Runtime 'consumer' $snapshot
    $receiptPath = Join-Path $run.directory 'consumer.json'
    $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json -Depth 30
    Check-G5 ($name + '-separate-launched-pid128-receipt-binding') ($run.processId -gt 0 -and $run.processId -ne $Main.processId -and
        $receipt.pid -eq $run.processId -and $receipt.runtime -ceq $Runtime -and $receipt.architecture -ceq 'X64' -and
        $receipt.mode -ceq 'consumer' -and $receipt.producerPid -eq $Main.processId -and $receipt.producerRuntime -ceq 'CoreCLR' -and
        $Main.runtime -ceq 'CoreCLR' -and $receipt.lane -ceq $Lane -and $receipt.seed -eq $Seed -and
        $receipt.startTick -eq $producer.startTick -and $receipt.endTick -eq $producer.endTick -and $receipt.ticks -eq 128 -and
        $receipt.inputSha256 -ceq (Hash-G5 $snapshot) -and $run.raw.resumeInputSha256 -ceq $receipt.inputSha256 -and
        $receipt.finalSha256 -ceq (Hash-G5 (Join-Path $run.directory 'final.bin')) -and $receipt.finalSha256 -ceq $producer.finalSha256 -and
        $receipt.manifestSha256 -ceq $taskManifestSha256 -and $receipt.contract -ceq $taskContract -and $receipt.executionContract -ceq $taskExecutionContract -and
        $receipt.pendingInputOrTarget -is [bool] -and $receipt.pendingInputOrTarget -eq $producer.pendingInputOrTarget -and $receipt.elapsedMilliseconds -ge 0 -and
        $run.raw.lanes[0].lane -ceq $Lane -and $run.raw.lanes[0].seed -eq $Seed)
    RawShape-G5 $name $run.directory $taskCanonical
    RawFrames-G5 $name $run.directory $Lane $Seed $Tick 128
    foreach ($file in $taskCanonical) { Equal-G5 ($name + '-allbytes-' + $file) (Join-Path $cpDirectory 'expected' $file) (Join-Path $run.directory $file) }
    $taskResumes.Add([ordered]@{ name = $name; runtime = $Runtime; lane = $Lane; seed = $Seed; startTick = $Tick; endTick = $Tick + 128; ticks = 128
        producerPid = $Main.processId; producerRuntime = $Main.runtime; consumerPid = $run.processId; inputSha256 = Hash-G5 $snapshot
        finalSha256 = $receipt.finalSha256; manifestSha256 = $taskManifestSha256; executionContract = $taskExecutionContract
        parentReportSha256 = Hash-G5 (Join-Path $Main.directory 'report.json')
        producerReceiptSha256 = Hash-G5 (Join-Path $cpDirectory 'producer.json'); consumerReceiptSha256 = Hash-G5 $receiptPath })
}

try {
    Check-G5 'windows-x64-host' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    Check-G5 'canonical-metadata-parameters' ($taskDraftRoot -ieq $taskMetadataRoot -and
        $taskScopePath -ieq (Join-Path $taskMetadataRoot 'scope-manifest.json') -and
        $taskDraftPath -ieq (Join-Path $taskMetadataRoot 'draft-manifest.json'))
    foreach ($directory in @($taskRoot, $taskCache, $taskDraftRoot)) { Check-G5 ('preflight-directory-' + $directory) (Test-Path -LiteralPath $directory -PathType Container) }
    foreach ($path in @($taskDotnet, $taskProps, $taskNuget, $taskGlobal, $taskCanonicalHelperPath, $taskScopePath, $taskDraftPath,
        (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj')) + @($taskProjects.Values) +
        @($taskRequiredSpecs | ForEach-Object { Join-Path $taskRoot $_ })) {
        Check-G5 ('preflight-file-' + $path) (Test-Path -LiteralPath $path -PathType Leaf)
    }
    Check-G5 'reviewed-fixed-manifest-bytes' ((Hash-G5 $taskScopePath) -ceq $taskManifestSha256)
    Check-G5 'reviewed-draft-input-ledger-bytes' ((Hash-G5 $taskDraftPath) -ceq $taskDraftManifestSha256)
    $manifest = Get-Content -LiteralPath $taskScopePath -Raw | ConvertFrom-Json -Depth 30
    $draft = Get-Content -LiteralPath $taskDraftPath -Raw | ConvertFrom-Json -Depth 30
    Check-G5 'fixed-scope-contract-environment-budgets' ($manifest.schemaVersion -eq 1 -and $manifest.profileId -ceq $taskProfile -and
        $manifest.g5Certificate -is [bool] -and -not $manifest.g5Certificate -and $manifest.workerCount -eq 1 -and
        $manifest.environmentLimits.producerWallSecondsMaximum -eq 7200 -and $manifest.environmentLimits.matrixStorageBytesMaximum -eq 21474836480L -and
        $manifest.checkpoints.suffixTicks -eq 128 -and $manifest.checkpoints.requireDistinctActualPid -and
        $manifest.checkpoints.acceptedConsumerParent -ceq 'accepted CoreCLR main producer only' -and
        $manifest.checkpoints.parentCheckpointCount -eq 48 -and $manifest.checkpoints.actualConsumerProcessCount -eq 96 -and
        $manifest.performance.warmupTicks -eq 128 -and $manifest.performance.p99MillisecondsMaximum -eq 15.625 -and
        $manifest.performance.maximumMillisecondsMaximum -eq 15.625 -and $manifest.performance.meanAllocatedBytesMaximum -eq 65536 -and
        $manifest.performance.maximumAllocatedBytesMaximum -eq 131072 -and $manifest.performance.generation2CollectionsMaximum -eq 0)
    $expectedInputs = @('README.md', 'scope-manifest.json', 'tests/Engine.Physics.Stabilization.G5.Probe/Engine.Physics.Stabilization.G5.Probe.csproj',
        'tests/Engine.Physics.Stabilization.G5.Probe/Fixtures.cs', 'tests/Engine.Physics.Stabilization.G5.Probe/Oracles.cs',
        'tests/Engine.Physics.Stabilization.G5.Probe/Performance.cs', 'tests/Engine.Physics.Stabilization.G5.Probe/Program.cs', 'tests/Engine.Physics.Stabilization.G5.Probe/Raw.cs')
    Check-G5 'reviewed-eight-input-shape' ($draft.schemaVersion -eq 1 -and $draft.scopeManifestSha256 -ceq $taskManifestSha256 -and
        $draft.profile -ceq $taskProfile -and @($draft.files).Count -eq 8 -and
        @(Compare-Object $expectedInputs @($draft.files | ForEach-Object { $_.path }) -CaseSensitive).Count -eq 0)
    $inputPaths = [Collections.Generic.List[string]]::new()
    foreach ($row in $draft.files) {
        $candidate = ReviewedInput-G5 $row.path
        Check-G5 ('reviewed-input-within-source-root-' + $row.path) ($candidate.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))
        Check-G5 ('reviewed-input-bytes-' + $row.path) ((Test-Path -LiteralPath $candidate -PathType Leaf) -and
            (Get-Item -LiteralPath $candidate).Length -eq $row.bytes -and (Hash-G5 $candidate) -ceq $row.sha256)
        $inputPaths.Add($candidate)
    }
    $taskInputPaths = $inputPaths.ToArray(); $taskInputRows = @($draft.files)
    Check-G5 'selected-scope-is-exact-reviewed-manifest' ((Hash-G5 (Join-Path $taskDraftRoot 'scope-manifest.json')) -ceq $taskManifestSha256)
    $dependencies = @(Dependencies-G5)
    $expectedDependencies = @('src/Engine.Core/Engine.Core.csproj', 'src/Engine.Physics/Engine.Physics.csproj',
        'tests/Engine.Physics.Stabilization.G5.Probe/Engine.Physics.Stabilization.G5.Probe.csproj')
    $relativeDependencies = @($dependencies | ForEach-Object { [IO.Path]::GetRelativePath($taskRoot, $_).Replace('\', '/') })
    Check-G5 'declared-three-project-literal-closure' ($dependencies.Count -eq 3 -and
        @(Compare-Object $expectedDependencies $relativeDependencies -CaseSensitive).Count -eq 0)
    foreach ($project in $dependencies) {
        [xml]$xml = [IO.File]::ReadAllText($project)
        Check-G5 ('no-undeclared-project-import-' + $project) ($xml.SelectNodes('//Import').Count -eq 0 -and
            [string]$xml.Project.Sdk -ceq 'Microsoft.NET.Sdk')
    }
    $taskSourcesBefore = @(Sources-G5); $taskLocksBefore = @(Locks-G5)
    Json-G5 (Join-Path $taskOutput 'sources-before.json') $taskSourcesBefore
    Json-G5 (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
    Json-G5 (Join-Path $taskOutput 'reviewed-draft-inputs.json') $taskInputRows
    Json-G5 (Join-Path $taskOutput 'reviewed-input-locations.json') ([ordered]@{ metadataRoot = $taskMetadataRoot
        compiledSourceRoot = $taskRoot; resolvedInputs = $taskInputPaths; duplicateSourceCopiesRequired = $false
        scope = 'Original eight-row reviewed ledger paths/bytes/SHA are unchanged. tests rows resolve directly in SourceRoot; README/scope resolve beside canonical metadata ledger.' })
    Json-G5 (Join-Path $taskOutput 'declared-project-dependencies-before.json') $dependencies
    Json-G5 (Join-Path $taskOutput 'explicit-build-inputs.json') ([ordered]@{
        props = $taskProps; targets = $taskTargets; targetsExist = Test-Path -LiteralPath $taskTargets
        restoreConfigFile = $taskNuget; sdkSelectionGlobalJson = $taskGlobal; workingDirectory = $taskRoot; dotnet = $taskDotnet
        packageSupply = $taskCache; cookedAssets = @(); packageSupplyFreshCloneCertified = $false
        scope = 'Identical explicit root imports for both private offline builds. Existing shared locks are immutable; absent root targets remain absent. Primitive authored fixtures have no cooked asset dependencies. Existing offline cache is not fresh-package/clone certification.'
    })
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'; $env:NUGET_PACKAGES = $taskCache
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    $taskStage = 'private-offline-build'
    $sdk = Invoke-G5 'selected-dotnet-info' $taskDotnet @('--info')
    Check-G5 'selected-sdk-info-recorded' ($sdk.exitCode -eq 0 -and $null -eq $sdk.failure)
    foreach ($runtime in @('CoreCLR', 'NativeAOT')) { $taskPrograms['Numeric-' + $runtime] = Build-G5 'Numeric' $runtime }
    $taskProductsBefore = @(Products-G5)
    Json-G5 (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    Check-G5 'two-private-products-and-resolved-graphs-recorded' ($taskProductsBefore.Count -gt 0 -and
        @($taskProductsBefore | Where-Object { $_.path.EndsWith('project.assets.json', [StringComparison]::Ordinal) }).Count -ge 2)
    Guard-G5 'after-build' -Products
    $taskEnvironmentBefore = Environment-G5 'before-measurements'
    $taskStage = 'three-serial-main-producers'
    foreach ($item in @(
        [ordered]@{ name = 'CoreCLR'; runtime = 'CoreCLR' },
        [ordered]@{ name = 'NativeAOT'; runtime = 'NativeAOT' },
        [ordered]@{ name = 'CoreCLR-repeat'; runtime = 'CoreCLR' })) {
        $main = Run-G5 $item.name $item.runtime 'producer'
        Producer-G5 $main
    }
    $producerRuns = @($taskRuns.Values)
    Check-G5 'three-actual-distinct-main-pids' ($producerRuns.Count -eq 3 -and @($producerRuns.processId | Sort-Object -Unique).Count -eq 3)
    CompareRaw-G5 'main-crossruntime-allbytes' $taskRuns.CoreCLR.directory $taskRuns.NativeAOT.directory
    CompareRaw-G5 'main-coreclr-repeat-allbytes' $taskRuns.CoreCLR.directory $taskRuns['CoreCLR-repeat'].directory
    $producerRows = @(RawRuns-G5 $producerRuns)
    Json-G5 (Join-Path $taskOutput 'producer-raw-before-resumes.json') $producerRows
    $taskStage = '96-new-pid128-core-parent-checkpoint-suffixes'
    foreach ($lane in $taskLanes) {
        foreach ($seed in $taskSeeds) {
            foreach ($tick in $(if ($lane -cin @('R', 'Y17')) { @(1024, 3072, 6144, 7168) } else { @(1024, 3072) })) {
                foreach ($runtime in @('CoreCLR', 'NativeAOT')) { Resume-G5 $taskRuns.CoreCLR $runtime $lane $seed $tick }
            }
        }
    }
    $producerRowsAfter = @(RawRuns-G5 $producerRuns)
    Json-G5 (Join-Path $taskOutput 'producer-raw-after-resumes.json') $producerRowsAfter
    Check-G5 'passed-producer-all-raw-receipts-performance-remained-fixed' (@(Changes-G5 $producerRows $producerRowsAfter).Count -eq 0)
    Check-G5 '96-actual-new-distinct-core-parent-pid128-suffixes' ($taskResumes.Count -eq 96 -and
        @($taskResumes.consumerPid | Sort-Object -Unique).Count -eq 96 -and
        @($taskResumes | Where-Object { $_.consumerPid -in $producerRuns.processId -or $_.producerPid -ne $taskRuns.CoreCLR.processId -or $_.producerRuntime -cne 'CoreCLR' }).Count -eq 0)
    Check-G5 '99-passed-launched-reports' ($taskReports.Count -eq 99 -and
        @($taskReports | Where-Object { $_.status -cne 'passed' -or @($_.failures).Count -gt 0 -or $_.g5Certificate }).Count -eq 0)
    $taskRawBefore = @(RawRuns-G5); Json-G5 (Join-Path $taskOutput 'raw-before-final-guard.json') $taskRawBefore
    $taskStage = 'final-guards'; Guard-G5 'complete' -Products
    $environmentComplete = Environment-G5 'complete'
    $taskEnvironmentClosure = QualifyEnvironment-G5 'complete-fixed-identity' $taskEnvironmentBefore $environmentComplete -IdentityOnly
    $null = Budget-G5 'complete'
    $taskStage = 'complete'
} catch { $taskFailure = $_.Exception.ToString() }
# A failed run is immutable evidence. Final inventories include registered partial
# runs/products even when Build, launch, numeric, budget, or receipt checks failed.
try {
    $taskSourcesAfter = @(Sources-G5); $taskLocksAfter = @(Locks-G5); $taskProductsAfter = @(Products-G5); $taskRawAfter = @(RawRuns-G5)
    $taskSourceChanges = @(Changes-G5 $taskSourcesBefore $taskSourcesAfter)
    $taskLockChanges = @(Changes-G5 $taskLocksBefore $taskLocksAfter)
    $taskProductChanges = $(if ($taskProductsBefore.Count -gt 0) { @(Changes-G5 $taskProductsBefore $taskProductsAfter) } else { @() })
    $taskRawChanges = $(if ($taskRawBefore.Count -gt 0) { @(Changes-G5 $taskRawBefore $taskRawAfter) } else { @() })
    Json-G5 (Join-Path $taskOutput 'sources-after.json') $taskSourcesAfter
    Json-G5 (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
    Json-G5 (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
    Json-G5 (Join-Path $taskOutput 'raw-after.json') $taskRawAfter
    Check-G5 'final-declared-source-lock-products-raw-shape-fixed' ($taskSourceChanges.Count -eq 0 -and $taskLockChanges.Count -eq 0 -and
        @($taskProductChanges).Count -eq 0 -and @($taskRawChanges).Count -eq 0)
} catch { $taskFailure = $(if ($taskFailure) { $taskFailure + "`n" + $_.Exception.ToString() } else { $_.Exception.ToString() }) }
$mainReports = @($taskReports | Where-Object { $_.mode -ceq 'producer' })
$numericPassed = -not $taskFailure -and $taskStage -ceq 'complete' -and $taskReports.Count -eq 99 -and $taskResumes.Count -eq 96
$verifiedMains = @($taskRuns.Values | Where-Object { $_.mode -ceq 'producer' })
$budgetPassed = $numericPassed -and $verifiedMains.Count -eq 3 -and
    @($verifiedMains | Where-Object { -not $_.performanceVerified -or -not $_.numericBudgetVerifiedPassed }).Count -eq 0
$environmentQualified = $verifiedMains.Count -eq 3 -and $null -ne $taskEnvironmentClosure -and $taskEnvironmentClosure.qualified -and
    @($verifiedMains | Where-Object { -not $_.performanceEnvironmentQualified }).Count -eq 0 -and
    @($taskEnvironmentQualifications | ForEach-Object { $_.reasons } | Where-Object { $_.code -ceq 'fixed-host-power-identity-changed' }).Count -eq 0
$performancePassed = $budgetPassed -and $environmentQualified
Json-G5 (Join-Path $taskOutput 'report.json') ([ordered]@{
    schemaVersion = 1; status = $(if ($numericPassed) { 'passed' } else { 'failed' }); stage = $taskStage; failure = $taskFailure
    sourceRoot = $taskRoot; profile = $taskProfile; contract = $taskContract; executionContract = $taskExecutionContract
    manifestSha256 = $taskManifestSha256; draftManifestSha256 = $taskDraftManifestSha256; g5Certificate = $false
    scopedNumericStabilityPassed = $numericPassed; matrixDeterminismPassed = $numericPassed
    numericBudgetPassed = $budgetPassed; performanceEnvironmentQualified = $environmentQualified; numericPerformancePassed = $performancePassed
    kernelPerformanceStatus = 'unmeasured'; generalExternalWorkEnergyStatus = 'unmeasured'; fullG5ScopeCoverage = $false
    consumerParentPolicy = 'CoreCLR main 48 checkpoints, each resumed once in CoreCLR and once in NativeAOT. Other producer checkpoint receipts/full raw are compared, without new processes resumed from those parents.'
    environmentLimits = [ordered]@{ producerWallSeconds = 7200; matrixStorageBytes = 21474836480L; rawFrameBytes = 1048576
        authorityBytes = 16777216; probeHeadroomBytes = 1073741824; commandDeadlinesAreLivenessOnly = $true }
    sourceCount = $taskSourcesBefore.Count; sourceChanges = $taskSourceChanges; sharedLockChanges = $taskLockChanges
    productCount = $taskProductsBefore.Count; productChanges = $taskProductChanges; rawChanges = $taskRawChanges; cookedAssets = @()
    checks = $taskChecks.ToArray(); commands = $taskCommands.ToArray(); builds = $taskBuilds.ToArray(); reports = $taskReports.ToArray()
    resumes = $taskResumes.ToArray(); performance = $taskPerformance.ToArray(); environmentWindows = $taskEnvironmentWindows.ToArray()
    environmentQualifications = $taskEnvironmentQualifications.ToArray(); environmentClosure = $taskEnvironmentClosure
    verifiedProducerPerformance = @($verifiedMains | ForEach-Object { [ordered]@{ name = $_.name
        verificationComplete = $_.performanceVerified; numericBudgetPassed = $_.numericBudgetVerifiedPassed
        performanceEnvironmentQualified = $_.performanceEnvironmentQualified; environmentQualification = $_.environmentQualification
        numericPerformancePassed = $_.performanceVerified -and $_.numericBudgetVerifiedPassed -and $_.performanceEnvironmentQualified } })
    rawValidation = $taskRawValidation.ToArray(); comparisonCount = $taskComparisons.Count; comparedBytes = $taskComparedBytes
    byteComparisons = $taskComparisons.ToArray(); rawRuns = $taskRawAfter; probeScopeGaps = $taskScopeGaps
    scope = 'First scoped Windows x64 single-thread numeric stability/determinism evidence, with three producers and 96 new distinct-PID128Tick suffixes from the CoreCLR parent only. Every bin/tsv shape and all bytes, full nested authority/snapshot/frame clocks, actual parent/consumer PID/runtime/contract/manifest receipts, local replay and real main128 frames are checked. Numeric status, independently verified sample budgets and read-only environment qualification remain separate. NumericPerformancePassed requires budget and qualified CPU/power/tool process boundaries for all three measured producers plus final fixed identity closure. Unavailable queries or active/unknown tools retain reasons without failing numeric acceptance. Performance uses all actual samples with fixed nearest-rank and allocation/Gen2 thresholds. Source/dependencies/explicit imports/specifications/tools/shared locks, two private outputs/resolved package graphs and reviewed draft inputs are re-enumerated. Failure prefixes and false performance flags are preserved. Ball-only fixture, unmeasured external work/stabilization/kernel, original12scenario/long Session/other CPU/ARM64/parallel/CI/clone/formal-save scope remains; G5Certificate is false.'
})
if (-not $numericPassed) { Write-Error $(if ($taskFailure) { $taskFailure } else { 'Incomplete G5 scoped numeric evidence.' }); exit 1 }
Write-Host ('G5 scoped numeric verification passed; performance flag is separate and G5Certificate=false: ' + $taskOutput)
