[CmdletBinding()]
param([string]$ArtifactDirectory = 'artifacts/instant-game-input-replay-20261019')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$ArtifactDirectory = [IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
$taskOutput = Join-Path $ArtifactDirectory 'input-replay-completion.json'
if (Test-Path -LiteralPath $taskOutput) { throw 'OUTPUT_EXISTS' }
function FileRecord([string]$Path) {
    $taskFile = Get-Item -LiteralPath $Path
    [ordered]@{ path = $taskFile.FullName; bytes = $taskFile.Length; sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
}
function SameBytes([string]$Left, [string]$Right) {
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($Left)) -ceq [Convert]::ToBase64String([IO.File]::ReadAllBytes($Right))
}
$taskCpuState = Join-Path $ArtifactDirectory 'cpu-v4/state'
$taskNativeState = Join-Path $ArtifactDirectory 'native-v3/state'
foreach ($taskState in @($taskCpuState, $taskNativeState)) {
    if ((Get-Content -LiteralPath (Join-Path $taskState 'result.txt') -Raw) -notmatch '(?m)^checks=71\r?$') { throw 'CPU checks incomplete' }
}
foreach ($taskName in @('input.json', 'logic.bin')) {
    if (-not (SameBytes (Join-Path $taskCpuState $taskName) (Join-Path $taskNativeState $taskName))) { throw "CPU bytes differ: $taskName" }
}
$taskCore = Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'consumer-coreclr-v2/report.json') -Raw | ConvertFrom-Json
$taskNative = Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'consumer-native-v2/report.json') -Raw | ConvertFrom-Json
foreach ($taskReport in @($taskCore, $taskNative)) {
    if ($taskReport.status -ne 'passed' -or $taskReport.engineProjectReferences -ne 0 -or $taskReport.gameCompileItems -ne 2) { throw 'Consumer incomplete' }
}
$taskComparisons = foreach ($taskName in @('input.json', 'logic.bin')) {
    $taskExpected = Join-Path $ArtifactDirectory "consumer-coreclr-v2/record/$taskName"
    foreach ($taskDirectory in @('consumer-coreclr-v2/replay', 'consumer-native-v2/record', 'consumer-native-v2/replay', 'cross-native', 'cross-coreclr')) {
        if (-not (SameBytes $taskExpected (Join-Path $ArtifactDirectory "$taskDirectory/$taskName"))) { throw "Cross-runtime bytes differ: $taskDirectory/$taskName" }
    }
    [ordered]@{ file = FileRecord $taskExpected; allSixOutputsEqual = $true }
}
if ((Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'legacy/picking.log') -Raw) -notmatch '53 checks passed' -or
    (Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'legacy/input-camera.log') -Raw) -notmatch '36 checks passed') { throw 'Legacy checks incomplete' }
$taskProducts = @(Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'cpu-v3/product') -Filter 'Engine.*.dll' | Sort-Object Name)
if ($taskProducts.Count -ne 9) { throw 'Unexpected product closure' }
$taskChangedProducts = @()
foreach ($taskProduct in $taskProducts) {
    if (-not (SameBytes $taskProduct.FullName (Join-Path $ArtifactDirectory "cpu-v4/product/$($taskProduct.Name)"))) { throw 'Final CPU products differ' }
    foreach ($taskConsumer in @($taskCore, $taskNative)) {
        $taskInput = @($taskConsumer.inputProducts | Where-Object { [IO.Path]::GetFileName($_.path) -ceq $taskProduct.Name })
        if ($taskInput.Count -ne 1 -or $taskInput[0].sha256 -cne (FileRecord $taskProduct.FullName).sha256) { throw 'Consumer runtime identity differs' }
    }
    if (-not (SameBytes $taskProduct.FullName (Join-Path $ArtifactDirectory "cpu-v1/product/$($taskProduct.Name)"))) { $taskChangedProducts += $taskProduct.Name }
}
if (($taskChangedProducts -join ',') -cne 'Engine.Gameplay.dll') { throw 'Unexpected final engine overlay' }
$taskSources = @(
    'src/Engine.Gameplay/InputRecording.cs', 'src/Engine.Gameplay/InputRecordingJson.cs', 'src/Engine.Gameplay.Scene/LogicInputActions.cs',
    'examples/InputReplayStarter/Program.cs', 'examples/InputReplayStarter/InputLogicGame.cs', 'examples/InputReplayStarter/InputReplayStarter.csproj',
    'examples/InputReplayStarter/packages.development-coreclr.lock.json', 'examples/InputReplayStarter/packages.development-native.lock.json',
    'examples/InputReplayStarter/README.md', 'tests/InputReplay/Program.cs', 'tests/InputReplay/InputReplay.Tests.csproj',
    'tests/InputReplay/packages.development-coreclr.lock.json', 'tests/InputReplay/packages.development-native.lock.json',
    'eng/verify-input-replay.ps1', 'eng/verify-input-replay-consumer.ps1', 'eng/record-input-replay-completion.ps1',
    'spec/input-recording-logic-v1.md', 'plans/instant-game-input-replay-progress.md', 'plans/instant-game-capability-roadmap.md', 'AGENTS.md', 'plans/README.md'
)
[ordered]@{
    schemaVersion = 1; status = 'passed'; scope = 'semantic-input-recording-pointer-logic-windows-cpu';
    createdUtc = [DateTime]::UtcNow.ToString('O');
    cpu = [ordered]@{ coreclr = 'cpu-v4'; nativeaot = 'native-v3'; checksEach = 71; state = FileRecord (Join-Path $taskCpuState 'logic.bin');
        input = FileRecord (Join-Path $taskCpuState 'input.json'); crossRuntimeByteEqual = $true };
    consumers = @($taskCore, $taskNative); crossProcessAndRuntime = @($taskComparisons);
    legacy = [ordered]@{ pickingChecks = 53; actionCameraChecks = 36; recompiledConsumers = $false };
    engineProducts = @($taskProducts | ForEach-Object { FileRecord $_.FullName });
    initialClosure = 'cpu-v1/product'; finalOverlay = @($taskChangedProducts); reusedUnchangedAssemblies = 8;
    sources = @($taskSources | ForEach-Object { FileRecord (Join-Path $taskRoot $_) });
    gpuExecuted = $false; actualDeviceExecuted = $false; sdkRegenerated = $false; webExecuted = $false;
    limitations = @('Input history requires matching initial game, scene, camera and pointer controller state.',
        'Seek is cursor-only; this is not a full game checkpoint.', 'Pointer fixture uses CPU meshes and scripted Mouse/Touch samples.',
        'Old Window SDK does not contain the new picking, recording or Logic bridge APIs.', 'All 49 capability categories remain the active implementation goal.')
} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
