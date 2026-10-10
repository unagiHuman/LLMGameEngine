#Requires -Version 7.0
<#
PRISM ATRIUM: public C# Scene/Material/Shader/Pass sample.
Space: pause/resume. C: capture the current 1920x1080 GPU output. Esc: close.
By default, use the current workspace engine with the paired Compute APIs.
-EngineRoot selects an explicit compatible engine checkout.
#>
[CmdletBinding()]
param(
    [string]$EngineRoot,
    [string]$OutputDirectory,
    [switch]$Reference,
    [switch]$FirstPerson,
    [switch]$CloudLightingLut,
    [switch]$Weather,
    [switch]$SynchronousPresent,
    [ValidateRange(0, 4096)][int]$Frames = 0
)
$ErrorActionPreference = 'Stop'
$prismWorkspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (-not $EngineRoot) {
    $EngineRoot = $prismWorkspace
}
$EngineRoot = [IO.Path]::GetFullPath($EngineRoot)
if (-not (Test-Path -LiteralPath (Join-Path $EngineRoot 'eng/engine.ps1'))) { throw 'Engine checkout not found.' }
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $prismWorkspace ('artifacts/graphics-showcase/prism-atrium-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (@($Reference, $FirstPerson, $CloudLightingLut, $Weather).Where({ $_.IsPresent }).Count -gt 1) { throw 'Select one of Reference, FirstPerson, CloudLightingLut or Weather.' }
$prismManifest = if ($Weather) { 'live-weather.json' } elseif ($CloudLightingLut) { 'live-cloud-lighting-lut.json' } elseif ($FirstPerson) { 'live-first-person.json' } elseif ($Reference) { 'live-reference.json' } else { 'live-source.json' }
$prismArguments = @('render', 'showcase', '--watch', '--live-source', (Join-Path $PSScriptRoot $prismManifest), '--output', $OutputDirectory,
    '--cook-cache', (Join-Path $prismWorkspace '.cache/shader-authoring-v1'), '--pipeline-cache', (Join-Path $prismWorkspace '.cache/vulkan-pipeline-v1'))
if ($Frames -gt 0) { $prismArguments += @('--frames', [string]$Frames) }
Push-Location -LiteralPath $EngineRoot
$prismPreviousPresentation=[Environment]::GetEnvironmentVariable('ENGINE_SHOWCASE_PIPELINED_PRESENT','Process')
try {
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_PIPELINED_PRESENT',$(if($SynchronousPresent){'0'}else{'1'}),'Process')
    & (Join-Path $EngineRoot 'eng/engine.ps1') @prismArguments
    exit $LASTEXITCODE
} finally {
    [Environment]::SetEnvironmentVariable('ENGINE_SHOWCASE_PIPELINED_PRESENT',$prismPreviousPresentation,'Process')
    Pop-Location
}
