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
if(-not(Test-Path -LiteralPath $taskDotnet -PathType Leaf)){throw 'The workspace dotnet runtime is required.'}
if(-not(Test-Path -LiteralPath $taskDll -PathType Leaf)){throw 'A built CoreCLR PipelineProbe is required.'}
if($Scope-ne'Cpu'-and-not(Test-Path -LiteralPath $taskShaders -PathType Container)){
    throw 'A built ShaderDirectory is required for GPU checks.'
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
if($Scope-ne'Gpu'){
    & $taskDotnet $taskDll atmosphere-api-probe > (Join-Path $taskOutput 'cpu.json')
    if($LASTEXITCODE-ne0){throw 'Atmosphere API check failed; see cpu.json.'}
}
if($Scope-ne'Cpu'){
    $taskGpuChecks=@(
        @{Command='atmosphere-lookup-gpu-probe';Output='gpu-lookup'},
        @{Command='atmosphere-transport-gpu-probe';Output='gpu-transport'},
        @{Command='atmosphere-runtime-gpu-probe';Output='gpu-runtime'},
        @{Command='cloud-gpu-probe';Output='gpu-cloud'}
    )
    foreach($taskGpuCheck in $taskGpuChecks){
        $taskGpuOutput=Join-Path $taskOutput $taskGpuCheck.Output
        & $taskDotnet $taskDll $taskGpuCheck.Command --engine-root $taskRoot --shaders $taskShaders --output $taskGpuOutput
        if($LASTEXITCODE-ne0){throw ($taskGpuCheck.Command+' failed; see '+(Join-Path $taskGpuOutput 'report.json')+'.')}
    }
}
Write-Host ('Passed '+$taskOutput)
