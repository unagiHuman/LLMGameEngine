#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk'
$product=Join-Path $work 'artifacts/moving-sun-stage2-probe-v2'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2'
& node eng/api-discovery-inventory.cjs verify
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet build src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj -c Release --no-restore -m:1 -o $product
if($LASTEXITCODE){exit $LASTEXITCODE}
$refs=@(Get-ChildItem "$work/.tools/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.12/ref/net10.0" -Filter '*.dll' -File)+@(Get-ChildItem $product -Filter 'Engine.*.dll' -File|Where-Object Name -ne 'Engine.Rendering.PipelineProbe.dll')+@(Get-Item "$sdk/lib/scene-window/coreclr/Engine.Gameplay.dll")
$refArgs=@($refs|ForEach-Object {'-r:'+$_.FullName})
& $dotnet "$work/.tools/dotnet/sdk/10.0.401/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib+ -nullable:enable -target:exe "-out:$product/SampleCompile.exe" @refArgs 'plans/engine-moving-sun-stage1/sample-global-usings.cs' 'eng/binary-sdk/examples/moving-outdoor-sun/Program.cs'
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/Engine.Rendering.PipelineProbe.dll" directional-sun-values --output "$out/forward-v2" --engine-root $work --shaders "$sdk/shaders"
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/Engine.Rendering.PipelineProbe.dll" directional-sun-deferred --output "$out/deferred-v2" --engine-root $work --shaders "$sdk/shaders"
exit $LASTEXITCODE
