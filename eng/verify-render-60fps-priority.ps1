#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ShaderDirectory,
    [string]$CpuFramePayload,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new workspace output directory.'
}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskDll=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){throw 'Pass a built CoreCLR PipelineProbe ProductDirectory.'}
if($Gpu){
    if(-not $ShaderDirectory){throw 'Gpu requires a built ShaderDirectory.'}
    $taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
    if(-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'ShaderDirectory is missing.'}
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
& $taskDotnet $taskDll atmosphere-low-api-probe > (Join-Path $taskOutput 'catalog.json')
if($LASTEXITCODE-ne0){throw 'Public API/catalog check failed; keep catalog.json.'}
foreach($taskCheck in @('compute-pair-probe','screen-spatial-center-probe')){
    $taskArguments=@($taskCheck,'--output',(Join-Path $taskOutput $taskCheck))
    if($taskCheck-eq'compute-pair-probe'-or$Gpu){$taskArguments+=@('--engine-root',$taskRoot)}
    if($Gpu){$taskArguments+=@('--gpu','--shaders',$taskShaders)}
    & $taskDotnet $taskDll @taskArguments
    if($LASTEXITCODE-ne0){throw ($taskCheck+' failed; keep its report.json.')}
}
if($Gpu){
    & $taskDotnet $taskDll volume-resolution-gpu-probe --engine-root $taskRoot --shaders $taskShaders --output (Join-Path $taskOutput 'volume-pair')
    if($LASTEXITCODE-ne0){throw 'Volume pair check failed; keep volume-pair/report.json.'}
    & $taskDotnet $taskDll shared-copy-submission-probe --payload (Join-Path $taskOutput 'screen-spatial-center-probe/original/screen.dpv') --output (Join-Path $taskOutput 'shared-copy')
    if($LASTEXITCODE-ne0){throw 'Shared submission check failed; keep shared-copy/report.json.'}
    if($CpuFramePayload){
        & $taskDotnet $taskDll cpu-preparation-gpu-probe --payload ([IO.Path]::GetFullPath($CpuFramePayload,$taskRoot)) --output (Join-Path $taskOutput 'cpu-preparation')
        if($LASTEXITCODE-ne0){throw 'CPU preparation check failed; keep its report.json.'}
        & $taskDotnet $taskDll scene-frame-preparation-probe --gpu --payload ([IO.Path]::GetFullPath($CpuFramePayload,$taskRoot)) --output (Join-Path $taskOutput 'scene-frame-preparation')
        if($LASTEXITCODE-ne0){throw 'Typed Scene frame preparation check failed; keep its report.json.'}
    }
}
Write-Host ('Passed '+$taskOutput)
