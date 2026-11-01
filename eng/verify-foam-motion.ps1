#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('api','gpu','cost')][string]$Phase='gpu',
    [string]$ShaderDirectory,
    [string]$PackagePath,
    [string]$BaselinePath,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskDll=Join-Path ([IO.Path]::GetFullPath($ProductDirectory,$taskRoot)) 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){throw 'Built CoreCLR PipelineProbe required.'}
$taskArguments=@('foam-motion','--engine-root',$taskRoot,'--output',$taskOutput,'--phase',$Phase)
if($Gpu){
    if([string]::IsNullOrWhiteSpace($ShaderDirectory)){throw 'ShaderDirectory required.'}
    $taskArguments+=@('--gpu','--shaders',[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot))
}
if($Phase-eq'cost'){
    if([string]::IsNullOrWhiteSpace($PackagePath)-or[string]::IsNullOrWhiteSpace($BaselinePath)){throw 'PackagePath and BaselinePath required.'}
    $taskArguments+=@('--package',[IO.Path]::GetFullPath($PackagePath,$taskRoot),'--baseline',[IO.Path]::GetFullPath($BaselinePath,$taskRoot))
}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') $taskDll @taskArguments
if($LASTEXITCODE-ne0){throw 'Foam/Motion verification failed; original evidence retained.'}
Write-Output ('Foam/Motion '+$Phase+' passed: '+$taskOutput)
