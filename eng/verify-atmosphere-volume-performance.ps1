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
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new workspace output directory.'
}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskDll=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDotnet -PathType Leaf)-or-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){
    throw 'A built CoreCLR PipelineProbe and workspace dotnet runtime are required.'
}
if($Scope-ne'Cpu'-and-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'A built ShaderDirectory is required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
if($Scope-ne'Gpu'){
    & $taskDotnet $taskDll atmosphere-low-api-probe > (Join-Path $taskOutput 'cpu.json')
    if($LASTEXITCODE-ne0){throw 'Low resolution API check failed; see cpu.json.'}
}
$taskReuseArgs=@('compute-reuse-probe','--engine-root',$taskRoot,'--output',(Join-Path $taskOutput 'reuse'))
if($Scope-ne'Cpu'){$taskReuseArgs+=@('--gpu','--shaders',$taskShaders)}
& $taskDotnet $taskDll @taskReuseArgs
if($LASTEXITCODE-ne0){throw 'Compute reuse check failed; see reuse/report.json.'}
if($Scope-ne'Cpu'){
    foreach($taskCheck in @(
        @{Command='volume-precision-gpu-probe';Output='precision'},
        @{Command='volume-resolution-gpu-probe';Output='volume'},
        @{Command='atmosphere-low-gpu-probe';Output='atmosphere'}
    )){
        & $taskDotnet $taskDll $taskCheck.Command --engine-root $taskRoot --shaders $taskShaders --output (Join-Path $taskOutput $taskCheck.Output)
        if($LASTEXITCODE-ne0){throw ($taskCheck.Command+' failed; see '+$taskCheck.Output+'/report.json.')}
    }
}
Write-Host ('Passed '+$taskOutput)
