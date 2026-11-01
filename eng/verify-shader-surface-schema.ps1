#Requires -Version 7
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$out=[IO.Path]::GetFullPath($OutputDirectory,$root)
if(!$out.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path $out)){throw 'A new output directory inside the workspace is required.'}
New-Item -ItemType Directory -Path $out | Out-Null
$dot=Join-Path $root '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$engine=Join-Path $root 'src/Engine.Rendering/Engine.Rendering.csproj'
$probe=Join-Path $root 'tests/Engine.Rendering.SurfaceSchema.Probe/Engine.Rendering.SurfaceSchema.Probe.csproj'
function Run([string]$name,[string[]]$arguments){
 & $dot @arguments *> (Join-Path $out "$name.log")
 if($LASTEXITCODE -ne 0){throw "$name failed; evidence retained in $out"}
}
Run 'engine-restore' @('restore',$engine,'-r','win-x64','-p:PublishAot=true','--locked-mode','-p:NuGetAudit=false')
Run 'engine-build' @('build',$engine,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',(Join-Path $out 'engine'))
$assembly=Join-Path $out 'engine/Engine.Rendering.dll'
Run 'probe-restore' @('restore',$probe,'--locked-mode','-p:NuGetAudit=false',"-p:EngineRenderingAssembly=$assembly")
Run 'probe-build' @('build',$probe,'-c','Release','--no-restore',"-p:EngineRenderingAssembly=$assembly",'-o',(Join-Path $out 'probe'))
$dll=Join-Path $out 'probe/Engine.Rendering.SurfaceSchema.Probe.dll'
Run 'writer' @($dll,'write',(Join-Path $out 'saved'))
Run 'reader' @($dll,'read',(Join-Path $out 'saved'))
Write-Output "Schema surface roundtrip passed: $out"
