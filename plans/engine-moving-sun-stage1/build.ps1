#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
& (Join-Path $work '.tools/dotnet/dotnet.exe') build src/Engine.Rendering.Vulkan/Engine.Rendering.Vulkan.csproj -c Release --no-restore -m:1
exit $LASTEXITCODE
