#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuiltLiveProductDirectory,[Parameter(Mandatory)][string]$ShaderDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
$taskLive=Join-Path ([IO.Path]::GetFullPath($BuiltLiveProductDirectory,$taskRoot)) 'Engine.GraphicsShowcase.Live.dll'
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
foreach($taskPath in @($taskLive,$taskDotnet)){if(-not(Test-Path -LiteralPath $taskPath -PathType Leaf)){throw ('Missing fixed product: '+$taskPath)}}
if(-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'Missing fixed Shader directory.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskSource=Join-Path $taskOutput 'source';[IO.Directory]::CreateDirectory($taskSource)|Out-Null
$taskSourceRoot=[IO.Path]::GetFullPath((Join-Path $taskRoot 'assets/showcase/tidal-cove'))
$taskManifestPath=Join-Path $taskSourceRoot 'live-source.json'
$taskManifest=Get-Content -LiteralPath $taskManifestPath -Raw|ConvertFrom-Json
if($taskManifest.files-isnot[array]-or$taskManifest.files.Count-eq0){throw 'Live source manifest must declare a nonempty files array.'}
$taskDeclaredPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$taskCopies=@(foreach($taskName in $taskManifest.files){
    if($taskName-isnot[string]-or[string]::IsNullOrWhiteSpace($taskName)-or[IO.Path]::IsPathRooted($taskName)){throw 'Live source files must be nonempty relative paths.'}
    $taskInput=[IO.Path]::GetFullPath($taskName,$taskSourceRoot)
    $taskDestination=[IO.Path]::GetFullPath($taskName,$taskSource)
    if(-not$taskInput.StartsWith($taskSourceRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or-not$taskDestination.StartsWith($taskSource+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw ('Live source path leaves its source root: '+$taskName)}
    if(-not(Test-Path -LiteralPath $taskInput -PathType Leaf)){throw ('Missing declared live source: '+$taskName)}
    if(-not$taskDeclaredPaths.Add($taskInput)){throw ('Duplicate declared live source: '+$taskName)}
    [pscustomobject]@{Source=$taskInput;Destination=$taskDestination}
})
if(-not$taskDeclaredPaths.Contains((Join-Path $taskSourceRoot 'Scene.cs'))){throw 'The reload fixture requires declared Scene.cs.'}
foreach($taskCopy in $taskCopies){
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskCopy.Destination))|Out-Null
    Copy-Item -LiteralPath $taskCopy.Source -Destination $taskCopy.Destination
}
Copy-Item -LiteralPath $taskManifestPath -Destination (Join-Path $taskSource 'live-source.json')
$taskScene=Join-Path $taskSource 'Scene.cs';$taskOriginal=[IO.File]::ReadAllText($taskScene)
$taskRun=Join-Path $taskOutput 'live';$taskReportPath=Join-Path $taskRun 'live.json'
$taskChecks=[Collections.Generic.List[object]]::new();$taskSummary=[ordered]@{status='running';failure=$null;scope='Focused Live GPU2 integration of immutable Uniform preparation and background source monitoring on a private Tidal Cove source copy. Invalid C# retains accepted pixels, valid edit and same-source forced refresh reapply without producer/consumer restart, then exact shared retirement. No long performance or old Console suite.';checks=$taskChecks}
function Save-WatchSummary{[IO.File]::WriteAllText((Join-Path $taskOutput 'summary.json'),($taskSummary|ConvertTo-Json -Depth 12)+"`n",[Text.UTF8Encoding]::new($false))}
function Check-Watch([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw $Name}}
function Read-Watch{try{if(Test-Path -LiteralPath $taskReportPath){return Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json}}catch{};return $null}
function Wait-Watch([scriptblock]$Condition,[string]$Name){
    $taskWatch=[Diagnostics.Stopwatch]::StartNew()
    while($taskWatch.Elapsed.TotalSeconds-lt90){$taskData=Read-Watch;if($taskData-and$taskData.status-eq'failed'){throw $taskData.failure};if($taskData-and(& $Condition $taskData)){Check-Watch $Name $true;return $taskData};if($taskProcess.HasExited){throw ('Host exited: '+$Name)};Start-Sleep -Milliseconds 50}
    throw ('Timeout: '+$Name)
}
function Capture-Watch{
    $taskBefore=Read-Watch;[IO.File]::WriteAllText((Join-Path $taskRun 'capture.request'),'capture')
    $taskCaptured=Wait-Watch {param($r)$r.frames-gt$taskBefore.frames-and$r.capturePath-ne$taskBefore.capturePath} 'requested-capture'
    return (Get-FileHash -LiteralPath $taskCaptured.capturePath).Hash
}
$taskStart=[Diagnostics.ProcessStartInfo]::new($taskDotnet);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskRoot;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
foreach($taskArgument in @($taskLive,'graphics-showcase','--engine-root',$taskRoot,'--shaders',$taskShaders,'--watch','--live-source',(Join-Path $taskSource 'live-source.json'),'--output',$taskRun,'--fixed-time','0','--save-pipeline','false')){$taskStart.ArgumentList.Add($taskArgument)}
foreach($taskPair in @(@('ENGINE_SHOWCASE_RENDER_THREAD','1'),@('ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT','2'),@('ENGINE_SHOWCASE_PIPELINED_PRESENT','1'),@('ENGINE_RENDER_CPU_JOBS','0'),@('ENGINE_RENDER_LEGACY_UNIFORM_PREPARATION','0'),@('ENGINE_SHOWCASE_LEGACY_SOURCE_POLL','0'),@('ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES','0'),@('ENGINE_RENDER_LEGACY_GPU_UPLOAD_SNAPSHOTS','0'),@('ENGINE_RENDER_LEGACY_FRAME_RELAY','0'),@('ENGINE_RENDER_LEGACY_OWNED_MESH_COPIES','0'))){$taskStart.Environment[$taskPair[0]]=$taskPair[1]}
foreach($taskVariable in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_SHOWCASE_FRAME_TIMINGS','ENGINE_RENDER_FRAME_TIMINGS','ENGINE_SHOWCASE_LEGACY_SCENE_INPUT')){[void]$taskStart.Environment.Remove($taskVariable)}
$taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart;$taskStarted=$false
try{
    Save-WatchSummary;[void]$taskProcess.Start();$taskStarted=$true;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync()
    $taskInitial=Wait-Watch {param($r)$r.revision-eq1-and$r.frames-ge8} 'initial-gpu-present'
    $taskBaseline=Capture-Watch
    [IO.File]::WriteAllText($taskScene,$taskOriginal+"`ninvalid C#")
    $taskRejected=Wait-Watch {param($r)$r.reloads.Count-ge2-and-not$r.reloads[-1].applied} 'background-invalid-edit-rejected'
    Check-Watch 'failed-edit-old-revision' ($taskRejected.revision-eq1-and@($taskRejected.reloads[-1].diagnostics|Where-Object{$_.line-gt0-and$_.file-eq$taskScene}).Count-gt0)
    Check-Watch 'failed-edit-old-pixels' ((Capture-Watch)-eq$taskBaseline)
    [IO.File]::WriteAllText($taskScene,$taskOriginal+"`n// background monitor accepted edit`n")
    $taskAccepted=Wait-Watch {param($r)$r.revision-eq2-and$r.reloads[-1].applied} 'background-valid-edit-applied'
    Check-Watch 'valid-edit-same-pixels' ((Capture-Watch)-eq$taskBaseline)
    [IO.File]::WriteAllText((Join-Path $taskRun 'reload.request'),'reload')
    $taskForced=Wait-Watch {param($r)$r.revision-eq3-and$r.reloads[-1].applied} 'forced-fresh-source-reload'
    Check-Watch 'same-source-forced' ($taskForced.reloads[-1].sourceSha256-eq$taskAccepted.reloads[-1].sourceSha256)
    Check-Watch 'same-processes' ($taskForced.producerPid-eq$taskInitial.producerPid-and$taskForced.consumerPid-eq$taskInitial.consumerPid)
    [IO.File]::WriteAllText((Join-Path $taskRun 'close.request'),'close')
    if(-not$taskProcess.WaitForExit(60000)){throw 'Focused Close timeout.'}
    $taskFinal=Read-Watch;Check-Watch 'closed' ($taskProcess.ExitCode-eq0-and$taskFinal.status-eq'closed'-and-not$taskFinal.failure-and-not$taskFinal.cleanupFailure)
    Check-Watch 'actual-policies' ($taskFinal.uniformPreparation.mode-eq'validated-packed'-and$taskFinal.sourceMonitor.mode-eq'background-events'-and-not$taskFinal.gpuProfilingEnabled)
    Check-Watch 'forced-request-completed' ($taskFinal.sourceMonitorAfterClose.requestedVersion-ge1-and$taskFinal.sourceMonitorAfterClose.completedVersion-ge$taskFinal.sourceMonitorAfterClose.requestedVersion)
    Check-Watch 'monitor-retirement' ($taskFinal.sourceMonitorAfterClose.closed-and-not$taskFinal.sourceMonitorAfterClose.running-and-not$taskFinal.sourceMonitorAfterClose.pending)
    Check-Watch 'normal-transfer-zero' ($taskFinal.present.imageReadbackBytes-eq0-and$taskFinal.present.cpuImageTransferBytes-eq0)
    $taskNative=@($taskFinal.discoveryTeardown)+@($taskFinal.producerTeardowns)
    Check-Watch 'native-retirement' (@($taskNative|Where-Object{$_.created-ne$_.destroyed-or$_.live-ne0-or$_.allocationBytes-ne0}).Count-eq0-and$taskFinal.consumerTeardown.created-eq$taskFinal.consumerTeardown.destroyed-and$taskFinal.consumerTeardown.live-eq0-and$taskFinal.consumerTeardown.allocationBytes-eq0)
    Check-Watch 'shared-retirement' (@($taskFinal.sharingTeardowns|Where-Object{$_.outstandingSlots-ne0-or$_.exportHandlesOpened-ne$_.exportHandlesClosed-or$_.processHandlesOpened-ne$_.processHandlesClosed}).Count-eq0-and$taskFinal.consumerTeardown.ntHandlesOpened-eq$taskFinal.consumerTeardown.ntHandlesClosed)
    Check-Watch 'owner-alc-retirement' ($taskFinal.renderThread.closed-and$taskFinal.liveRetiredContexts-eq0-and-not$taskFinal.producerRecoverySkipped)
    $taskSummary.report=$taskReportPath;$taskSummary.baselineCaptureSha256=$taskBaseline;$taskSummary.sourceMonitor=$taskFinal.sourceMonitorAfterClose;$taskSummary.uniformPreparation=$taskFinal.uniformPreparation;$taskSummary.status='passed';Save-WatchSummary;Write-Output ('passed '+(Join-Path $taskOutput 'summary.json'))
}catch{$taskSummary.status='failed';$taskSummary.failure=$_.Exception.ToString();Save-WatchSummary;throw}
finally{
    if($taskStarted){if(-not$taskProcess.HasExited){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)};foreach($taskLog in @(@('stdout',$taskOut),@('stderr',$taskError))){[IO.File]::WriteAllText((Join-Path $taskOutput ($taskLog[0]+'.log')),$taskLog[1].GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))}}
    $taskProcess.Dispose()
}
