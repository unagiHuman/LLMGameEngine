#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$Gpu)

$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if (-not $OutputDirectory) { $OutputDirectory = 'artifacts/physics-mutable-dev/run-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8) }
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'Use a fresh directory inside the workspace.' }
$null = New-Item -ItemType Directory -Path $taskOutput
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskReports = [Collections.Generic.List[object]]::new()
$taskComparisons = [Collections.Generic.List[object]]::new()
$taskResumes = [Collections.Generic.List[object]]::new()
$taskBuilds = [Collections.Generic.List[object]]::new()
$taskConsoleSourceChecks = [Collections.Generic.List[object]]::new()
$taskFailure = $null

function Get-MDevHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Write-MDevJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 40) + "`n", $taskUtf8) }
function Get-MDevInventory([string[]]$Directories, [string[]]$Files = @()) {
    $taskPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($taskPath in $Files) { $null = $taskPaths.Add($taskPath) }
    foreach ($taskDirectory in $Directories) {
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Recurse) {
            if ($taskFile.FullName -notmatch '[\\/](bin|obj)[\\/]' -and ($taskFile.Extension -in @('.cs', '.csproj', '.template', '.slang') -or $taskFile.Name -ceq 'sdk-template.json')) {
                $null = $taskPaths.Add([IO.Path]::GetRelativePath($taskRoot, $taskFile.FullName).Replace('\', '/'))
            }
        }
    }
    foreach ($taskPath in @($taskPaths | Sort-Object -CaseSensitive)) {
        $taskFullPath = Join-Path $taskRoot $taskPath
        [ordered]@{ path = $taskPath; exists = (Test-Path -LiteralPath $taskFullPath -PathType Leaf); bytes = $(if (Test-Path -LiteralPath $taskFullPath -PathType Leaf) { (Get-Item -LiteralPath $taskFullPath).Length } else { $null }); sha256 = $(if (Test-Path -LiteralPath $taskFullPath -PathType Leaf) { Get-MDevHash $taskFullPath } else { $null }) }
    }
}
function Compare-MDevInventory($Before, $After) {
    @(Compare-Object @($Before | ForEach-Object { $_.path + ':' + $_.bytes + ':' + $_.sha256 }) @($After | ForEach-Object { $_.path + ':' + $_.bytes + ':' + $_.sha256 }) -CaseSensitive)
}
function Invoke-MDev([string]$Name, [string]$Executable, [string[]]$Arguments) {
    Write-Host ('Running ' + $Name)
    $taskStart = [Diagnostics.ProcessStartInfo]::new($Executable)
    $taskStart.WorkingDirectory = $taskRoot; $taskStart.UseShellExecute = $false; $taskStart.CreateNoWindow = $true
    $taskStart.RedirectStandardOutput = $true; $taskStart.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskStart.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskStart
    $taskWatch = [Diagnostics.Stopwatch]::StartNew(); $taskChildPid = $null; $taskExit = $null; $taskStartFailure = $null; $taskText = ''
    try {
        if (-not $taskProcess.Start()) { throw 'Process start failed.' }
        $taskChildPid = $taskProcess.Id
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit(); $taskExit = $taskProcess.ExitCode
        $taskText = $taskStdout.GetAwaiter().GetResult() + $taskStderr.GetAwaiter().GetResult()
    } catch { $taskStartFailure = $_.Exception.ToString(); $taskText += "`n" + $taskStartFailure }
    finally { $taskProcess.Dispose(); $taskWatch.Stop() }
    $taskLog = Join-Path $taskOutput ($Name + '.log'); [IO.File]::WriteAllText($taskLog, $taskText, $taskUtf8)
    $taskRecord = [ordered]@{ name = $Name; processId = $taskChildPid; executable = $Executable; executableSha256 = $(if (Test-Path -LiteralPath $Executable) { Get-MDevHash $Executable } else { $null }); arguments = $Arguments; exitCode = $taskExit; failure = $taskStartFailure; wallMilliseconds = $taskWatch.Elapsed.TotalMilliseconds; log = [IO.Path]::GetRelativePath($taskOutput, $taskLog).Replace('\', '/'); logSha256 = Get-MDevHash $taskLog }
    $taskCommands.Add($taskRecord)
    if ($taskExit -ne 0 -or $taskStartFailure) { throw ($Name + ' failed; see ' + $taskLog) }
    return $taskRecord
}
function Run-MDev([string]$Name, [string]$Program, [string[]]$Arguments) {
    if ($Program.EndsWith('.dll', [StringComparison]::OrdinalIgnoreCase)) { Invoke-MDev $Name $taskDotnet (@($Program) + $Arguments) }
    else { Invoke-MDev $Name $Program $Arguments }
}
function Build-MDev([string]$Name, [string]$Project, [string]$Runtime) {
    $taskProducts = Join-Path $taskOutput ('products-' + $Name); $taskArtifacts = Join-Path $taskOutput ('obj-' + $Name)
    $taskNative = $Runtime -ceq 'NativeAOT'; $taskAot = $taskNative.ToString().ToLowerInvariant()
    $taskPrivate = @('-p:RestorePackagesWithLockFile=false', '-p:RestoreLockedMode=false', ('-p:NuGetLockFilePath=' + (Join-Path $taskArtifacts 'unused-private.lock.json')))
    $null = Invoke-MDev ('restore-' + $Name) $taskDotnet (@('restore', $Project, '-r', 'win-x64', ('-p:PublishAot=' + $taskAot), '-p:EnableGameDevelopment=true', '-p:NuGetAudit=false', '--source', $env:NUGET_PACKAGES, '--artifacts-path', $taskArtifacts) + $taskPrivate)
    $null = Invoke-MDev ('build-' + $Name) $taskDotnet (@($(if ($taskNative) { 'publish' } else { 'build' }), $Project, '-c', 'Release', '-r', 'win-x64', '--no-restore', ('-p:PublishAot=' + $taskAot), '-p:EnableGameDevelopment=true', '--artifacts-path', $taskArtifacts, '-o', $taskProducts) + $taskPrivate)
    $taskBuilds.Add([ordered]@{ name = $Name; runtime = $Runtime; directory = [IO.Path]::GetRelativePath($taskOutput, $taskProducts); artifactsDirectory = [IO.Path]::GetRelativePath($taskOutput, $taskArtifacts) })
    Join-Path $taskProducts ([IO.Path]::GetFileNameWithoutExtension($Project) + $(if ($taskNative) { '.exe' } else { '.dll' }))
}
function Read-MDevReport([string]$Name, [string]$Directory, [string]$Runtime, $Command) {
    $taskPath = Join-Path $Directory 'report.json'; $taskReport = Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json
    $taskCheckCount = $(if ($taskReport.checks -is [array]) { @($taskReport.checks).Count } else { $taskReport.checks })
    $taskReports.Add([ordered]@{ name = $Name; runtime = $taskReport.runtime; processId = $taskReport.processId; status = $taskReport.status; checks = $taskCheckCount; controls = $taskReport.controls; rawChecks = $taskReport.checks; report = [IO.Path]::GetRelativePath($taskOutput, $taskPath).Replace('\', '/'); reportSha256 = Get-MDevHash $taskPath })
    if ($taskReport.status -cnotin @('passed', 'success') -or $taskReport.runtime -cne $Runtime -or $taskReport.processId -ne $Command.processId) { throw ('Report identity failed: ' + $Name) }
    if ($taskReport.checks -is [array] -and @($taskReport.checks | Where-Object { $_.passed -isnot [bool] -or -not $_.passed }).Count -gt 0) { throw ('Rejected raw checks: ' + $Name) }
    return $taskReport
}
function Compare-MDev([string]$Name, [string]$Expected, [string]$Actual) {
    $taskExpected = [IO.File]::ReadAllBytes($Expected); $taskActual = [IO.File]::ReadAllBytes($Actual)
    $taskEqual = [Linq.Enumerable]::SequenceEqual[byte]($taskExpected, $taskActual)
    $taskComparisons.Add([ordered]@{ name = $Name; passed = $taskEqual; bytes = $taskExpected.Length; expected = [IO.Path]::GetRelativePath($taskOutput, $Expected).Replace('\', '/'); expectedSha256 = Get-MDevHash $Expected; actual = [IO.Path]::GetRelativePath($taskOutput, $Actual).Replace('\', '/'); actualSha256 = Get-MDevHash $Actual })
    if (-not $taskEqual) { throw ('All bytes differ: ' + $Name) }
}
function Get-MDevProducts {
    foreach ($taskBuild in $taskBuilds) {
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskOutput $taskBuild.directory) -Recurse -File | Sort-Object FullName) {
            [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $taskFile.FullName).Replace('\', '/'); category = 'immutable-product'; bytes = $taskFile.Length; sha256 = Get-MDevHash $taskFile.FullName }
        }
        foreach ($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskOutput $taskBuild.artifactsDirectory) -Recurse -File | Sort-Object FullName) {
            if ($taskFile.Name -ceq 'project.assets.json' -or $taskFile.Name.EndsWith('.nuget.dgspec.json', [StringComparison]::Ordinal)) {
                [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $taskFile.FullName).Replace('\', '/'); category = 'private-resolved-package-graph'; bytes = $taskFile.Length; sha256 = Get-MDevHash $taskFile.FullName }
            }
        }
    }
}
function Get-MDevProjectDirectories([string[]]$Directories) {
    $taskFound = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskQueue = [Collections.Generic.Queue[string]]::new()
    foreach ($taskDirectory in $Directories) {
        foreach ($taskProject in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Filter '*.csproj') { $taskQueue.Enqueue($taskProject.FullName) }
    }
    $taskVisited = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    while ($taskQueue.Count -gt 0) {
        $taskProjectPath = [IO.Path]::GetFullPath($taskQueue.Dequeue())
        if (-not $taskVisited.Add($taskProjectPath)) { continue }
        if (-not $taskProjectPath.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Declared project dependency escapes this source checkout.' }
        $taskParent = Split-Path $taskProjectPath -Parent
        $null = $taskFound.Add([IO.Path]::GetRelativePath($taskRoot, $taskParent).Replace('\', '/'))
        [xml]$taskProjectXml = [IO.File]::ReadAllText($taskProjectPath)
        foreach ($taskReference in $taskProjectXml.SelectNodes('//ProjectReference')) {
            $taskReferenced = [IO.Path]::GetFullPath([string]$taskReference.Include, $taskParent)
            if (-not (Test-Path -LiteralPath $taskReferenced -PathType Leaf)) { throw ('Declared project dependency missing: ' + $taskReferenced) }
            $taskQueue.Enqueue($taskReferenced)
        }
    }
    @($taskFound | Sort-Object -CaseSensitive)
}
$taskSourceDirectories = @('src/Engine.Core', 'src/Engine.Contracts', 'src/Engine.Simulation', 'src/Engine.Physics', 'src/Engine.Physics.Session', 'src/Engine.Development', 'src/Engine.Reload.CoreClr', 'src/Engine.DebugConsole', 'src/Engine.Gameplay.SdkGenerator', 'src/Engine.Cli', 'src/Samples.PhysicsMutable', 'src/Engine.Physics.Lab', 'assets/templates/physics-mutable-development', 'assets/templates/physics-mutable-development-legacy-v1', 'assets/templates/physics-mutable-development-legacy-v2')
$taskSourceFiles = @('Directory.Build.props', 'global.json', 'NuGet.Config', 'eng/engine.ps1', 'eng/physics-console.ps1', 'eng/launch-physics-console.ps1', 'eng/physics-lab.ps1', 'eng/verify-physics-mutable-development.ps1', 'eng/build-p6-shaders.ps1', 'eng/shader-toolchain.json')
$taskSharedDirectories = @('src/Engine.Rendering', 'src/Engine.Rendering.Vulkan', 'src/Engine.Gameplay', 'assets/shaders')
$taskDiscoveredDirectories = @(Get-MDevProjectDirectories $taskSourceDirectories)
$taskSourceDirectories = @($taskSourceDirectories + @($taskDiscoveredDirectories | Where-Object { $_ -cnotin $taskSharedDirectories }) | Sort-Object -Unique)
Write-MDevJson (Join-Path $taskOutput 'declared-project-dependencies.json') $taskDiscoveredDirectories
$taskBefore = @(Get-MDevInventory $taskSourceDirectories $taskSourceFiles)
$taskSharedBefore = @(Get-MDevInventory $taskSharedDirectories)
Write-MDevJson (Join-Path $taskOutput 'source-before.json') $taskBefore
Write-MDevJson (Join-Path $taskOutput 'shared-dependency-before.json') $taskSharedBefore
$taskProductsBefore = @(); $taskProductsAfter = @()
try {
    $taskCli = Build-MDev 'cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj') 'CoreCLR'
    $taskConsole = Build-MDev 'console' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') 'CoreCLR'
    $taskSdk = Join-Path $taskOutput 'MutableSdk'
    $taskGenerator = Join-Path (Split-Path $taskCli -Parent) 'Engine.Gameplay.SdkGenerator.dll'
    $taskV6Template = Join-Path $taskRoot 'assets/templates/physics-mutable-development-legacy-v2'
    $null = Run-MDev 'create-frozen-sdk-v6' $taskGenerator @('--template', $taskV6Template, '--engineRoot', $taskRoot, '--name', 'MutableSdk', '--output', $taskSdk)
    $taskManifest = Get-Content -LiteralPath (Join-Path $taskSdk 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
    if ($taskManifest.schemaVersion -ne 6 -or $taskManifest.templateId -cne 'physics-mutable-v2' -or $taskManifest.serializer -cne 'DEVHOST1/MUTGAME2/RIGSES13') { throw 'SDK v6 manifest identity.' }
    $taskDescriptor = Get-Content -LiteralPath (Join-Path $taskV6Template 'sdk-template.json') -Raw | ConvertFrom-Json
    foreach ($taskSource in $taskDescriptor.sourceFiles) {
        $taskName = $taskSource.Replace('.template', ''); $taskTemplate = Join-Path $taskV6Template $taskSource
        if ([IO.File]::ReadAllText($taskTemplate).Replace('namespace Samples.PhysicsMutable;', 'namespace Generated.MutableSdk;') -cne [IO.File]::ReadAllText((Join-Path $taskSdk $taskName))) { throw ('SDK source transformation ' + $taskSource) }
    }
    foreach ($taskFile in $taskManifest.files) { if ((Get-MDevHash (Join-Path $taskSdk $taskFile.path)) -cne $taskFile.sha256) { throw 'Generated file differs from SDK manifest.' } }
    $taskLegacySdk = Join-Path $taskOutput 'LegacyMutableSdk'
    $taskGenerator = Join-Path (Split-Path $taskCli -Parent) 'Engine.Gameplay.SdkGenerator.dll'
    $null = Run-MDev 'create-frozen-legacy-sdk-v5' $taskGenerator @('--template', (Join-Path $taskRoot 'assets/templates/physics-mutable-development-legacy-v1'), '--engineRoot', $taskRoot, '--name', 'LegacyMutableSdk', '--output', $taskLegacySdk)
    $taskLegacyManifest = Get-Content -LiteralPath (Join-Path $taskLegacySdk 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
    if ($taskLegacyManifest.schemaVersion -ne 5 -or $taskLegacyManifest.templateId -cne 'physics-mutable-v1' -or $taskLegacyManifest.serializer -cne 'DEVHOST1/MUTGAME1/RIGSES12') { throw 'Frozen SDK v5 manifest identity.' }
    $taskLegacyDescriptor = Get-Content -LiteralPath (Join-Path $taskRoot 'assets/templates/physics-mutable-development-legacy-v1/sdk-template.json') -Raw | ConvertFrom-Json
    foreach ($taskSource in $taskLegacyDescriptor.sourceFiles) {
        $taskName = $taskSource.Replace('.template', '')
        $taskOriginal = Join-Path $taskRoot ('assets/templates/physics-mutable-development-legacy-v1/' + $taskSource)
        if ([IO.File]::ReadAllText($taskOriginal).Replace('namespace Samples.PhysicsMutable;', 'namespace Generated.LegacyMutableSdk;') -cne [IO.File]::ReadAllText((Join-Path $taskLegacySdk $taskName))) { throw ('Frozen SDK v5 source transformation ' + $taskSource) }
    }
    foreach ($taskFile in $taskLegacyManifest.files) { if ((Get-MDevHash (Join-Path $taskLegacySdk $taskFile.path)) -cne $taskFile.sha256) { throw 'Frozen SDK v5 file differs from manifest.' } }
    $taskPrograms = @{}
    foreach ($taskRuntime in @('CoreCLR', 'NativeAOT')) {
        $taskPrograms['Lab-' + $taskRuntime] = Build-MDev ('lab-' + $taskRuntime) (Join-Path $taskRoot 'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj') $taskRuntime
        foreach ($taskProfile in @('Sample', 'Sdk', 'LegacySdk')) {
            $taskProject = $(if ($taskProfile -ceq 'Sample') { Join-Path $taskRoot 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj' } elseif ($taskProfile -ceq 'LegacySdk') { Join-Path $taskLegacySdk 'LegacyMutableSdk.csproj' } else { Join-Path $taskSdk 'MutableSdk.csproj' })
            $taskPrograms[$taskProfile + '-' + $taskRuntime] = Build-MDev ($taskProfile + '-' + $taskRuntime) $taskProject $taskRuntime
        }
    }
    $taskShaders = $null
    if ($Gpu) { $taskShaders = Join-Path $taskOutput 'shaders'; $null = Invoke-MDev 'shaders' 'pwsh' @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-p6-shaders.ps1'), '-OutputDirectory', $taskShaders) }
    $taskProductsBefore = @(Get-MDevProducts); Write-MDevJson (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    foreach ($taskProfile in @('Sample', 'Sdk', 'LegacySdk')) { foreach ($taskRuntime in @('CoreCLR', 'NativeAOT')) {
        $taskLabel = $taskProfile + '-' + $taskRuntime; $taskRun = Join-Path $taskOutput $taskLabel
        $taskCommand = Run-MDev ('game-' + $taskLabel) $taskPrograms[$taskLabel] @('--development-verify', '--output', $taskRun)
        $taskReport = Read-MDevReport $taskLabel $taskRun $taskRuntime $taskCommand
        $taskResume = Join-Path $taskOutput ($taskLabel + '-resume')
        $taskResumeCommand = Run-MDev ('resume-' + $taskLabel) $taskPrograms[$taskLabel] @('--development-resume', (Join-Path $taskRun 'pending.devhost'), '--output', $taskResume)
        $taskResumeReport = Read-MDevReport ($taskLabel + '-resume') $taskResume $taskRuntime $taskResumeCommand
        if ($taskReport.processId -eq $taskResumeReport.processId) { throw 'Resume must use a different PID.' }
        Compare-MDev ($taskLabel + '-continuation') (Join-Path $taskRun 'continuation.tsv') (Join-Path $taskResume 'states.tsv')
        Compare-MDev ($taskLabel + '-events') (Join-Path $taskRun 'events.tsv') (Join-Path $taskResume 'events.tsv')
        Compare-MDev ($taskLabel + '-final') (Join-Path $taskRun 'final.devhost') (Join-Path $taskResume 'final.devhost')
        $taskResumes.Add([ordered]@{ name = $taskLabel; mainPid = $taskReport.processId; resumePid = $taskResumeReport.processId; ticks = 128 })
        $taskBaseline = $(if ($taskProfile -ceq 'LegacySdk') { 'LegacySdk-CoreCLR' } else { 'Sample-CoreCLR' })
        if ($taskLabel -cne $taskBaseline) {
            foreach ($taskFile in @('payload.tsv', 'states.tsv', 'pending.devhost', 'continuation.tsv', 'events.tsv', 'final.devhost')) { Compare-MDev ($taskLabel + '-' + $taskFile) (Join-Path $taskOutput ($taskBaseline + '/' + $taskFile)) (Join-Path $taskRun $taskFile) }
        }
    } }
    # New game code must restore legacy MUTGAME1 without enabling Joint editing or changing its old continuation.
    foreach ($taskProfile in @('Sample', 'Sdk')) { foreach ($taskRuntime in @('CoreCLR', 'NativeAOT')) {
        $taskLabel = $taskProfile + '-' + $taskRuntime + '-legacy-resume'
        $taskResume = Join-Path $taskOutput $taskLabel
        $taskLegacyMain = Join-Path $taskOutput 'LegacySdk-CoreCLR'
        $taskCommand = Run-MDev $taskLabel $taskPrograms[$taskProfile + '-' + $taskRuntime] @('--development-resume', (Join-Path $taskLegacyMain 'pending.devhost'), '--domain', 'legacy', '--output', $taskResume)
        $taskReport = Read-MDevReport $taskLabel $taskResume $taskRuntime $taskCommand
        $taskLegacyPid = @($taskReports | Where-Object name -ceq 'LegacySdk-CoreCLR')[0].processId
        if ($taskReport.processId -eq $taskLegacyPid) { throw 'Legacy restore must use a separate PID.' }
        Compare-MDev ($taskLabel + '-continuation') (Join-Path $taskLegacyMain 'continuation.tsv') (Join-Path $taskResume 'states.tsv')
        Compare-MDev ($taskLabel + '-events') (Join-Path $taskLegacyMain 'events.tsv') (Join-Path $taskResume 'events.tsv')
        Compare-MDev ($taskLabel + '-final') (Join-Path $taskLegacyMain 'final.devhost') (Join-Path $taskResume 'final.devhost')
        $taskResumes.Add([ordered]@{ name = $taskLabel; mainPid = $taskLegacyPid; resumePid = $taskReport.processId; ticks = 128; domain = 'legacy-v1' })
    } }
    foreach ($taskRuntime in @('CoreCLR', 'NativeAOT')) {
        $taskLabel = 'Lab-' + $taskRuntime; $taskRun = Join-Path $taskOutput $taskLabel
        $taskCommand = Run-MDev ('lab-' + $taskRuntime) $taskPrograms[$taskLabel] @('--mutable-only', '--output', $taskRun)
        $taskReport = Read-MDevReport $taskLabel $taskRun $taskRuntime $taskCommand
        $taskResume = Join-Path $taskOutput ($taskLabel + '-resume')
        $taskResumeCommand = Run-MDev ('lab-resume-' + $taskRuntime) $taskPrograms[$taskLabel] @('--resume-mutable', (Join-Path $taskRun 'mutable-resume.phylab'), '--output', $taskResume)
        $taskResumeReport = Read-MDevReport ($taskLabel + '-resume') $taskResume $taskRuntime $taskResumeCommand
        if ($taskReport.processId -eq $taskResumeReport.processId) { throw 'Lab resume must use a different PID.' }
        Compare-MDev ($taskLabel + '-continuation') (Join-Path $taskRun 'mutable-resume-expected.tsv') (Join-Path $taskResume 'states.tsv')
        Compare-MDev ($taskLabel + '-final') (Join-Path $taskRun 'mutable-resume-final.phylab') (Join-Path $taskResume 'final.phylab')
        $taskResumes.Add([ordered]@{ name = $taskLabel; mainPid = $taskReport.processId; resumePid = $taskResumeReport.processId; ticks = 128 })
        if ($taskRuntime -ceq 'NativeAOT') { foreach ($taskFile in @('states.tsv', 'mutable-resume.phylab', 'mutable-resume-expected.tsv', 'mutable-resume-final.phylab')) { Compare-MDev ('Lab-runtime-' + $taskFile) (Join-Path $taskOutput ('Lab-CoreCLR/' + $taskFile)) (Join-Path $taskRun $taskFile) } }
        $taskJointResume = Join-Path $taskOutput ($taskLabel + '-joint-resume')
        $taskJointCommand = Run-MDev ('lab-joint-resume-' + $taskRuntime) $taskPrograms[$taskLabel] @('--resume-mutable', (Join-Path $taskRun 'mutable-joint-resume.phylab'), '--output', $taskJointResume)
        $taskJointReport = Read-MDevReport ($taskLabel + '-joint-resume') $taskJointResume $taskRuntime $taskJointCommand
        if ($taskReport.processId -eq $taskJointReport.processId) { throw 'Lab Joint resume must use a separate PID.' }
        Compare-MDev ($taskLabel + '-joint-continuation') (Join-Path $taskRun 'mutable-joint-resume-expected.tsv') (Join-Path $taskJointResume 'states.tsv')
        Compare-MDev ($taskLabel + '-joint-final') (Join-Path $taskRun 'mutable-joint-resume-final.phylab') (Join-Path $taskJointResume 'final.phylab')
        $taskResumes.Add([ordered]@{ name = $taskLabel + '-joint'; mainPid = $taskReport.processId; resumePid = $taskJointReport.processId; ticks = 128; domain = 'joint-lifetimes-v13' })
        if ($taskRuntime -ceq 'NativeAOT') { foreach ($taskFile in @('mutable-joint-resume.phylab', 'mutable-joint-resume-expected.tsv', 'mutable-joint-resume-final.phylab')) { Compare-MDev ('Lab-joint-runtime-' + $taskFile) (Join-Path $taskOutput ('Lab-CoreCLR/' + $taskFile)) (Join-Path $taskRun $taskFile) } }
        if ($Gpu) {
            $taskGpuRun = Join-Path $taskOutput ($taskLabel + '-gpu'); $taskGpuCommand = Run-MDev ('lab-gpu-' + $taskRuntime) $taskPrograms[$taskLabel] @('--mutable-gpu-smoke', '--shaders', (Join-Path $taskShaders 'a'), '--output', $taskGpuRun)
            $taskGpuReport = Read-MDevReport ($taskLabel + '-gpu') $taskGpuRun $taskRuntime $taskGpuCommand
            $taskLabResources = $taskGpuReport.window.resources
            if ($null -eq $taskLabResources -or $taskGpuReport.gpuStatus -cne 'passed' -or $taskLabResources.live -ne 0 -or $taskLabResources.allocationBytes -ne 0 -or $taskLabResources.created -ne $taskLabResources.destroyed -or $taskLabResources.poisoned) { throw 'Lab GPU resources not normally recovered.' }
            if ($taskRuntime -ceq 'NativeAOT') { foreach ($taskFile in @('session.phylab', 'gpu-session.phylab', 'gpu-final.png')) { Compare-MDev ('Lab-gpu-runtime-' + $taskFile) (Join-Path $taskOutput ('Lab-CoreCLR-gpu/' + $taskFile)) (Join-Path $taskGpuRun $taskFile) } }
        }
    }
    foreach ($taskProfile in @('Sample', 'Sdk', 'LegacySdk')) { foreach ($taskRuntime in @('CoreCLR', 'NativeAOT')) {
        $taskLabel = $taskProfile + '-' + $taskRuntime; $taskRun = Join-Path $taskOutput ('Console-' + $taskLabel)
        $taskProject = $(if ($taskProfile -ceq 'Sample') { Join-Path $taskRoot 'src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj' } elseif ($taskProfile -ceq 'LegacySdk') { Join-Path $taskLegacySdk 'LegacyMutableSdk.csproj' } else { Join-Path $taskSdk 'MutableSdk.csproj' })
        $taskArgs = @('--physics-development', '--profile', 'mutable', '--root', $taskRoot, '--project', $taskProject, '--program', $taskPrograms[$taskLabel], '--runtime', $taskRuntime, '--verify', '--output', $taskRun)
        if ($taskProfile -ceq 'Sample') { $taskArgs += @('--game-profile', 'joints') }
        if ($taskProfile -cne 'LegacySdk') { $taskArgs += @('--legacy-snapshot', (Join-Path $taskOutput 'LegacySdk-CoreCLR/pending.devhost')) }
        if ($Gpu) { $taskArgs += @('--shaders', (Join-Path $taskShaders 'a')) }
        $taskConsoleBefore = @(Get-MDevInventory ($taskSourceDirectories + $taskSharedDirectories) $taskSourceFiles)
        Write-MDevJson (Join-Path $taskOutput ('Console-' + $taskLabel + '-source-before.json')) $taskConsoleBefore
        $taskCommand = Run-MDev ('console-' + $taskLabel) $taskConsole $taskArgs
        $taskReport = Read-MDevReport ('Console-' + $taskLabel) $taskRun $taskRuntime $taskCommand
        $taskConsoleAfter = @(Get-MDevInventory ($taskSourceDirectories + $taskSharedDirectories) $taskSourceFiles)
        Write-MDevJson (Join-Path $taskOutput ('Console-' + $taskLabel + '-source-after.json')) $taskConsoleAfter
        $taskConsoleChanges = @(Compare-MDevInventory $taskConsoleBefore $taskConsoleAfter)
        $taskConsoleSourceChecks.Add([ordered]@{ name = $taskLabel; sources = $taskConsoleBefore.Count; changes = $taskConsoleChanges; passed = $taskConsoleChanges.Count -eq 0 })
        if ($taskConsoleChanges.Count -ne 0) { throw ('Console inputs changed during actual interaction: ' + $taskLabel) }
        foreach ($taskRunner in Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'runner-*') {
            $taskExit = Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'exit.json') -Raw | ConvertFrom-Json
            if ($taskExit.status -cne 'passed' -or $taskExit.runtime -cne $taskRuntime) { throw 'Runner exit failed.' }
            if ($Gpu -and ($null -eq $taskExit.resources -or $taskExit.resources.live -ne 0 -or $taskExit.resources.allocationBytes -ne 0 -or $taskExit.resources.created -ne $taskExit.resources.destroyed -or $taskExit.resources.poisoned)) { throw 'Console Runner GPU resources not normally recovered.' }
            if ($taskRuntime -ceq 'CoreCLR') {
                $taskUnload = Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'module-unload.json') -Raw | ConvertFrom-Json
                if (-not $taskUnload.unloaded -or @($taskUnload.registrationsAfter).Count -ne 0) { throw 'Console retained the collectible gameplay module.' }
            }
        }
        $taskBaseline = $(if ($taskProfile -ceq 'LegacySdk') { 'Console-LegacySdk-CoreCLR' } else { 'Console-Sample-CoreCLR' })
        if (('Console-' + $taskLabel) -cne $taskBaseline) {
            Compare-MDev ('Console-' + $taskLabel + '-final') (Join-Path $taskOutput ($taskBaseline + '/final.devhost')) (Join-Path $taskRun 'final.devhost')
            if ($Gpu) { Compare-MDev ('Console-' + $taskLabel + '-image') (Join-Path $taskOutput ($taskBaseline + '/console-game.png')) (Join-Path $taskRun 'console-game.png') }
        }
    } }
} catch { $taskFailure = $_.Exception.ToString() }
$taskAfter = @(Get-MDevInventory $taskSourceDirectories $taskSourceFiles)
$taskSharedAfter = @(Get-MDevInventory $taskSharedDirectories)
$taskSourceChanges = @(Compare-MDevInventory $taskBefore $taskAfter)
$taskSharedChanges = @(Compare-MDevInventory $taskSharedBefore $taskSharedAfter)
$taskProductsAfter = @(Get-MDevProducts)
$taskProductChanges = @()
if ($taskProductsBefore.Count -gt 0) { $taskProductChanges = @(Compare-MDevInventory $taskProductsBefore $taskProductsAfter) }
Write-MDevJson (Join-Path $taskOutput 'source-after.json') $taskAfter
Write-MDevJson (Join-Path $taskOutput 'shared-dependency-after.json') $taskSharedAfter
Write-MDevJson (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
if ($taskSourceChanges.Count -ne 0 -and -not $taskFailure) { $taskFailure = 'Scoped physics / Console / SDK code changed during verification.' }
if ($taskProductChanges.Count -ne 0 -and -not $taskFailure) { $taskFailure = 'Built immutable products or their private resolved dependency inputs changed during verification.' }
[long]$taskComparedBytes = 0
foreach ($taskComparison in $taskComparisons) { if ($taskComparison.passed) { $taskComparedBytes += [long]$taskComparison.bytes } }
Write-MDevJson (Join-Path $taskOutput 'report.json') ([ordered]@{
    schemaVersion = 1; status = $(if ($taskFailure) { 'failed' } else { 'passed' }); failure = $taskFailure; gpu = $Gpu.IsPresent
    sourceCount = $taskBefore.Count; sourceChanges = $taskSourceChanges; sharedDependencySourceCount = $taskSharedBefore.Count; sharedDependencySourceChanges = $taskSharedChanges
    sourceScope = 'Scoped Physics/Core/Contracts/Simulation/Development/Reload/Console/SDK/CLI/Sample/Lab/template and declared scripts. Shared rendering/gameplay/shader changes are separately inventoried; successful individual Console windows require these inspected dependencies to remain unchanged. No repository-wide formal freeze is asserted.'
    productCount = $taskProductsBefore.Count; productChanges = $taskProductChanges; commands = $taskCommands.ToArray(); reports = $taskReports.ToArray(); resumes = $taskResumes.ToArray(); consoleSourceWindows = $taskConsoleSourceChecks.ToArray(); byteComparisons = $taskComparisons.ToArray(); comparedBytes = $taskComparedBytes
    scope = 'Windows x64 Sample/SDK6 and frozen legacy SDK5 CoreCLR and NativeAOT, separate-PID 128-Tick pending and Joint lifetime resume, new-code legacy-v1 continuation all-byte comparison, visible mutable Joint/Body Lab and six generic Console cases, actual Method or native rebuild-restart, stale Joint/Body lifetimes and failed candidates retain accepted state, optional Vulkan readback. Legacy SDK5 keeps v12 and disables Joint controls with an explicit reason. Other Targets/Plane/Mesh topology/layout migration/parallelism/long-term performance/G5/full old regression/clean clone/CI/formal saved checkpoint are not certified.'
})
if ($taskFailure) { Write-Error $taskFailure; exit 1 }
Write-Host ('Mutable development verification passed: ' + $taskOutput)
