[CmdletBinding()]
param([string]$ArtifactRoot = 'artifacts/instant-game-widgets-20261019')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot; $ArtifactRoot = [IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactRoot))
function Read-WidgetJson([string]$Path) { Get-Content -LiteralPath (Join-Path $ArtifactRoot $Path) -Raw | ConvertFrom-Json }
function Require-WidgetLog([string]$Path, [string]$Text) {
    if (-not (Get-Content -LiteralPath (Join-Path $ArtifactRoot $Path) -Raw).Contains($Text)) { throw "RESULT_MISSING: $Path" }
}
$taskScene = (Get-FileHash -LiteralPath (Join-Path $ArtifactRoot 'runtime-v4/Engine.Gameplay.Scene.dll')).Hash.ToLowerInvariant()
foreach ($taskRun in @('cpu-final-coreclr-v2','cpu-final-native-v2')) {
    Require-WidgetLog "$taskRun/tests.log" 'UI widgets: 60 checks passed; trace=5ed405658d8a2f6a64ef412b921c3c1999df9003fe17877b657ba87bc100cd9c'
    $taskCpu = Read-WidgetJson "$taskRun/report.json"
    if ($taskCpu.status -cne 'passed' -or $taskCpu.sceneDllSha256 -cne $taskScene -or $taskCpu.engineProjectReferences -ne 0) { throw 'CPU_RESULT' }
}
$taskCpuItems = Read-WidgetJson 'cpu-final-coreclr-v2/items.json'
if (@($taskCpuItems.Items.Compile).Count -ne 1 -or @($taskCpuItems.Items.ProjectReference).Count -ne 0 -or
    @($taskCpuItems.Items.Reference).Count -ne 9) { throw 'CPU_BOUNDARY' }
$taskRuns = @('window-coreclr-v3','window-native-v2')
$taskWindows = @($taskRuns | ForEach-Object {
    $taskReport = Read-WidgetJson "$_/report.json"; $taskGpu = $taskReport.gpu
    if ($taskReport.status -cne 'passed' -or $taskReport.engineProjectReferences -ne 0 -or $taskReport.gameCompileItems -ne 3 -or
        $taskGpu.frames -ne 40 -or $taskGpu.score -ne 3 -or $taskGpu.selfChecks -ne 9 -or $taskGpu.uiActivations -ne 3 -or
        $taskGpu.worldClicks -ne 1 -or $taskGpu.cancelledPresses -ne 1 -or $taskGpu.blockedDown -ne 2 -or
        -not $taskGpu.resized -or -not $taskGpu.anchorRetained -or -not $taskGpu.keyboardFocus -or
        $taskGpu.ordinaryImageReadbackBytes -ne 0 -or $taskGpu.cpuImageTransferBytes -ne 0 -or $taskGpu.diagnosticCaptures -ne 7 -or
        $taskGpu.rendererCreated -ne 206 -or $taskGpu.rendererDestroyed -ne 206 -or
        $taskGpu.presenterCreated -ne $taskGpu.presenterDestroyed -or $taskGpu.handlesOpened -ne $taskGpu.handlesClosed -or
        $taskGpu.nativeTextAcquired -ne $taskGpu.nativeTextReleased) { throw 'WIDGET_WINDOW_RESULT' }
    foreach ($taskInput in $taskReport.inputProducts) {
        $taskFile = Join-Path $ArtifactRoot ('runtime-v4/' + [IO.Path]::GetFileName($taskInput.path))
        if ((Get-FileHash -LiteralPath $taskFile).Hash.ToLowerInvariant() -cne $taskInput.sha256) { throw "PRODUCT_CHANGED: $taskFile" }
    }
    $taskReport
})
Require-WidgetLog 'legacy-cpu-v2/PointerPicking.Tests.log' 'Pointer picking: 53 checks passed.'
Require-WidgetLog 'legacy-cpu-v2/InputActions.Tests.log' 'Input actions/camera: 36 checks passed.'
Require-WidgetLog 'legacy-cpu-v2/InputReplay.Tests.log' 'InputReplay passed: 71;'
Add-Type -TypeDefinition 'public static class UiWidgetCompletionBytes { public static bool Equal(byte[] a,byte[] b) { return System.Linq.Enumerable.SequenceEqual(a,b); } }'
function Compare-WidgetFiles([string]$First, [string]$Second, [string[]]$Names) {
    @($Names | ForEach-Object {
        $taskA = Join-Path $ArtifactRoot (Join-Path $First $_); $taskB = Join-Path $ArtifactRoot (Join-Path $Second $_)
        if (-not [UiWidgetCompletionBytes]::Equal([IO.File]::ReadAllBytes($taskA), [IO.File]::ReadAllBytes($taskB))) { throw "BYTES_DIFFER: $_" }
        [ordered]@{path=$_;bytes=(Get-Item -LiteralPath $taskA).Length;byteEqual=$true;sha256=(Get-FileHash -LiteralPath $taskA).Hash.ToLowerInvariant()}
    })
}
$taskGameComparison = Compare-WidgetFiles 'window-coreclr-v3/gpu' 'window-native-v2/gpu' @('session.bin','logic.bin','events.txt')
$taskCpuComparison = Compare-WidgetFiles 'cpu-final-coreclr-v2/state' 'cpu-final-native-v2/state' @('input.json','trace.txt')
$taskProducts = @(Get-ChildItem -LiteralPath (Join-Path $ArtifactRoot 'runtime-v4') -Filter '*.dll' | ForEach-Object {
    $taskPrevious = Join-Path $taskRoot ('artifacts/instant-game-text-20261019/runtime-v5/' + $_.Name)
    [ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant();
        reusedByteEqual=[UiWidgetCompletionBytes]::Equal([IO.File]::ReadAllBytes($_.FullName),[IO.File]::ReadAllBytes($taskPrevious))}
})
$taskChanged = @($taskProducts | Where-Object { -not $_.reusedByteEqual })
if ($taskProducts.Count -ne 15 -or $taskChanged.Count -ne 1 -or $taskChanged[0].path -cne 'Engine.Gameplay.Scene.dll') { throw 'NARROW_BUILD_CLOSURE' }
$taskSourcePaths = @('src/Engine.Gameplay.Scene/UiDocument.cs','src/Engine.Gameplay.Scene/UiInteraction.cs',
    'tests/UiWidgets/Program.cs','tests/UiWidgets/UiWidgets.Tests.csproj','tests/UiWidgets/packages.development-coreclr.lock.json','tests/UiWidgets/packages.development-native.lock.json',
    'examples/WidgetUiStarter/Program.cs','examples/WidgetUiStarter/WidgetUiStarter.csproj',
    'examples/WidgetUiStarter/packages.development-coreclr.lock.json','examples/WidgetUiStarter/packages.development-native.lock.json',
    'eng/verify-ui-widgets.ps1','eng/verify-widget-ui.ps1','eng/record-ui-widgets-completion.ps1')
$taskSources = @($taskSourcePaths | ForEach-Object { [ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash.ToLowerInvariant()} })
[ordered]@{status='passed';scope='Windows retained UI / primary pointer ownership / action focus / Anchor / DLL-only game';
    cpuChecksPerRuntime=60;cpuSourceBoundary='1 fixture / 0 ProjectReference / 9 engine DLL';windowRuns=$taskWindows;
    cpuReplayComparison=$taskCpuComparison;gameComparison=$taskGameComparison;imageComparison=(Read-WidgetJson 'image-comparison-v2.json');
    legacyCpuChecks=@(53,36,71);engineCompiles=1;reusedDlls=14;products=$taskProducts;sources=$taskSources;sdkRegenerated=$false;
    remaining=@('font cache and Text / UI SDK export','Audio and remaining 49-category roadmap','Web / physical touch and gamepad',
        'modal focus scope / automatic layout / scroll / accessibility / IME','UI transient state persistence and full-game checkpoint')
} | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $ArtifactRoot 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactRoot 'completion.json')
