#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ShaderDirectory,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskDll=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){throw 'A built CoreCLR PipelineProbe is required.'}
$taskArguments=@('water-foam-fft','--engine-root',$taskRoot,'--output',$taskOutput)
if($Gpu){
    if([string]::IsNullOrWhiteSpace($ShaderDirectory)){throw 'ShaderDirectory is required for GPU verification.'}
    $taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
    foreach($taskName in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','geometry-validate.comp.spv','finite-validation.comp.spv')){
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskName) -PathType Leaf)){throw ('Missing fixed shader: '+$taskName)}
    }
    $taskArguments+=@('--gpu','--shaders',$taskShaders)
}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') $taskDll @taskArguments
if($LASTEXITCODE-ne0){throw 'Water foam/FFT verification failed; original evidence retained.'}
Write-Output ('Water foam/FFT passed: '+$taskOutput)
