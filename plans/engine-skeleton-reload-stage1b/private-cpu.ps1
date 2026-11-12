#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $work 'artifacts/skeleton-reload-stage1b-sdk';$game=Join-Path $stage 'private-cpu/Game';$product=Join-Path $stage 'private-cpu/product'
Measure-Process 'private-cpu-generate' 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','PrivateCpu','-OutputDirectory',$game,'-Dotnet',$dotnet)
Measure-Process 'private-cpu-development-build' 'pwsh' @('-NoProfile','-File',"$sdk/build-game.ps1",'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$dotnet,'-Development')
if(Test-Path -LiteralPath (Join-Path $product 'game-product.json')){throw 'PRIVATE_DEVELOPMENT_HAS_RECEIPT'}
Measure-Process 'private-cpu-selftest' $dotnet @((Join-Path $product 'PrivateCpu.dll'),'--self-test')
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json;$entry=@($manifest.files|Where-Object path -CEQ 'AGENTS.md')
if($entry.Count -ne 1 -or $entry[0].sha256 -ine (Get-FileHash -LiteralPath (Join-Path $game 'AGENTS.md') -Algorithm SHA256).Hash){throw 'PRIVATE_AGENTS_MANIFEST_MISMATCH'}
Write-Host 'PRIVATE_SDK_CPU_PASS'
