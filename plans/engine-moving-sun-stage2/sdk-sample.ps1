#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/moving-sun-stage2-private-sdk'
$game=Join-Path $work 'artifacts/moving-sun-stage2-sdk-game'
$product=Join-Path $work 'artifacts/moving-sun-stage2-sdk-game-product'
$capture='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/sdk-sample'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name MovingSunStage2 -OutputDirectory $game -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-outdoor-sun/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/MovingSunStage2.dll" $sdk $capture
exit $LASTEXITCODE
