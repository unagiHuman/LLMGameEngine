#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Overview','Close','Far')][string]$View = 'Overview',
    [ValidateSet('Static','Travel')][string]$Camera = 'Static',
    [ValidateRange(0,4096)][int]$Frames = 0,
    [ValidateRange(-1,1000000)][float]$FixedTime = -1,
    [ValidateRange(0,.1)][float]$AnimationStep = 0,
    [ValidateRange(0,4096)][int]$CaptureEvery = 0,
    [switch]$Profile,
    [switch]$FreeCamera,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
if ($FixedTime -ge 0 -and $AnimationStep -gt 0) { throw 'FixedTime freezes animation. Select either FixedTime or AnimationStep.' }
$oceanRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$oceanRuntime = Join-Path $oceanRoot 'artifacts/sunset-ocean-20261018/mouse-fix-v3/runtime'
$oceanShaders = Join-Path $oceanRoot 'artifacts/render-foundation-api-20261016/fixed-shaders'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $oceanRoot ('artifacts/sunset-ocean-20261018/live-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
$oceanArgs = @('graphics-showcase','--engine-root',$oceanRoot,'--shaders',$oceanShaders,'--watch',
    '--live-source',(Join-Path $PSScriptRoot 'live-source.json'),'--output',$OutputDirectory,
    '--cook-cache',(Join-Path $oceanRoot '.cache/sunset-ocean-cook-v1'),
    '--pipeline-cache',(Join-Path $oceanRoot '.cache/vulkan-pipeline-v1'))
if ($Frames -gt 0) { $oceanArgs += @('--frames',[string]$Frames) }
if ($FixedTime -ge 0) { $oceanArgs += @('--fixed-time',$FixedTime.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($AnimationStep -gt 0) { $oceanArgs += @('--animation-step',$AnimationStep.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($CaptureEvery -gt 0) { $oceanArgs += @('--capture-every',[string]$CaptureEvery) }
if ($FreeCamera) { $oceanArgs += @('--free-camera','true') }
$oceanNames = @('SUNSET_VIEW','SUNSET_CAMERA','ENGINE_SHOWCASE_PIPELINED_PRESENT','ENGINE_SHOWCASE_FRAME_TIMINGS','ENGINE_GPU_PROFILE_DIRECTORY')
$oceanOld = @{}
foreach ($oceanName in $oceanNames) { $oceanOld[$oceanName] = [Environment]::GetEnvironmentVariable($oceanName,'Process') }
try {
    $env:SUNSET_VIEW = $View
    $env:SUNSET_CAMERA = $Camera
    $env:ENGINE_SHOWCASE_PIPELINED_PRESENT = '1'
    $env:ENGINE_SHOWCASE_FRAME_TIMINGS = '1'
    [Environment]::SetEnvironmentVariable('ENGINE_GPU_PROFILE_DIRECTORY',$(if($Profile){Join-Path $OutputDirectory 'profiles'}else{[NullString]::Value}),'Process')
    & (Join-Path $oceanRoot '.tools/dotnet/dotnet.exe') (Join-Path $oceanRuntime 'Engine.GraphicsShowcase.Live.dll') @oceanArgs
    $oceanExit = $LASTEXITCODE
    if (Test-Path -LiteralPath $OutputDirectory) {
        [ordered]@{ view=$View; camera=$Camera; fixedTime=$FixedTime; animationStep=$AnimationStep; frames=$Frames;
            captureEvery=$CaptureEvery; runtime=$oceanRuntime; shaders=$oceanShaders; profile=[bool]$Profile; freeCameraRequested=[bool]$FreeCamera;
            sourceSha256=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'Module.cs')).Hash.ToLowerInvariant(); exitCode=$oceanExit
        } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'run-conditions.json') -Encoding utf8
    }
    exit $oceanExit
} finally {
    foreach ($oceanName in $oceanNames) { [Environment]::SetEnvironmentVariable($oceanName,$oceanOld[$oceanName],'Process') }
}
