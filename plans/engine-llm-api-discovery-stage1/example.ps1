#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/api-discovery-sdk';$game=Join-Path $work 'artifacts/api-disc-game';$product=Join-Path $work 'artifacts/api-disc-product';$capture=Join-Path $work 'artifacts/api-disc-capture';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name ShadowDiscovery -OutputDirectory $game -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-forward-shadow/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/ShadowDiscovery.dll" "$sdk/shaders" $capture;exit $LASTEXITCODE
