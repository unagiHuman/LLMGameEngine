#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltLiveProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) {
    throw 'Use a new output directory inside this checkout.'
}
$taskProduct = [IO.Path]::GetFullPath($BuiltLiveProductDirectory, $taskRoot)
$taskLive = Join-Path $taskProduct 'Engine.GraphicsShowcase.Live.dll'
$taskShaders = [IO.Path]::GetFullPath($ShaderDirectory, $taskRoot)
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
foreach ($taskPath in @($taskLive, $taskDotnet)) {
    if (-not (Test-Path -LiteralPath $taskPath -PathType Leaf)) { throw ('Missing fixed product: ' + $taskPath) }
}
if (-not (Test-Path -LiteralPath $taskShaders -PathType Container)) { throw 'Missing fixed Shader directory.' }
[IO.Directory]::CreateDirectory($taskOutput) | Out-Null
$taskSource = Join-Path $taskOutput 'source'
[IO.Directory]::CreateDirectory($taskSource) | Out-Null
$taskCopies = @(
    @{ Source = Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs'; Name = 'Scene.cs' },
    @{ Source = Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/GraphicsShowcasePipeline.cs'; Name = 'Pipeline.cs' },
    @{ Source = Join-Path $taskRoot 'assets/showcase/aureole/AureoleLiveModule.cs'; Name = 'Module.cs' }
)
foreach ($taskCopy in $taskCopies) {
    if (-not (Test-Path -LiteralPath $taskCopy.Source -PathType Leaf)) { throw ('Missing source: ' + $taskCopy.Source) }
    $taskCopy.OriginalSha256 = (Get-FileHash -LiteralPath $taskCopy.Source -Algorithm SHA256).Hash.ToLowerInvariant()
    Copy-Item -LiteralPath $taskCopy.Source -Destination (Join-Path $taskSource $taskCopy.Name)
}
$taskManifestPath = Join-Path $taskSource 'live-source.json'
[IO.File]::WriteAllText($taskManifestPath, (@{ type = 'Engine.Rendering.PipelineProbe.AureoleLiveModule'; files = @('Scene.cs', 'Pipeline.cs', 'Module.cs') } | ConvertTo-Json) + "`n", [Text.UTF8Encoding]::new($false))
$taskScenePath = Join-Path $taskSource 'Scene.cs'
$taskPipelinePath = Join-Path $taskSource 'Pipeline.cs'
$taskSceneOriginal = [IO.File]::ReadAllText($taskScenePath)
$taskPipelineOriginal = [IO.File]::ReadAllText($taskPipelinePath)
$taskRun = Join-Path $taskOutput 'live'
$taskReportPath = Join-Path $taskRun 'live.json'
$taskChecks = [Collections.Generic.List[object]]::new()
$taskCommands = [Collections.Generic.List[object]]::new()
$taskSourceVersions = [Collections.Generic.List[object]]::new()
$taskReloads = [Collections.Generic.List[object]]::new()
$taskSummary = [ordered]@{
    status = 'running'; failure = $null
    scope = 'Private Aureole Live source; existing fixed products; watch GPU2 host; numeric Scene and Shader value reloads, structural fallback, exact-ack cold clock Capture A/B/C, mismatched schedule rejection and resource retirement. No Build, old suite or performance certification.'
    report = $taskReportPath; builtProductDirectory = $taskProduct; shaderDirectory = $taskShaders
    sampleCondition = @{ startTime = 0; stepSeconds = [float](1.0 / 60); warmupFrames = 4; cameraBookmark = 'shore'; moduleResetRequired = $false }
    sourceVersions = $taskSourceVersions; commands = $taskCommands; reloads = $taskReloads; checks = $taskChecks
}
function Save-AuthoringSummary {
    [IO.File]::WriteAllText((Join-Path $taskOutput 'summary.json'), ($taskSummary | ConvertTo-Json -Depth 24) + "`n", [Text.UTF8Encoding]::new($false))
}
function Check-Authoring([string]$Name, [bool]$Passed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw $Name }
}
function Read-AuthoringJson([string]$Path) {
    $taskStream = $null; $taskReader = $null
    try {
        $taskStream = [IO.FileStream]::new($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $taskReader = [IO.StreamReader]::new($taskStream)
        return $taskReader.ReadToEnd() | ConvertFrom-Json
    }
    finally { if ($taskReader) { $taskReader.Dispose() }; if ($taskStream) { $taskStream.Dispose() } }
}
function Read-AuthoringReport {
    try { if (Test-Path -LiteralPath $taskReportPath) { return Read-AuthoringJson $taskReportPath } } catch { }
    return $null
}
function Wait-Authoring([scriptblock]$Condition, [string]$Name, [int]$Seconds = 90) {
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    while ($taskWatch.Elapsed.TotalSeconds -lt $Seconds) {
        $taskData = Read-AuthoringReport
        if ($taskData -and $taskData.status -eq 'failed') { throw $taskData.failure }
        if ($taskData -and (& $Condition $taskData)) { Check-Authoring $Name $true; return $taskData }
        if ($taskProcess.HasExited) { throw ('Host exited: ' + $Name) }
        Start-Sleep -Milliseconds 50
    }
    throw ('Timeout: ' + $Name)
}
function Write-AuthoringSource([string]$Path, [string]$Text) {
    [IO.File]::WriteAllText($Path + '.pending', $Text, [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($Path + '.pending', $Path, $true)
}
function Replace-AuthoringOnce([string]$Text, [string]$From, [string]$To) {
    if ([regex]::Matches($Text, [regex]::Escape($From)).Count -ne 1) { throw ('Expected one fixture token: ' + $From) }
    return $Text.Replace($From, $To)
}
function Record-AuthoringSource([string]$Label) {
    $taskVersion = Join-Path $taskOutput ('source-versions/' + $Label)
    if (Test-Path -LiteralPath $taskVersion) { throw ('Source receipt already exists: ' + $Label) }
    [IO.Directory]::CreateDirectory($taskVersion) | Out-Null
    $taskFiles = @(foreach ($taskCopy in $taskCopies) {
        $taskFile = Join-Path $taskSource $taskCopy.Name
        Copy-Item -LiteralPath $taskFile -Destination (Join-Path $taskVersion $taskCopy.Name)
        @{ path = $taskCopy.Name; sha256 = (Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant(); bytes = (Get-Item -LiteralPath $taskFile).Length }
    })
    Copy-Item -LiteralPath $taskManifestPath -Destination (Join-Path $taskVersion 'live-source.json')
    $taskSourceVersions.Add(@{ label = $Label; directory = $taskVersion; files = $taskFiles })
}
function Send-AuthoringCommand([string]$Command, [long]$Revision, [hashtable]$Arguments = @{}, [string]$ExpectedCode = '') {
    $taskId = [Guid]::NewGuid().ToString('N')
    $taskRequest = @{ id = $taskId; expectedRevision = $Revision; command = $Command }
    foreach ($taskKey in $Arguments.Keys) { $taskRequest[$taskKey] = $Arguments[$taskKey] }
    $taskRequestPath = Join-Path $taskRun 'session.request.json'
    if (Test-Path -LiteralPath $taskRequestPath) { throw 'Another authoring command is pending.' }
    $taskPending = Join-Path $taskRun ('session-' + $taskId + '.pending')
    [IO.File]::WriteAllText($taskPending, ($taskRequest | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($taskPending, $taskRequestPath, $false)
    $taskReplyPath = Join-Path $taskRun ('session/' + $taskId + '.reply.json')
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    while ($taskWatch.Elapsed.TotalSeconds -lt 90) {
        if (Test-Path -LiteralPath $taskReplyPath) {
            $taskReply = Read-AuthoringJson $taskReplyPath
            if ($taskReply.id -ne $taskId) { throw 'Session reply identity mismatch.' }
            if ($taskReply.status -eq 'rejected' -or $Command -ne 'capture' -or $taskReply.status -eq 'completed') {
                $taskCommands.Add(@{ request = $taskRequest; reply = $taskReply; replyPath = $taskReplyPath })
                if ($ExpectedCode) { Check-Authoring ($Command + '-expected-rejection') ($taskReply.status -eq 'rejected' -and $taskReply.code -eq $ExpectedCode) }
                else { Check-Authoring ($Command + '-accepted-' + $taskId) ($taskReply.status -in @('accepted', 'completed')); if ($taskReply.status -eq 'rejected') { throw $taskReply.code } }
                return $taskReply
            }
        }
        $taskData = Read-AuthoringReport
        if ($taskData -and $taskData.status -eq 'failed') { throw $taskData.failure }
        if ($taskProcess.HasExited) { throw ('Host exited during session command: ' + $Command) }
        Start-Sleep -Milliseconds 50
    }
    throw ('Session command timed out: ' + $Command + '; do not retry without inspecting ' + $taskReplyPath)
}
function Capture-Authoring([string]$Label, [long]$Revision, [string]$SourceSha256, [int]$Warmup = 4) {
    $taskReply = Send-AuthoringCommand 'capture' $Revision @{ name = $Label; startTime = 0; stepSeconds = [float](1.0 / 60); warmupFrames = $Warmup }
    $taskImage = Read-AuthoringJson (Join-Path $taskRun ('session/' + $Label + '.json'))
    Check-Authoring ('capture-' + $Label + '-actual-png') ((Test-Path -LiteralPath $taskReply.path -PathType Leaf) -and $taskReply.path -eq $taskImage.path -and $taskImage.width -gt 0 -and $taskImage.height -gt 0)
    Check-Authoring ('capture-' + $Label + '-source-revision') ($taskImage.capture.revision -eq $Revision -and $taskImage.capture.sourceSha256 -eq $SourceSha256)
    Check-Authoring ('capture-' + $Label + '-cold-schedule') ($taskImage.capture.startTime -eq 0 -and [float]$taskImage.capture.stepSeconds -eq [float](1.0 / 60) -and $taskImage.capture.warmupFrames -eq $Warmup -and [float]$taskImage.capture.time -eq [float]([float](1.0 / 60) * $Warmup) -and $taskImage.capture.historyPolicy -eq 'all-cold-clock-replay')
    Check-Authoring ('capture-' + $Label + '-sha256') ((Get-FileHash -LiteralPath $taskImage.path -Algorithm SHA256).Hash.ToLowerInvariant() -eq $taskImage.sha256)
    return $taskImage
}
function Record-AuthoringReload($Report, [string]$Label, [bool]$Reused) {
    $taskReload = $Report.reloads[-1]
    Check-Authoring ($Label + '-accepted-path') ($taskReload.applied -and $taskReload.rendererReused -eq $Reused)
    if ($Reused) { Check-Authoring ($Label + '-no-shader-compile') ($taskReload.cookCount -eq 0 -and $taskReload.compilerStarts -eq 0) }
    Check-Authoring ($Label + '-same-processes') ($Report.producerPid -eq $taskInitial.producerPid -and $Report.consumerPid -eq $taskInitial.consumerPid)
    $taskReloads.Add(@{ label = $Label; reportRevision = $Report.revision; sourceSha256 = $taskReload.sourceSha256; observation = $taskReload })
}
$taskStart = [Diagnostics.ProcessStartInfo]::new($taskDotnet)
$taskStart.UseShellExecute = $false; $taskStart.CreateNoWindow = $true; $taskStart.WorkingDirectory = $taskRoot
$taskStart.RedirectStandardOutput = $true; $taskStart.RedirectStandardError = $true
foreach ($taskArgument in @($taskLive, 'graphics-showcase', '--engine-root', $taskRoot, '--shaders', $taskShaders, '--watch', '--live-source', $taskManifestPath, '--output', $taskRun, '--fixed-time', '0', '--save-pipeline', 'false')) { $taskStart.ArgumentList.Add($taskArgument) }
foreach ($taskPair in @(@('ENGINE_SHOWCASE_RENDER_THREAD','1'),@('ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT','2'),@('ENGINE_SHOWCASE_PIPELINED_PRESENT','1'),@('ENGINE_RENDER_CPU_JOBS','0'),@('ENGINE_RENDER_LEGACY_UNIFORM_PREPARATION','0'),@('ENGINE_SHOWCASE_LEGACY_SOURCE_POLL','0'),@('ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES','0'),@('ENGINE_RENDER_LEGACY_GPU_UPLOAD_SNAPSHOTS','0'),@('ENGINE_RENDER_LEGACY_FRAME_RELAY','0'),@('ENGINE_RENDER_LEGACY_OWNED_MESH_COPIES','0'))) { $taskStart.Environment[$taskPair[0]] = $taskPair[1] }
foreach ($taskVariable in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_SHOWCASE_FRAME_TIMINGS','ENGINE_RENDER_FRAME_TIMINGS','ENGINE_SHOWCASE_LEGACY_SCENE_INPUT')) { [void]$taskStart.Environment.Remove($taskVariable) }
$taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskStart; $taskStarted = $false
try {
    Record-AuthoringSource 'initial'; Save-AuthoringSummary
    [void]$taskProcess.Start(); $taskStarted = $true
    $taskOut = $taskProcess.StandardOutput.ReadToEndAsync(); $taskError = $taskProcess.StandardError.ReadToEndAsync()
    $taskInitial = Wait-Authoring { param($r) $r.revision -eq 1 -and $r.frames -gt 8 } 'initial-gpu-present' 120
    $taskReloads.Add(@{ label = 'initial'; reportRevision = 1; sourceSha256 = $taskInitial.reloads[-1].sourceSha256; observation = $taskInitial.reloads[-1] })
    [void](Send-AuthoringCommand 'bookmark-save' 1 @{ name = 'shore' })
    $taskA = Capture-Authoring 'A' 1 $taskInitial.reloads[-1].sourceSha256

    $taskSceneNumeric = Replace-AuthoringOnce $taskSceneOriginal 'Material("pale-stone", new(.60f, .53f, .39f, 1)' 'Material("pale-stone", new(.10f, .20f, .90f, 1)'
    Write-AuthoringSource $taskScenePath $taskSceneNumeric; Record-AuthoringSource 'scene-numeric'
    $taskSceneReload = Wait-Authoring { param($r) $r.revision -eq 2 -and $r.reloads[-1].applied } 'scene-numeric-revision2'
    Record-AuthoringReload $taskSceneReload 'scene-numeric' $true
    $taskB = Capture-Authoring 'B' 2 $taskSceneReload.reloads[-1].sourceSha256
    [void](Send-AuthoringCommand 'compare' 2 @{ name = 'A'; other = 'B' })
    Check-Authoring 'scene-material-color-actual-pixels-changed' ($taskA.sha256 -ne $taskB.sha256)
    Check-Authoring 'scene-material-color-exact-camera' (($taskA.capture.camera | ConvertTo-Json -Depth 8 -Compress) -eq ($taskB.capture.camera | ConvertTo-Json -Depth 8 -Compress))
    Copy-Item -LiteralPath (Join-Path $taskRun 'session/comparison.json') -Destination (Join-Path $taskOutput 'comparison-A-B.json')
    Copy-Item -LiteralPath (Join-Path $taskRun 'session/comparison.html') -Destination (Join-Path $taskRun 'session/comparison-A-B.html')

    $taskPipelineNumeric = Replace-AuthoringOnce $taskPipelineOriginal 'shader.Uniform("heightDensity", .012f)' 'shader.Uniform("heightDensity", .006f)'
    Write-AuthoringSource $taskPipelinePath $taskPipelineNumeric; Record-AuthoringSource 'shader-numeric'
    $taskShaderReload = Wait-Authoring { param($r) $r.revision -eq 3 -and $r.reloads[-1].applied } 'shader-numeric-revision3'
    Record-AuthoringReload $taskShaderReload 'shader-numeric' $true

    Write-AuthoringSource $taskScenePath ($taskSceneNumeric + "`ninvalid C#`n"); Record-AuthoringSource 'invalid-csharp'
    $taskRejected = Wait-Authoring { param($r) $r.reloads.Count -ge 4 -and -not $r.reloads[-1].applied } 'invalid-csharp-retained'
    Check-Authoring 'invalid-csharp-old-revision' ($taskRejected.revision -eq 3 -and @($taskRejected.reloads[-1].diagnostics | Where-Object { $_.line -gt 0 -and $_.file -eq $taskScenePath }).Count -gt 0)
    Check-Authoring 'invalid-csharp-same-processes' ($taskRejected.producerPid -eq $taskInitial.producerPid -and $taskRejected.consumerPid -eq $taskInitial.consumerPid)
    $taskReloads.Add(@{ label = 'invalid-csharp'; reportRevision = $taskRejected.revision; observation = $taskRejected.reloads[-1] })
    Write-AuthoringSource $taskScenePath ($taskSceneNumeric + "`n// authoring session accepted source restoration`n"); Record-AuthoringSource 'restored-valid'
    $taskRestored = Wait-Authoring { param($r) $r.revision -eq 4 -and $r.reloads[-1].applied } 'restored-valid-revision4'
    Record-AuthoringReload $taskRestored 'restored-valid' $true

    $taskPipelineStructural = Replace-AuthoringOnce $taskPipelineNumeric 'new VolumeFogOptions { Steps = 16, MaxDistance = 64f }' 'new VolumeFogOptions { Steps = 8, MaxDistance = 64f }'
    Write-AuthoringSource $taskPipelinePath $taskPipelineStructural; Record-AuthoringSource 'shader-structural'
    $taskStructural = Wait-Authoring { param($r) $r.revision -eq 5 -and $r.reloads[-1].applied } 'structural-revision5'
    Record-AuthoringReload $taskStructural 'shader-structural' $false
    $taskC = Capture-Authoring 'C' 5 $taskStructural.reloads[-1].sourceSha256
    [void](Send-AuthoringCommand 'compare' 5 @{ name = 'B'; other = 'C' })
    $taskComparisonPath = Join-Path $taskRun 'session/comparison.json'
    $taskComparisonHtml = Join-Path $taskRun 'session/comparison.html'
    $taskComparisonSha = (Get-FileHash -LiteralPath $taskComparisonPath -Algorithm SHA256).Hash
    $taskComparisonHtmlSha = (Get-FileHash -LiteralPath $taskComparisonHtml -Algorithm SHA256).Hash
    Copy-Item -LiteralPath $taskComparisonPath -Destination (Join-Path $taskOutput 'comparison-B-C.json')
    Copy-Item -LiteralPath $taskComparisonHtml -Destination (Join-Path $taskRun 'session/comparison-B-C.html')
    $taskD = Capture-Authoring 'D' 5 $taskStructural.reloads[-1].sourceSha256 5
    [void](Send-AuthoringCommand 'compare' 5 @{ name = 'C'; other = 'D' } 'LIVE_SESSION_COMPARISON_CONDITIONS')
    Check-Authoring 'mismatched-comparison-keeps-old-receipt' ((Get-FileHash -LiteralPath $taskComparisonPath -Algorithm SHA256).Hash -eq $taskComparisonSha -and (Get-FileHash -LiteralPath $taskComparisonHtml -Algorithm SHA256).Hash -eq $taskComparisonHtmlSha)
    [void](Send-AuthoringCommand 'seek' 4 @{ time = 10 } 'LIVE_SESSION_REVISION')
    $taskAfterStale = Read-AuthoringReport
    Check-Authoring 'stale-seek-keeps-revision-and-source' ($taskAfterStale.revision -eq 5 -and $taskAfterStale.reloads[-1].sourceSha256 -eq $taskStructural.reloads[-1].sourceSha256)
    [void](Send-AuthoringCommand 'camera-free' 5)

    [IO.File]::WriteAllText((Join-Path $taskRun 'close.request'), 'close')
    if (-not $taskProcess.WaitForExit(60000)) { throw 'Authoring session Close timeout.' }
    $taskFinal = Read-AuthoringReport
    Check-Authoring 'closed' ($taskProcess.ExitCode -eq 0 -and $taskFinal.status -eq 'closed' -and -not $taskFinal.failure -and -not $taskFinal.cleanupFailure)
    Check-Authoring 'four-exact-ack-session-captures' ($taskFinal.sessionCaptures -eq 4)
    Check-Authoring 'normal-transfer-zero' ($taskFinal.present.imageReadbackBytes -eq 0 -and $taskFinal.present.cpuImageTransferBytes -eq 0)
    $taskNative = @($taskFinal.discoveryTeardown) + @($taskFinal.producerTeardowns)
    Check-Authoring 'native-retirement' (@($taskNative | Where-Object { $_.created -ne $_.destroyed -or $_.live -ne 0 -or $_.allocationBytes -ne 0 }).Count -eq 0 -and $taskFinal.consumerTeardown.created -eq $taskFinal.consumerTeardown.destroyed -and $taskFinal.consumerTeardown.live -eq 0 -and $taskFinal.consumerTeardown.allocationBytes -eq 0)
    Check-Authoring 'shared-retirement' (@($taskFinal.sharingTeardowns | Where-Object { $_.outstandingSlots -ne 0 -or $_.exportHandlesOpened -ne $_.exportHandlesClosed -or $_.processHandlesOpened -ne $_.processHandlesClosed }).Count -eq 0 -and $taskFinal.consumerTeardown.ntHandlesOpened -eq $taskFinal.consumerTeardown.ntHandlesClosed)
    Check-Authoring 'owner-alc-retirement' ($taskFinal.renderThread.closed -and $taskFinal.liveRetiredContexts -eq 0 -and -not $taskFinal.producerRecoverySkipped)
    foreach ($taskCopy in $taskCopies) { Check-Authoring ('original-source-unchanged-' + $taskCopy.Name) ((Get-FileHash -LiteralPath $taskCopy.Source -Algorithm SHA256).Hash.ToLowerInvariant() -eq $taskCopy.OriginalSha256) }
    $taskSummary.captures = @{ A = $taskA; B = $taskB; C = $taskC; D = $taskD }
    $taskSummary.comparison = $taskComparisonPath; $taskSummary.comparisonHtml = $taskComparisonHtml
    $taskSummary.producerPid = $taskFinal.producerPid; $taskSummary.consumerPid = $taskFinal.consumerPid
    $taskSummary.sourceMonitor = $taskFinal.sourceMonitorAfterClose; $taskSummary.uniformPreparation = $taskFinal.uniformPreparation
    $taskSummary.status = 'passed'; Save-AuthoringSummary
    Write-Output ('passed ' + (Join-Path $taskOutput 'summary.json'))
}
catch { $taskSummary.status = 'failed'; $taskSummary.failure = $_.Exception.ToString(); Save-AuthoringSummary; throw }
finally {
    if ($taskStarted) {
        if (-not $taskProcess.HasExited) {
            try { if (Test-Path -LiteralPath $taskRun -PathType Container) { [IO.File]::WriteAllText((Join-Path $taskRun 'close.request'), 'close') } } catch { }
            if (-not $taskProcess.WaitForExit(10000)) { $taskProcess.Kill($true); [void]$taskProcess.WaitForExit(10000) }
        }
        foreach ($taskLog in @(@('stdout', $taskOut), @('stderr', $taskError))) {
            [IO.File]::WriteAllText((Join-Path $taskOutput ($taskLog[0] + '.log')), $taskLog[1].GetAwaiter().GetResult(), [Text.UTF8Encoding]::new($false))
        }
    }
    $taskProcess.Dispose()
}
