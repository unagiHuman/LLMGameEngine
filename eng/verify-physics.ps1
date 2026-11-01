#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = 'artifacts/physics/run-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
}
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) {
    throw 'Physics verification requires a new directory inside the workspace.'
}
$null = New-Item -ItemType Directory -Path $taskOutput
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$taskRestoreSourceArgs = @()
if ($Offline) {
    $taskCachedPackages = Join-Path $taskRoot '.cache/nuget/packages'
    if (-not (Test-Path -LiteralPath $taskCachedPackages -PathType Container)) { throw 'Offline physics verification requires the populated package cache.' }
    $taskRestoreSourceArgs = @('--source', $taskCachedPackages, '-p:NuGetAudit=false')
}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$taskProject = Join-Path $taskRoot 'src/Engine.Physics.Probe/Engine.Physics.Probe.csproj'
$taskProducts = Join-Path $taskOutput 'products'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskFailure = $null; $taskBefore = @(); $taskAfter = @(); $taskSourceChanges = @(); $taskGit = $null
$taskSourcePaths = @(
    'eng/verify-physics.ps1', 'Directory.Build.props', 'global.json', 'NuGet.Config',
    'src/Engine.Physics.Session/Engine.Physics.Session.csproj', 'src/Engine.Physics.Session/packages.lock.json', 'spec/physics-session-v10.md',
    'src/Engine.Physics/Engine.Physics.csproj', 'src/Engine.Physics/packages.lock.json', 'src/Engine.Physics/PhysicsMath.cs',
    'src/Engine.Physics.Probe/Engine.Physics.Probe.csproj', 'src/Engine.Physics.Probe/packages.lock.json', 'src/Engine.Physics.Probe/Program.cs',
    'src/Engine.Core/Engine.Core.csproj', 'src/Engine.Core/packages.lock.json', 'src/Engine.Gameplay/Engine.Gameplay.csproj', 'src/Engine.Gameplay/packages.lock.json',
    'src/Engine.Gameplay/DeterministicPhysicsWorld.cs', 'src/Engine.Gameplay/DeterministicPhysicsContracts.cs', 'src/Engine.Gameplay/DeterministicPhysicsSnapshot.cs',
    'src/Engine.Core/Numerics/Prototypes/Fix64.cs', 'spec/physics-numerics-v0.md', 'spec/deterministic-physics-foundation-v1.md',
    'src/Engine.Physics/PhysicsQuaternion.cs', 'src/Engine.Physics/PhysicsMatrix3.cs', 'src/Engine.Physics/FreeRigidBodyWorld.cs',
    'src/Engine.Physics.Probe/RotationSuite.cs', 'spec/physics-rotation-v0.md',
    'src/Engine.Physics/RigidCollision.cs', 'src/Engine.Physics/RigidContactSolver.cs', 'src/Engine.Physics/RigidContactWorld.cs',
    'src/Engine.Physics/RigidContactSnapshot.cs', 'src/Engine.Physics.Probe/ContactSuite.cs', 'spec/physics-contacts-v0.md',
    'src/Engine.Physics/RigidFrictionSolver.cs', 'src/Engine.Physics/RigidDynamicsWorld.cs', 'src/Engine.Physics/RigidDynamicsSnapshot.cs',
    'src/Engine.Physics/RigidJointSolver.cs', 'src/Engine.Physics/RigidSweep.cs', 'src/Engine.Physics.Probe/DynamicsSuite.cs',
    'src/Engine.Physics.Probe/JointCcdSuite.cs', 'spec/physics-dynamics-v1.md',
    'src/Engine.Physics/RigidShapeGeometry.cs', 'src/Engine.Physics/RigidShapeMassProperties.cs', 'src/Engine.Physics/RigidShapeCollision.cs',
    'src/Engine.Physics/RigidShapeSnapshot.cs', 'src/Engine.Physics.Probe/ShapeDynamicsSuite.cs', 'src/Engine.Physics.Probe/CapsuleCollisionSuite.cs', 'spec/physics-shapes-v2.md', 'spec/physics-activity-lab-v3.md','spec/physics-joint-ccd-v4.md','spec/physics-static-mesh-v5.md','spec/physics-mesh-ccd-v6.md','spec/physics-query-filter-v7.md','spec/physics-kinematic-v8.md','spec/physics-controller-v9.md'
)
function Get-PhysicsHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Write-PhysicsJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 40) + "`n", $taskUtf8) }
function Confirm-Physics([string]$Name, [bool]$Passed, $Observed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed; observed = $Observed })
    if (-not $Passed) { throw ('Physics verification failed: ' + $Name) }
}
function Get-PhysicsSourceSnapshot {
    $taskPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($taskPath in $taskSourcePaths) { $null = $taskPaths.Add($taskPath) }
    foreach ($taskDirectory in @('src/Engine.Core', 'src/Engine.Contracts', 'src/Engine.Gameplay', 'src/Engine.Physics', 'src/Engine.Physics.Session', 'src/Engine.Physics.Probe')) {
        $taskAbsolute = Join-Path $taskRoot $taskDirectory
        if (Test-Path -LiteralPath $taskAbsolute) {
            foreach ($taskFile in Get-ChildItem -LiteralPath $taskAbsolute -Recurse -File) {
                if ($taskFile.FullName -notmatch '[\\/](bin|obj)[\\/]' -and ($taskFile.Extension -in @('.cs', '.csproj') -or $taskFile.Name -like 'packages*.lock.json')) {
                    $null = $taskPaths.Add([IO.Path]::GetRelativePath($taskRoot, $taskFile.FullName).Replace('\', '/'))
                }
            }
        }
    }
    foreach ($taskPath in ($taskPaths | Sort-Object)) {
        $taskAbsolute = Join-Path $taskRoot $taskPath
        if (Test-Path -LiteralPath $taskAbsolute -PathType Leaf) {
            $taskFile = Get-Item -LiteralPath $taskAbsolute
            [ordered]@{ path = $taskPath; exists = $true; bytes = $taskFile.Length; sha256 = Get-PhysicsHash $taskAbsolute }
        } else { [ordered]@{ path = $taskPath; exists = $false; bytes = $null; sha256 = $null } }
    }
}
function Invoke-Physics([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running physics ' + $Name)
    $taskInfo = [Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskInfo
    $taskChildPid = $null; $taskExit = $null; $taskText = ''; $taskStartFailure = $null
    try {
        if (-not $taskProcess.Start()) { throw ('Unable to start ' + $Name) }
        $taskChildPid = $taskProcess.Id
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskExit = $taskProcess.ExitCode
        $taskText = $taskStdout.GetAwaiter().GetResult() + $taskStderr.GetAwaiter().GetResult()
    } catch { $taskStartFailure = $_.Exception.Message; $taskText += "`n" + $_.Exception.ToString() }
    finally { $taskWatch.Stop(); $taskProcess.Dispose() }
    $taskLog = Join-Path $taskOutput ($Name + '.log')
    [IO.File]::WriteAllText($taskLog, $taskText, $taskUtf8)
    $taskCommand = [ordered]@{
        name = $Name; executable = $Executable; executableSha256 = $(if (Test-Path -LiteralPath $Executable -PathType Leaf) { Get-PhysicsHash $Executable } else { $null })
        arguments = $Arguments; processId = $taskChildPid; exitCode = $taskExit; failure = $taskStartFailure
        wallMilliseconds = $taskWatch.Elapsed.TotalMilliseconds; log = [IO.Path]::GetRelativePath($taskOutput, $taskLog).Replace('\', '/'); logSha256 = Get-PhysicsHash $taskLog
    }
    $taskCommands.Add($taskCommand)
    if ($null -ne $taskStartFailure -or $taskExit -ne 0) { throw ($Name + ' failed; see ' + $taskLog) }
    return $taskCommand
}
function Get-PhysicsGitMetadata {
    $taskGitCommand = Get-Command git -ErrorAction SilentlyContinue
    if ($null -eq $taskGitCommand) { return [ordered]@{ available = $false; reason = 'Git executable unavailable'; commit = $null; branch = $null; targetedDirty = @() } }
    function Read-PhysicsGit([string[]]$Arguments) {
        $taskInfo = [Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName = $taskGitCommand.Source; $taskInfo.WorkingDirectory = $taskRoot
        $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true; $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
        foreach ($taskArg in @('-c', ('safe.directory=' + $taskRoot.Replace('\', '/')), '-C', $taskRoot) + $Arguments) { $taskInfo.ArgumentList.Add($taskArg) }
        $taskProcess = [Diagnostics.Process]::Start($taskInfo)
        try {
            $taskOut = $taskProcess.StandardOutput.ReadToEndAsync(); $taskErr = $taskProcess.StandardError.ReadToEndAsync(); $taskProcess.WaitForExit()
            return [ordered]@{ exitCode = $taskProcess.ExitCode; output = $taskOut.GetAwaiter().GetResult().TrimEnd(); error = $taskErr.GetAwaiter().GetResult().TrimEnd() }
        } finally { $taskProcess.Dispose() }
    }
    $taskCommit = Read-PhysicsGit @('rev-parse', 'HEAD')
    if ($taskCommit.exitCode -ne 0) { return [ordered]@{ available = $false; reason = $taskCommit.error; commit = $null; branch = $null; targetedDirty = @() } }
    $taskBranch = Read-PhysicsGit @('rev-parse', '--abbrev-ref', 'HEAD')
    $taskDirty = Read-PhysicsGit (@('status', '--porcelain=v1', '--', 'src/Engine.Core', 'src/Engine.Contracts', 'src/Engine.Gameplay', 'src/Engine.Physics', 'src/Engine.Physics.Session', 'src/Engine.Physics.Probe') + $taskSourcePaths)
    return [ordered]@{ available = $true; commit = $taskCommit.output; branch = $taskBranch.output; targetedDirty = @($taskDirty.output -split "`n" | Where-Object { $_.Length -gt 0 }); statusExitCode = $taskDirty.exitCode; statusError = $taskDirty.error }
}
function Get-PhysicsRowMarker($Row) {
    if ($null -eq $Row) { return '<end>' }
    $taskFields = @($Row -split "`t")
    return (($taskFields | Select-Object -First $(if ($taskFields[0] -in @('physics', 'rotation', 'contacts', 'dynamics')) { 3 } else { 2 })) -join "`t")
}
function Find-PhysicsFirstDifference([byte[]]$Left, [byte[]]$Right, [switch]$Binary) {
    if ($Binary) {
        for ($taskIndex = 0; $taskIndex -lt [Math]::Max($Left.Length, $Right.Length); $taskIndex++) {
            $taskLeftByte = $(if ($taskIndex -lt $Left.Length) { [int]$Left[$taskIndex] } else { $null })
            $taskRightByte = $(if ($taskIndex -lt $Right.Length) { [int]$Right[$taskIndex] } else { $null })
            if ($taskLeftByte -ne $taskRightByte) { return [ordered]@{ byteOffset = $taskIndex; leftByte = $taskLeftByte; rightByte = $taskRightByte } }
        }
        return $null
    }
    $taskLeftRows = $taskUtf8.GetString($Left).Split([char]10); $taskRightRows = $taskUtf8.GetString($Right).Split([char]10)
    for ($taskIndex = 0; $taskIndex -lt [Math]::Max($taskLeftRows.Length, $taskRightRows.Length); $taskIndex++) {
        $taskLeftRow = $(if ($taskIndex -lt $taskLeftRows.Length) { $taskLeftRows[$taskIndex] } else { $null })
        $taskRightRow = $(if ($taskIndex -lt $taskRightRows.Length) { $taskRightRows[$taskIndex] } else { $null })
        if ($taskLeftRow -cne $taskRightRow) { return [ordered]@{ row = $taskIndex + 1; leftMarker = Get-PhysicsRowMarker $taskLeftRow; rightMarker = Get-PhysicsRowMarker $taskRightRow } }
    }
    return $null
}
function Compare-PhysicsPayload([string]$Name, [string]$LeftPath, [string]$LeftSha256, [string]$RightPath, [string]$RightSha256, [switch]$Binary) {
    $taskLeft = [IO.File]::ReadAllBytes($LeftPath); $taskRight = [IO.File]::ReadAllBytes($RightPath)
    $taskLeftActual = Get-PhysicsHash $LeftPath; $taskRightActual = Get-PhysicsHash $RightPath
    $taskHashesValid = $LeftSha256 -cmatch '^[0-9a-f]{64}$' -and $RightSha256 -cmatch '^[0-9a-f]{64}$' -and $LeftSha256 -ceq $taskLeftActual -and $RightSha256 -ceq $taskRightActual
    # Structural equality compares every byte; equal hashes alone are insufficient.
    $taskEqual = ([Collections.IStructuralEquatable]$taskLeft).Equals($taskRight, [Collections.StructuralComparisons]::StructuralEqualityComparer)
    $taskDifference = $(if (-not $taskEqual) { Find-PhysicsFirstDifference $taskLeft $taskRight -Binary:$Binary } else { $null })
    return [ordered]@{
        name = $Name; domain = $(if ($Binary) { 'binary' } else { 'tsv' }); passed = $taskHashesValid -and $taskEqual; hashesValid = $taskHashesValid; bytesEqual = $taskEqual
        reason = $(if (-not $taskHashesValid) { 'payload-hash-mismatch' } elseif (-not $taskEqual) { 'payload-bytes-differ' } else { 'identical' })
        left = [IO.Path]::GetRelativePath($taskOutput, $LeftPath).Replace('\', '/'); right = [IO.Path]::GetRelativePath($taskOutput, $RightPath).Replace('\', '/')
        leftBytes = $taskLeft.Length; rightBytes = $taskRight.Length; leftDeclaredSha256 = $LeftSha256; rightDeclaredSha256 = $RightSha256
        leftActualSha256 = $taskLeftActual; rightActualSha256 = $taskRightActual; firstDifference = $taskDifference
    }
}
function Confirm-PhysicsReport([string]$Name, [string]$Directory, [string]$Runtime, $Command) {
    $taskReportPath = Join-Path $Directory 'report.json'; $taskReport = Get-Content -LiteralPath $taskReportPath -Raw | ConvertFrom-Json
    Confirm-Physics ($Name + '-report') ($taskReport.status -ceq 'passed' -and $taskReport.runtime -ceq $Runtime -and $taskReport.rid -ceq 'win-x64' -and $taskReport.architecture -ceq 'X64' -and @($taskReport.checks).Count -gt 0 -and @($taskReport.checks | Where-Object { -not $_.passed }).Count -eq 0) $taskReport
    Confirm-Physics ($Name + '-actual-child-pid') ($taskReport.processId -eq $Command.processId -and $Command.processId -gt 0) @{ reported = $taskReport.processId; observed = $Command.processId }
    Confirm-Physics ($Name + '-rotation-contract') ($taskReport.rotationMathContract -ceq 'physics-q32.32-rotation-rne-checked-v0' -and $taskReport.rotationContract -ceq 'physics-free-rigid-q32.32-sub4-momentum-v0') @{ math = $taskReport.rotationMathContract; world = $taskReport.rotationContract }
    Confirm-Physics ($Name + '-contact-contract') ($taskReport.collisionContract -ceq 'physics-obb-sat15-manifold4-q32.32-v0' -and $taskReport.contactSolverContract -ceq 'physics-contact-normal-angular-sub4-iter8-pos16-v0' -and $taskReport.contactWorldContract -ceq 'physics-contact-world-sphere-obb-plane-v0') @{ geometry = $taskReport.collisionContract; solver = $taskReport.contactSolverContract; world = $taskReport.contactWorldContract }
    Confirm-Physics ($Name + '-dynamics-contract') ($taskReport.dynamicsContract -ceq 'physics-dynamics-warm-joint-sphereccd-sub4-iter12-pos16-v1' -and $taskReport.frictionContract -ceq 'physics-friction-disk2-rne-v1' -and $taskReport.jointContract -ceq 'physics-joint-ball-hinge-cordic-gauss-q32.32-v1' -and $taskReport.sweepContract -ceq 'physics-sphere-linear-rounded-obb-sweep-q32.32-v1') @{ world = $taskReport.dynamicsContract; friction = $taskReport.frictionContract; joint = $taskReport.jointContract; sweep = $taskReport.sweepContract }
    Confirm-Physics ($Name + '-shape-contract') ($taskReport.shapeWorldContract -ceq 'physics-dynamics-capsule-compound-angularpose-coldwarm-fullsave-v2' -and $taskReport.shapeMassContract -ceq 'physics-capsule-compound-full-tensor-rne-v2' -and $taskReport.shapeCollisionContract -ceq 'physics-capsule-compound-childmanifold-q32.32-v2') @{ world=$taskReport.shapeWorldContract; mass=$taskReport.shapeMassContract; collision=$taskReport.shapeCollisionContract }
    Confirm-Physics ($Name + '-activity-contract') ($taskReport.activityContract -ceq 'physics-island-minid-sleep-tick64-wake-component-limitcache-atomic-v3' -and $taskReport.shapeSweepContract -like 'physics-shape-*v3') @{ activity=$taskReport.activityContract; sweep=$taskReport.shapeSweepContract }
    Confirm-Physics ($Name + '-joint-ccd-contract') ($taskReport.jointCcdContract -ceq 'physics-jointccd-closure-schur32-contact32-toi12-motoronce-pospath4096-atomic-v4') $taskReport.jointCcdContract
    Confirm-Physics ($Name + '-mesh-contract') ($taskReport.meshCookContract -ceq 'physics-staticmesh-grid65536-altitudegrid-cyclic-bvhmedian4-seams-patches-v1' -and $taskReport.meshWorldContract -ceq 'physics-staticmesh16-finite-allprimitive-ccdbasis32-fullnormal-sub4-pos16-target2048activation0or8192-warm-fullsave-v6' -and $taskReport.meshCollisionContract -ceq 'physics-finitetri-sphere-capsuleprism-coplanar2-finitepatch-owner-or-certified-exit-boxsat13-clip4-areacentre-zerofacet-frontwitness-seams-v2') @{cook=$taskReport.meshCookContract;collision=$taskReport.meshCollisionContract;world=$taskReport.meshWorldContract}
    Confirm-Physics ($Name + '-mesh-sweep-contract') ($taskReport.meshSweepContract -ceq 'physics-mesh-sweep-finitegjk64-ca64-bisect32-radialbvh-guard1024-band4096-frontcertificate-v6') $taskReport.meshSweepContract
    Confirm-Physics ($Name + '-query-filter-contract') ($taskReport.worldQueryContract -ceq 'physics-world-query-affine-exact-ray128-overlap-translationband4096-idchildtri-v7' -and $taskReport.filterTriggerContract -ceq 'physics-layer1bit-mask32-disabled4560-trigger-tickend-pairs-enterstayexit-atomic-fullsave-v7') @{query=$taskReport.worldQueryContract;filter=$taskReport.filterTriggerContract}
    Confirm-Physics ($Name + '-kinematic-contract') ($taskReport.kinematicContract -ceq 'physics-kinematic-translation-target64-infinitemass-delta1over8-fixedq-pending-fullsave-v8') $taskReport.kinematicContract
    Confirm-Physics ($Name + '-controller-contract') ($taskReport.controllerContract -ceq 'physics-controller-upright-capsule-slide4-step1over16-serialcarry-stagedstep64-pending-fullsave-v9') $taskReport.controllerContract
    Confirm-Physics ($Name + '-session-contract') ($taskReport.sessionContract -ceq 'physics-session-fixed96-entityuuid36-controller64-pending-fullsave-v10') $taskReport.sessionContract
    $taskPayload = Join-Path $Directory 'payload.tsv'; $taskBytes = [IO.File]::ReadAllBytes($taskPayload)
    $taskRows = @($taskUtf8.GetString($taskBytes).Split([char]10) | Where-Object { $_.Length -gt 0 }).Count
    Confirm-Physics ($Name + '-payload-identity') ($taskReport.payloadRows -gt 0 -and $taskReport.payloadRows -eq $taskRows -and $taskReport.payloadSha256 -ceq (Get-PhysicsHash $taskPayload) -and $taskReport.mathContract -ceq 'physics-q32.32-vector-rne-checked-v0' -and $taskReport.scalarContract -ceq 'fix64-q32.32-rne-checked-v1-prototype' -and -not [string]::IsNullOrWhiteSpace($taskReport.physicsContract)) @{ rows = $taskRows; sha256 = Get-PhysicsHash $taskPayload; mathContract = $taskReport.mathContract; physicsContract = $taskReport.physicsContract }
    $taskReports.Add([ordered]@{ name = $Name; runtime = $Runtime; processId = $taskReport.processId; checks = @($taskReport.checks).Count; report = [IO.Path]::GetRelativePath($taskOutput, $taskReportPath).Replace('\', '/'); reportSha256 = Get-PhysicsHash $taskReportPath; payloadSha256 = $taskReport.payloadSha256; payloadRows = $taskRows })
    return $taskReport
}
try {
    $taskBefore = @(Get-PhysicsSourceSnapshot); Write-PhysicsJson (Join-Path $taskOutput 'source-before.json') $taskBefore
    Confirm-Physics 'source-required-files-exist' (@($taskBefore | Where-Object { -not $_.exists }).Count -eq 0) $taskBefore
    $taskGit = Get-PhysicsGitMetadata; Write-PhysicsJson (Join-Path $taskOutput 'git-context.json') $taskGit
    $null = Invoke-Physics 'restore-locked' $taskDotnet (@('restore', $taskProject, '-r', 'win-x64', '-p:PublishAot=true', '--locked-mode', '--artifacts-path', $taskProducts) + $taskRestoreSourceArgs)
    $taskMainReports = @{}
    foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
        $taskBuild = Join-Path $taskOutput ('build-' + $taskMode)
        $taskBuildArgs = @($(if ($taskMode -ceq 'NativeAOT') { 'publish' } else { 'build' }), $taskProject, '-c', 'Release', '-r', 'win-x64', '--no-restore', ('-p:PublishAot=' + ($taskMode -ceq 'NativeAOT').ToString().ToLowerInvariant()), '--artifacts-path', $taskProducts, '-o', $taskBuild)
        $null = Invoke-Physics ('build-' + $taskMode) $taskDotnet $taskBuildArgs
        $taskFiles = @(Get-ChildItem -LiteralPath $taskBuild -Recurse -File | Sort-Object FullName | ForEach-Object { [ordered]@{ path = [IO.Path]::GetRelativePath($taskBuild, $_.FullName).Replace('\', '/'); bytes = $_.Length; sha256 = Get-PhysicsHash $_.FullName } })
        Confirm-Physics ($taskMode + '-build-files-present') ($taskFiles.Count -gt 0) $taskFiles
        $taskBuilds.Add([ordered]@{ runtime = $taskMode; directory = [IO.Path]::GetRelativePath($taskOutput, $taskBuild).Replace('\', '/'); files = $taskFiles })
        $taskExecutable = $(if ($taskMode -ceq 'CoreCLR') { $taskDotnet } else { Join-Path $taskBuild 'Engine.Physics.Probe.exe' })
        $taskPrefix = @(); if ($taskMode -ceq 'CoreCLR') { $taskPrefix = @((Join-Path $taskBuild 'Engine.Physics.Probe.dll')) }
        $taskRun = Join-Path $taskOutput $taskMode
        $taskCommand = Invoke-Physics ('run-' + $taskMode) $taskExecutable ($taskPrefix + @('--output', $taskRun))
        $taskMainReports[$taskMode] = Confirm-PhysicsReport $taskMode $taskRun $taskMode $taskCommand
        $taskResume = Join-Path $taskOutput ($taskMode + '-resume')
        $taskResumeCommand = Invoke-Physics ('resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume', (Join-Path $taskRun 'resume-snapshot.bin'), '--output', $taskResume))
        $taskResumeReport = Confirm-PhysicsReport ($taskMode + '-resume') $taskResume $taskMode $taskResumeCommand
        Confirm-Physics ($taskMode + '-separate-resume-process') ($taskResumeCommand.processId -ne $taskCommand.processId) @{ original = $taskCommand.processId; resumed = $taskResumeCommand.processId }
        $taskExpected = Join-Path $taskRun 'resume-expected.tsv'
        $taskComparison = Compare-PhysicsPayload ($taskMode + '-resume-suffix') $taskExpected (Get-PhysicsHash $taskExpected) (Join-Path $taskResume 'payload.tsv') $taskResumeReport.payloadSha256
        $taskComparisons.Add($taskComparison); Confirm-Physics $taskComparison.name $taskComparison.passed $taskComparison
        $taskExpectedFinal = Join-Path $taskRun 'resume-final.bin'; $taskActualFinal = Join-Path $taskResume 'final.bin'
        $taskFinalComparison = Compare-PhysicsPayload ($taskMode + '-resume-final') $taskExpectedFinal (Get-PhysicsHash $taskExpectedFinal) $taskActualFinal (Get-PhysicsHash $taskActualFinal) -Binary
        $taskComparisons.Add($taskFinalComparison); Confirm-Physics $taskFinalComparison.name $taskFinalComparison.passed $taskFinalComparison
        $taskRotationResume = Join-Path $taskOutput ($taskMode + '-rotation-resume')
        $taskRotationCommand = Invoke-Physics ('rotation-resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume-rotation', (Join-Path $taskRun 'rotation-resume-snapshot.bin'), '--output', $taskRotationResume))
        $taskRotationReport = Confirm-PhysicsReport ($taskMode + '-rotation-resume') $taskRotationResume $taskMode $taskRotationCommand
        Confirm-Physics ($taskMode + '-separate-rotation-process') ($taskRotationCommand.processId -ne $taskCommand.processId) @{ original = $taskCommand.processId; resumed = $taskRotationCommand.processId }
        $taskExpectedRotation = Join-Path $taskRun 'rotation-resume-expected.tsv'
        $taskRotationComparison = Compare-PhysicsPayload ($taskMode + '-rotation-suffix') $taskExpectedRotation (Get-PhysicsHash $taskExpectedRotation) (Join-Path $taskRotationResume 'payload.tsv') $taskRotationReport.payloadSha256
        $taskComparisons.Add($taskRotationComparison); Confirm-Physics $taskRotationComparison.name $taskRotationComparison.passed $taskRotationComparison
        $taskExpectedRotationFinal = Join-Path $taskRun 'rotation-resume-final.bin'; $taskActualRotationFinal = Join-Path $taskRotationResume 'final.bin'
        $taskRotationFinalComparison = Compare-PhysicsPayload ($taskMode + '-rotation-final') $taskExpectedRotationFinal (Get-PhysicsHash $taskExpectedRotationFinal) $taskActualRotationFinal (Get-PhysicsHash $taskActualRotationFinal) -Binary
        $taskComparisons.Add($taskRotationFinalComparison); Confirm-Physics $taskRotationFinalComparison.name $taskRotationFinalComparison.passed $taskRotationFinalComparison
        $taskContactResume = Join-Path $taskOutput ($taskMode + '-contact-resume')
        $taskContactCommand = Invoke-Physics ('contact-resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume-contact', (Join-Path $taskRun 'contact-resume-snapshot.bin'), '--output', $taskContactResume))
        $taskContactReport = Confirm-PhysicsReport ($taskMode + '-contact-resume') $taskContactResume $taskMode $taskContactCommand
        Confirm-Physics ($taskMode + '-separate-contact-process') ($taskContactCommand.processId -ne $taskCommand.processId) @{ original = $taskCommand.processId; resumed = $taskContactCommand.processId }
        $taskExpectedContact = Join-Path $taskRun 'contact-resume-expected.tsv'
        $taskContactComparison = Compare-PhysicsPayload ($taskMode + '-contact-suffix') $taskExpectedContact (Get-PhysicsHash $taskExpectedContact) (Join-Path $taskContactResume 'payload.tsv') $taskContactReport.payloadSha256
        $taskComparisons.Add($taskContactComparison); Confirm-Physics $taskContactComparison.name $taskContactComparison.passed $taskContactComparison
        $taskExpectedContactFinal = Join-Path $taskRun 'contact-resume-final.bin'; $taskActualContactFinal = Join-Path $taskContactResume 'final.bin'
        $taskContactFinalComparison = Compare-PhysicsPayload ($taskMode + '-contact-final') $taskExpectedContactFinal (Get-PhysicsHash $taskExpectedContactFinal) $taskActualContactFinal (Get-PhysicsHash $taskActualContactFinal) -Binary
        $taskComparisons.Add($taskContactFinalComparison); Confirm-Physics $taskContactFinalComparison.name $taskContactFinalComparison.passed $taskContactFinalComparison
        $taskDynamicsResume = Join-Path $taskOutput ($taskMode + '-dynamics-resume')
        $taskDynamicsCommand = Invoke-Physics ('dynamics-resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume-dynamics', (Join-Path $taskRun 'dynamics-resume-snapshot.bin'), '--output', $taskDynamicsResume))
        $taskDynamicsReport = Confirm-PhysicsReport ($taskMode + '-dynamics-resume') $taskDynamicsResume $taskMode $taskDynamicsCommand
        Confirm-Physics ($taskMode + '-separate-dynamics-process') ($taskDynamicsCommand.processId -ne $taskCommand.processId) @{ original = $taskCommand.processId; resumed = $taskDynamicsCommand.processId }
        $taskExpectedDynamics = Join-Path $taskRun 'dynamics-resume-expected.tsv'
        $taskDynamicsComparison = Compare-PhysicsPayload ($taskMode + '-dynamics-suffix') $taskExpectedDynamics (Get-PhysicsHash $taskExpectedDynamics) (Join-Path $taskDynamicsResume 'payload.tsv') $taskDynamicsReport.payloadSha256
        $taskComparisons.Add($taskDynamicsComparison); Confirm-Physics $taskDynamicsComparison.name $taskDynamicsComparison.passed $taskDynamicsComparison
        $taskExpectedDynamicsFinal = Join-Path $taskRun 'dynamics-resume-final.bin'; $taskActualDynamicsFinal = Join-Path $taskDynamicsResume 'final.bin'
        $taskDynamicsFinalComparison = Compare-PhysicsPayload ($taskMode + '-dynamics-final') $taskExpectedDynamicsFinal (Get-PhysicsHash $taskExpectedDynamicsFinal) $taskActualDynamicsFinal (Get-PhysicsHash $taskActualDynamicsFinal) -Binary
        $taskComparisons.Add($taskDynamicsFinalComparison); Confirm-Physics $taskDynamicsFinalComparison.name $taskDynamicsFinalComparison.passed $taskDynamicsFinalComparison
        $taskShapesResume = Join-Path $taskOutput ($taskMode + '-shapes-resume')
        $taskShapesCommand = Invoke-Physics ('shapes-resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume-shapes', (Join-Path $taskRun 'shapes-resume-snapshot.bin'), '--output', $taskShapesResume))
        $taskShapesReport = Confirm-PhysicsReport ($taskMode + '-shapes-resume') $taskShapesResume $taskMode $taskShapesCommand
        Confirm-Physics ($taskMode + '-separate-shapes-process') ($taskShapesCommand.processId -ne $taskCommand.processId) @{ original=$taskCommand.processId; resumed=$taskShapesCommand.processId }
        $taskShapesExpected = Join-Path $taskRun 'shapes-resume-expected.tsv'
        $taskShapesComparison = Compare-PhysicsPayload ($taskMode + '-shapes-suffix') $taskShapesExpected (Get-PhysicsHash $taskShapesExpected) (Join-Path $taskShapesResume 'payload.tsv') $taskShapesReport.payloadSha256
        $taskComparisons.Add($taskShapesComparison); Confirm-Physics $taskShapesComparison.name $taskShapesComparison.passed $taskShapesComparison
        $taskShapesFinal = Join-Path $taskRun 'shapes-resume-final.bin'; $taskShapesActual = Join-Path $taskShapesResume 'final.bin'
        $taskShapesFinalComparison = Compare-PhysicsPayload ($taskMode + '-shapes-final') $taskShapesFinal (Get-PhysicsHash $taskShapesFinal) $taskShapesActual (Get-PhysicsHash $taskShapesActual) -Binary
        $taskComparisons.Add($taskShapesFinalComparison); Confirm-Physics $taskShapesFinalComparison.name $taskShapesFinalComparison.passed $taskShapesFinalComparison
        $taskActivityResume = Join-Path $taskOutput ($taskMode + '-activity-resume')
        $taskActivityCommand = Invoke-Physics ('activity-resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume-activity', (Join-Path $taskRun 'activity-resume-snapshot.bin'), '--output', $taskActivityResume))
        $taskActivityReport = Confirm-PhysicsReport ($taskMode + '-activity-resume') $taskActivityResume $taskMode $taskActivityCommand
        Confirm-Physics ($taskMode + '-separate-activity-process') ($taskActivityCommand.processId -ne $taskCommand.processId) @{ original=$taskCommand.processId; resumed=$taskActivityCommand.processId }
        foreach ($taskSuffix in @('suffix','final')) {
            $taskExpectedActivity = Join-Path $taskRun $(if($taskSuffix -eq 'suffix'){'activity-resume-expected.tsv'}else{'activity-resume-final.bin'})
            $taskActualActivity = Join-Path $taskActivityResume $(if($taskSuffix -eq 'suffix'){'payload.tsv'}else{'final.bin'})
            $taskActivityComparison = Compare-PhysicsPayload ($taskMode + '-activity-' + $taskSuffix) $taskExpectedActivity (Get-PhysicsHash $taskExpectedActivity) $taskActualActivity (Get-PhysicsHash $taskActualActivity) -Binary:($taskSuffix -eq 'final')
            $taskComparisons.Add($taskActivityComparison); Confirm-Physics $taskActivityComparison.name $taskActivityComparison.passed $taskActivityComparison
        }
        $taskJointCcdResume=Join-Path $taskOutput ($taskMode+'-joint-ccd-resume')
        $taskJointCcdCommand=Invoke-Physics ('joint-ccd-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-joint-ccd',(Join-Path $taskRun 'joint-ccd-resume-snapshot.bin'),'--output',$taskJointCcdResume))
        $taskJointCcdReport=Confirm-PhysicsReport ($taskMode+'-joint-ccd-resume') $taskJointCcdResume $taskMode $taskJointCcdCommand
        Confirm-Physics ($taskMode+'-separate-joint-ccd-process') ($taskJointCcdCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskJointCcdCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedJointCcd=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'joint-ccd-resume-expected.tsv'}else{'joint-ccd-resume-final.bin'})
            $taskActualJointCcd=Join-Path $taskJointCcdResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskJointCcdComparison=Compare-PhysicsPayload ($taskMode+'-joint-ccd-'+$taskSuffix) $taskExpectedJointCcd (Get-PhysicsHash $taskExpectedJointCcd) $taskActualJointCcd (Get-PhysicsHash $taskActualJointCcd) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskJointCcdComparison);Confirm-Physics $taskJointCcdComparison.name $taskJointCcdComparison.passed $taskJointCcdComparison
        }
        $taskMeshResume=Join-Path $taskOutput ($taskMode+'-mesh-resume')
        $taskMeshCommand=Invoke-Physics ('mesh-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-mesh',(Join-Path $taskRun 'mesh-resume-snapshot.bin'),'--output',$taskMeshResume))
        $taskMeshReport=Confirm-PhysicsReport ($taskMode+'-mesh-resume') $taskMeshResume $taskMode $taskMeshCommand
        Confirm-Physics ($taskMode+'-separate-mesh-process') ($taskMeshCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskMeshCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedMesh=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'mesh-resume-expected.tsv'}else{'mesh-resume-final.bin'})
            $taskActualMesh=Join-Path $taskMeshResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskMeshComparison=Compare-PhysicsPayload ($taskMode+'-mesh-'+$taskSuffix) $taskExpectedMesh (Get-PhysicsHash $taskExpectedMesh) $taskActualMesh (Get-PhysicsHash $taskActualMesh) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskMeshComparison);Confirm-Physics $taskMeshComparison.name $taskMeshComparison.passed $taskMeshComparison
        }
        $taskMeshCcdResume=Join-Path $taskOutput ($taskMode+'-mesh-ccd-resume')
        $taskMeshCcdCommand=Invoke-Physics ('mesh-ccd-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-mesh-ccd',(Join-Path $taskRun 'mesh-ccd-resume-snapshot.bin'),'--output',$taskMeshCcdResume))
        $taskMeshCcdReport=Confirm-PhysicsReport ($taskMode+'-mesh-ccd-resume') $taskMeshCcdResume $taskMode $taskMeshCcdCommand
        Confirm-Physics ($taskMode+'-separate-mesh-ccd-process') ($taskMeshCcdCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskMeshCcdCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedMeshCcd=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'mesh-ccd-resume-expected.tsv'}else{'mesh-ccd-resume-final.bin'})
            $taskActualMeshCcd=Join-Path $taskMeshCcdResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskMeshCcdComparison=Compare-PhysicsPayload ($taskMode+'-mesh-ccd-'+$taskSuffix) $taskExpectedMeshCcd (Get-PhysicsHash $taskExpectedMeshCcd) $taskActualMeshCcd (Get-PhysicsHash $taskActualMeshCcd) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskMeshCcdComparison);Confirm-Physics $taskMeshCcdComparison.name $taskMeshCcdComparison.passed $taskMeshCcdComparison
        }
        $taskFilterResume=Join-Path $taskOutput ($taskMode+'-filter-trigger-resume')
        $taskFilterCommand=Invoke-Physics ('filter-trigger-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-filter-trigger',(Join-Path $taskRun 'filter-trigger-resume-snapshot.bin'),'--output',$taskFilterResume))
        $taskFilterReport=Confirm-PhysicsReport ($taskMode+'-filter-trigger-resume') $taskFilterResume $taskMode $taskFilterCommand
        Confirm-Physics ($taskMode+'-separate-filter-trigger-process') ($taskFilterCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskFilterCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedFilter=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'filter-trigger-resume-expected.tsv'}else{'filter-trigger-resume-final.bin'})
            $taskActualFilter=Join-Path $taskFilterResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskFilterComparison=Compare-PhysicsPayload ($taskMode+'-filter-trigger-'+$taskSuffix) $taskExpectedFilter (Get-PhysicsHash $taskExpectedFilter) $taskActualFilter (Get-PhysicsHash $taskActualFilter) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskFilterComparison);Confirm-Physics $taskFilterComparison.name $taskFilterComparison.passed $taskFilterComparison
        }
        $taskKinematicResume=Join-Path $taskOutput ($taskMode+'-kinematic-resume')
        $taskKinematicCommand=Invoke-Physics ('kinematic-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-kinematic',(Join-Path $taskRun 'kinematic-resume-snapshot.bin'),'--output',$taskKinematicResume))
        $taskKinematicReport=Confirm-PhysicsReport ($taskMode+'-kinematic-resume') $taskKinematicResume $taskMode $taskKinematicCommand
        Confirm-Physics ($taskMode+'-separate-kinematic-process') ($taskKinematicCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskKinematicCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedKinematic=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'kinematic-resume-expected.tsv'}else{'kinematic-resume-final.bin'})
            $taskActualKinematic=Join-Path $taskKinematicResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskKinematicComparison=Compare-PhysicsPayload ($taskMode+'-kinematic-'+$taskSuffix) $taskExpectedKinematic (Get-PhysicsHash $taskExpectedKinematic) $taskActualKinematic (Get-PhysicsHash $taskActualKinematic) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskKinematicComparison);Confirm-Physics $taskKinematicComparison.name $taskKinematicComparison.passed $taskKinematicComparison
        }
        $taskControllerResume=Join-Path $taskOutput ($taskMode+'-controller-resume')
        $taskControllerCommand=Invoke-Physics ('controller-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-controller',(Join-Path $taskRun 'controller-resume-snapshot.bin'),'--output',$taskControllerResume))
        $taskControllerReport=Confirm-PhysicsReport ($taskMode+'-controller-resume') $taskControllerResume $taskMode $taskControllerCommand
        Confirm-Physics ($taskMode+'-separate-controller-process') ($taskControllerCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskControllerCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedController=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'controller-resume-expected.tsv'}else{'controller-resume-final.bin'})
            $taskActualController=Join-Path $taskControllerResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskControllerComparison=Compare-PhysicsPayload ($taskMode+'-controller-'+$taskSuffix) $taskExpectedController (Get-PhysicsHash $taskExpectedController) $taskActualController (Get-PhysicsHash $taskActualController) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskControllerComparison);Confirm-Physics $taskControllerComparison.name $taskControllerComparison.passed $taskControllerComparison
        }
        $taskStageResume=Join-Path $taskOutput ($taskMode+'-controller-stage-resume')
        $taskStageCommand=Invoke-Physics ('controller-stage-resume-'+$taskMode) $taskExecutable ($taskPrefix+@('--resume-controller',(Join-Path $taskRun 'controller-stage-resume-snapshot.bin'),'--output',$taskStageResume))
        $taskStageReport=Confirm-PhysicsReport ($taskMode+'-controller-stage-resume') $taskStageResume $taskMode $taskStageCommand
        Confirm-Physics ($taskMode+'-separate-controller-stage-process') ($taskStageCommand.processId-ne$taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskStageCommand.processId}
        foreach($taskSuffix in @('suffix','final')) {
            $taskExpectedStage=Join-Path $taskRun $(if($taskSuffix-eq'suffix'){'controller-stage-resume-expected.tsv'}else{'controller-stage-resume-final.bin'})
            $taskActualStage=Join-Path $taskStageResume $(if($taskSuffix-eq'suffix'){'payload.tsv'}else{'final.bin'})
            $taskStageComparison=Compare-PhysicsPayload ($taskMode+'-controller-stage-'+$taskSuffix) $taskExpectedStage (Get-PhysicsHash $taskExpectedStage) $taskActualStage (Get-PhysicsHash $taskActualStage) -Binary:($taskSuffix-eq'final')
            $taskComparisons.Add($taskStageComparison);Confirm-Physics $taskStageComparison.name $taskStageComparison.passed $taskStageComparison
        }
        foreach ($taskSessionStem in @('session', 'session-stage')) {
            $taskSessionResume = Join-Path $taskOutput ($taskMode + '-' + $taskSessionStem + '-resume')
            $taskSessionCommand = Invoke-Physics ($taskSessionStem + '-resume-' + $taskMode) $taskExecutable ($taskPrefix + @('--resume-session', (Join-Path $taskRun ($taskSessionStem + '-resume-snapshot.bin')), '--output', $taskSessionResume))
            $taskSessionReport = Confirm-PhysicsReport ($taskMode + '-' + $taskSessionStem + '-resume') $taskSessionResume $taskMode $taskSessionCommand
            Confirm-Physics ($taskMode + '-separate-' + $taskSessionStem + '-process') ($taskSessionCommand.processId -ne $taskCommand.processId) @{original=$taskCommand.processId;resumed=$taskSessionCommand.processId}
            foreach ($taskSuffix in @('suffix', 'final')) {
                $taskExpectedSession = Join-Path $taskRun ($taskSessionStem + $(if($taskSuffix -eq 'suffix'){'-resume-expected.tsv'}else{'-resume-final.bin'}))
                $taskActualSession = Join-Path $taskSessionResume $(if($taskSuffix -eq 'suffix'){'payload.tsv'}else{'final.bin'})
                $taskSessionComparison = Compare-PhysicsPayload ($taskMode + '-' + $taskSessionStem + '-' + $taskSuffix) $taskExpectedSession (Get-PhysicsHash $taskExpectedSession) $taskActualSession (Get-PhysicsHash $taskActualSession) -Binary:($taskSuffix -eq 'final')
                $taskComparisons.Add($taskSessionComparison); Confirm-Physics $taskSessionComparison.name $taskSessionComparison.passed $taskSessionComparison
            }
        }
    }
    $taskComparison = Compare-PhysicsPayload 'cross-runtime-payload' (Join-Path $taskOutput 'CoreCLR/payload.tsv') $taskMainReports['CoreCLR'].payloadSha256 (Join-Path $taskOutput 'NativeAOT/payload.tsv') $taskMainReports['NativeAOT'].payloadSha256
    $taskComparisons.Add($taskComparison); Confirm-Physics $taskComparison.name $taskComparison.passed $taskComparison
    Confirm-Physics 'cross-runtime-contracts' ($taskMainReports['CoreCLR'].mathContract -ceq $taskMainReports['NativeAOT'].mathContract -and $taskMainReports['CoreCLR'].scalarContract -ceq $taskMainReports['NativeAOT'].scalarContract -and $taskMainReports['CoreCLR'].physicsContract -ceq $taskMainReports['NativeAOT'].physicsContract) @{ CoreCLR = $taskMainReports['CoreCLR'].physicsContract; NativeAOT = $taskMainReports['NativeAOT'].physicsContract }
    $taskRepeat = Join-Path $taskOutput 'CoreCLR-repeat'
    $taskRepeatCommand = Invoke-Physics 'repeat-CoreCLR' $taskDotnet @((Join-Path $taskOutput 'build-CoreCLR/Engine.Physics.Probe.dll'), '--output', $taskRepeat)
    $taskRepeatReport = Confirm-PhysicsReport 'CoreCLR-repeat' $taskRepeat 'CoreCLR' $taskRepeatCommand
    $taskOriginalPid = @($taskReports | Where-Object { $_.name -ceq 'CoreCLR' })[0].processId
    Confirm-Physics 'separate-repeat-process' ($taskRepeatCommand.processId -ne $taskOriginalPid) @{ original = $taskOriginalPid; repeated = $taskRepeatCommand.processId }
    $taskComparison = Compare-PhysicsPayload 'repeat-CoreCLR-payload' (Join-Path $taskOutput 'CoreCLR/payload.tsv') $taskMainReports['CoreCLR'].payloadSha256 (Join-Path $taskRepeat 'payload.tsv') $taskRepeatReport.payloadSha256
    $taskComparisons.Add($taskComparison); Confirm-Physics $taskComparison.name $taskComparison.passed $taskComparison
    $taskNegative = Join-Path $taskOutput 'negative-controls'; $null = New-Item -ItemType Directory -Path $taskNegative
    $taskOriginal = Join-Path $taskOutput 'CoreCLR/payload.tsv'; $taskChanged = [IO.File]::ReadAllBytes($taskOriginal)
    Confirm-Physics 'negative-control-input-nonempty' ($taskChanged.Length -gt 0) $taskChanged.Length
    $taskChanged[0] = $taskChanged[0] -bxor 1
    foreach ($taskControl in @('corrupt-old-hash', 'changed-recomputed-hash')) {
        $taskControlPath = Join-Path $taskNegative ($taskControl + '.tsv'); [IO.File]::WriteAllBytes($taskControlPath, $taskChanged)
        $taskClaimed = $(if ($taskControl -ceq 'corrupt-old-hash') { $taskMainReports['CoreCLR'].payloadSha256 } else { Get-PhysicsHash $taskControlPath })
        $taskComparison = Compare-PhysicsPayload $taskControl $taskOriginal $taskMainReports['CoreCLR'].payloadSha256 $taskControlPath $taskClaimed
        $taskComparisons.Add($taskComparison); Write-PhysicsJson (Join-Path $taskNegative ($taskControl + '.json')) $taskComparison
        $taskReason = $(if ($taskControl -ceq 'corrupt-old-hash') { 'payload-hash-mismatch' } else { 'payload-bytes-differ' })
        Confirm-Physics ('comparator-reject-' + $taskControl) (-not $taskComparison.passed -and $taskComparison.reason -ceq $taskReason -and $null -ne $taskComparison.firstDifference -and $taskComparison.firstDifference.row -eq 1) $taskComparison
    }
} catch { $taskFailure = $_.Exception.ToString() }
finally {
    try {
        $taskAfter = @(Get-PhysicsSourceSnapshot); Write-PhysicsJson (Join-Path $taskOutput 'source-after.json') $taskAfter
        $taskSourceChanges = @(Compare-Object ($taskBefore | ForEach-Object { $_.path + '=' + $_.exists + ':' + $_.sha256 }) ($taskAfter | ForEach-Object { $_.path + '=' + $_.exists + ':' + $_.sha256 }))
        $taskUnchanged = $taskBefore.Count -gt 0 -and $taskSourceChanges.Count -eq 0
        $taskChecks.Add([ordered]@{ name = 'source-unchanged-during-verification'; passed = $taskUnchanged; observed = $taskSourceChanges })
        if (-not $taskUnchanged) {
            $taskMessage = 'Targeted source files changed during verification; this run is preserved and cannot certify one Source.'
            $taskFailure = $(if ($null -eq $taskFailure) { $taskMessage } else { $taskFailure + "`n" + $taskMessage })
        }
    } catch { $taskFailure = $(if ($null -eq $taskFailure) { $_.Exception.ToString() } else { $taskFailure + "`nSource observation failed: " + $_.Exception.ToString() }) }
    Write-PhysicsJson (Join-Path $taskOutput 'comparisons.json') $taskComparisons.ToArray()
    Write-PhysicsJson (Join-Path $taskOutput 'build-files.json') $taskBuilds.ToArray()
    Write-PhysicsJson (Join-Path $taskOutput 'report.json') ([ordered]@{
        schemaVersion = 1; suiteVersion = 'physics-session-v10'; status = $(if ($null -eq $taskFailure) { 'passed' } else { 'failed' }); failure = $taskFailure
        generatedAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); git = $taskGit; offline = [bool]$Offline; restoreSourceArguments = $taskRestoreSourceArgs; sourceBefore = 'source-before.json'; sourceAfter = 'source-after.json'; sourceChanges = $taskSourceChanges
        commands = $taskCommands.ToArray(); checks = $taskChecks.ToArray(); reports = $taskReports.ToArray(); comparisons = $taskComparisons.ToArray(); builds = $taskBuilds.ToArray()
        scope = 'Windows x64 CoreCLR/NativeAOT fixed Entity UUID Physics Session registration/input/terrain targets/Body-Mesh poses/Ground-Trigger mapping with pending/staged-step full Save, upright Capsule controller, translation-only Kinematic, Query/filter/endpoint triggers, static Mesh Cook/BVH/finite contacts and bounded rotational CCD, Joint/newshape CCD, Island/Sleep, inertia oracle and previous physics paths. Complete bytes/events and fifteen separate 128Tick resume domains. Harness timing is not solver performance or G5 acceptance.'
        unverified = @('GPU', 'ARM64', 'other OS/Target', 'all old regressions', 'fresh clone', 'hosted CI', 'formal release/save-point acceptance')
    })
}
if ($null -ne $taskFailure) { throw $taskFailure }
Write-Host ('Physics verification passed: ' + $taskOutput)
