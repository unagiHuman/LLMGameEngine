#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$source=Join-Path $work 'artifacts/moving-sun-stage2-probe-v1'
$product=Join-Path $work 'artifacts/moving-sun-stage2-sample-preflight-v2'
$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk'
$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/sample-preflight-v2'
if(Test-Path $product){throw 'Use a new preflight product.'}
Copy-Item -LiteralPath $source -Destination $product -Recurse
Copy-Item -LiteralPath "$sdk/lib/scene-window/coreclr/Engine.Gameplay.dll" -Destination $product
Copy-Item -LiteralPath "$work/artifacts/moving-sun-sdk-game-product/MovingSunStage1.deps.json" -Destination $product
& $dotnet exec --depsfile "$product/MovingSunStage1.deps.json" --runtimeconfig "$product/Engine.Rendering.PipelineProbe.runtimeconfig.json" "$product/SampleCompile.exe" $sdk $out
exit $LASTEXITCODE
