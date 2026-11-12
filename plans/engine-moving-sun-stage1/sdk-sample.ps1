#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/moving-sun-private-sdk'
$game=Join-Path $work 'artifacts/moving-sun-sdk-game'
$product=Join-Path $work 'artifacts/moving-sun-sdk-game-product'
$capture='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage1/sdk-sample'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name MovingSunStage1 -OutputDirectory $game -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-named-sun/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/MovingSunStage1.dll" $sdk $capture
exit $LASTEXITCODE
