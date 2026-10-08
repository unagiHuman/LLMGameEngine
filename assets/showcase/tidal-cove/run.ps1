#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [ValidateSet('Surface','Underwater')][string]$Mode = 'Surface',
    [ValidateSet('Beach','Shore','Offshore','Runup')][string]$View = 'Beach',
    [ValidateSet('None','AirSideMask','GeometricFacing','RefractionConfidence','FallbackValidity','OpticalPath')][string]$WaterDiagnostic = 'None',
    [ValidateRange(0,4096)][int]$Frames = 0,
    [ValidateRange(-1,1000000)][float]$FixedTime = -1,
    [ValidateRange(0,.1)][float]$AnimationStep = 0,
    [ValidateRange(0,4096)][int]$CaptureEvery = 0,
    [switch]$SavePipeline,
    [switch]$Profile,
    [switch]$ShadowDiagnostic,
    [ValidateSet('Off','Physical','Coastal')][string]$AirMode = 'Coastal',
    [ValidateSet('Nearest','Interpolated')][string]$ShadowFilter = 'Interpolated',
    [string]$ProductDirectory,
    [string]$ShaderDirectory,
    [string]$SourceDirectory
)
$ErrorActionPreference = 'Stop'
$tidalRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $tidalRoot ('artifacts/tidal-cove/live-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
if ($Profile -and $Frames -eq 0) { $Frames = 180 }
if ($Mode -eq 'Underwater' -and $View -ne 'Beach') { throw 'Underwater has its own camera; select the default Beach view.' }
if ($ShadowDiagnostic -and $WaterDiagnostic -ne 'None') { throw 'Select one of shadow visibility or water optics diagnostics.' }
$tidalManifestName = if ($Mode -eq 'Underwater') { 'live-underwater.json' }
    elseif ($View -eq 'Shore') { 'live-shore.json' }
    elseif ($View -eq 'Offshore') { 'live-offshore.json' }
    elseif ($View -eq 'Runup') { 'live-runup.json' }
    else { 'live-source.json' }
$tidalSource = if ($SourceDirectory) { [IO.Path]::GetFullPath($SourceDirectory) } else { $PSScriptRoot }
$tidalManifest = Join-Path $tidalSource $tidalManifestName
if (-not (Test-Path -LiteralPath $tidalManifest -PathType Leaf)) { throw 'The selected source directory must contain the view manifest.' }
$tidalArgs = @('--watch','--live-source',$tidalManifest,'--output',$OutputDirectory)
if ($SavePipeline) { $tidalArgs += @('--save-pipeline','true','--save-size','256x144') }
if ($Frames -gt 0) { $tidalArgs += @('--frames',[string]$Frames) }
if ($FixedTime -ge 0) { $tidalArgs += @('--fixed-time',$FixedTime.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($AnimationStep -gt 0) { $tidalArgs += @('--animation-step',$AnimationStep.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($CaptureEvery -gt 0) { $tidalArgs += @('--capture-every',[string]$CaptureEvery) }
$tidalOptions = @('ENGINE_SHOWCASE_PIPELINED_PRESENT','ENGINE_SHOWCASE_FRAME_TIMINGS','ENGINE_GPU_PROFILE_DIRECTORY','TIDAL_WATER_DIAGNOSTIC','TIDAL_SHADOW_DIAGNOSTIC','TIDAL_AIR_MODE','TIDAL_SHADOW_FILTER')
$tidalPrevious = @{}
foreach ($tidalOption in $tidalOptions) { $tidalPrevious[$tidalOption] = [Environment]::GetEnvironmentVariable($tidalOption,'Process') }
Push-Location -LiteralPath $tidalRoot
try {
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_PIPELINED_PRESENT','1','Process')
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_FRAME_TIMINGS','1','Process')
    [Environment]::SetEnvironmentVariable('TIDAL_WATER_DIAGNOSTIC',$WaterDiagnostic,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SHADOW_DIAGNOSTIC',$(if ($ShadowDiagnostic) { '1' } else { [NullString]::Value }),'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_AIR_MODE',$AirMode,'Process')
    [Environment]::SetEnvironmentVariable('TIDAL_SHADOW_FILTER',$ShadowFilter,'Process')
    [Environment]::SetEnvironmentVariable('ENGINE_GPU_PROFILE_DIRECTORY',$(if ($Profile) { Join-Path $OutputDirectory 'profiles' } else { [NullString]::Value }),'Process')
    if ($ProductDirectory) {
        if (-not $ShaderDirectory) { throw 'A supplied product requires its explicit fixed ShaderDirectory.' }
        $tidalProduct = [IO.Path]::GetFullPath($ProductDirectory)
        $env:DOTNET_CLI_HOME = Join-Path $tidalRoot '.cache/dotnet-home'
        $env:NUGET_PACKAGES = Join-Path $tidalRoot '.cache/nuget/packages'
        # A supplied product is used exactly; the default path prepares the current workspace engine.
        & (Join-Path $tidalRoot '.tools/dotnet/dotnet.exe') (Join-Path $tidalProduct 'Engine.GraphicsShowcase.Live.dll') graphics-showcase --engine-root $tidalRoot --shaders ([IO.Path]::GetFullPath($ShaderDirectory)) @tidalArgs
    } else {
        & (Join-Path $tidalRoot 'eng/engine.ps1') render showcase @tidalArgs
    }
    $tidalExitCode = $LASTEXITCODE
    if (Test-Path -LiteralPath $OutputDirectory) {
        [ordered]@{ schemaVersion=1; mode=$Mode; view=$View; waterDiagnostic=$WaterDiagnostic;
            fixedTime=$FixedTime; animationStep=$AnimationStep; frames=$Frames; captureEvery=$CaptureEvery;
            profilingRequested=[bool]$Profile; shadowDiagnostic=[bool]$ShadowDiagnostic; airMode=$AirMode; shadowFilter=$ShadowFilter; productDirectory=$ProductDirectory; shaderDirectory=$ShaderDirectory; sourceDirectory=$tidalSource;
            scope='Explicit wrapper configuration; actual Present, profiling, source hashes and recovery are in live.json';
            exitCode=$tidalExitCode } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'run-conditions.json') -Encoding utf8
    }
    exit $tidalExitCode
} finally {
    foreach ($tidalOption in $tidalOptions) { [Environment]::SetEnvironmentVariable($tidalOption,$tidalPrevious[$tidalOption],'Process') }
    Pop-Location
}
