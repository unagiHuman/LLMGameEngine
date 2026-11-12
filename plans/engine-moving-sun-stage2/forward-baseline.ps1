#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk=Join-Path $work 'artifacts/moving-sun-stage2-private-sdk'
$game=Join-Path $work 'artifacts/moving-sun-stage2-forward-game'
$product=Join-Path $work 'artifacts/moving-sun-stage2-forward-product'
$capture='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/forward-baseline'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
& pwsh -NoProfile -File "$sdk/new-game.ps1" -Template scene-window -Name ForwardBaseline -OutputDirectory $game -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
Copy-Item -LiteralPath "$sdk/examples/moving-named-sun/Program.cs" -Destination "$game/Program.cs" -Force
& pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $dotnet
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet "$product/ForwardBaseline.dll" $sdk $capture
if($LASTEXITCODE){exit $LASTEXITCODE}
$expected=@{'high-wide'='1ce11e56a091ef511d34688c1ec78ff610e40abcdf52454b28f0bb2bdd01a3b2';'middle-wide'='2e6a026b23aa197c6005020bf16072adc33b4c288af3ea8a3660630f46019a06';'low-wide'='35cadd1aa096ecdd838b7ab82ae83ab1ff2b2e63a7e0d83fbf57d6ed3682c538'}
foreach($name in $expected.Keys){$hash=(Get-FileHash "$capture/$name.ppm" -Algorithm SHA256).Hash.ToLowerInvariant();Write-Output "$name $hash";if($hash -cne $expected[$name]){throw "Forward Sun image changed: $name"}}
