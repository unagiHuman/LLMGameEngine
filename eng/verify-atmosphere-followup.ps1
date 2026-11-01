#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Cpu','Gpu','Both')][string]$Scope='Both'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new workspace output directory.'
}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskDll=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){throw 'A built CoreCLR PipelineProbe is required.'}
if($Scope-ne'Cpu'-and-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'A built ShaderDirectory is required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
if($Scope-ne'Gpu'){
    & $taskDotnet $taskDll atmosphere-followup-api-probe > (Join-Path $taskOutput 'cpu.json')
    if($LASTEXITCODE-ne0){throw 'API check failed; see cpu.json.'}
}
if($Scope-ne'Cpu'){
    & $taskDotnet $taskDll cloud-ground-shadow-probe --gpu --engine-root $taskRoot --shaders $taskShaders --output (Join-Path $taskOutput 'ground')
    if($LASTEXITCODE-ne0){throw 'Ground shadow check failed; original evidence retained.'}
    & $taskDotnet $taskDll cloud-temporal-gpu-probe --engine-root $taskRoot --shaders $taskShaders --output (Join-Path $taskOutput 'temporal')
    if($LASTEXITCODE-ne0){throw 'Cloud Temporal check failed; original evidence retained.'}
}
Write-Output ('Atmosphere followup passed: '+$taskOutput)
