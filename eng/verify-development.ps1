#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$Gpu, [switch]$UpdateLocks)

$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'Development evidence requires a new directory inside the workspace.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskConnections = [Collections.Generic.List[object]]::new()
$taskMeasurements = [Collections.Generic.List[object]]::new()
$taskCases = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'; $taskFailure = $null; $taskRevision = $null; $taskInitialSource = @(); $taskExecutionSource = @(); $taskFinalSource = @()
$taskGpuStatus = 'unverified'; $taskIntentionalLocks = @(); $taskObservationCount = 0
$taskRuntime = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw | ConvertFrom-Json).sdk.runtimeVersion

# These helpers inspect saved bytes only; they do not draw, run Simulation, or invoke native APIs.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Text.Json;
public static class DevelopmentEvidenceBytes {
    public static bool UniqueJson(JsonElement value) {
        if (value.ValueKind == JsonValueKind.Object) {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || !UniqueJson(property.Value)) return false;
        } else if (value.ValueKind == JsonValueKind.Array) {
            foreach (var item in value.EnumerateArray())
                if (!UniqueJson(item)) return false;
        }
        return true;
    }
    public static bool Planes(byte[] depth, byte[] ids, uint[] objects) {
        if (depth.Length != ids.Length || depth.Length % 4 != 0) return false;
        var valid = new HashSet<uint>(objects);
        if (valid.Count != objects.Length || valid.Contains(0)) return false;
        for (int i=0; i<depth.Length; i+=4) {
            float value=BitConverter.ToSingle(depth,i); uint id=BitConverter.ToUInt32(ids,i);
            if (!float.IsFinite(value) || value<0 || value>1 || (id!=0 && !valid.Contains(id))) return false;
        }
        return true;
    }
    public static long[] Screenshot(byte[] bmp, byte[] rgba) {
        if(bmp.Length != 54+1400*900*4 || bmp[0]!=66 || bmp[1]!=77 ||
           BitConverter.ToInt32(bmp,10)!=54 || BitConverter.ToInt32(bmp,18)!=1400 ||
           BitConverter.ToInt32(bmp,22)!=-900 || BitConverter.ToInt16(bmp,28)!=32 || rgba.Length!=256*256*4)
            throw new ArgumentException("Actual BMP/plane dimensions do not match.");
        long compared=0,matching=0,nonzero=0;var colors=new HashSet<int>();
        for(int y=0;y<900;y++)for(int x=0;x<1400;x++){
            int q=54+(y*1400+x)*4;int rgb=bmp[q]|bmp[q+1]<<8|bmp[q+2]<<16;
            if(rgb!=0)nonzero++;
            if(x>=10&&x<522&&y>=100&&y<612){int p=(((y-100)/2)*256+(x-10)/2)*4;compared++;
                if(bmp[q]==rgba[p+2]&&bmp[q+1]==rgba[p+1]&&bmp[q+2]==rgba[p])matching++;}
            if(x>=550&&x<1375&&y>=465&&y<875)colors.Add(rgb);
        }
        return new[]{compared,matching,nonzero,(long)colors.Count};
    }
}
'@

function Get-DevHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Get-DevBytesHash([byte[]]$Bytes) { [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant() }
function Get-DevTextHash([string]$Text) { Get-DevBytesHash $taskUtf8.GetBytes($Text) }
function Write-DevJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 100) + "`n", $taskUtf8) }
function Assert-Dev([bool]$Passed, [string]$Message) { if (-not $Passed) { throw ('Development evidence mismatch: ' + $Message) } }
function Confirm-Dev([string]$Name, [bool]$Passed, $Observed) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed; observed = $Observed })
    Assert-Dev $Passed $Name
}
function Read-DevJson([string]$Path, [int]$MaximumBytes = 134217728) {
    [byte[]]$taskBytes = [IO.File]::ReadAllBytes($Path)
    Assert-Dev ($taskBytes.Length -le $MaximumBytes) ('JSON bounds ' + $Path)
    $taskText = $taskUtf8.GetString($taskBytes)
    $taskDocument = [Text.Json.JsonDocument]::Parse($taskText)
    try { Assert-Dev ([DevelopmentEvidenceBytes]::UniqueJson($taskDocument.RootElement)) ('duplicate JSON property in ' + $Path) } finally { $taskDocument.Dispose() }
    ConvertFrom-Json -InputObject $taskText -Depth 100
}
function Get-DevRaw([string]$Json, [string[]]$Properties) {
    $taskDocument = [Text.Json.JsonDocument]::Parse($Json)
    try { $taskElement = $taskDocument.RootElement; foreach ($taskProperty in $Properties) { $taskElement = $taskElement.GetProperty($taskProperty) }; $taskElement.GetRawText() } finally { $taskDocument.Dispose() }
}
function Get-DevSourceSnapshot([string]$Root = $taskRoot) {
    $taskFiles = [Collections.Generic.List[string]]::new()
    foreach ($taskDirectory in @('src', 'eng', 'assets', 'tests', 'spec', 'third_party')) {
        $taskFolder = Join-Path $Root $taskDirectory
        if (Test-Path -LiteralPath $taskFolder) { foreach ($taskFile in Get-ChildItem -LiteralPath $taskFolder -File -Recurse) { if ($taskFile.FullName -notmatch '[\\/](bin|obj|\.git|\.cache|artifacts)[\\/]') { $taskFiles.Add($taskFile.FullName) } } }
    }
    foreach ($taskName in @('Directory.Build.props', 'Directory.Build.targets', 'global.json', 'NuGet.Config', 'LLMGameEngine.slnx', '.gitattributes', '.github/workflows/windows-core.yml')) { $taskPath = Join-Path $Root $taskName; if (Test-Path -LiteralPath $taskPath) { $taskFiles.Add($taskPath) } }
    [string[]]$taskSorted = $taskFiles.ToArray(); [Array]::Sort($taskSorted, [StringComparer]::Ordinal)
    @(foreach ($taskPath in $taskSorted) { [ordered]@{ path = [IO.Path]::GetRelativePath($Root, $taskPath).Replace('\', '/'); sha256 = Get-DevHash $taskPath; bytes = (Get-Item -LiteralPath $taskPath).Length } })
}
function Get-DevSourceChanges($Before, $After) {
    $taskOld = @{}; $taskNew = @{}
    foreach ($taskFile in $Before) { $taskOld[$taskFile.path] = $taskFile }; foreach ($taskFile in $After) { $taskNew[$taskFile.path] = $taskFile }
    [string[]]$taskNames = @($taskOld.Keys + $taskNew.Keys | Sort-Object -Unique); [Array]::Sort($taskNames, [StringComparer]::Ordinal)
    @(foreach ($taskName in $taskNames) { $taskA = $taskOld[$taskName]; $taskB = $taskNew[$taskName]; if ($null -eq $taskA -or $null -eq $taskB -or $taskA.sha256 -cne $taskB.sha256 -or $taskA.bytes -ne $taskB.bytes) { [ordered]@{ path = $taskName; before = $taskA; after = $taskB } } })
}
function Invoke-Dev([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$TimeoutSeconds = 2700) {
    Write-Host ('Running development ' + $Name)
    $taskStartInfo = [Diagnostics.ProcessStartInfo]::new(); $taskStartInfo.FileName = $Executable; $taskStartInfo.WorkingDirectory = $taskRoot
    $taskStartInfo.UseShellExecute = $false; $taskStartInfo.CreateNoWindow = $true; $taskStartInfo.RedirectStandardOutput = $true; $taskStartInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskStartInfo.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskStartInfo
    $taskStarted = [Diagnostics.Stopwatch]::GetTimestamp(); $taskStartUtc = [DateTimeOffset]::UtcNow.ToString('o'); $taskExit = $null; $taskTimedOut = $false; $taskPid = $null
    try {
        Assert-Dev ($taskProcess.Start()) ('cannot start ' + $Name); $taskPid = $taskProcess.Id
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) { $taskTimedOut = $true; $taskProcess.Kill($true); $taskProcess.WaitForExit() }
        $taskExit = $taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stdout.log')), $taskStdout.GetAwaiter().GetResult(), $taskUtf8)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $taskStderr.GetAwaiter().GetResult(), $taskUtf8)
    } finally {
        $taskCompleted = [Diagnostics.Stopwatch]::GetTimestamp(); $taskProcess.Dispose()
        $taskCommands.Add([ordered]@{ name = $Name; executable = [IO.Path]::GetFullPath($Executable); executableSha256 = Get-DevHash $Executable; arguments = $Arguments; processId = $taskPid; started = $taskStarted; completed = $taskCompleted; frequency = [Diagnostics.Stopwatch]::Frequency; startedAtUtc = $taskStartUtc; completedAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); exitCode = $taskExit; timedOut = $taskTimedOut; passed = ($taskExit -eq 0 -and -not $taskTimedOut); stdout = ($Name + '.stdout.log'); stderr = ($Name + '.stderr.log') })
        Write-DevJson (Join-Path $taskOutput 'commands.json') $taskCommands.ToArray()
    }
    Assert-Dev ($taskExit -eq 0 -and -not $taskTimedOut) ($Name + ' failed; see saved stdout/stderr')
}
function Confirm-DevSuite([string]$Name, [string]$Path, [string]$CommandName, [string]$PidProperty = 'processId') {
    $taskReport = Read-DevJson $Path
    $taskCommand = @($taskCommands | Where-Object name -CEQ $CommandName)
    Confirm-Dev $Name ($taskReport.status -ceq 'passed' -and @($taskReport.checks).Count -gt 0 -and @($taskReport.checks | Where-Object { -not $_.passed }).Count -eq 0 -and $taskCommand.Count -eq 1 -and $taskReport.$PidProperty -eq $taskCommand[0].processId) @{ path = [IO.Path]::GetRelativePath($taskOutput, $Path); sha256 = Get-DevHash $Path; checks = @($taskReport.checks).Count; actualPid = $taskCommand[0].processId }
    $taskReport
}
function Confirm-DevBuildFiles($Identity, [string]$Directory, [string]$Runtime, [string]$HostPath, [int]$ObservedProcessId) {
    Assert-Dev ($Identity.runtime -ceq $Runtime -and $Identity.processId -eq $ObservedProcessId -and $Identity.architecture -ceq 'X64' -and $Identity.framework -ceq ('.NET ' + $taskRuntime)) 'runtime/architecture/framework/PID'
    Assert-Dev ([string]::Equals($Identity.hostPath, $HostPath, [StringComparison]::OrdinalIgnoreCase) -and $Identity.hostSha256 -ceq (Get-DevHash $HostPath)) 'actual runtime host SHA'
    [string[]]$taskExpected = @(Get-ChildItem -LiteralPath $Directory -File | Where-Object { $_.Extension -in @('.exe', '.dll', '.json') } | ForEach-Object Name); [Array]::Sort($taskExpected, [StringComparer]::Ordinal)
    Assert-Dev (($taskExpected -join "`n") -ceq (@($Identity.applicationFiles | ForEach-Object path) -join "`n")) 'complete actual application file set'
    foreach ($taskFile in $Identity.applicationFiles) { $taskPath = Join-Path $Directory $taskFile.path; Assert-Dev ($taskFile.path -ceq [IO.Path]::GetFileName($taskFile.path) -and $taskFile.sha256 -ceq (Get-DevHash $taskPath) -and $taskFile.bytes -eq (Get-Item -LiteralPath $taskPath).Length) ('actual app file ' + $taskFile.path) }
    Assert-Dev ($Identity.buildHash -ceq (Get-DevTextHash ((@($Identity.applicationFiles | ForEach-Object { $_.path + '=' + $_.sha256 })) -join "`n"))) 'actual disk BuildHash'
}
function Confirm-DevSnapshot($Reply) {
    Assert-Dev ($Reply.schemaVersion -eq 1 -and $Reply.snapshot.schemaVersion -eq 1 -and $Reply.snapshot.state.schemaVersion -eq 1 -and $Reply.snapshot.state.contractId -ceq 'p6-gravity-gate-development-v1') 'snapshot schema/contract'
    $taskCanonical = [string]$Reply.canonicalState
    Assert-Dev ($Reply.stateSha256 -ceq (Get-DevTextHash $taskCanonical) -and $Reply.snapshot.stateSha256 -ceq $Reply.stateSha256) 'canonical FullState SHA'
    $taskBare = '{"schemaVersion":1,"state":' + $taskCanonical + ',"stateSha256":"' + $Reply.stateSha256 + '","contentSha256":""}'
    Assert-Dev ($Reply.snapshot.contentSha256 -ceq (Get-DevTextHash $taskBare)) 'whole snapshot content SHA'
    $taskParsed = ConvertFrom-Json -InputObject $taskCanonical -Depth 100
    Assert-Dev (($taskParsed | ConvertTo-Json -Depth 100 -Compress) -ceq ($Reply.snapshot.state | ConvertTo-Json -Depth 100 -Compress)) 'canonical and persisted State complete equality'
    $taskGameJson = Get-DevRaw $taskCanonical @('game'); $taskGameStateJson = Get-DevRaw $taskCanonical @('game', 'state')
    Assert-Dev ($Reply.snapshot.state.game.stateSha256 -ceq (Get-DevTextHash $taskGameStateJson)) 'embedded GameState SHA'
    $taskGameBare = $taskGameJson.Replace('"contentSha256":"' + $Reply.snapshot.state.game.contentSha256 + '"', '"contentSha256":""')
    Assert-Dev ($Reply.snapshot.state.game.contentSha256 -ceq (Get-DevTextHash $taskGameBare)) 'embedded whole GameSave content SHA'
    $taskState = $Reply.snapshot.state; Assert-Dev ($taskState.runMode -cin @('paused', 'playing', 'stopped') -and $taskState.codeEpoch -ge 1 -and $taskState.simEpoch -ge 1 -and $taskState.renderEpoch -ge 1 -and $taskState.dataRevision -ge 0) 'mode/epoch ranges'
    [byte[]]$taskGoalSource = [Convert]::FromBase64String($taskState.goal.sourceUtf8Base64)
    Assert-Dev ((Get-DevBytesHash $taskGoalSource) -ceq $taskState.goal.activeSourceSha256 -and $taskState.goal.activeCodeSha256 -ceq $taskState.goal.activeSourceSha256 -and $taskState.goal.goalThresholdRaw -cin @('12884901888', '17179869184')) 'active actual goal source/threshold identity'
    $taskGoalText = $taskUtf8.GetString($taskGoalSource)
    Assert-Dev ($taskGoalText.Contains('stateRaw >= ' + $taskState.goal.goalThresholdRaw + 'L ? 1L : 0L', [StringComparison]::Ordinal)) 'goal threshold actual Source body'
    $taskVisualJson = Get-DevRaw $taskCanonical @('visual'); $taskVisualBare = $taskVisualJson.Replace('"manifestSha256":"' + $taskState.visual.manifestSha256 + '"', '"manifestSha256":""')
    Assert-Dev ((Get-DevTextHash $taskVisualBare) -ceq $taskState.visual.manifestSha256) 'logical visual manifest SHA'
    foreach ($taskAsset in $taskState.visual.assets) { [byte[]]$taskPayload = [Convert]::FromBase64String($taskAsset.payloadBase64); Assert-Dev ($taskAsset.logicalBytes -eq $taskPayload.Length -and $taskAsset.cookedSha256 -ceq (Get-DevBytesHash $taskPayload)) 'logical asset complete opaque payload SHA/size' }
    $taskBranches = @($taskState.branches); Assert-Dev ($taskBranches.Count -gt 0 -and @($taskBranches | Where-Object id -CEQ $taskState.branchId).Count -eq 1) 'active replay branch'
    $taskOrdinal = 0; foreach ($taskRecord in $taskState.commandJournal) { $taskOrdinal++; Assert-Dev ($taskRecord.ordinal -eq $taskOrdinal) 'contiguous command journal' }
    [ordered]@{ game = $taskGameJson; gameState = $taskGameStateJson }
}
function Confirm-DevFrame($Reply, $Raw) {
    if (-not $Gpu) { Assert-Dev ($null -eq $Reply.frame -and -not $Reply.capabilities.actualGpuFrame -and -not $Reply.capabilities.assetReload) 'CPU does not claim HWND/GPU/asset exchange'; return }
    $taskFrame = $Reply.frame; $taskKey = $taskFrame.key; $taskState = $Reply.snapshot.state
    Assert-Dev ($Reply.capabilities.actualGpuFrame -and $Reply.capabilities.assetReload -and $null -ne $taskFrame -and $taskFrame.width -eq 256 -and $taskFrame.height -eq 256) 'real game GPU frame dimensions/capabilities'
    Assert-Dev ($taskKey.runId -ceq $Reply.runId -and $taskKey.runnerGeneration -eq $Reply.runnerGeneration -and $taskKey.processId -eq $Reply.processId -and $taskKey.requestSequence -le $Reply.sequence -and $taskKey.frameSequence -ge 1 -and $taskKey.tick -eq $taskState.game.state.tick -and $taskKey.fullStateSha256 -ceq $Reply.stateSha256 -and $taskKey.gameStateSha256 -ceq $taskState.game.stateSha256 -and $taskKey.buildHash -ceq $Reply.buildIdentity.buildHash -and $taskKey.activeCodeSha256 -ceq $taskState.goal.activeCodeSha256 -and $taskKey.codeEpoch -eq $taskState.codeEpoch -and $taskKey.simEpoch -eq $taskState.simEpoch -and $taskKey.renderEpoch -eq $taskState.renderEpoch -and $taskKey.visualManifestSha256 -ceq $taskState.visual.manifestSha256) 'accepted FrameKey joins complete runtime State'
    Assert-Dev ($taskFrame.canonicalFullState -ceq $Reply.canonicalState -and $taskFrame.canonicalGameState -ceq $Raw.gameState) 'real Frame canonical full/game binding'
    foreach ($taskPlane in @(@('colorRgbaBase64', 'colorSha256'), @('depthFloat32LittleEndianBase64', 'depthSha256'), @('objectIdsUInt32LittleEndianBase64', 'objectIdsSha256'))) {
        [byte[]]$taskPlaneBytes = [Convert]::FromBase64String($taskFrame.($taskPlane[0])); Assert-Dev ($taskPlaneBytes.Length -eq 262144 -and (Get-DevBytesHash $taskPlaneBytes) -ceq $taskKey.($taskPlane[1])) ('GPU plane ' + $taskPlane[0])
    }
    Assert-Dev (@($taskFrame.objects).Count -gt 0 -and @($taskFrame.passes).Count -gt 0) 'actual frame Inspector/Profiler packet'
    Assert-Dev ([DevelopmentEvidenceBytes]::Planes([Convert]::FromBase64String($taskFrame.depthFloat32LittleEndianBase64), [Convert]::FromBase64String($taskFrame.objectIdsUInt32LittleEndianBase64), [uint[]]@($taskFrame.objects | ForEach-Object objectId))) 'finite D32 and actual ObjectId membership'
    foreach ($taskObject in $taskFrame.objects) {
        Assert-Dev ($taskObject.sourceLine -gt 0 -and $taskObject.sourceSha256 -ceq (Get-DevHash $taskObject.sourcePath) -and ([string]$taskObject.sourceSnippet).Length -gt 0) 'actual source/span SHA'
        $taskLines = [IO.File]::ReadAllText($taskObject.sourcePath, $taskUtf8).Replace("`r`n", "`n").Split("`n"); $taskSnippet = @($taskLines | Select-Object -Skip ($taskObject.sourceLine - 1) -First 5) -join "`n"
        Assert-Dev ($taskObject.sourceLine -le $taskLines.Length -and $taskSnippet -ceq $taskObject.sourceSnippet) 'actual five-line source snippet at declared line'
        $taskProvenance = ConvertFrom-Json -InputObject $taskObject.fieldProvenanceJson -Depth 100; Assert-Dev ($taskProvenance.snapshotSha256 -ceq $taskKey.fullStateSha256) 'Inspector field provenance bound to accepted full State'
    }
}
function Confirm-DevTransition($Before, $After, $Request, $BeforeRaw, $AfterRaw) {
    $taskOld = $Before.snapshot.state; $taskNew = $After.snapshot.state; $taskAction = $Request.action
    Assert-Dev ($After.buildIdentity.buildHash -ceq $Before.buildIdentity.buildHash -and $After.processId -eq $Before.processId -and $After.sourceIdentity.goalCompiledSourceSha256 -ceq $Before.sourceIdentity.goalCompiledSourceSha256) 'same Runner retains disk Build/compiled identity'
    if ($After.status -ceq 'rejected') {
        Assert-Dev ($After.canonicalState -ceq $Before.canonicalState -and $After.snapshot.contentSha256 -ceq $Before.snapshot.contentSha256) 'rejected candidate preserves whole persisted runtime'
        if ($Gpu) { Assert-Dev (($After.frame | ConvertTo-Json -Depth 100 -Compress) -ceq ($Before.frame | ConvertTo-Json -Depth 100 -Compress)) 'rejected candidate retains exact accepted frame/key/planes' }
        return
    }
    Assert-Dev ($After.status -ceq 'ok') 'accepted request status'
    $taskChanged = $After.stateSha256 -cne $Before.stateSha256
    Assert-Dev (@($taskNew.commandJournal).Count -eq (@($taskOld.commandJournal).Count + [int]$taskChanged)) 'one command record per accepted mutation'
    if ($Gpu -and $taskChanged) { Assert-Dev ($After.frame.key.frameSequence -eq $Before.frame.key.frameSequence + 1 -and $After.frame.key.requestSequence -eq $Request.sequence) 'new accepted actual capture for full State change' }
    if ($taskAction -ceq 'method' -and $taskChanged) {
        Assert-Dev ($BeforeRaw.game -ceq $AfterRaw.game -and $taskNew.codeEpoch -eq $taskOld.codeEpoch + 1 -and $taskNew.simEpoch -eq $taskOld.simEpoch + 1 -and $taskNew.renderEpoch -eq $taskOld.renderEpoch -and $taskNew.dataRevision -eq $taskOld.dataRevision -and @($taskNew.branches).Count -eq @($taskOld.branches).Count + 1 -and $After.codeUpdate.applied -and $After.codeUpdate.moduleVersionId.Length -gt 0 -and $After.codeUpdate.generation -ge 1) 'actual supported method delta holds GameSave and creates code branch'
    } elseif ($taskAction -ceq 'asset' -and $taskChanged) {
        Assert-Dev ($BeforeRaw.game -ceq $AfterRaw.game -and $taskNew.codeEpoch -eq $taskOld.codeEpoch -and $taskNew.simEpoch -eq $taskOld.simEpoch -and $taskNew.renderEpoch -eq $taskOld.renderEpoch + 1 -and $taskNew.dataRevision -eq $taskOld.dataRevision -and $taskNew.branchId -ceq $taskOld.branchId -and $After.assetUpdate.applied) 'actual asset exchange changes Render only'
    } elseif ($taskAction -ceq 'reset' -and $taskChanged) {
        Assert-Dev ($taskNew.game.state.tick -eq 0 -and $taskNew.game.state.inputCursor -eq 0 -and $taskNew.game.state.inputSequence -eq 0 -and $taskNew.game.state.uiSequence -eq 0 -and $taskNew.game.state.phase -ceq 'title' -and $taskNew.game.state.heldDriveRaw -ceq '0' -and @($taskNew.game.pending).Count -eq 0 -and @($taskNew.pendingData).Count -eq 0 -and $taskNew.codeEpoch -eq $taskOld.codeEpoch -and $taskNew.simEpoch -eq $taskOld.simEpoch -and $taskNew.renderEpoch -eq $taskOld.renderEpoch -and $taskNew.dataRevision -eq $taskOld.dataRevision + 1 -and @($taskNew.branches).Count -eq @($taskOld.branches).Count + 1) 'explicit Reset clears buffers/defaults and preserves epochs/history'
        Assert-Dev ((Get-DevRaw $Before.canonicalState @('game', 'inputTape')) -ceq (Get-DevRaw $After.canonicalState @('game', 'inputTape')) -and (Get-DevRaw $Before.canonicalState @('editedScene')) -ceq (Get-DevRaw $After.canonicalState @('editedScene')) -and (Get-DevRaw $After.canonicalState @('runtimeScene')) -ceq (Get-DevRaw $After.canonicalState @('editedScene'))) 'Reset retains tape/authoring Scene and restores authoring runtime'
    } else {
        Assert-Dev ($taskNew.codeEpoch -eq $taskOld.codeEpoch -and $taskNew.simEpoch -eq $taskOld.simEpoch -and $taskNew.renderEpoch -eq $taskOld.renderEpoch -and $taskNew.branchId -ceq $taskOld.branchId) 'ordinary controls preserve code/sim/render epochs and branch'
        if ($taskAction -cin @('step', 'tick')) { Assert-Dev ($taskNew.game.state.tick -eq $taskOld.game.state.tick + 1 -and $taskNew.game.state.inputCursor -eq $taskOld.game.state.inputCursor + 1 -and $taskNew.runMode -ceq $taskOld.runMode) 'one fixed input/Physics tick in explicit mode' }
        elseif ($taskAction -ceq 'pause') { Assert-Dev ($BeforeRaw.game -ceq $AfterRaw.game -and $taskNew.runMode -ceq 'paused') 'Pause preserves complete physical GameSave' }
        elseif ($taskAction -ceq 'applyData') { Assert-Dev ($taskNew.game.state.tick -eq $taskOld.game.state.tick -and $taskNew.game.state.inputCursor -eq $taskOld.game.state.inputCursor -and $taskNew.game.state.body.position.xRaw -ceq $taskOld.game.state.body.position.xRaw) 'quiescent Data boundary does not integrate Physics/input' }
    }
    if (@($After.transactions).Count -gt 0) {
        Assert-Dev ($taskNew.dataRevision -eq $taskOld.dataRevision + @($After.transactions).Count -and @($taskNew.dataJournal).Count -eq @($taskOld.dataJournal).Count + @($After.transactions).Count) 'accepted Data journal/revision count'
        foreach ($taskResult in $After.transactions) { Assert-Dev ($taskResult.applied -and $taskResult.appliedTick -eq $taskNew.game.state.tick -and $taskResult.afterRevision -eq $taskResult.beforeRevision + 1 -and @($taskResult.changes).Count -gt 0) 'Data applied at exact accepted quiescent/advanced Tick' }
    }
}

function Confirm-DevBuildReceipt($Build) {
    Assert-Dev ($Build.frequency -gt 0 -and $Build.completed -ge $Build.started) 'raw actual build timing'
    $taskStage = Split-Path $Build.project -Parent
    [string[]]$taskNames = @($Build.sourceFiles | ForEach-Object path); $taskSorted = $taskNames.Clone(); [Array]::Sort($taskSorted, [StringComparer]::Ordinal)
    Assert-Dev (($taskNames -join "`n") -ceq ($taskSorted -join "`n")) 'Build Source inventory ordinal order'
    foreach ($taskFile in $Build.sourceFiles) {
        $taskPath = $(if ($taskFile.path.StartsWith('candidate/', [StringComparison]::Ordinal)) { Join-Path $taskStage $taskFile.path.Substring(10) } else { Join-Path $taskRoot $taskFile.path })
        Assert-Dev ($taskFile.sha256 -ceq (Get-DevHash $taskPath) -and $taskFile.bytes -eq (Get-Item -LiteralPath $taskPath).Length) ('Build actual Source bytes ' + $taskFile.path)
    }
    Assert-Dev ($Build.sourceScopeSha256 -ceq (Get-DevTextHash ((@($Build.sourceFiles | ForEach-Object { $_.path + '=' + $_.sha256 })) -join "`n")) -and $Build.goalSourceSha256 -ceq (Get-DevHash (Join-Path $taskStage 'GravityGateGoalRule.cs'))) 'complete actual source scope and compiled goal source'
    if ($Build.status -ceq 'passed') {
        Assert-Dev ($Build.restoreExitCode -eq 0 -and $Build.buildExitCode -eq 0 -and (Test-Path -LiteralPath $Build.runner)) 'successful actual restored/compiled Runner'
        $taskProducts = Split-Path $Build.runner -Parent; $taskManifestPath = Join-Path (Split-Path $taskProducts -Parent) 'products-manifest.json'; $taskProductsManifest = @(Read-DevJson $taskManifestPath)
        [string[]]$taskActualNames = @(Get-ChildItem -LiteralPath $taskProducts -File -Recurse | ForEach-Object { [IO.Path]::GetRelativePath($taskProducts, $_.FullName) }); [Array]::Sort($taskActualNames, [StringComparer]::Ordinal)
        [string[]]$taskDeclaredNames = @($taskProductsManifest | ForEach-Object path); [Array]::Sort($taskDeclaredNames, [StringComparer]::Ordinal)
        Assert-Dev (($taskActualNames -join "`n") -ceq ($taskDeclaredNames -join "`n")) 'candidate products complete file set'
        foreach ($taskFile in $taskProductsManifest) { $taskReal = Join-Path $taskProducts $taskFile.path; Assert-Dev ($taskFile.sha256 -ceq (Get-DevHash $taskReal) -and $taskFile.bytes -eq (Get-Item -LiteralPath $taskReal).Length) ('candidate product actual SHA/size ' + $taskFile.path) }
        Assert-Dev ((Get-DevHash (Join-Path $taskProducts 'Content/GravityGateGoalRule.cs')) -ceq $Build.goalSourceSha256) 'compiled goal and distributed Source same actual bytes'
    } else { Assert-Dev ($Build.status -ceq 'failed' -and ($Build.restoreExitCode -ne 0 -or $Build.buildExitCode -ne 0) -and ([string]$Build.diagnostic).Length -gt 0) 'failed actual build retains compiler diagnostic/nonzero exit' }
    $taskMeasurements.Add([ordered]@{ category = $(if ($Build.cacheHit) { 'unchanged-build-reuse' } else { 'changed-actual-build-publish' }); started = $Build.started; completed = $Build.completed; frequency = $Build.frequency; milliseconds = ($Build.completed - $Build.started) * 1000.0 / $Build.frequency; status = $Build.status; sourceScopeSha256 = $Build.sourceScopeSha256; project = $Build.project })
}
function Confirm-DevOperations([string]$Directory) {
    $taskIndexPath = Join-Path $Directory 'runner/operations/operation-observations.json'
    if (-not (Test-Path -LiteralPath $taskIndexPath)) { return 0 }
    $taskRecords = @(Read-DevJson $taskIndexPath); $taskOrdinal = 0
    foreach ($taskRecord in $taskRecords) {
        $taskOrdinal++; $taskPath = Join-Path (Split-Path $taskIndexPath -Parent) $taskRecord.file
        Assert-Dev ($taskRecord.ordinal -eq $taskOrdinal -and $taskRecord.file -ceq [IO.Path]::GetFileName($taskRecord.file) -and (Get-DevHash $taskPath) -ceq $taskRecord.sha256) 'per-operation raw inventory SHA/order'
        $taskOperation = Read-DevJson $taskPath
        Assert-Dev ($taskOperation.ordinal -eq $taskRecord.ordinal -and $taskOperation.request.action -ceq $taskRecord.action -and $taskOperation.reply.status -ceq $taskRecord.status -and $taskOperation.beforeSnapshot.stateSha256 -ceq $taskRecord.beforeStateSha256 -and $taskOperation.afterSnapshot.stateSha256 -ceq $taskRecord.afterStateSha256 -and $taskOperation.afterCanonicalState -ceq $taskOperation.reply.canonicalState -and (Get-DevTextHash $taskOperation.beforeCanonicalState) -ceq $taskRecord.beforeStateSha256 -and (Get-DevTextHash $taskOperation.afterCanonicalState) -ceq $taskRecord.afterStateSha256) 'raw operation joins request/reply/full before-after canonical State'
        $taskReplyPath = Join-Path $Directory ('reply-' + ([int]$taskOperation.request.sequence).ToString('D6') + '.json')
        if (Test-Path -LiteralPath $taskReplyPath) { $taskReply = Read-DevJson $taskReplyPath 4194305; Assert-Dev ($taskReply.canonicalState -ceq $taskOperation.reply.canonicalState -and $taskReply.snapshot.contentSha256 -ceq $taskOperation.reply.snapshot.contentSha256) 'Runner operation and Console accepted reply binding' }
    }
    $taskOrdinal
}
function Confirm-DevConsole([string]$CaseName, [string]$Directory, [string]$CommandName, [string]$Runtime) {
    $taskConsole = Confirm-DevSuite ($CaseName + '-actual-console-probe') (Join-Path $Directory 'report.json') $CommandName 'consoleProcessId'
    Assert-Dev ($taskConsole.runtime -ceq $Runtime -and $taskConsole.gpu -eq [bool]$Gpu) 'requested Console runtime/GPU route'
    foreach ($taskBuild in $taskConsole.builds) { Confirm-DevBuildReceipt $taskBuild }
    Assert-Dev (@($taskConsole.builds | Where-Object cacheHit).Count -gt 0 -and @($taskConsole.builds | Where-Object status -CEQ 'failed').Count -gt 0) 'verified reuse and actual failed build control'
    $taskRows = [Collections.Generic.List[object]]::new(); $taskTxRows = [Collections.Generic.List[object]]::new(); $taskAcceptedConnections = [Collections.Generic.List[object]]::new(); $taskRejectedStarts = 0
    $taskLaunchFiles = @(Get-ChildItem -LiteralPath $Directory -Filter launch.json -File -Recurse)
    foreach ($taskLaunchFile in $taskLaunchFiles) {
        $taskConnection = $taskLaunchFile.DirectoryName; $taskLaunch = Read-DevJson $taskLaunchFile.FullName
        Assert-Dev ($taskLaunch.processId -gt 0 -and $taskLaunch.processId -ne $taskConsole.consoleProcessId -and $taskLaunch.runnerGeneration -ge 1 -and $taskLaunch.launcherSha256 -ceq (Get-DevHash $taskLaunch.launcher)) 'actual separate child launch identity'
        $taskReadyObservationPath = Join-Path $taskConnection 'ready-observation.json'; $taskShutdownPath = Join-Path $taskConnection 'shutdown.json'
        Assert-Dev (Test-Path -LiteralPath $taskShutdownPath) 'actual child shutdown evidence retained'
        $taskShutdown = Read-DevJson $taskShutdownPath; Assert-Dev ($taskShutdown.processId -eq $taskLaunch.processId -and $taskShutdown.exited -and $taskShutdown.completed -ge $taskShutdown.started -and $taskShutdown.frequency -gt 0) 'OS-observed child exit/PID/timing'
        if (-not (Test-Path -LiteralPath $taskReadyObservationPath)) {
            Assert-Dev (Test-Path -LiteralPath (Join-Path $taskConnection 'startup-failure.log')) 'failed candidate ready preserves structured startup diagnostics'
            $taskRejectedStarts++; $taskConnections.Add([ordered]@{ case = $CaseName; directory = $taskConnection; status = 'rejected-before-ready'; processId = $taskLaunch.processId; launchSha256 = Get-DevHash $taskLaunchFile.FullName; shutdownSha256 = Get-DevHash $taskShutdownPath }); continue
        }
        $taskObserved = Read-DevJson $taskReadyObservationPath; Assert-Dev ($taskObserved.processId -eq $taskLaunch.processId -and -not $taskObserved.exited -and $taskObserved.completed -ge $taskObserved.started -and $taskObserved.frequency -gt 0) 'OS-observed Ready process/alive/timing'
        $taskReadyPath = Join-Path $taskConnection 'reply-000000.json'; $taskReady = Read-DevJson $taskReadyPath 4194305
        Assert-Dev ($taskReady.status -ceq 'ready' -and $taskReady.sequence -eq 0 -and $taskReady.processId -eq $taskLaunch.processId -and $taskReady.runId -ceq $taskLaunch.runId -and $taskReady.runnerGeneration -eq $taskLaunch.runnerGeneration -and $taskReady.sourceIdentity.sourceRevision -ceq $taskRevision -and $taskReady.sourceIdentity.sourceScopeSha256 -ceq $taskLaunch.sourceScopeSha256 -and $taskReady.sourceIdentity.goalCompiledSourceSha256 -ceq $taskLaunch.goalCompiledSourceSha256 -and $taskReady.buildIdentity.buildHash -ceq $taskLaunch.buildHash) 'Ready launch/Source/build binding'
        Confirm-DevBuildFiles $taskReady.buildIdentity (Split-Path $taskLaunch.runner -Parent) $Runtime $taskLaunch.launcher $taskLaunch.processId
        $taskBeforeRaw = Confirm-DevSnapshot $taskReady; Confirm-DevFrame $taskReady $taskBeforeRaw
        $taskAcceptedConnections.Add([ordered]@{ launch = $taskLaunch; ready = $taskReady; observation = $taskObserved; directory = $taskConnection })
        if ($null -ne $taskLaunch.snapshotPath) {
            $taskInputText = [IO.File]::ReadAllText($taskLaunch.snapshotPath, $taskUtf8).TrimEnd("`n", "`r")
            $taskReadyText = Get-DevRaw ([IO.File]::ReadAllText($taskReadyPath, $taskUtf8)) @('snapshot')
            if ($taskLaunch.restoreMode -ceq 'exact') { Assert-Dev ($taskReadyText -ceq $taskInputText) 'exact new-process restore entire snapshot original bytes' }
            else { Assert-Dev ((Get-DevRaw $taskInputText @('state', 'game')) -ceq $taskBeforeRaw.game) 'code-change new-process restore whole physical GameSave bytes' }
        }
        $taskExchangesPath = Join-Path $taskConnection 'exchanges.json'; $taskExchanges = $(if (Test-Path -LiteralPath $taskExchangesPath) { @(Read-DevJson $taskExchangesPath) } else { @() })
        $taskBefore = $taskReady; $taskSequence = 0
        foreach ($taskExchange in $taskExchanges) {
            $taskSequence++; Assert-Dev ($taskExchange.sequence -eq $taskSequence -and $taskExchange.started -le $taskExchange.completed -and $taskExchange.frequency -gt 0) 'sequential bounded IPC/raw exchange times'
            $taskRequestPath = Join-Path $taskConnection $taskExchange.requestFile; $taskReplyPath = Join-Path $taskConnection $taskExchange.replyFile
            foreach ($taskLineFile in @($taskRequestPath, $taskReplyPath)) { [byte[]]$taskLineBytes = [IO.File]::ReadAllBytes($taskLineFile); Assert-Dev ($taskLineBytes.Length -gt 1 -and $taskLineBytes.Length -le 4194305 -and $taskLineBytes[-1] -eq 10 -and $taskLineBytes[0] -ne 239) 'strict bounded UTF8 LF stdio original bytes' }
            $taskRequest = Read-DevJson $taskRequestPath 4194305; $taskAfter = Read-DevJson $taskReplyPath 4194305
            Assert-Dev ($taskRequest.schemaVersion -eq 1 -and $taskRequest.sequence -eq $taskSequence -and $taskRequest.action -ceq $taskExchange.action -and $taskRequest.runId -ceq $taskLaunch.runId -and $taskRequest.runnerGeneration -eq $taskLaunch.runnerGeneration -and $taskAfter.sequence -eq $taskSequence -and $taskAfter.runId -ceq $taskLaunch.runId -and $taskAfter.runnerGeneration -eq $taskLaunch.runnerGeneration -and $taskAfter.processId -eq $taskLaunch.processId -and $taskAfter.status -ceq $taskExchange.status -and $taskExchange.beforeStateSha256 -ceq $taskBefore.stateSha256 -and $taskExchange.afterStateSha256 -ceq $taskAfter.stateSha256) 'actual IPC envelope/request/reply/current accepted State join'
            Assert-Dev (($taskReady.buildIdentity | ConvertTo-Json -Depth 100 -Compress) -ceq ($taskAfter.buildIdentity | ConvertTo-Json -Depth 100 -Compress) -and ($taskReady.sourceIdentity | ConvertTo-Json -Depth 100 -Compress) -ceq ($taskAfter.sourceIdentity | ConvertTo-Json -Depth 100 -Compress)) 'every reply retains actual compiled disk identity'
            $taskAfterRaw = Confirm-DevSnapshot $taskAfter; Confirm-DevFrame $taskAfter $taskAfterRaw; Confirm-DevTransition $taskBefore $taskAfter $taskRequest $taskBeforeRaw $taskAfterRaw
            $taskGame = $taskAfter.snapshot.state.game.state; $taskState = $taskAfter.snapshot.state
            $taskRows.Add([ordered]@{ processId = $taskLaunch.processId; connection = [IO.Path]::GetRelativePath($Directory, $taskConnection); sequence = $taskSequence; action = $taskRequest.action; status = $taskAfter.status; replyFile = [IO.Path]::GetRelativePath($Directory, $taskReplyPath); replySha256 = Get-DevHash $taskReplyPath; stateSha256 = $taskAfter.stateSha256; snapshotContentSha256 = $taskAfter.snapshot.contentSha256; goalThresholdRaw = $taskState.goal.goalThresholdRaw; tick = $taskGame.tick; phase = $taskGame.phase; xRaw = $taskGame.body.position.xRaw; yRaw = $taskGame.body.position.yRaw; vxRaw = $taskGame.body.velocity.xRaw; inputCursor = $taskGame.inputCursor; inputSequence = $taskGame.inputSequence; heldDriveRaw = $taskGame.heldDriveRaw; pendingTicks = @($taskState.game.pending | ForEach-Object tick); codeEpoch = $taskState.codeEpoch; simEpoch = $taskState.simEpoch; renderEpoch = $taskState.renderEpoch; dataRevision = $taskState.dataRevision; branchId = $taskState.branchId })
            foreach ($taskTx in $taskAfter.transactions) { $taskTxRows.Add([ordered]@{ processId = $taskLaunch.processId; replyFile = [IO.Path]::GetRelativePath($Directory, $taskReplyPath); txId = $taskTx.txId; undoOf = $taskTx.undoOf; appliedTick = $taskTx.appliedTick; beforeRevision = $taskTx.beforeRevision; afterRevision = $taskTx.afterRevision; changes = $taskTx.changes }) }
            $taskCategory = $(if ($taskRequest.action -ceq 'method' -and $taskAfter.codeUpdate.applied -eq $true) { 'compile-apply' } elseif ($taskRequest.action -ceq 'asset' -and $taskAfter.assetUpdate.applied -eq $true) { 'GPU-upload-fence-draw' } elseif (@($taskAfter.transactions).Count -gt 0) { 'data-accepted-boundary' } else { 'control-stdio-capture' })
            $taskMeasurements.Add([ordered]@{ category = $taskCategory; case = $CaseName; runtime = $Runtime; processId = $taskLaunch.processId; action = $taskRequest.action; status = $taskAfter.status; started = $taskExchange.started; completed = $taskExchange.completed; frequency = $taskExchange.frequency; milliseconds = ($taskExchange.completed - $taskExchange.started) * 1000.0 / $taskExchange.frequency; replyFile = $taskReplyPath })
            $taskBefore = $taskAfter; $taskBeforeRaw = $taskAfterRaw; $script:taskObservationCount++
        }
        $taskOperations = Confirm-DevOperations $taskConnection
        Assert-Dev ($taskOperations -ge $taskExchanges.Count) 'all accepted/rejected operations preserve per-operation complete before/after evidence'
        $taskConnections.Add([ordered]@{ case = $CaseName; directory = $taskConnection; status = 'accepted'; processId = $taskLaunch.processId; runnerGeneration = $taskLaunch.runnerGeneration; buildHash = $taskLaunch.buildHash; sourceScopeSha256 = $taskLaunch.sourceScopeSha256; readyStateSha256 = $taskReady.stateSha256; finalStateSha256 = $taskBefore.stateSha256; exchanges = $taskExchanges.Count; operationFiles = $taskOperations; launchSha256 = Get-DevHash $taskLaunchFile.FullName; shutdownSha256 = Get-DevHash $taskShutdownPath })
    }
    Assert-Dev ($taskAcceptedConnections.Count -ge 4 -and $taskRejectedStarts -ge 1) 'multiple actual accepted Runner generations and candidate startup failure'
    foreach ($taskSwitch in $taskConsole.switches) {
        Assert-Dev ($taskSwitch.frequency -gt 0 -and $taskSwitch.completed -ge $taskSwitch.started) 'actual restore-switch timing'
        if ($taskSwitch.status -ceq 'passed') {
            # Windows may reuse an exited PID. Select the unique actual launch/Ready inside this switch's clock interval.
            $taskReadyMatches = @($taskAcceptedConnections | Where-Object { $_.launch.processId -eq $taskSwitch.newProcessId -and $_.observation.frequency -eq $taskSwitch.frequency -and $_.observation.started -ge $taskSwitch.started -and $_.observation.completed -le $taskSwitch.completed })
            Assert-Dev ($taskSwitch.oldProcessId -ne $taskSwitch.newProcessId -and $taskReadyMatches.Count -eq 1) 'unique actual new Runner launch/Ready inside accepted process switch'
            $taskNewReady = $taskReadyMatches[0].ready
            Assert-Dev ($taskNewReady.snapshot.contentSha256 -ceq $taskSwitch.afterSnapshotSha256) 'switch actual Ready whole snapshot binding'
            if ($taskSwitch.mode -ceq 'exact') { Assert-Dev ($taskSwitch.beforeSnapshotSha256 -ceq $taskSwitch.afterSnapshotSha256) 'same logic switch entire snapshot content equality' }
        } else { Assert-Dev ($taskSwitch.status -ceq 'failed' -and $taskSwitch.beforeSnapshotSha256 -ceq $taskSwitch.afterSnapshotSha256 -and $taskSwitch.newProcessId -eq 0) 'failed build/restore preserves old accepted process pair' }
        $taskMeasurements.Add([ordered]@{ category = 'candidate-restore-switch'; case = $CaseName; runtime = $Runtime; status = $taskSwitch.status; mode = $taskSwitch.mode; oldProcessId = $taskSwitch.oldProcessId; newProcessId = $taskSwitch.newProcessId; started = $taskSwitch.started; completed = $taskSwitch.completed; frequency = $taskSwitch.frequency; milliseconds = ($taskSwitch.completed - $taskSwitch.started) * 1000.0 / $taskSwitch.frequency; scope = $(if ($taskSwitch.status -ceq 'passed') { 'successful build is timed separately; candidate launch/restore/frame validation and retirement' } else { 'failure path may include failed build; excluded from restore performance samples' }) })
    }
    $taskPairs = @(Read-DevJson (Join-Path $Directory 'paired-suffix.json')); Assert-Dev ($taskPairs.Count -eq 39) 'complete 50 Hz same-logic restored suffix65..103'
    $taskTick = 64; foreach ($taskPair in $taskPairs) { $taskTick++; Assert-Dev ($taskPair.tick -eq $taskTick -and $taskPair.oldProcessId -ne $taskPair.resumedProcessId -and $taskPair.oldSnapshot -ceq $taskPair.resumedSnapshot) 'actual paired PID whole snapshot suffix bytes' }
    foreach ($taskExpected in @(
        @{ tick = 65; raw = '202722457'; phase = 'playing' }
        @{ tick = 103; raw = '12970801235'; phase = 'playing' }
        @{ tick = 112; raw = '16063177687'; phase = 'playing' }
        @{ tick = 113; raw = '16406775071'; phase = 'playing' }
        @{ tick = 115; raw = '17093969839'; phase = 'playing' }
        @{ tick = 116; raw = '17437567223'; phase = 'goal' }
    )) {
        $taskFound = @($taskRows | Where-Object { $_.goalThresholdRaw -ceq '17179869184' -and $_.tick -eq $taskExpected.tick -and $_.xRaw -ceq $taskExpected.raw -and $_.phase -ceq $taskExpected.phase })
        Confirm-Dev ($CaseName + '-50hz-goal4-raw-' + $taskExpected.tick) ($taskFound.Count -gt 0) @{ observations = $taskFound.Count; tick = $taskExpected.tick; xRaw = $taskExpected.raw; phase = $taskExpected.phase }
    }
    Confirm-Dev ($CaseName + '-old-rule103-and-new-release116') (
        @($taskRows | Where-Object { $_.goalThresholdRaw -ceq '12884901888' -and $_.tick -eq 103 -and $_.phase -ceq 'goal' -and $_.inputSequence -eq 2 -and $_.heldDriveRaw -ceq '4294967296' -and $_.pendingTicks.Count -eq 0 }).Count -gt 0 -and
        @($taskRows | Where-Object { $_.goalThresholdRaw -ceq '17179869184' -and $_.tick -eq 112 -and $_.pendingTicks.Count -eq 1 -and $_.pendingTicks[0] -eq 113 }).Count -gt 0 -and
        @($taskRows | Where-Object { $_.goalThresholdRaw -ceq '17179869184' -and $_.tick -eq 116 -and $_.phase -ceq 'goal' -and $_.inputCursor -eq 116 -and $_.inputSequence -eq 3 -and $_.heldDriveRaw -ceq '0' -and $_.pendingTicks.Count -eq 0 }).Count -gt 0
    ) '50 Hz compiled rules stop at 103 and 116, on opposite sides of release113.'
    Confirm-Dev ($CaseName + '-frozen-data33-inverse41') (@($taskTxRows | Where-Object { $_.txId -ceq '66000000-0000-4000-8000-000000000001' -and $_.appliedTick -eq 33 -and $_.beforeRevision -eq 0 -and $_.afterRevision -eq 1 }).Count -eq 1 -and @($taskTxRows | Where-Object { $_.txId -ceq '6d77dee8-77cb-8e1b-aba7-c15e27099cca' -and $_.undoOf -ceq '66000000-0000-4000-8000-000000000001' -and $_.appliedTick -eq 41 -and $_.afterRevision -eq 2 }).Count -eq 1) 'Typed gate transaction and independently frozen deterministic inverse ID applied at actual fixed boundaries.'
    Confirm-Dev ($CaseName + '-50hz-disabled65-and-goal120') (@($taskRows | Where-Object { $_.tick -eq 65 -and $_.xRaw -ceq '-2133739753' -and $_.vxRaw -ceq '687194768' }).Count -gt 0 -and @($taskRows | Where-Object { $_.tick -eq 120 -and $_.phase -ceq 'goal' -and $_.xRaw -ceq '12970801232' }).Count -gt 0) 'Actual disabled collider physical suffix, retaining old rule3.'
    Write-DevJson (Join-Path $Directory 'outer-state-observations.json') $taskRows.ToArray()
    Write-DevJson (Join-Path $Directory 'outer-data-observations.json') $taskTxRows.ToArray()
    if ($Gpu) {
        Assert-Dev (@($taskConsole.captures).Count -gt 0) 'actual native Console Capture button evidence'
        foreach ($taskCaptureDirectory in $taskConsole.captures) {
            $taskCaptureReply = Read-DevJson (Join-Path $taskCaptureDirectory 'reply.json') 4194305; $taskCaptureRaw = Confirm-DevSnapshot $taskCaptureReply; Confirm-DevFrame $taskCaptureReply $taskCaptureRaw
            foreach ($taskPlane in @(@('color.rgba', 'colorRgbaBase64'), @('depth.f32', 'depthFloat32LittleEndianBase64'), @('object-ids.u32', 'objectIdsUInt32LittleEndianBase64'))) { Assert-Dev ((Get-DevHash (Join-Path $taskCaptureDirectory $taskPlane[0])) -ceq (Get-DevBytesHash ([Convert]::FromBase64String($taskCaptureReply.frame.($taskPlane[1]))))) 'cached Capture actual raw attachment bytes' }
            $taskBmp = Join-Path $taskCaptureDirectory 'console.bmp'
            if (Test-Path -LiteralPath $taskBmp) { $taskPixelCounts = [DevelopmentEvidenceBytes]::Screenshot([IO.File]::ReadAllBytes($taskBmp), [Convert]::FromBase64String($taskCaptureReply.frame.colorRgbaBase64)); Confirm-Dev ($CaseName + '-actual-hwnd-gdi-capture-' + (Split-Path $taskCaptureDirectory -Leaf)) ($taskPixelCounts[0] -eq 262144 -and $taskPixelCounts[1] -eq 262144 -and $taskPixelCounts[2] -gt 262144 -and $taskPixelCounts[3] -gt 1) @{ screenshotSha256 = Get-DevHash $taskBmp; comparedGpuPixels = $taskPixelCounts[0]; matchingGpuPixels = $taskPixelCounts[1]; nonzeroRgbPixels = $taskPixelCounts[2]; sourceEditorDistinctColors = $taskPixelCounts[3]; alphaPolicy = 'BI_RGB: RGB only' } }
        }
    }
    $taskCases.Add([ordered]@{ name = $CaseName; runtime = $Runtime; gpu = [bool]$Gpu; report = Join-Path $Directory 'report.json'; reportSha256 = Get-DevHash (Join-Path $Directory 'report.json'); acceptedConnections = $taskAcceptedConnections.Count; rejectedStarts = $taskRejectedStarts; operations = $taskRows.Count; builds = @($taskConsole.builds).Count; switches = @($taskConsole.switches).Count; pairedSuffixRows = $taskPairs.Count })
}

function Get-DevTreeSnapshot([string]$Root) {
    # A generated project is itself under artifacts; inspect relative paths to exclude only its build directories.
    [string[]]$taskPaths = @(Get-ChildItem -LiteralPath $Root -File -Recurse | Where-Object { [IO.Path]::GetRelativePath($Root, $_.FullName) -notmatch '(^|[\\/])(bin|obj|\.git|\.cache|artifacts)([\\/]|$)' } | ForEach-Object FullName)
    [Array]::Sort($taskPaths, [StringComparer]::Ordinal)
    @(foreach ($taskPath in $taskPaths) { [ordered]@{ path = [IO.Path]::GetRelativePath($Root, $taskPath).Replace('\', '/'); sha256 = Get-DevHash $taskPath; bytes = (Get-Item -LiteralPath $taskPath).Length } })
}
function Write-DevPerformance {
    $taskBudgets = [ordered]@{ 'data-accepted-boundary' = 200; 'GPU-upload-fence-draw' = 2000; 'compile-apply' = 5000; 'candidate-restore-switch' = 15000 }
    $taskGroups = [Collections.Generic.List[object]]::new()
    $taskCaseLookup = @{}
    foreach ($taskCase in $taskCases) { $taskCaseLookup[$taskCase.name] = $taskCase.runtime }
    # Partial failed cases can still contain valid raw observations; retain their separate scope.
    foreach ($taskMeasurement in $taskMeasurements) { if ($taskMeasurement.case -and -not $taskCaseLookup.ContainsKey($taskMeasurement.case)) { $taskCaseLookup[$taskMeasurement.case] = $taskMeasurement.runtime } }
    [string[]]$taskCaseNames = @($taskCaseLookup.Keys); [Array]::Sort($taskCaseNames, [StringComparer]::Ordinal)
    foreach ($taskCaseName in $taskCaseNames) {
        $taskCaseRuntime = $taskCaseLookup[$taskCaseName]
        foreach ($taskCategory in $taskBudgets.Keys) {
            $taskRaw = @($taskMeasurements | Where-Object { $_.case -ceq $taskCaseName -and $_.category -ceq $taskCategory -and $_.status -cin @('ok', 'passed') })
            $taskSamples = @($taskRaw | Select-Object -Skip 20); $taskP50 = $null; $taskP95 = $null; $taskMax = $null; $taskBudgetStatus = 'unverified-insufficient-samples'; $taskUnavailable = 'This case does not contain 20 warmups plus 32 independent measured operations in this scope. No percentile/budget claim is made.'
            if ($taskCategory -ceq 'compile-apply' -and $taskCaseRuntime -ceq 'NativeAOT') {
                Assert-Dev ($taskRaw.Count -eq 0) 'NativeAOT cannot claim supported dynamic method update samples'
                $taskBudgetStatus = 'unsupported-runtime'; $taskUnavailable = 'NativeAOT uses actual rebuild/publish and has no supported dynamic method update samples.'
            } elseif ($taskCategory -ceq 'GPU-upload-fence-draw' -and -not $Gpu) {
                Assert-Dev ($taskRaw.Count -eq 0) 'CPU mode cannot claim actual GPU asset exchange samples'
                $taskBudgetStatus = 'unverified-gpu-not-requested'; $taskUnavailable = 'CPU mode omits native GPU upload/fence/draw; no Asset percentile or budget is certified.'
            } elseif ($taskSamples.Count -ge 32) {
                [double[]]$taskSorted = @($taskSamples | ForEach-Object milliseconds); [Array]::Sort($taskSorted)
                $taskP50 = $taskSorted[[int][Math]::Ceiling($taskSorted.Length * .50) - 1]; $taskP95 = $taskSorted[[int][Math]::Ceiling($taskSorted.Length * .95) - 1]; $taskMax = $taskSorted[-1]
                $taskBudgetStatus = $(if ($taskP95 -le $taskBudgets[$taskCategory]) { 'passed' } else { 'missed' }); $taskUnavailable = $null
            }
            $taskGroups.Add([ordered]@{ case = $taskCaseName; runtime = $taskCaseRuntime; gpuRequested = [bool]$Gpu; category = $taskCategory; rawAcceptedSamples = $taskRaw.Count; warmupExcluded = [Math]::Min(20, $taskRaw.Count); measuredSamples = $taskSamples.Count; minimumMeasuredSamples = 32; p50Milliseconds = $taskP50; p95Milliseconds = $taskP95; maxMilliseconds = $taskMax; budgetP95Milliseconds = $taskBudgets[$taskCategory]; status = $taskBudgetStatus; unavailableReason = $taskUnavailable })
        }
    }
    Write-DevJson (Join-Path $taskOutput 'performance.json') ([ordered]@{ schemaVersion = 2; scope = 'Raw owner-process timestamps; category × case/Runtime, with 20 warmups excluded independently per case and at least 32 measured operations. Actual changed build/publish and verified cache reuse remain raw-only. Compile/apply, accepted Data, GPU upload/fence/draw and successful candidate restore/switch are separate complete operation latencies, not prepared extraction zero-allocation or LLM task times.'; measurements = $taskMeasurements.ToArray(); categories = $taskGroups.ToArray(); performanceStatus = $(if ($taskGroups.Count -gt 0 -and @($taskGroups | Where-Object status -CNE 'passed').Count -eq 0) { 'passed' } else { 'partial' }) })
}

Push-Location $taskRoot
try {
    $taskInitialSource = @(Get-DevSourceSnapshot); Write-DevJson (Join-Path $taskOutput 'source-before.json') $taskInitialSource
    $taskGitHead = @(& git -c ('safe.directory=' + $taskRoot.Replace('\', '/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    Assert-Dev ($LASTEXITCODE -eq 0 -and $taskGitHead.Count -eq 1 -and $taskGitHead[0] -match '^[0-9a-f]{40}$') 'actual Git source commit required'
    $taskRevision = $taskGitHead[0].Trim()
    $taskFrozen = [ordered]@{
        'spec/p6-windows-acceptance.md' = '5347bbd7beeae1419a475dba52634d567daf8814bd855e65e6d92c12de941dd0'
        'tests/p6/fixtures-v1.json' = '916fa0a5a707804685add3a89ab8ff6a80d149fbc8b7fb2f8af295800b69b29e'
        'spec/p6-contract-details-v1.md' = '08fe75f172162c55e0230a021ce35c365affaaa35e08ce0f482fb5699c5e0f9c'
        'tests/p6/contract-details-v1.json' = '2e53558c64e10575a60c76954bae265ce1e4714640848a66ed72427763087601'
        'tests/p6/scenes-v1.json' = '6db1d9194e6d65ca8bddb773d5bab9f4f4d03b853c18257112b90f3189f537ab'
        'spec/p6-development-integration-acceptance.md' = '1159ccafadf930815ccf03b57b1901eb909d8a866c564f1f0fbe08143cea3578'
        'spec/p6-development-contract-details-v1.md' = '2462ed1bd9584d26bc0683b6e10de8db733908a84c0f9cae86466c02cba73631'
        'spec/p6-development-contract-details-v2.md' = '31273b907e66756980d3f9c1e74c34fd2267589e6ce98dc5dae1f19c1d33dd27'
        'spec/p6-development-contract-details-v3.md' = 'bd1d4c831745b4b55772aae8491c02ec4c3d7ed71dd786e8a343651dbb3877eb'
        'spec/p6-development-contract-details-v4.md' = 'aa398ba2d2b2542de128260985fab7ad8f08822d5b0135b297ced5073379cf24'
        'spec/p6-development-contract-details-v5.md' = '674fdf5c5fcd14671ec4f24e701044831dd28092e1b586e69815a8c5116e1b0d'
        'spec/p6-development-contract-details-v6.md' = 'f236dec6c9f30908ca5869b0f5376bfbf7c3e18f4341ca36b5d20e4b25a88d5e'
        'tests/p6-development/fixtures-v1.json' = '35d4fb12e157c3ea6128a6d232eed233a996c35ce5a89e66caf11281105c789a'
        'tests/p6-development/fixtures-v2.json' = 'df60af6d2ef1adb636c04313c1766b23ac688538eb4809bd5ab158a1837d6ca3'
        'tests/p6-development/fixtures-v3.json' = '3914f4fe9422e521702d05f939fc2a77caf7f82433aa153bd5a921b74d2a2dc4'
        'tests/p6-development/fixtures-v4.json' = 'b70726f0b12a9403304b9ae1a0e98a0b29f6e4ff23084d17c3fa2aa3ed39c786'
        'tests/p6-development/fixtures-v5.json' = '9fef6fdf3a7b6e3b430298852d5ba508f3840818983c7b4a5efc18b06abed708'
        'tests/p6-development/fixtures-v6.json' = 'dba99f8d0bcef4adec65126650862873f1712ee4a26ac495255b0b78323aeedf'
    }
    foreach ($taskPath in $taskFrozen.Keys) {
        Confirm-Dev ('frozen-' + $taskPath) ((Get-DevHash $taskPath) -ceq $taskFrozen[$taskPath]) $taskFrozen[$taskPath]
        $taskCopy = Join-Path $taskOutput ('criteria/' + $taskPath); New-Item -ItemType Directory -Path (Split-Path $taskCopy -Parent) -Force | Out-Null; [IO.File]::WriteAllBytes($taskCopy, [IO.File]::ReadAllBytes($taskPath))
    }
    [byte[]]$taskOldV5 = [IO.File]::ReadAllBytes('tests/p6-development/fixtures-v5.json'); [byte[]]$taskFixedV6 = [IO.File]::ReadAllBytes('tests/p6-development/fixtures-v6.json')
    Confirm-Dev 'v6-tooling-only-original-v5-preserved' ($taskOldV5[0] -eq 43 -and (Get-DevBytesHash ([byte[]]$taskOldV5[1..($taskOldV5.Length - 1)])) -ceq (Get-DevBytesHash $taskFixedV6)) 'Original malformed v5 is immutable; effective v6 removes only its first ASCII + byte.'
    $taskFixture = Read-DevJson 'tests/p6-development/fixtures-v1.json'; $taskTyped = Read-DevJson 'tests/p6-development/fixtures-v2.json'; $taskTickFixture = Read-DevJson 'tests/p6-development/fixtures-v3.json'; $taskBoundary = Read-DevJson 'tests/p6-development/fixtures-v4.json'; $taskUndo = Read-DevJson 'tests/p6-development/fixtures-v6.json'
    $taskUndoText = 'p6-development-undo-v1' + "`n" + $taskUndo.undoRequest.undoTxId + "`n" + $taskUndo.inverseIdDerivation.revisionInvariantDecimal
    Confirm-Dev 'frozen-independent-undo-formula' ((Get-DevTextHash $taskUndoText) -ceq $taskUndo.inverseIdDerivation.sha256 -and $taskUndo.inverseIdDerivation.inverseTxId -ceq '6d77dee8-77cb-8e1b-aba7-c15e27099cca' -and $taskUndo.schemaVersion -eq 5 -and $taskTyped.ipc.requestMaxUtf8Bytes -eq 4194304 -and $taskTyped.ipc.replyMaxUtf8Bytes -eq 4194304 -and $taskTickFixture.simulationDtRaw -ceq '67108864' -and $taskBoundary.quiescentApplyData.tickDelta -eq 0) 'Effective supplements preserve typed bool, 4MiB protocol, fixed dt, quiescent boundary and deterministic inverse.'
    Write-DevJson (Join-Path $taskOutput 'criteria-binding.json') ([ordered]@{ sourceRevision = $taskRevision; frozen = $taskFrozen; effectiveUndoFixture = 'tests/p6-development/fixtures-v6.json'; preservedMalformedOriginal = 'tests/p6-development/fixtures-v5.json'; authoritativePreimplementationFreeze = 'artifacts/windows-foundation/p6-dev-adopted-preimplementation-20261001-163543-907/freeze-v2.json'; authoritativePreimplementationFreezeSha256 = 'f21da9dc749750d85c5b30436730b5a005a3827a7c1cddbbc302d3ca124d80cb'; ignoredFreezeAvailabilityRequired = $false })
    $taskLockArguments = $(if ($UpdateLocks) { @('--force-evaluate') } else { @('--locked-mode') })
    Invoke-Dev 'locked-windows-sdk' $taskDotnet (@('restore', 'eng/WindowsSdk/WindowsSdk.csproj') + $taskLockArguments)
    $taskShaderOutput = Join-Path $taskOutput 'shaders'; $taskDevelopmentShaderOutput = Join-Path $taskOutput 'development-shaders'
    Invoke-Dev 'fixed-p6-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-p6-shaders.ps1'), '-OutputDirectory', $taskShaderOutput)
    Invoke-Dev 'fixed-development-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-development-shaders.ps1'), '-OutputDirectory', $taskDevelopmentShaderOutput)
    $taskP6Shaders = Read-DevJson (Join-Path $taskShaderOutput 'report.json'); $taskDevelopmentShaders = Read-DevJson (Join-Path $taskDevelopmentShaderOutput 'report.json')
    Confirm-Dev 'fixed-actual-shaders-original-and-development' ($taskP6Shaders.status -ceq 'passed' -and $taskP6Shaders.repeatedBuildBytesEqual -and $taskDevelopmentShaders.status -ceq 'passed' -and @($taskDevelopmentShaders.products).Count -eq 4) @{ oldShaderReportSha256 = Get-DevHash (Join-Path $taskShaderOutput 'report.json'); developmentShaderReportSha256 = Get-DevHash (Join-Path $taskDevelopmentShaderOutput 'report.json') }
    foreach ($taskVariant in @('original', 'swap-rb')) {
        $taskA = @($taskDevelopmentShaders.products | Where-Object { $_.pass -ceq 'a' -and $_.variant -ceq $taskVariant }); $taskB = @($taskDevelopmentShaders.products | Where-Object { $_.pass -ceq 'b' -and $_.variant -ceq $taskVariant })
        Assert-Dev ($taskA.Count -eq 1 -and $taskB.Count -eq 1 -and $taskA[0].spirvSha256 -ceq $taskB[0].spirvSha256 -and $taskA[0].reflectionSha256 -ceq $taskB[0].reflectionSha256) 'two actual compiler invocations retain equal SPIR-V/reflection bytes'
        foreach ($taskProduct in @($taskA[0], $taskB[0])) { $taskProductPath = Join-Path $taskDevelopmentShaderOutput $taskProduct.path; Assert-Dev ($taskProduct.spirvSha256 -ceq (Get-DevHash $taskProductPath) -and $taskProduct.reflectionSha256 -ceq (Get-DevHash ($taskProductPath + '.reflection.json')) -and $taskProduct.payloadSha256 -ceq (Get-DevHash (Join-Path $taskDevelopmentShaderOutput $taskProduct.payloadPath))) 'compiler product receipt bound to original saved SPIR-V/reflection/payload' }
    }
    foreach ($taskProject in @('Engine.Gameplay.Probe', 'Engine.Gameplay.SdkGenerator', 'Engine.Rendering.DevelopmentProbe')) {
        $taskProjectPath = 'src/' + $taskProject + '/' + $taskProject + '.csproj'
        Invoke-Dev ($taskProject + '-default-restore') $taskDotnet (@('restore', $taskProjectPath, '-r', 'win-x64', '-p:PublishAot=true') + $taskLockArguments)
        Invoke-Dev ($taskProject + '-default-coreclr-build') $taskDotnet @('build', $taskProjectPath, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=false', '-o', (Join-Path $taskOutput ($taskProject + '-coreclr')))
        if ($taskProject -ceq 'Engine.Rendering.DevelopmentProbe') { Invoke-Dev ($taskProject + '-default-native-publish') $taskDotnet @('publish', $taskProjectPath, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=true', '-o', (Join-Path $taskOutput ($taskProject + '-native'))) }
    }
    foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
        $taskAot = $(if ($taskMode -ceq 'NativeAOT') { 'true' } else { 'false' }); $taskModeDirectory = $(if ($taskMode -ceq 'NativeAOT') { 'native' } else { 'coreclr' })
        Invoke-Dev ('Console-' + $taskModeDirectory + '-development-restore') $taskDotnet (@('restore', 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot)) + $taskLockArguments)
        Invoke-Dev ('Console-' + $taskModeDirectory + '-development-build') $taskDotnet @($(if ($taskMode -ceq 'NativeAOT') { 'publish' } else { 'build' }), 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '-o', (Join-Path $taskOutput ('Console-' + $taskModeDirectory)))
    }
    $taskProvisionedSource = @(Get-DevSourceSnapshot); $taskIntentionalLocks = @(Get-DevSourceChanges $taskInitialSource $taskProvisionedSource)
    Confirm-Dev 'only-intentional-lock-provisioning' (@($taskIntentionalLocks | Where-Object { -not $UpdateLocks -or $_.path -notmatch '(^|/)packages(\.development-(coreclr|native))?\.lock\.json$' }).Count -eq 0) $taskIntentionalLocks
    Write-DevJson (Join-Path $taskOutput 'intentional-lock-provisioning.json') ([ordered]@{ updateLocksRequested = [bool]$UpdateLocks; changes = $taskIntentionalLocks; auditPolicy = 'Default NuGet audit remains enabled; dependency versions are pinned and changed locks are explicitly recorded.' })
    $taskGameplayOutput = Join-Path $taskOutput 'old-gameplay-inputs'
    Invoke-Dev 'old-gameplay-default-suite' $taskDotnet @((Join-Path $taskOutput 'Engine.Gameplay.Probe-coreclr/Engine.Gameplay.Probe.dll'), '--suite', (Join-Path $taskRoot 'tests/p6/fixtures-v1.json'), '--details', (Join-Path $taskRoot 'tests/p6/contract-details-v1.json'), '--output', $taskGameplayOutput)
    $taskOldGameplay = Confirm-DevSuite 'old-gameplay-default-fixed-fixtures' (Join-Path $taskGameplayOutput 'report.json') 'old-gameplay-default-suite'
    Confirm-DevBuildFiles $taskOldGameplay.buildIdentity (Join-Path $taskOutput 'Engine.Gameplay.Probe-coreclr') 'CoreCLR' $taskDotnet $taskOldGameplay.processId
    Confirm-Dev 'old-P6-physics-input-fixtures-bound' ($taskOldGameplay.fixtureSha256 -ceq $taskFrozen['tests/p6/fixtures-v1.json'] -and $taskOldGameplay.detailsSha256 -ceq $taskFrozen['tests/p6/contract-details-v1.json']) @{ fixtureSha256 = $taskOldGameplay.fixtureSha256; detailsSha256 = $taskOldGameplay.detailsSha256 }
    $taskOriginalPayload = Join-Path $taskDevelopmentShaderOutput 'a/forward-original.payload.json'; $taskSwapPayload = Join-Path $taskDevelopmentShaderOutput 'a/forward-swap-rb.payload.json'
    foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
        $taskModeDirectory = $(if ($taskMode -ceq 'NativeAOT') { 'native' } else { 'coreclr' }); $taskPayloadOutput = Join-Path $taskOutput ('payload-' + $taskModeDirectory)
        $taskExecutable = $(if ($taskMode -ceq 'CoreCLR') { $taskDotnet } else { Join-Path $taskOutput 'Engine.Rendering.DevelopmentProbe-native/Engine.Rendering.DevelopmentProbe.exe' })
        $taskArguments = @('--validate', '--original', $taskOriginalPayload, '--swap', $taskSwapPayload, '--output', $taskPayloadOutput)
        if ($taskMode -ceq 'CoreCLR') { $taskArguments = @((Join-Path $taskOutput 'Engine.Rendering.DevelopmentProbe-coreclr/Engine.Rendering.DevelopmentProbe.dll')) + $taskArguments }
        Invoke-Dev ('payload-' + $taskModeDirectory + '-suite') $taskExecutable $taskArguments
        $taskPayload = Confirm-DevSuite ('payload-' + $taskModeDirectory + '-actual-cpu-contract') (Join-Path $taskPayloadOutput 'report.json') ('payload-' + $taskModeDirectory + '-suite')
        Assert-Dev ($taskPayload.runtime -ceq $taskMode -and [string]::Equals($taskPayload.runtimeHostPath, $taskExecutable, [StringComparison]::OrdinalIgnoreCase) -and $taskPayload.runtimeHostSha256 -ceq (Get-DevHash $taskExecutable)) 'actual payload runtime host'
        $taskIdentity = [pscustomobject]@{ runtime = $taskPayload.runtime; processId = $taskPayload.processId; architecture = 'X64'; framework = '.NET ' + $taskRuntime; hostPath = $taskPayload.runtimeHostPath; hostSha256 = $taskPayload.runtimeHostSha256; applicationFiles = $taskPayload.buildFiles; buildHash = $taskPayload.buildHash }
        Confirm-DevBuildFiles $taskIdentity (Join-Path $taskOutput ('Engine.Rendering.DevelopmentProbe-' + $taskModeDirectory)) $taskMode $taskExecutable $taskPayload.processId
        Assert-Dev ((Get-DevHash (Join-Path $taskPayloadOutput 'original.payload.json')) -ceq (Get-DevHash $taskOriginalPayload) -and (Get-DevHash (Join-Path $taskPayloadOutput 'swap.payload.json')) -ceq (Get-DevHash $taskSwapPayload)) 'actual pinned payload input bytes'
    }
    foreach ($taskFile in @('mesh-a.bin', 'mesh-b.bin', 'original.payload.json', 'swap.payload.json')) { Confirm-Dev ('payload-both-runtime-exact-' + $taskFile) ((Get-DevHash (Join-Path $taskOutput ('payload-coreclr/' + $taskFile))) -ceq (Get-DevHash (Join-Path $taskOutput ('payload-native/' + $taskFile)))) $taskFile }
    $taskTemplateRoot = Join-Path $taskOutput 'generated-template-v2'
    Invoke-Dev 'generate-public-sdk-v2' $taskDotnet @((Join-Path $taskOutput 'Engine.Gameplay.SdkGenerator-coreclr/Engine.Gameplay.SdkGenerator.dll'), '--template', (Join-Path $taskRoot 'assets/templates/gravity-gate-development'), '--engineRoot', $taskRoot, '--name', 'DevelopmentGate', '--output', $taskTemplateRoot)
    $taskManifest = Read-DevJson (Join-Path $taskTemplateRoot 'game-sdk-manifest.json')
    Confirm-Dev 'SDK-v2-public-template-manifest' ($taskManifest.schemaVersion -eq 2 -and @($taskManifest.publicProjectReferences).Count -eq 5 -and $taskManifest.templateSha256 -ceq (Get-DevHash 'assets/templates/gravity-gate-development/sdk-template.json')) @{ templateId = $taskManifest.templateId; manifestSha256 = Get-DevHash (Join-Path $taskTemplateRoot 'game-sdk-manifest.json'); publicProjects = $taskManifest.publicProjectReferences }
    foreach ($taskFile in $taskManifest.files) { $taskPath = Join-Path $taskTemplateRoot $taskFile.path; Assert-Dev ($taskFile.sha256 -ceq (Get-DevHash $taskPath) -and $taskFile.bytes -eq (Get-Item -LiteralPath $taskPath).Length) 'generated public template original bytes' }
    $taskGeneratedProject = Join-Path $taskTemplateRoot 'DevelopmentGate.csproj'
    foreach ($taskMode in @('coreclr', 'native')) {
        $taskAot = $(if ($taskMode -ceq 'native') { 'true' } else { 'false' })
        # A new generated project intentionally has no lock; only this initial creation evaluates it.
        Invoke-Dev ('template-' + $taskMode + '-first-lock') $taskDotnet @('restore', $taskGeneratedProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--force-evaluate')
        Invoke-Dev ('template-' + $taskMode + '-locked-restore') $taskDotnet @('restore', $taskGeneratedProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--locked-mode')
    }
    $taskExecutionSource = @(Get-DevSourceSnapshot); Confirm-Dev 'generated-first-lock-no-engine-source-patch' (@(Get-DevSourceChanges $taskProvisionedSource $taskExecutionSource).Count -eq 0) 'Initial generated locks did not patch engine source or original project lock variants.'
    Write-DevJson (Join-Path $taskOutput 'source-execution-baseline.json') $taskExecutionSource
    $taskTemplateBefore = @(Get-DevTreeSnapshot $taskTemplateRoot); Write-DevJson (Join-Path $taskOutput 'template-before.json') $taskTemplateBefore
    $taskOpenInput = Join-Path $taskGameplayOutput 'input-open.json'; $taskClosedInput = Join-Path $taskGameplayOutput 'input-closed.json'
    $taskInputBinding = @(@{ path = $taskOpenInput; sha256 = Get-DevHash $taskOpenInput }, @{ path = $taskClosedInput; sha256 = Get-DevHash $taskClosedInput }); Write-DevJson (Join-Path $taskOutput 'input-binding.json') $taskInputBinding
    foreach ($taskGame in @(@{ name = 'sample'; project = Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj' }, @{ name = 'template-v2'; project = $taskGeneratedProject })) {
        foreach ($taskMode in @('CoreCLR', 'NativeAOT')) {
            $taskModeDirectory = $(if ($taskMode -ceq 'NativeAOT') { 'native' } else { 'coreclr' }); $taskCaseName = $taskGame.name + '-' + $taskModeDirectory; $taskCaseDirectory = Join-Path $taskOutput $taskCaseName
            $taskExecutable = $(if ($taskMode -ceq 'CoreCLR') { $taskDotnet } else { Join-Path $taskOutput 'Console-native/Engine.DebugConsole.exe' })
            $taskArguments = @('--game-development', '--probe', '--root', $taskRoot, '--dotnet', $taskDotnet, '--project', $taskGame.project, '--runtime', $taskMode, '--input', $taskOpenInput, '--closed-input', $taskClosedInput, '--shaders', (Join-Path $taskShaderOutput 'a'), '--development-shaders', (Join-Path $taskDevelopmentShaderOutput 'a'), '--output', $taskCaseDirectory, '--source-revision', $taskRevision)
            if (-not $Gpu) { $taskArguments += '--cpu' }; if ($taskMode -ceq 'CoreCLR') { $taskArguments = @((Join-Path $taskOutput 'Console-coreclr/Engine.DebugConsole.dll')) + $taskArguments }
            Invoke-Dev ($taskCaseName + '-actual-development-probe') $taskExecutable $taskArguments
            Confirm-DevConsole $taskCaseName $taskCaseDirectory ($taskCaseName + '-actual-development-probe') $taskMode
            Confirm-Dev ($taskCaseName + '-no-original-source-patch') (@(Get-DevSourceChanges $taskExecutionSource @(Get-DevSourceSnapshot)).Count -eq 0 -and @(Get-DevSourceChanges $taskTemplateBefore @(Get-DevTreeSnapshot $taskTemplateRoot)).Count -eq 0) 'Actual build/rebuild/restores copy Source into candidate directories; engine and generated originals retain every byte.'
            foreach ($taskInput in $taskInputBinding) { Assert-Dev ($taskInput.sha256 -ceq (Get-DevHash $taskInput.path)) 'recorded input source remains immutable' }
        }
    }
    Write-DevJson (Join-Path $taskOutput 'template-after.json') @(Get-DevTreeSnapshot $taskTemplateRoot)
    foreach ($taskPath in $taskFrozen.Keys) { Assert-Dev ((Get-DevHash $taskPath) -ceq $taskFrozen[$taskPath]) ('frozen criterion retained after execution ' + $taskPath) }
    $taskGpuStatus = $(if ($Gpu) { 'passed' } else { 'unverified' }); $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    try {
        $taskFinalSource = @(Get-DevSourceSnapshot); Write-DevJson (Join-Path $taskOutput 'source-after.json') $taskFinalSource
        if ($taskExecutionSource.Count -gt 0) { $taskFinalChanges = @(Get-DevSourceChanges $taskExecutionSource $taskFinalSource); Write-DevJson (Join-Path $taskOutput 'source-execution-changes.json') $taskFinalChanges; if ($taskFinalChanges.Count -gt 0) { $taskStatus = 'failed'; $taskFailure = 'Engine/source files changed during actual development verification.' } }
        Write-DevJson (Join-Path $taskOutput 'connections.json') $taskConnections.ToArray(); Write-DevPerformance
        $taskArtifactInventory = @(Get-ChildItem -LiteralPath $taskOutput -File -Recurse | Sort-Object FullName | ForEach-Object { [ordered]@{ path = [IO.Path]::GetRelativePath($taskOutput, $_.FullName).Replace('\', '/'); bytes = $_.Length; sha256 = Get-DevHash $_.FullName } })
        Write-DevJson (Join-Path $taskOutput 'artifact-inventory.json') $taskArtifactInventory
        $taskReport = [ordered]@{ schemaVersion = 1; task = 'P6-Windows-game-development-integration'; status = $taskStatus; generatedAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); sourceRevision = $taskRevision; gpuRequested = [bool]$Gpu; gpuStatus = $taskGpuStatus; performanceStatus = 'reported-separately'; host = @{ os = [Runtime.InteropServices.RuntimeInformation]::OSDescription; architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString(); powershellVersion = $PSVersionTable.PSVersion.ToString() }; cases = $taskCases.ToArray(); commands = $taskCommands.ToArray(); checks = $taskChecks.ToArray(); validatedOperationCount = $taskObservationCount; sourceFiles = $taskFinalSource; artifactInventorySha256 = Get-DevHash (Join-Path $taskOutput 'artifact-inventory.json'); artifactCount = $taskArtifactInventory.Count; failure = $taskFailure; unverified = @('Windows x64 limited Gravity Gate development API; W29-W64 general Physics, Mobile/Metal/ARM64 and full product gates remain unverified.', 'Human-visible usability, controller/touch hardware, DPI/accessibility and audio audibility are not certified by automated hidden-window checks.', $(if (-not $Gpu) { 'CPU mode explicitly omits all HWND/GPU/native asset execution.' } else { 'Actual local GPU/hidden HWND are tested; other GPUs/hosts are unverified.' }), 'Performance goals retain their original budgets; see raw scopes and sample sufficiency in performance.json. Functional status is not a claim that every performance/product gate passed.') }
        Write-DevJson (Join-Path $taskOutput 'report.json') $taskReport
    } catch { $taskStatus = 'failed'; if ($null -eq $taskFailure) { $taskFailure = $_.Exception.Message }; [IO.File]::WriteAllText((Join-Path $taskOutput 'finalization-failure.log'), $_.ToString(), $taskUtf8) }
    Pop-Location
}
if ($taskStatus -cne 'passed') { throw $taskFailure }
Write-Output ('Development integration passed. Report: ' + (Join-Path $taskOutput 'report.json'))
