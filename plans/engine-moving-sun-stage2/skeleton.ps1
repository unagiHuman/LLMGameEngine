#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/moving-sun-stage2-private-sdk';$game=Join-Path $work 'artifacts/moving-sun-stage2-skeleton';$product=Join-Path $work 'artifacts/moving-sun-stage2-skeleton-product';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/skeleton.ppm';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Name DiscoveryDefault -OutputDirectory $game -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
$env:MINIGAME_SHADERS=Join-Path $sdk 'shaders';& $dotnet (Join-Path $product 'DiscoveryDefault.dll') --capture $out;if($LASTEXITCODE){exit $LASTEXITCODE}
$hash=(Get-FileHash $out -Algorithm SHA256).Hash.ToLowerInvariant();Write-Output "SKELETON_SHA256 $hash";if($hash -cne '0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a'){throw 'skeleton image mismatch'}
