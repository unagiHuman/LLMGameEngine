#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ShaderDirectory,
    [ValidateSet('choppy','cascade','environment','motion','coast','underwater','interaction','api','cost')][string]$Phase='choppy',
    [string]$PackagePath,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskDll=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){throw 'A built CoreCLR PipelineProbe is required.'}
$taskArguments=@('ocean-priority','--engine-root',$taskRoot,'--output',$taskOutput,'--phase',$Phase)
if($Phase-eq'cost'){
    if([string]::IsNullOrWhiteSpace($PackagePath)){throw 'PackagePath is required for cost verification.'}
    $taskArguments+=@('--package',[IO.Path]::GetFullPath($PackagePath,$taskRoot))
}
if($Gpu){
    if([string]::IsNullOrWhiteSpace($ShaderDirectory)){throw 'ShaderDirectory is required for GPU verification.'}
    $taskArguments+=@('--gpu','--shaders',[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot))
}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') $taskDll @taskArguments
if($LASTEXITCODE-ne0){throw 'Ocean verification failed; original evidence retained.'}
Write-Output ('Ocean '+$Phase+' passed: '+$taskOutput)
