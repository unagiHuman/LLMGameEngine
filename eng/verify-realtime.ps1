#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory = ('artifacts/development-console/realtime-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [switch]$Gpu,
    [switch]$SdkV2,
    [switch]$Preview,
    [switch]$ColorReadback,
    [switch]$Performance,
    [switch]$SimulationCache,
    [switch]$Buffers,
    [switch]$Logs,
    [switch]$RequestBuffers,
    [switch]$MetadataOnly
)

$ErrorActionPreference = 'Stop'
if($Logs){$Buffers=$true}
if($RequestBuffers){$Buffers=$true}
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'Use a new realtime evidence directory inside this workspace.' }
if ($SdkV2 -and -not $Gpu) { throw '-SdkV2 adds the generated-game GPU main path and requires -Gpu.' }
if ($ColorReadback -and -not $Gpu) { throw '-ColorReadback checks actual GPU copies and requires -Gpu.' }
if ($MetadataOnly -and (-not $Buffers -or $Gpu -or $SdkV2)) { throw '-MetadataOnly selects the buffer writer CPU suite without GPU/SDK cases.' }
if (($Performance -or $SimulationCache) -and $Gpu) { $ColorReadback = $true }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskCases = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'; $taskFailure = $null; $taskRevision = $null; $taskScopeHash = $null

function Get-RealtimeHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Write-RealtimeJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 60) + "`n", $taskUtf8) }
function Confirm-Realtime([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed }); if (-not $Passed) { throw ('Realtime check failed: ' + $Name) }
}
function Invoke-Realtime([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$TimeoutSeconds = 900, [switch]$ModifiableAssemblies, [ValidateSet('color', 'full')][string]$PreviewReadback = 'color', [ValidateSet('binary','legacy')][string]$PreviewTransport='binary', [ValidateSet('prepared','legacy')][string]$PreviewPrepare='prepared') {
    Write-Host ('Running realtime ' + $Name)
    $taskInfo = [Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true; $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    if ($ModifiableAssemblies) { $taskInfo.Environment['DOTNET_MODIFIABLE_ASSEMBLIES'] = 'debug' }
    $taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK'] = $PreviewReadback
    $taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT'] = $PreviewTransport
    $taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE'] = $PreviewPrepare
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskInfo
    $taskPid = $null; $taskExit = $null; $taskTimedOut = $false; $taskStarted = [DateTimeOffset]::UtcNow.ToString('o'); $taskClock = [Diagnostics.Stopwatch]::StartNew()
    try {
        if (-not $taskProcess.Start()) { throw ('Cannot start: ' + $Name) }; $taskPid = $taskProcess.Id
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) { $taskTimedOut = $true; $taskProcess.Kill($true); $taskProcess.WaitForExit() }
        $taskExit = $taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stdout.log')), $taskStdout.GetAwaiter().GetResult(), $taskUtf8)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $taskStderr.GetAwaiter().GetResult(), $taskUtf8)
    } finally {
        $taskClock.Stop(); $taskProcess.Dispose()
        $taskCommands.Add([ordered]@{ name = $Name; executable = $Executable; arguments = $Arguments; processId = $taskPid; exitCode = $taskExit; timedOut = $taskTimedOut; startedAtUtc = $taskStarted; elapsedMilliseconds = $taskClock.Elapsed.TotalMilliseconds; modifiableAssemblies = $(if ($ModifiableAssemblies) { 'debug' } else { $null }); previewReadback = $PreviewReadback; previewTransport=$PreviewTransport; previewPreparation=$PreviewPrepare; stdout = ($Name + '.stdout.log'); stderr = ($Name + '.stderr.log') })
        Write-RealtimeJson (Join-Path $taskOutput 'commands.json') $taskCommands.ToArray()
    }
    Confirm-Realtime ($Name + '-exit') ($taskExit -eq 0 -and -not $taskTimedOut)
    $taskPid
}
function Build-RealtimeTool([string]$Name) {
    $taskProject = Join-Path $taskRoot ('src/' + $Name + '/' + $Name + '.csproj'); $taskProducts = Join-Path $taskOutput $Name
    $null = Invoke-Realtime ($Name + '-locked-restore') $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '-p:PublishAot=true', '--locked-mode')
    $null = Invoke-Realtime ($Name + '-build') $taskDotnet @('build', $taskProject, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=false', '-o', $taskProducts)
    Join-Path $taskProducts ($Name + '.dll')
}
function Get-RealtimeSourceScope {
    # Same original source scope as DevelopmentBuild; this is one binding, not a full artifact audit.
    $taskFiles = [Collections.Generic.List[string]]::new()
    foreach ($taskName in @('src', 'eng', 'assets', 'tests', 'spec', 'third_party')) {
        $taskDirectory = Join-Path $taskRoot $taskName
        if (Test-Path -LiteralPath $taskDirectory) {
            foreach ($taskFile in Get-ChildItem -LiteralPath $taskDirectory -File -Recurse) {
                if ([IO.Path]::GetRelativePath($taskRoot, $taskFile.FullName) -notmatch '(^|[\\/])(bin|obj|\.git|\.cache|artifacts)([\\/]|$)') { $taskFiles.Add($taskFile.FullName) }
            }
        }
    }
    foreach ($taskName in @('Directory.Build.props', 'Directory.Build.targets', 'global.json', 'NuGet.Config', 'LLMGameEngine.slnx', '.gitattributes', '.github/workflows/windows-core.yml')) {
        $taskPath = Join-Path $taskRoot $taskName; if (Test-Path -LiteralPath $taskPath -PathType Leaf) { $taskFiles.Add($taskPath) }
    }
    [string[]]$taskSorted = $taskFiles.ToArray(); [Array]::Sort($taskSorted, [StringComparer]::Ordinal)
    $taskRows = @(foreach ($taskPath in $taskSorted) { [ordered]@{ path = [IO.Path]::GetRelativePath($taskRoot, $taskPath).Replace('\', '/'); sha256 = Get-RealtimeHash $taskPath; bytes = (Get-Item -LiteralPath $taskPath).Length } })
    Write-RealtimeJson (Join-Path $taskOutput 'cpu-source-files.json') $taskRows
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes((@($taskRows | ForEach-Object { $_.path + '=' + $_.sha256 })) -join "`n"))).ToLowerInvariant()
}
function Confirm-RealtimeReport([string]$Name, [string]$Path, [int]$ProcessId, [string]$Runtime, [switch]$Console) {
    $taskReport = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -Depth 60
    $taskObservedPid = $(if ($Console) { $taskReport.consoleProcessId } else { $taskReport.processId })
    Confirm-Realtime $Name ($taskReport.status -ceq 'passed' -and @($taskReport.checks).Count -gt 0 -and @($taskReport.checks | Where-Object { -not $_.passed }).Count -eq 0 -and $taskObservedPid -eq $ProcessId)
    if ($Console) { Confirm-Realtime ($Name + '-runtime-gpu') ($taskReport.runtime -ceq $Runtime -and $taskReport.gpu) }
    else { Confirm-Realtime ($Name + '-runtime-source') ($taskReport.buildIdentity.runtime -ceq $Runtime -and $taskReport.sourceIdentity.sourceRevision -ceq $taskRevision -and $taskReport.sourceIdentity.sourceScopeSha256 -ceq $taskScopeHash) }
    $taskReport
}
function Confirm-Readback([string]$Name, [string]$Directory, [string]$Mode) {
    $taskPreviewSeen = 0; $taskRows = [Collections.Generic.List[object]]::new()
    foreach ($taskConnection in Get-ChildItem -LiteralPath $Directory -Directory -Filter 'connection-*') {
        $taskEvidence = Join-Path $taskConnection.FullName 'runner/renderer-evidence'
        $taskLedger = @(Get-Content -LiteralPath (Join-Path $taskEvidence 'renderer-readbacks.json') -Raw | ConvertFrom-Json -Depth 30)
        $taskLaunch = Get-Content -LiteralPath (Join-Path $taskConnection.FullName 'launch.json') -Raw | ConvertFrom-Json
        Confirm-Realtime ($Name + '-' + $taskConnection.Name + '-bounded-ledger') ($taskLedger.Count -ge 1 -and $taskLedger.Count -le 64)
        foreach ($taskEntry in $taskLedger) {
            $taskCopyIds = @($taskEntry.readback.copies.resourceId)
            $taskCompleted = $taskEntry.readback.completedSerial
            Confirm-Realtime ($Name + '-' + $taskConnection.Name + '-' + $taskEntry.mode + '-fence') ($taskEntry.processId -eq $taskLaunch.processId -and $taskCompleted -gt 0 -and $taskEntry.readback.submittedSerial -eq $taskCompleted -and $taskEntry.resources.completedSerial -eq $taskCompleted -and -not $taskEntry.resources.poisoned -and $taskEntry.resources.created - $taskEntry.resources.destroyed -eq $taskEntry.resources.live)
            if ($taskEntry.mode -ceq 'preview-color') {
                $taskPreviewSeen++
                Confirm-Realtime ($Name + '-color-only-copy') ($Mode -ceq 'color' -and $taskCopyIds.Count -eq 1 -and $taskCopyIds[0] -ceq 'color' -and $taskEntry.readback.copies[0].bufferOffset -eq 0 -and $taskEntry.readback.copies[0].bytes -eq 256*256*4 -and $taskEntry.readback.hostMappedBytes -eq 256*256*4)
            } else {
                if ($taskEntry.mode -ceq 'preview-full') { $taskPreviewSeen++; Confirm-Realtime ($Name + '-full-control-mode') ($Mode -ceq 'full') }
                Confirm-Realtime ($Name + '-full-planes') (($taskCopyIds | Sort-Object) -join ',' -ceq 'color,depth,objectId,shadow' -and $taskEntry.readback.hostMappedBytes -ge (@($taskEntry.readback.copies.bytes) | Measure-Object -Sum).Sum)
            }
            $taskRows.Add($taskEntry)
        }
        $taskDispose = Get-Content -LiteralPath (Join-Path $taskEvidence 'renderer-dispose.json') -Raw | ConvertFrom-Json -Depth 40
        Confirm-Realtime ($Name + '-' + $taskConnection.Name + '-dispose') ($taskDispose.resources.live -eq 0 -and -not $taskDispose.resources.poisoned -and $taskDispose.deviceDestroyed -and $taskDispose.deviceWaitIdleResult -eq 0)
    }
    Confirm-Realtime ($Name + '-preview-actual-copy-observed') ($taskPreviewSeen -ge 1)
    Write-RealtimeJson (Join-Path $Directory 'readback-summary.json') @{ mode = $Mode; transitions = $taskRows.ToArray(); scope = 'Bounded mode/epoch transitions emitted by actual Vulkan copy/map operations; complete checkpoint color equality and IDs/depth checks are in Console main-path report.' }
}

Push-Location $taskRoot
try {
    $null = Invoke-Realtime 'fixed-sdk-bootstrap' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap.ps1'))
    $null = Invoke-Realtime 'fixed-shader-bootstrap' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap-shaders.ps1'))
    $taskShaders = Join-Path $taskOutput 'shaders'; $taskDevelopmentShaders = Join-Path $taskOutput 'development-shaders'
    $null = Invoke-Realtime 'fixed-p6-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-p6-shaders.ps1'), '-OutputDirectory', $taskShaders)
    $null = Invoke-Realtime 'fixed-development-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-development-shaders.ps1'), '-OutputDirectory', $taskDevelopmentShaders)
    $taskProbe = Build-RealtimeTool 'Engine.Gameplay.Probe'; $taskInputDirectory = Join-Path $taskOutput 'recorded-input'
    $null = Invoke-Realtime 'recorded-input-fixtures' $taskDotnet @($taskProbe, '--suite', (Join-Path $taskRoot 'tests/p6/fixtures-v1.json'), '--details', (Join-Path $taskRoot 'tests/p6/contract-details-v1.json'), '--output', $taskInputDirectory)
    $taskInput = Join-Path $taskInputDirectory 'input-open.json'
    $taskHead = @(& git -c ('safe.directory=' + $taskRoot.Replace('\', '/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or $taskHead.Count -ne 1 -or $taskHead[0] -notmatch '^[0-9a-f]{40}$') { throw 'An actual Git source revision is required.' }
    $taskRevision = $taskHead[0].Trim(); $taskScopeHash = Get-RealtimeSourceScope
    Write-RealtimeJson (Join-Path $taskOutput 'selection.json') @{ sourceRevision = $taskRevision; cpuSourceScopeSha256 = $taskScopeHash; input = $taskInput; inputSha256 = Get-RealtimeHash $taskInput; shaders = (Join-Path $taskShaders 'a'); developmentShaders = (Join-Path $taskDevelopmentShaders 'a'); gpuRequested = [bool]$Gpu; sdkV2Requested = [bool]$SdkV2; previewRequested = [bool]$Preview; colorReadbackRequested = [bool]$ColorReadback; performanceRequested=[bool]$Performance; longObservation='5s warmup +55s measured with4096 idle tape frames; no forced GC; 60 unique WM_PAINT/s remains the target, not physical Present FPS'; comparisonOrder = $(if ($Performance) { 'CoreCLR legacy JSON/static preparation then binary/prepared Sample both Runtimes and SDK v2 CoreCLR; one112 Tick observation and one60s observation per optimized case, no rerun-until-fast.' } elseif ($ColorReadback) { 'Sample CoreCLR full readback first, then color readback CoreCLR/NativeAOT, then SDK v2 CoreCLR; one fixed 112 Tick play observation each. No performance pass threshold or rerun-until-fast.' } else { $null }) }
    if ($SimulationCache) {
        $taskSelection = Get-Content -LiteralPath (Join-Path $taskOutput 'selection.json') -Raw | ConvertFrom-Json -AsHashtable
        $taskSelection['simulationCacheRequested'] = $true
        $taskSelection['comparisonOrder'] = 'Private Tape hash/cache/fork CPU controls and lazy full sealing, then one binary/prepared/color short and 5s+55s observation per Sample Runtime and SDK v2 CoreCLR. Earlier performance-v4 run is the historical GPU allocation baseline; no rerun-until-fast.'
        Write-RealtimeJson (Join-Path $taskOutput 'selection.json') $taskSelection
    }
    if ($Buffers) {
        $taskSelection = Get-Content -LiteralPath (Join-Path $taskOutput 'selection.json') -Raw | ConvertFrom-Json -AsHashtable
        $taskSelection['buffersRequested'] = $true
        $taskSelection['metadataOnlyRequested'] = [bool]$MetadataOnly
        $taskSelection['comparisonOrder'] = 'Reusable UTF8 writer, owned public previews, private image publication and mixed framed reader CPU controls; then one binary/prepared/color short and 5s+55s observation for Sample CoreCLR/NativeAOT and optional SDK v2 CoreCLR. Previous preview-state-v2 is a historical baseline; no rerun-until-fast.'
        if($MetadataOnly){$taskSelection['comparisonOrder']='Writer CPU suites only, both Runtimes; focused rejected-request observation streaming fallback follow-up. Main GPU/performance Source and evidence retained separately; no GPU/long replay in this run.'}
        if($Logs){$taskSelection['logsRequested']=$true;$taskSelection['comparisonOrder']='Bounded append-only Preview journal CPU controls, sourcegen writer regression and exact byte locators; one short and 5s+55s GPU observation per Sample Runtime/optional SDK v2 CoreCLR. Earlier preview-buffers-v1 is historical, not an interleaved control; no rerun-until-fast.'}
        if($RequestBuffers){$taskSelection['requestBuffersRequested']=$true;$taskSelection['longObservation']='Not run: request encoding changes are checked with CPU lifetime/bounds controls and short main paths.';$taskSelection['comparisonOrder']='Request JSON/LF byte equality, asynchronous staging lifetime, exclusive payload limit/reset/retention and focused allocation controls; one short main-path observation per Sample Runtime/optional SDK v2 CoreCLR. No long-session or W20 log-overhead remeasurement.'}
        Write-RealtimeJson (Join-Path $taskOutput 'selection.json') $taskSelection
    }
    $null = Invoke-Realtime 'locked-windows-sdk' $taskDotnet @('restore', (Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'), '--locked-mode')
    $taskSampleProject = Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'
    $taskConsoleProject = Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj'
    foreach ($taskRuntime in @('CoreCLR', 'NativeAOT')) {
        $taskNative = $taskRuntime -ceq 'NativeAOT'; $taskMode = $(if ($taskNative) { 'native' } else { 'coreclr' }); $taskAot = $taskNative.ToString().ToLowerInvariant()
        $taskSelectedBuilds = $(if($MetadataOnly){@(@{name='sample';project=$taskSampleProject})}else{@(@{ name = 'console'; project = $taskConsoleProject }, @{ name = 'sample'; project = $taskSampleProject })})
        foreach ($taskBuild in $taskSelectedBuilds) {
            $taskProducts = Join-Path $taskOutput ($taskBuild.name + '-' + $taskMode)
            $null = Invoke-Realtime ($taskBuild.name + '-' + $taskMode + '-locked-restore') $taskDotnet @('restore', $taskBuild.project, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--locked-mode')
            $null = Invoke-Realtime ($taskBuild.name + '-' + $taskMode + '-build') $taskDotnet @($(if ($taskNative) { 'publish' } else { 'build' }), $taskBuild.project, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '-o', $taskProducts)
        }
        $taskSuites = @()
        if (-not $ColorReadback -and -not $Performance -and -not $Buffers) {
            $taskSuites = @(@{ name = ('cpu-' + $taskMode); action = '--development-advance-suite' })
            if ($Preview) { $taskSuites += @{ name = ('cpu-preview-' + $taskMode); action = '--development-preview-suite' } }
        }
        if($Performance){$taskSuites=@(@{name=('cpu-compact-'+$taskMode);action='--development-compact-suite'})}
        if($SimulationCache){$taskSuites=@(
            @{name=('cpu-advance-'+$taskMode);action='--development-advance-suite'},
            @{name=('cpu-preview-'+$taskMode);action='--development-preview-suite'},
            @{name=('cpu-compact-'+$taskMode);action='--development-compact-suite'},
            @{name=('cpu-game-session-'+$taskMode);action='--development-game-session-suite'},
            @{name=('cpu-preview-state-'+$taskMode);action='--development-preview-state-suite'})}
        if($Buffers){$taskSuites=@(
            @{name=('cpu-buffer-'+$taskMode);action='--development-buffer-suite'},
            @{name=('cpu-compact-'+$taskMode);action='--development-compact-suite'})}
        if($MetadataOnly){$taskSuites=@(@{name=('cpu-buffer-'+$taskMode);action='--development-buffer-suite'})}
        if($Logs){$taskSuites=@(@{name=('cpu-buffer-'+$taskMode);action='--development-buffer-suite'})}
        if($RequestBuffers){$taskSuites=@(@{name=('cpu-buffer-'+$taskMode);action='--development-buffer-suite'})}
        foreach ($taskSuite in $taskSuites) {
            $taskCpuOutput = Join-Path $taskOutput $taskSuite.name
            $taskExecutable = $(if ($taskNative) { Join-Path $taskOutput 'sample-native/Samples.GravityGate.exe' } else { $taskDotnet })
            $taskArguments = @($taskSuite.action, '--input', $taskInput, '--shaders', (Join-Path $taskShaders 'a'), '--development-shaders', (Join-Path $taskDevelopmentShaders 'a'), '--source-revision', $taskRevision, '--source-scope-sha', $taskScopeHash, '--output', $taskCpuOutput)
            if (-not $taskNative) { $taskArguments = @((Join-Path $taskOutput 'sample-coreclr/Samples.GravityGate.dll')) + $taskArguments }
            $taskPid = Invoke-Realtime ($taskSuite.name + '-suite') $taskExecutable $taskArguments -ModifiableAssemblies:(-not $taskNative)
            $taskReport = Confirm-RealtimeReport ($taskSuite.name + '-main-paths') (Join-Path $taskCpuOutput 'report.json') $taskPid $taskRuntime
            $taskCases.Add([ordered]@{ name = $taskSuite.name; runtime = $taskRuntime; gpu = $false; suite = $taskSuite.action; report = (Join-Path $taskCpuOutput 'report.json'); checks = @($taskReport.checks).Count })
        }
        if (($Performance -or $Buffers) -and -not $MetadataOnly -and -not $Logs -and -not $RequestBuffers) {
            foreach($taskCpuName in $(if($Buffers){@('stream')}else{@('stream','preview-assets')})) {
                $taskCpuOutput=Join-Path $taskOutput ('cpu-'+$taskCpuName+'-'+$taskMode)
                if($taskCpuName -ceq 'stream') {
                    $taskExecutable=$(if($taskNative){Join-Path $taskOutput 'console-native/Engine.DebugConsole.exe'}else{$taskDotnet})
                    $taskArguments=@('--development-stream-suite','--output',$taskCpuOutput)
                    if(-not $taskNative){$taskArguments=@((Join-Path $taskOutput 'console-coreclr/Engine.DebugConsole.dll'))+$taskArguments}
                } else {
                    $taskRendererProject=Join-Path $taskRoot 'src/Engine.Rendering.DevelopmentProbe/Engine.Rendering.DevelopmentProbe.csproj';$taskRendererProducts=Join-Path $taskOutput ('renderer-'+$taskMode)
                    # This probe keeps one AOT-inclusive lock for both build modes, like Build-RealtimeTool.
                    $null=Invoke-Realtime ('renderer-'+$taskMode+'-locked-restore') $taskDotnet @('restore',$taskRendererProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
                    $null=Invoke-Realtime ('renderer-'+$taskMode+'-build') $taskDotnet @($(if($taskNative){'publish'}else{'build'}),$taskRendererProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot),'-o',$taskRendererProducts)
                    $taskExecutable=$(if($taskNative){Join-Path $taskRendererProducts 'Engine.Rendering.DevelopmentProbe.exe'}else{$taskDotnet})
                    $taskArguments=@('--preview-assets','--output',$taskCpuOutput)
                    if(-not $taskNative){$taskArguments=@((Join-Path $taskRendererProducts 'Engine.Rendering.DevelopmentProbe.dll'))+$taskArguments}
                }
                $taskPid=Invoke-Realtime ('cpu-'+$taskCpuName+'-'+$taskMode) $taskExecutable $taskArguments
                $taskReport=Get-Content -LiteralPath (Join-Path $taskCpuOutput 'report.json') -Raw|ConvertFrom-Json -Depth 60
                Confirm-Realtime ('cpu-'+$taskCpuName+'-'+$taskMode+'-checks') ($taskReport.status -ceq 'passed' -and $taskReport.processId -eq $taskPid -and @($taskReport.checks).Count -gt 0 -and @($taskReport.checks|Where-Object{-not $_.passed}).Count -eq 0)
                $taskCases.Add([ordered]@{name=('cpu-'+$taskCpuName+'-'+$taskMode);runtime=$taskRuntime;gpu=$false;report=(Join-Path $taskCpuOutput 'report.json');checks=@($taskReport.checks).Count})
            }
        }
    }
    if ($Gpu) {
        $taskGames = [Collections.Generic.List[object]]::new()
        if ($Performance) { $taskGames.Add(@{ name = 'sample-legacy'; project = $taskSampleProject; runtimes = @('CoreCLR'); readback = 'color' }) }
        elseif ($ColorReadback) { $taskGames.Add(@{ name = 'sample-full'; project = $taskSampleProject; runtimes = @('CoreCLR'); readback = 'full' }) }
        $taskGames.Add(@{ name = 'sample'; project = $taskSampleProject; runtimes = @('CoreCLR', 'NativeAOT'); readback = 'color' })
        if ($SdkV2) {
            $taskGenerator = Build-RealtimeTool 'Engine.Gameplay.SdkGenerator'; $taskGenerated = Join-Path $taskOutput 'sdk-v2-project'
            $null = Invoke-Realtime 'generate-sdk-v2' $taskDotnet @($taskGenerator, '--template', (Join-Path $taskRoot 'assets/templates/gravity-gate-development'), '--engineRoot', $taskRoot, '--name', 'RealtimeGate', '--output', $taskGenerated)
            $taskGeneratedProject = Join-Path $taskGenerated 'RealtimeGate.csproj'
            # Only the newly generated game has no lock. Existing engine and sample locks stay locked.
            $null = Invoke-Realtime 'sdk-v2-first-lock' $taskDotnet @('restore', $taskGeneratedProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', '-p:PublishAot=false', '--force-evaluate')
            $null = Invoke-Realtime 'sdk-v2-locked-restore' $taskDotnet @('restore', $taskGeneratedProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', '-p:PublishAot=false', '--locked-mode')
            $taskGames.Add(@{ name = 'sdk-v2'; project = $taskGeneratedProject; runtimes = @('CoreCLR'); readback = 'color' })
        }
        foreach ($taskGame in $taskGames) {
            foreach ($taskRuntime in $taskGame.runtimes) {
                $taskNative = $taskRuntime -ceq 'NativeAOT'; $taskMode = $(if ($taskNative) { 'native' } else { 'coreclr' }); $taskCaseName = 'gpu-' + $taskGame.name + '-' + $taskMode
                $taskCaseOutput = Join-Path $taskOutput $taskCaseName
                $taskExecutable = $(if ($taskNative) { Join-Path $taskOutput 'console-native/Engine.DebugConsole.exe' } else { $taskDotnet })
                $taskArguments = @('--game-development', '--realtime-probe', '--root', $taskRoot, '--dotnet', $taskDotnet, '--project', $taskGame.project, '--runtime', $taskRuntime, '--input', $taskInput, '--shaders', (Join-Path $taskShaders 'a'), '--development-shaders', (Join-Path $taskDevelopmentShaders 'a'), '--output', $taskCaseOutput, '--source-revision', $taskRevision)
                if (-not $taskNative) { $taskArguments = @((Join-Path $taskOutput 'console-coreclr/Engine.DebugConsole.dll')) + $taskArguments }
                $taskLegacy=$taskGame.name -ceq 'sample-legacy';$taskTransport=$(if($taskLegacy){'legacy'}else{'binary'});$taskPrepare=$(if($taskLegacy){'legacy'}else{'prepared'})
                $taskPid = Invoke-Realtime ($taskCaseName + '-realtime-probe') $taskExecutable $taskArguments -PreviewReadback $taskGame.readback -PreviewTransport $taskTransport -PreviewPrepare $taskPrepare
                $taskReport = Confirm-RealtimeReport ($taskCaseName + '-main-paths') (Join-Path $taskCaseOutput 'report.json') $taskPid $taskRuntime -Console
                $taskRealtime = Get-Content -LiteralPath (Join-Path $taskCaseOutput 'realtime-report.json') -Raw | ConvertFrom-Json -Depth 60
                Confirm-Realtime ($taskCaseName + '-realtime-report') ($taskRealtime.runtime -ceq $taskRuntime -and $taskRealtime.ticks -eq 112 -and $taskRealtime.seconds -gt 0 -and $taskRealtime.uniquePreviewPaints -gt 0)
                if ($ColorReadback -or $Buffers) { Confirm-Readback $taskCaseName $taskCaseOutput $taskGame.readback }
                $taskCases.Add([ordered]@{ name = $taskCaseName; runtime = $taskRuntime; gpu = $true; readbackMode = $taskGame.readback; transport=$taskTransport; preparation=$taskPrepare; report = (Join-Path $taskCaseOutput 'report.json'); realtimeReport = (Join-Path $taskCaseOutput 'realtime-report.json'); measurements = $taskRealtime })
                if(($Performance -or $SimulationCache -or $Buffers) -and -not $taskLegacy -and -not $RequestBuffers) {
                    $taskLongName='long-'+$taskGame.name+'-'+$taskMode;$taskLongOutput=Join-Path $taskOutput $taskLongName
                    $taskLongArguments=@($taskArguments|ForEach-Object{if($_ -ceq '--realtime-probe'){'--long-realtime-probe'}elseif($_ -ceq $taskCaseOutput){$taskLongOutput}else{$_}})
                    $taskLongPid=Invoke-Realtime $taskLongName $taskExecutable $taskLongArguments
                    $taskLongReport=Confirm-RealtimeReport ($taskLongName+'-main-paths') (Join-Path $taskLongOutput 'report.json') $taskLongPid $taskRuntime -Console
                    Confirm-Readback $taskLongName $taskLongOutput 'color'
                    $taskLongMeasurements=Get-Content -LiteralPath (Join-Path $taskLongOutput 'long-realtime-report.json') -Raw|ConvertFrom-Json -Depth 60
                    $taskCases.Add([ordered]@{name=$taskLongName;runtime=$taskRuntime;gpu=$true;report=(Join-Path $taskLongOutput 'report.json');measurements=$taskLongMeasurements})
                }
            }
        }
    }
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    Write-RealtimeJson (Join-Path $taskOutput 'report.json') @{ schemaVersion = 1; task = $(if ($RequestBuffers) { 'development-console-reusable-request-json' } elseif ($Logs) { 'development-console-bounded-preview-log-journals' } elseif ($Buffers) { 'development-console-reusable-utf8-metadata-and-private-image-buffers' } elseif ($SimulationCache) { 'development-preview-private-tape-cache-and-lazy-full-state' } elseif ($Performance) { 'development-console-preview-transport-preparation-and-long-session' } elseif ($ColorReadback) { 'development-console-color-readback-main-paths-and-comparison' } elseif ($Preview) { 'development-console-lightweight-preview-main-paths' } else { 'development-console-realtime-main-paths' }); status = $taskStatus; generatedAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); sourceRevision = $taskRevision; cpuSourceScopeSha256 = $taskScopeHash; previewRequested = [bool]$Preview; colorReadbackRequested = [bool]$ColorReadback; performanceRequested=[bool]$Performance; simulationCacheRequested=[bool]$SimulationCache; buffersRequested=[bool]$Buffers; logsRequested=[bool]$Logs; requestBuffersRequested=[bool]$RequestBuffers; gpuRequested = [bool]$Gpu; gpuStatus = $(if ($Gpu -and $taskStatus -ceq 'passed') { 'passed' } else { 'unverified' }); cases = $taskCases.ToArray(); checks = $taskChecks.ToArray(); failure = $taskFailure; unverified = @('Other OS/CPU/GPU and physical input.', 'Human usability, full legacy regression and formal save-point acceptance.', '60 display FPS is not certified by fixed simulation Tick frequency; see distinct realtime measurements.', 'CPU checks are scoped to the selected mode; no unrelated full legacy recertification.') }
    Pop-Location
}
if ($taskStatus -cne 'passed') { throw $taskFailure }
Write-Output ('Realtime main paths passed. Evidence: ' + $taskOutput)
