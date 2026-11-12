#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/api-discovery-sdk'
$game=Join-Path $work 'artifacts/api-stage2-outdoor-preflight-game'
$product=Join-Path $work 'artifacts/api-stage2-outdoor-preflight-product'
$cpu=Join-Path $work 'artifacts/api-stage2-outdoor-preflight-cpu'
$capture=Join-Path $work 'artifacts/api-stage2-outdoor-preflight-capture'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name OutdoorDiscovery -OutputDirectory $game -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item 'eng/binary-sdk/examples/outdoor-sky-fog/Program.cs' "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/OutdoorDiscovery.dll" $sdk $cpu --self-test
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/OutdoorDiscovery.dll" $sdk $capture
exit $LASTEXITCODE
