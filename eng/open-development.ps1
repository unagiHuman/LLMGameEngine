#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('CoreCLR', 'NativeAOT')][string]$Runtime = 'CoreCLR',
    [ValidateSet('Sample', 'SdkV2')][string]$Game = 'Sample',
    [string]$SdkProject,
    [string]$InputFile,
    [string]$Pipeline,
    [long]$PipelineInputBytes = 0,
    [string]$WaterConfiguration,
    [string]$PipelineReload,
    [string]$ProbeFile,
    [string]$VisibilityFile,
    [string]$ProbeAuthoring,
    [switch]$GpuGameView,
    [ValidateSet(0,2,3)][int]$GpuPresentContexts = 0,
    [string]$LaunchReceipt,
    [string]$OutputDirectory = ('artifacts/development-console/open-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
)

$ErrorActionPreference = 'Stop'
if ($GpuPresentContexts -and -not $GpuGameView) { throw 'GpuPresentContexts requires GpuGameView.' }
if ($ProbeFile -and (-not $Pipeline -or -not $GpuGameView)) { throw 'ProbeFile requires a TPB1/TPB2 Pipeline and GpuGameView.' }
if ($VisibilityFile -and -not $ProbeFile) { throw 'VisibilityFile requires ProbeFile, a TPB2 Pipeline and GpuGameView.' }
if ($WaterConfiguration -and ($Game -cne 'Sample' -or $Runtime -cne 'CoreCLR' -or -not $Pipeline -or -not $GpuGameView)) { throw 'WaterConfiguration currently requires the CoreCLR Sample, an owned DPV Pipeline and GpuGameView.' }
if ($PipelineReload -and (-not $Pipeline -or -not $GpuGameView)) { throw 'PipelineReload requires Pipeline and GpuGameView.' }
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
# Match DevelopmentPipelinePackage.Load; Deferred owns DPV5 and compressed Color owns DPV6.
$taskOwnedPipelineHeaders = @('DPV1', 'DPV2', 'DPV3', 'DPV4', 'DPV5', 'DPV6')
if ($PipelineInputBytes) { if ($PipelineInputBytes -lt 80 -or $PipelineInputBytes -gt [int]::MaxValue) { throw 'DEV_PIPELINE_BUDGET_POLICY' }; $taskOwnedPipelineHeaders += 'DPV7' }
function Resolve-DevelopmentPath([string]$Path, [switch]$WorkspaceOnly) {
    $taskPath = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $taskRoot $Path }))
    if ($WorkspaceOnly -and -not $taskPath.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Use a new output directory and launch receipt inside this engine workspace.' }
    $taskPath
}
$taskOutput = $null; $taskReceipt = $null; $taskProject = $null; $taskConsoleOutput = $null; $taskLocationPushed = $false; $taskOutputOwned = $false
$taskCommands = [Collections.Generic.List[object]]::new()
function Write-DevelopmentJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 30) + "`n", $taskUtf8) }
function Write-DevelopmentLaunchReceipt([string]$Status, $ProcessId, [string]$Message) {
    if (-not $taskReceipt) { return }
    $taskReceiptTemporary = $taskReceipt + '.tmp-' + [Guid]::NewGuid().ToString('N')
    Write-DevelopmentJson $taskReceiptTemporary ([ordered]@{ schemaVersion = 1; status = $Status; processId = $ProcessId; project = $taskProject; runtime = $Runtime; output = $taskOutput; consoleOutput = $taskConsoleOutput; message = $Message; observedAtUtc = [DateTimeOffset]::UtcNow.ToString('o') })
    [IO.File]::Move($taskReceiptTemporary, $taskReceipt, $true)
}
function Invoke-DevelopmentPreparation([string]$Name, [string]$Executable, [string[]]$Arguments, [switch]$VisibleConsole) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    # The Console creates its own visible HWND. Suppress only the extra terminal window.
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true; $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    if ($Arguments[0] -ceq 'publish' -and $Arguments -contains '-p:PublishAot=true') {
        . (Join-Path $PSScriptRoot 'binary-sdk/nativeaot-toolchain.ps1')
        $taskInfo.Environment['PATH'] = Add-NativeAotInstallerPath (Get-NativeAotVswhere) $taskInfo.Environment['PATH']
    }
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    Write-Host ($(if ($VisibleConsole) { 'Starting the visible development Console. Close its window to end this script.' } else { 'Preparing ' + $Name }))
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskInfo; $taskPid = $null; $taskExit = $null
    $taskStart = [Diagnostics.Stopwatch]::GetTimestamp(); $taskStartUtc = [DateTimeOffset]::UtcNow.ToString('o')
    try {
        if (-not $taskProcess.Start()) { throw ('Cannot start ' + $Name) }; $taskPid = $taskProcess.Id
        $taskRecord = [ordered]@{ name = $Name; processId = $taskPid; executable = $Executable; executableSha256 = (Get-FileHash -LiteralPath $Executable -Algorithm SHA256).Hash.ToLowerInvariant(); arguments = $Arguments; started = $taskStart; startedAtUtc = $taskStartUtc; frequency = [Diagnostics.Stopwatch]::Frequency; visibleGameConsole = [bool]$VisibleConsole }
        Write-DevelopmentJson (Join-Path $taskOutput ($Name + '-start.json')) $taskRecord
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        if ($VisibleConsole) {
            # Process.Start is separate from actual runner Ready/window readiness, which the CLI observes.
            Write-DevelopmentLaunchReceipt 'started' $taskPid $null
            Write-Host ('Console PID ' + $taskPid + '. Evidence: ' + $taskOutput); $taskProcess.WaitForExit()
        }
        elseif (-not $taskProcess.WaitForExit(900000)) { $taskProcess.Kill($true); $taskProcess.WaitForExit(); throw ('Preparation timed out: ' + $Name) }
        $taskExit = $taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stdout.log')), $taskStdout.GetAwaiter().GetResult(), $taskUtf8)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $taskStderr.GetAwaiter().GetResult(), $taskUtf8)
    } finally {
        $taskProcess.Dispose()
        $taskCommands.Add([ordered]@{ name = $Name; processId = $taskPid; executable = $Executable; arguments = $Arguments; started = $taskStart; completed = [Diagnostics.Stopwatch]::GetTimestamp(); frequency = [Diagnostics.Stopwatch]::Frequency; startedAtUtc = $taskStartUtc; completedAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); exitCode = $taskExit; visibleGameConsole = [bool]$VisibleConsole })
        Write-DevelopmentJson (Join-Path $taskOutput 'commands.json') $taskCommands.ToArray()
    }
    if ($taskExit -ne 0) { throw ($Name + ' failed. See saved stdout/stderr in ' + $taskOutput) }
}
function Build-DevelopmentTool([string]$Project) {
    $taskPath = 'src/' + $Project + '/' + $Project + '.csproj'; $taskProducts = Join-Path $taskOutput $Project
    Invoke-DevelopmentPreparation ($Project + '-locked-restore') $taskDotnet @('restore', $taskPath, '-r', 'win-x64', '-p:PublishAot=true', '--locked-mode')
    Invoke-DevelopmentPreparation ($Project + '-build') $taskDotnet @('build', $taskPath, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=false', '-o', $taskProducts)
    Join-Path $taskProducts ($Project + '.dll')
}

try {
    if ($LaunchReceipt) {
        $taskReceiptCandidate = Resolve-DevelopmentPath $LaunchReceipt -WorkspaceOnly
        if (Test-Path -LiteralPath $taskReceiptCandidate) { throw 'Use a new launch receipt; existing results are preserved.' }
        if (-not (Test-Path -LiteralPath (Split-Path $taskReceiptCandidate -Parent) -PathType Container)) { throw 'The launch receipt parent directory must already exist.' }
        $taskReceipt = $taskReceiptCandidate
    }
    $taskOutput = Resolve-DevelopmentPath $OutputDirectory -WorkspaceOnly
    if (Test-Path -LiteralPath $taskOutput) { throw 'Use a new output directory; existing runs are preserved.' }
    if ($SdkProject -and $Game -cne 'SdkV2') { throw '-SdkProject requires -Game SdkV2.' }
    if ($SdkProject) {
        $taskProject = Resolve-DevelopmentPath $SdkProject
        if (-not (Test-Path -LiteralPath $taskProject -PathType Leaf) -or [IO.Path]::GetExtension($taskProject) -ine '.csproj') { throw 'SdkProject must name an existing public SDK v2 .csproj.' }
        $taskManifest = Get-Content -LiteralPath (Join-Path (Split-Path $taskProject -Parent) 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
        if ($taskManifest.schemaVersion -ne 2 -or $taskManifest.gameName -cne [IO.Path]::GetFileNameWithoutExtension($taskProject) -or -not [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($taskManifest.engineRoot)).Equals($taskRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'The selected project is not a generated SDK v2 project for this engine workspace.' }
    }
    if ($InputFile) { $taskInput = Resolve-DevelopmentPath $InputFile; if (-not (Test-Path -LiteralPath $taskInput -PathType Leaf)) { throw 'The recorded input file does not exist.' } }
    if ($WaterConfiguration) {
        $taskWaterConfiguration = Resolve-DevelopmentPath $WaterConfiguration
        $taskWaterInfo = [IO.FileInfo]::new($taskWaterConfiguration)
        if (-not $taskWaterInfo.Exists -or $taskWaterInfo.Length -le 0 -or $taskWaterInfo.Length -gt 8192) { throw 'WaterConfiguration must name a bounded existing water recipe JSON.' }
        $taskWaterPipeline = Resolve-DevelopmentPath $Pipeline
        $taskWaterPipelineInfo = [IO.FileInfo]::new($taskWaterPipeline)
        if (-not $taskWaterPipelineInfo.Exists -or $taskWaterPipelineInfo.Length -lt 12 -or $taskWaterPipelineInfo.Length -gt 524288) { throw 'WaterConfiguration requires a bounded owned DPV Pipeline.' }
        $taskWaterHeader = [byte[]]::new(4); $taskWaterStream = [IO.File]::OpenRead($taskWaterPipeline)
        try { $taskWaterStream.ReadExactly($taskWaterHeader) } finally { $taskWaterStream.Dispose() }
        if ([Text.Encoding]::ASCII.GetString($taskWaterHeader) -cnotin $taskOwnedPipelineHeaders) { throw 'WaterConfiguration requires an owned DPV1 through DPV6 Pipeline.' }
    }
    if ($PipelineReload) {
        $taskPipelineReload = Resolve-DevelopmentPath $PipelineReload
        $taskReloadInfo = [IO.FileInfo]::new($taskPipelineReload)
        if (-not $taskReloadInfo.Exists -or $taskReloadInfo.Length -lt 12 -or $taskReloadInfo.Length -gt $(if($PipelineInputBytes){$PipelineInputBytes}else{524288})) { throw 'PipelineReload must name a bounded existing owned DPV Pipeline.' }
        $taskReloadHeader = [byte[]]::new(4); $taskReloadStream = [IO.File]::OpenRead($taskPipelineReload)
        try { $taskReloadStream.ReadExactly($taskReloadHeader) } finally { $taskReloadStream.Dispose() }
        if ([Text.Encoding]::ASCII.GetString($taskReloadHeader) -cnotin $taskOwnedPipelineHeaders -and -not ($PipelineInputBytes -and [Text.Encoding]::ASCII.GetString($taskReloadHeader) -ceq 'TPB3')) { throw '所有DPVまたは明示予算付きTPB3のReload候補を指定してください。' }
    }
    if ($ProbeFile) {
        $taskProbePipeline = Resolve-DevelopmentPath $Pipeline
        $taskProbePipelineInfo = [IO.FileInfo]::new($taskProbePipeline)
        if (-not $taskProbePipelineInfo.Exists -or $taskProbePipelineInfo.Length -lt 48 -or $taskProbePipelineInfo.Length -gt $(if($PipelineInputBytes){$PipelineInputBytes}else{524288})) { throw 'ProbeFile requires a bounded TPB1 Pipeline.' }
        $taskProbeHeader = [byte[]]::new(4); $taskProbeStream = [IO.File]::OpenRead($taskProbePipeline)
        try { $taskProbeStream.ReadExactly($taskProbeHeader) } finally { $taskProbeStream.Dispose() }
        $taskProbeMagic = [Text.Encoding]::ASCII.GetString($taskProbeHeader)
        if ($taskProbeMagic -ceq 'TPB3') {
            if (-not $PipelineInputBytes) { throw 'DEV_PIPELINE_BUDGET_REQUIRED' }
            $taskContractStream=[IO.File]::OpenRead($taskProbePipeline)
            try { $taskContractStream.Position=12; $taskContract=[byte[]]::new(4); $taskContractStream.ReadExactly($taskContract); $taskProbeMagic='TPB'+[BitConverter]::ToUInt32($taskContract) } finally { $taskContractStream.Dispose() }
        }
        if ($taskProbeMagic -cnotin @('TPB1','TPB2') -or (($taskProbeMagic -ceq 'TPB2') -ne [bool]$VisibilityFile)) { throw 'ProbeFile requires TPB1 without VisibilityFile, or TPB2 with VisibilityFile.' }
    }
    New-Item -ItemType Directory -Path $taskOutput | Out-Null; $taskOutputOwned = $true
    $taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
    $taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
    $env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
    $env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    Push-Location $taskRoot; $taskLocationPushed = $true
    $taskLockDirectories = @((Join-Path $taskRoot 'src'), (Join-Path $taskRoot 'eng'))
    if ($SdkProject) { $taskLockDirectories += (Split-Path $taskProject -Parent) }
    $taskOriginalLocks = @(Get-ChildItem -LiteralPath $taskLockDirectories -Filter 'packages*.lock.json' -File -Recurse | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | Sort-Object FullName -Unique | ForEach-Object { [ordered]@{ path = $_.FullName; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } })
    Invoke-DevelopmentPreparation 'fixed-sdk-bootstrap' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap.ps1'))
    Invoke-DevelopmentPreparation 'fixed-shader-bootstrap' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap-shaders.ps1'))
    $taskShaders = Join-Path $taskOutput 'shaders'; $taskDevelopmentShaders = Join-Path $taskOutput 'development-shaders'
    if ($WaterConfiguration -or $PipelineReload) {
        Invoke-DevelopmentPreparation 'fixed-pipeline-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'), '-OutputDirectory', $taskShaders)
    } else {
        Invoke-DevelopmentPreparation 'fixed-p6-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-p6-shaders.ps1'), '-OutputDirectory', $taskShaders)
    }
    Invoke-DevelopmentPreparation 'fixed-development-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-development-shaders.ps1'), '-OutputDirectory', $taskDevelopmentShaders)
    if (-not $InputFile) {
        $taskProbe = Build-DevelopmentTool 'Engine.Gameplay.Probe'; $taskInputs = Join-Path $taskOutput 'recorded-input'
        Invoke-DevelopmentPreparation 'fixed-recorded-input' $taskDotnet @($taskProbe, '--suite', (Join-Path $taskRoot 'tests/p6/fixtures-v1.json'), '--details', (Join-Path $taskRoot 'tests/p6/contract-details-v1.json'), '--output', $taskInputs)
        $taskInput = Join-Path $taskInputs 'input-open.json'
    }
    if ($Game -ceq 'Sample') { $taskProject = Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj' }
    elseif (-not $SdkProject) {
        $taskGenerator = Build-DevelopmentTool 'Engine.Gameplay.SdkGenerator'; $taskGenerated = Join-Path $taskOutput 'public-sdk-v2'
        Invoke-DevelopmentPreparation 'generate-public-sdk-v2' $taskDotnet @($taskGenerator, '--template', (Join-Path $taskRoot 'assets/templates/gravity-gate-development'), '--engineRoot', $taskRoot, '--name', 'DevelopmentGate', '--output', $taskGenerated)
        $taskProject = Join-Path $taskGenerated 'DevelopmentGate.csproj'
    }
    if ($Game -ceq 'SdkV2') {
        foreach ($taskAot in @('false', 'true')) {
            $taskLockName = $(if ($taskAot -ceq 'true') { 'packages.development-native.lock.json' } else { 'packages.development-coreclr.lock.json' })
            if (-not (Test-Path -LiteralPath (Join-Path (Split-Path $taskProject -Parent) $taskLockName) -PathType Leaf)) {
                # A generated game owns these initial locks. Preserve all existing game and engine locks.
                Invoke-DevelopmentPreparation ('generated-first-lock-' + $taskAot) $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--force-evaluate')
            }
            Invoke-DevelopmentPreparation ('generated-locked-restore-' + $taskAot) $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--locked-mode')
        }
    }
    $taskConsoleRuntime = $(if ($ProbeAuthoring) { 'CoreCLR' } else { $Runtime })
    $taskAot = $(if ($taskConsoleRuntime -ceq 'NativeAOT') { 'true' } else { 'false' })
    if ($Runtime -ceq 'NativeAOT') { Invoke-DevelopmentPreparation 'locked-windows-sdk' $taskDotnet @('restore', (Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'), '--locked-mode') }
    $taskConsoleProducts = Join-Path $taskOutput 'console-build'
    Invoke-DevelopmentPreparation 'console-locked-restore' $taskDotnet @('restore', 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--locked-mode')
    Invoke-DevelopmentPreparation 'console-build' $taskDotnet @($(if ($taskConsoleRuntime -ceq 'NativeAOT') { 'publish' } else { 'build' }), 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '-o', $taskConsoleProducts)
    foreach ($taskLock in $taskOriginalLocks) { if ((Get-FileHash -LiteralPath $taskLock.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskLock.sha256) { throw ('An original project lock changed: ' + $taskLock.path) } }
    $taskHead = @(& git -c ('safe.directory=' + $taskRoot.Replace('\', '/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or $taskHead.Count -ne 1 -or $taskHead[0] -notmatch '^[0-9a-f]{40}$') { throw 'An actual Git source revision is required.' }
    $taskConsoleOutput = Join-Path $taskOutput 'console-session'
    $taskArguments = @('--game-development', '--root', $taskRoot, '--dotnet', $taskDotnet, '--project', $taskProject, '--runtime', $Runtime, '--input', $taskInput, '--shaders', (Join-Path $taskShaders 'a'), '--development-shaders', (Join-Path $taskDevelopmentShaders 'a'), '--output', $taskConsoleOutput, '--source-revision', $taskHead[0].Trim())
    if($GpuGameView){$taskArguments+=@("--gpu-game-view")}
    if($GpuPresentContexts){$taskArguments+=@('--gpu-present-contexts',$GpuPresentContexts.ToString([Globalization.CultureInfo]::InvariantCulture))}
    if($Pipeline){$taskArguments+=@('--pipeline',(Resolve-DevelopmentPath $Pipeline))}
    if($PipelineInputBytes){$taskArguments+=@('--pipeline-input-bytes',$PipelineInputBytes.ToString([Globalization.CultureInfo]::InvariantCulture))}
    if($WaterConfiguration){$taskArguments+=@('--water',$taskWaterConfiguration)}
    if($PipelineReload){$taskArguments+=@('--pipeline-reload',$taskPipelineReload)}
    if($ProbeFile){$taskArguments+=@('--probe-file',(Resolve-DevelopmentPath $ProbeFile))}
    if($VisibilityFile){$taskArguments+=@('--visibility-file',(Resolve-DevelopmentPath $VisibilityFile))}
    if($ProbeAuthoring){$taskArguments+=@('--probe-authoring',(Resolve-DevelopmentPath $ProbeAuthoring))}
    $taskExecutable = $(if ($taskConsoleRuntime -ceq 'CoreCLR') { $taskDotnet } else { Join-Path $taskConsoleProducts 'Engine.DebugConsole.exe' })
    if ($taskConsoleRuntime -ceq 'CoreCLR') { $taskArguments = @((Join-Path $taskConsoleProducts 'Engine.DebugConsole.dll')) + $taskArguments }
    Write-DevelopmentJson (Join-Path $taskOutput 'selection.json') @{ runtime = $Runtime; game = $Game; project = $taskProject; input = $taskInput; inputSha256 = (Get-FileHash -LiteralPath $taskInput -Algorithm SHA256).Hash.ToLowerInvariant(); sourceRevision = $taskHead[0].Trim(); consoleOutput = $taskConsoleOutput; interactive = $true }
    Invoke-DevelopmentPreparation 'visible-development-console' $taskExecutable $taskArguments -VisibleConsole
} catch {
    if ($taskOutputOwned) { Write-DevelopmentJson (Join-Path $taskOutput 'failure.json') @{ status = 'failed'; message = $_.Exception.Message } }
    Write-DevelopmentLaunchReceipt 'failed' $null $_.Exception.Message
    throw
}
finally { if ($taskLocationPushed) { Pop-Location } }
Write-Output ('Console closed. Session files: ' + $taskOutput)
