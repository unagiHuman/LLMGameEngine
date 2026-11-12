#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& $dotnet build src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj -c Release --no-restore -m:1 -o artifacts/moving-sun-stage2-probe
exit $LASTEXITCODE
