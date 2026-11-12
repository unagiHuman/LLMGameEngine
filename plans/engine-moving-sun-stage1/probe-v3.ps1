#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe';$product=Join-Path $work 'artifacts/moving-sun-probe-v3';$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage1/probe-v3'
& node eng/api-discovery-inventory.cjs verify;if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet build src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj -c Release --no-restore -m:1 -o $product;if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet (Join-Path $product 'Engine.Rendering.PipelineProbe.dll') directional-sun-values --output $out --engine-root $work --shaders (Join-Path $sdk 'shaders');if($LASTEXITCODE){exit $LASTEXITCODE}
& pwsh -NoProfile -File eng/verify-shadow-projection-values.ps1 -OutputDirectory artifacts/moving-sun-oldsetters-v3 -ProductDirectory $product -ShaderDirectory (Join-Path $sdk 'shaders') -Runtime CoreCLR
exit $LASTEXITCODE
