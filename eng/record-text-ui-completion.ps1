[CmdletBinding()]
param([string]$ArtifactRoot = 'artifacts/instant-game-text-20261019')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$ArtifactRoot = [IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactRoot))
function Read-TaskJson([string]$Path) { Get-Content -LiteralPath (Join-Path $ArtifactRoot $Path) -Raw | ConvertFrom-Json }
function Require-TaskText([string]$Path, [string]$Text) {
    if (-not (Get-Content -LiteralPath (Join-Path $ArtifactRoot $Path) -Raw).Contains($Text)) { throw "RESULT_MISSING: $Path" }
}
Require-TaskText 'cpu-v3/tests.log' 'Text assets: 33 checks passed; native 86/86;'
Require-TaskText 'cpu-native-v2/tests.log' 'Text assets: 33 checks passed; native 86/86;'
Require-TaskText 'pipeline-coreclr-v2/gpu/result.txt' 'checks=26'
Require-TaskText 'legacy-v1/InputReplay.Tests.log' 'InputReplay passed: 71;'
Require-TaskText 'legacy-v1/PointerPicking.Tests.log' 'Pointer picking: 53 checks passed.'
Require-TaskText 'legacy-v1/InputActions.Tests.log' 'Input actions/camera: 36 checks passed.'
$taskCore = Read-TaskJson 'window-coreclr-v3/report.json'
$taskNative = Read-TaskJson 'window-native-v1/report.json'
foreach ($taskReport in @($taskCore, $taskNative)) {
    $taskGpu = $taskReport.gpu
    if ($taskReport.status -cne 'passed' -or $taskReport.engineProjectReferences -ne 0 -or $taskReport.gameCompileItems -ne 3 -or
        $taskGpu.frames -ne 40 -or $taskGpu.score -ne 36 -or $taskGpu.selfChecks -ne 9 -or -not $taskGpu.linearAlphaProbe -or
        $taskGpu.ordinaryImageReadbackBytes -ne 0 -or $taskGpu.cpuImageTransferBytes -ne 0 -or $taskGpu.diagnosticCaptures -ne 5 -or
        $taskGpu.maximumTextures -ne 9 -or $taskGpu.rendererCreated -ne $taskGpu.rendererDestroyed -or
        $taskGpu.presenterCreated -ne $taskGpu.presenterDestroyed -or $taskGpu.handlesOpened -ne $taskGpu.handlesClosed -or
        $taskGpu.nativeTextAcquired -ne $taskGpu.nativeTextReleased) { throw 'TEXT_UI_RESULT' }
    foreach ($taskInput in $taskReport.inputProducts) {
        $taskFile = Join-Path $ArtifactRoot ('runtime-v5/' + [IO.Path]::GetFileName($taskInput.path))
        if ((Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskInput.sha256) { throw "PRODUCT_CHANGED: $taskFile" }
    }
}
Add-Type -TypeDefinition 'public static class TextCompletionBytes { public static bool Equal(byte[] a,byte[] b) { return System.Linq.Enumerable.SequenceEqual(a,b); } }'
function Compare-TaskFiles([string]$First, [string]$Second, [string[]]$Names) {
    @($Names | ForEach-Object {
        $taskA = Join-Path $First $_; $taskB = Join-Path $Second $_
        if (-not [TextCompletionBytes]::Equal([IO.File]::ReadAllBytes($taskA), [IO.File]::ReadAllBytes($taskB))) { throw "BYTES_DIFFER: $_" }
        [ordered]@{path=$_;bytes=(Get-Item -LiteralPath $taskA).Length;byteEqual=$true;sha256=(Get-FileHash -LiteralPath $taskA).Hash.ToLowerInvariant()}
    })
}
$taskCoreGpu = Join-Path $ArtifactRoot 'window-coreclr-v3/gpu'
$taskNativeGpu = Join-Path $ArtifactRoot 'window-native-v1/gpu'
$taskPortableFiles = @('session.bin', 'logic.bin') + @(Get-ChildItem -LiteralPath (Join-Path $taskCoreGpu 'text-assets') -File | ForEach-Object { 'text-assets/' + $_.Name })
$taskPortable = Compare-TaskFiles $taskCoreGpu $taskNativeGpu $taskPortableFiles
$taskLegacy = Read-TaskJson 'legacy-window-v1/gpu/window.json'
if ($taskLegacy.status -cne 'passed' -or $taskLegacy.frames -ne 28 -or $taskLegacy.rendererCreated -ne 133 -or
    $taskLegacy.rendererDestroyed -ne 133 -or $taskLegacy.presenterCreated -ne 24 -or $taskLegacy.presenterDestroyed -ne 24 -or
    $taskLegacy.ordinaryImageReadbackBytes -ne 0 -or $taskLegacy.cpuImageTransferBytes -ne 0) { throw 'LEGACY_WINDOW_RESULT' }
$taskOldOutput = Join-Path $taskRoot 'artifacts/instant-game-interaction-sdk-20261019/consumer-v1/coreclr-window'
$taskLegacyFiles = Compare-TaskFiles $taskOldOutput (Join-Path $ArtifactRoot 'legacy-window-v1/gpu') @(
    'session.bin','logic.bin','input.json','scene-graph.json','selected.png','dragged.png','near.png','travel.png','far.png')
$taskSources = @(
    'src/Engine.Assets/TextAsset.cs','src/Engine.Assets/TextAssetCodec.cs','src/Engine.Assets/WindowsTextRasterizer.cs',
    'src/Engine.Rendering/UiCanvas.cs','src/Engine.Rendering/ForwardContracts.cs','src/Engine.Rendering/ForwardPreviewAssets.cs','src/Engine.Rendering/RenderGraphContracts.cs',
    'src/Engine.Rendering.Vulkan/UiOverlayGpu.cs','src/Engine.Rendering.Vulkan/ForwardRenderer.cs','src/Engine.Rendering.Vulkan/ForwardPasses.cs',
    'src/Engine.Rendering.Vulkan/ForwardTexture.cs','src/Engine.Rendering.Vulkan/ForwardFrame.cs','src/Engine.Rendering.Vulkan/RenderPipeline.cs',
    'assets/shaders/ui-overlay/ui.slang','tests/TextAssets/Program.cs','tests/TextAssets/TextAssets.Tests.csproj',
    'examples/TextUiStarter/Program.cs','examples/TextUiStarter/TextUiStarter.csproj',
    'examples/TextUiPipelineChecks/Program.cs','examples/TextUiPipelineChecks/TextUiPipelineChecks.csproj',
    'eng/verify-text-assets.ps1','eng/verify-text-ui.ps1','eng/record-text-ui-completion.ps1')
$taskHashes = @($taskSources | ForEach-Object { $taskPath = Join-Path $taskRoot $_; [ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath $taskPath).Hash.ToLowerInvariant()} })
$taskProducts = @(Get-ChildItem -LiteralPath (Join-Path $ArtifactRoot 'runtime-v5') -Filter '*.dll' | ForEach-Object {
    [ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}
})
$taskShaders = @(Get-ChildItem -LiteralPath (Join-Path $ArtifactRoot 'shaders-v4') -Filter '*.spv' | ForEach-Object {
    [ordered]@{path=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}
})
[ordered]@{status='passed';scope='Windows text cook / portable paragraph assets / synchronous textured UI overlay';
    cpuChecksPerRuntime=33;coreClrPipelineGpuChecks=26;legacyCpuChecks=@(71,53,36);sdkRegenerated=$false;
    windowRuns=@($taskCore,$taskNative);portableByteComparison=$taskPortable;imageComparison=(Read-TaskJson 'image-comparison-v1.json');
    legacyWindow=$taskLegacy;legacyByteComparison=$taskLegacyFiles;products=$taskProducts;shaders=$taskShaders;sources=$taskHashes;
    remaining=@('UI hit / Button / Focus / Anchor','font cache / private font files / rich text / IME','new SDK export',
        'Web / other targets','frames in flight UI','Deferred-specific verification','Audio and remaining 49-category roadmap')
} | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $ArtifactRoot 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactRoot 'completion.json')
