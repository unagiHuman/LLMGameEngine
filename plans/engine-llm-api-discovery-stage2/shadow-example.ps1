#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/api-discovery-stage2-sdk';$game=Join-Path $work 'artifacts/api-stage2-shadow-game';$product=Join-Path $work 'artifacts/api-stage2-shadow-product';$capture=Join-Path $work 'artifacts/api-stage2-shadow-capture';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name ShadowDiscovery -OutputDirectory $game -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-forward-shadow/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/ShadowDiscovery.dll" "$sdk/shaders" $capture;exit $LASTEXITCODE

