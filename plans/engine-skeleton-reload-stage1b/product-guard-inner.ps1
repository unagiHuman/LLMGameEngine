#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture';$devGame=Join-Path $stage 'cpu-fixture/ProbeCpu';$devProduct=Join-Path $stage 'cpu-fixture/prebuild'
$output=Join-Path $stage 'product-guard/dev'
$result=& pwsh -NoProfile -File (Join-Path $fixture 'run-game.ps1') -Project $devGame -ProductDirectory $devProduct -Dotnet $dotnet -OutputDirectory $output -Smoke -Frames 1 2>&1
if($LASTEXITCODE -eq 0 -or ($result -join "`n") -notmatch 'GAME_RUN_PRODUCT_STALE'){throw 'DEVELOPMENT_PRODUCT_ACCEPTED'}
if(Test-Path -LiteralPath $output){throw 'DEVELOPMENT_PRODUCT_LAUNCHED'}
Write-Host 'DEVELOPMENT_PRODUCT_STALE_GUARD_PASS'
$game=Join-Path $stage 'release-baseline/EmptySkeleton';$product=Join-Path $stage 'release-baseline/EmptySkeleton-product';$source=Join-Path $game 'GameRules.cs';$bytes=[IO.File]::ReadAllBytes($source)
try{
 Add-Content -LiteralPath $source -Value '// deliberately stale source'
 $output=Join-Path $stage 'product-guard/stale'
 $result=& pwsh -NoProfile -File (Join-Path $fixture 'run-game.ps1') -Project $game -ProductDirectory $product -Dotnet $dotnet -OutputDirectory $output -Smoke -Frames 1 2>&1
 if($LASTEXITCODE -eq 0 -or ($result -join "`n") -notmatch 'GAME_RUN_PRODUCT_STALE'){throw 'STALE_PRODUCT_ACCEPTED'}
 if(Test-Path -LiteralPath $output){throw 'STALE_PRODUCT_LAUNCHED'}
 Write-Host 'CHANGED_SOURCE_STALE_GUARD_PASS'
}finally{[IO.File]::WriteAllBytes($source,$bytes)}
