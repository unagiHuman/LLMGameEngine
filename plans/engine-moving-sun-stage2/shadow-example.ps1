#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/moving-sun-stage2-private-sdk';$game=Join-Path $work 'artifacts/moving-sun-stage2-old-shadow-game';$product=Join-Path $work 'artifacts/moving-sun-stage2-old-shadow-product';$capture=Join-Path $work 'artifacts/moving-sun-stage2-old-shadow-capture';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name ShadowDiscovery -OutputDirectory $game -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-forward-shadow/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet;if($LASTEXITCODE){exit $LASTEXITCODE}
$result=& $dotnet "$product/ShadowDiscovery.dll" "$sdk/shaders" $capture
$code=$LASTEXITCODE
$result|Write-Output
if($code){exit $code}
$expected='before=bfc5eebea74c919f683a54db058091a5d80069dd1d3500360595ebe7faf53f34 after=b33def402d0a46e024fffedaba7eca6626b2e863606fed6bffe4a05718808282'
if(($result -join "`n") -notlike "*$expected*"){throw 'Original shadow RGBA image hashes differ.'}
