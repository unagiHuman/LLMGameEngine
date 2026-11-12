#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/cache-budget-default-sdk';$game=Join-Path $work 'artifacts/cache-budget-game';$product=Join-Path $work 'artifacts/cache-budget-game-product';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-cache-budget-default/stage1/skeleton.ppm'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Name CacheSkeleton -OutputDirectory $game;if($LASTEXITCODE){exit $LASTEXITCODE}
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product;if($LASTEXITCODE){exit $LASTEXITCODE}
$env:MINIGAME_SHADERS=Join-Path $sdk 'shaders';& (Join-Path $work '.tools/dotnet/dotnet.exe') (Join-Path $product 'CacheSkeleton.dll') --capture $out;if($LASTEXITCODE){exit $LASTEXITCODE}
$hash=(Get-FileHash $out -Algorithm SHA256).Hash.ToLowerInvariant();Write-Output "SKELETON_SHA256 $hash";if($hash -cne '0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a'){throw 'skeleton image mismatch'}
