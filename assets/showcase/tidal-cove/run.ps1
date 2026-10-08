#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [ValidateSet('Surface','Underwater')][string]$Mode = 'Surface',
    [ValidateRange(0,4096)][int]$Frames = 0,
    [ValidateRange(-1,1000000)][float]$FixedTime = -1,
    [ValidateRange(0,.1)][float]$AnimationStep = 0,
    [ValidateRange(0,4096)][int]$CaptureEvery = 0,
    [switch]$SavePipeline,
    [switch]$Profile,
    [string]$ProductDirectory,
    [string]$ShaderDirectory
)
$ErrorActionPreference = 'Stop'
$tidalRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $tidalRoot ('artifacts/tidal-cove/live-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
if ($Profile -and $Frames -eq 0) { $Frames = 180 }
$tidalManifest = Join-Path $PSScriptRoot $(if ($Mode -eq 'Underwater') { 'live-underwater.json' } else { 'live-source.json' })
$tidalArgs = @('--watch','--live-source',$tidalManifest,'--output',$OutputDirectory)
if ($SavePipeline) { $tidalArgs += @('--save-pipeline','true','--save-size','256x144') }
if ($Frames -gt 0) { $tidalArgs += @('--frames',[string]$Frames) }
if ($FixedTime -ge 0) { $tidalArgs += @('--fixed-time',$FixedTime.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($AnimationStep -gt 0) { $tidalArgs += @('--animation-step',$AnimationStep.ToString('R',[Globalization.CultureInfo]::InvariantCulture)) }
if ($CaptureEvery -gt 0) { $tidalArgs += @('--capture-every',[string]$CaptureEvery) }
$tidalOptions = @('ENGINE_SHOWCASE_PIPELINED_PRESENT','ENGINE_SHOWCASE_FRAME_TIMINGS','ENGINE_GPU_PROFILE_DIRECTORY')
$tidalPrevious = @{}
foreach ($tidalOption in $tidalOptions) { $tidalPrevious[$tidalOption] = [Environment]::GetEnvironmentVariable($tidalOption,'Process') }
Push-Location -LiteralPath $tidalRoot
try {
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_PIPELINED_PRESENT','1','Process')
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_FRAME_TIMINGS','1','Process')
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
    exit $LASTEXITCODE
} finally {
    foreach ($tidalOption in $tidalOptions) { [Environment]::SetEnvironmentVariable($tidalOption,$tidalPrevious[$tidalOption],'Process') }
    Pop-Location
}
