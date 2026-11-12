#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage1/probe-v1';$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk'
& (Join-Path $work '.tools/dotnet/dotnet.exe') (Join-Path $work 'artifacts/moving-sun-probe/Engine.Rendering.PipelineProbe.dll') directional-sun-values --output $out --engine-root $work --shaders (Join-Path $sdk 'shaders')
exit $LASTEXITCODE
