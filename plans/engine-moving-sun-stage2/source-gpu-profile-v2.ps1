#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
$env:ENGINE_GPU_PROFILE_DIRECTORY='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/source-profile-v2'
$env:SUN2_TEST_PROFILE='1'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk'
$product=Join-Path $work 'artifacts/moving-sun-stage2-profile-v2'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/deferred-profile-v2'
& $dotnet build src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj -c Release --no-restore -m:1 -o $product
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/Engine.Rendering.PipelineProbe.dll" directional-sun-deferred --output $out --engine-root $work --shaders "$sdk/shaders"
exit $LASTEXITCODE
