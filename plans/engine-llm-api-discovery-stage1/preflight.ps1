#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/cache-budget-default-sdk';$game=Join-Path $work 'artifacts/api-disc-preflight-game';$product=Join-Path $work 'artifacts/api-disc-preflight-product';$capture=Join-Path $work 'artifacts/api-disc-preflight-capture';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
if(-not(Test-Path "$sdk/binary-sdk.json")){throw 'Prior private SDK fixture unavailable'}
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name ShadowTrial -OutputDirectory $game -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath (Join-Path $work 'eng/binary-sdk/examples/moving-forward-shadow/Program.cs') -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/ShadowTrial.dll" "$sdk/shaders" $capture;exit $LASTEXITCODE
