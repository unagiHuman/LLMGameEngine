#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$product=Join-Path $work 'artifacts/moving-sun-stage2-probe-v4'
$shaders=Join-Path $work 'artifacts/api-discovery-stage2-sdk/shaders'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/cloud-existing'
& pwsh -NoProfile -File eng/verify-shadow-projection-values.ps1 -OutputDirectory artifacts/moving-sun-stage2-oldsetters -ProductDirectory $product -ShaderDirectory $shaders -Runtime CoreCLR
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/Engine.Rendering.PipelineProbe.dll" cloud-ground-shadow-probe --output $out --engine-root $work --gpu --shaders $shaders
exit $LASTEXITCODE
