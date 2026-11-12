#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
& node plans/engine-llm-api-discovery-stage2/verify-shards.cjs artifacts/api-search-fixture2
if($LASTEXITCODE){exit $LASTEXITCODE}
& node eng/api-discovery-inventory.cjs verify
if($LASTEXITCODE){exit $LASTEXITCODE}
& (Join-Path $work '.tools/dotnet/dotnet.exe') build src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj -c Release --no-restore -m:1
exit $LASTEXITCODE
