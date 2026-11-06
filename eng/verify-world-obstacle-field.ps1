#Requires -Version 7.0
# World obstacle field: CPU bake/payload/rejection/source generation, and with -Gpu the GPU bilinear reads
# against the CPU reference plus native resource reclamation. Windows CoreCLR.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ShaderDirectory,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NuGetAudit='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
function Invoke-Step([string]$Name,[string]$Command,[string[]]$Arguments){
    & $Command @Arguments *> (Join-Path $taskOutput ($Name+'.log'))
    if($LASTEXITCODE-ne0){throw ('World obstacle field step failed: '+$Name+'; original evidence retained.')}
}
Invoke-Step 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
$taskProduct=Join-Path $taskOutput 'build'
Invoke-Step 'build' $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskProduct)
$taskDll=Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'
& $taskDotnet $taskDll 'world-obstacle-field-api' > (Join-Path $taskOutput 'api.json')
if($LASTEXITCODE-ne0){throw 'World obstacle field API checks failed; original evidence retained.'}
if($Gpu){
    if([string]::IsNullOrWhiteSpace($ShaderDirectory)){
        Invoke-Step 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'))
        $taskShaders=Join-Path $taskOutput 'shaders/a'
    }else{$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)}
    & $taskDotnet $taskDll 'world-obstacle-field-gpu' '--output' (Join-Path $taskOutput 'gpu') '--engine-root' $taskRoot '--shaders' $taskShaders
    if($LASTEXITCODE-ne0){throw 'World obstacle field GPU checks failed; original evidence retained.'}
}
Write-Output ('World obstacle field passed: '+$taskOutput)
