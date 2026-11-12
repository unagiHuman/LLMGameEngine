#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/moving-sun-stage2-private-sdk-v2'
$game=Join-Path $work 'artifacts/moving-sun-stage2-sdk-game-v2'
$product=Join-Path $work 'artifacts/moving-sun-stage2-sdk-product-v2'
$capture='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/sdk-sample-v2'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name MovingSunStage2v2 -OutputDirectory $game -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-outdoor-sun/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
$result=& $dotnet "$product/MovingSunStage2v2.dll" $sdk $capture
$code=$LASTEXITCODE
$result|Write-Output
if($code){exit $code}
if(($result -join "`n") -notmatch 'RENDER_SUN_DEPENDENCIES_UNVERIFIED'){throw 'The author dependency warning was not displayed.'}
