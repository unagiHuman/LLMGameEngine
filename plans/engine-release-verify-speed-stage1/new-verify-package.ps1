#Requires -Version 7
param([Parameter(Mandatory)][ValidateSet('before1','before1r','before2','after1','after2','final1','final2')][string]$Run)
. "$PSScriptRoot/common.ps1"
$product="$stage/new-$Run-product";$before="$stage/new-$Run-hash-before.json";$after="$stage/new-$Run-hash-after.json";$receipt="$stage/new-$Run-distribution.json";$zip="$stage/new-$Run.zip"
if($Run.StartsWith('after')){$sdk="$work/artifacts/rv-candidate-sdk"}
if($Run.StartsWith('final')){$sdk="$work/artifacts/rv-candidate-sdk-final"}
$env:RV_SDK=$sdk;$env:RV_EVIDENCE="$stage/new-$Run-evidence";$env:ENGINE_GAME_CACHE_DIRECTORY="$stage/new-$Run-driver-cache"
Measure-Process "new-$Run-hash-before" 'pwsh' @('-NoProfile','-File',"$scripts/product-hashes.ps1",'-Product',$product,'-Output',$before)
With-Gpu "new-$Run-verify" {Measure-Process "new-$Run-verify" 'pwsh' @('-NoProfile','-File',"$sdk/verify-game.ps1",'-ProductDirectory',$product,'-FullValidationScript',"$scripts/new-validation-adapter.ps1")}
Measure-Process "new-$Run-hash-after" 'pwsh' @('-NoProfile','-File',"$scripts/product-hashes.ps1",'-Product',$product,'-Output',$after)
if([IO.File]::ReadAllText($before) -cne [IO.File]::ReadAllText($after)){throw 'RV_PRODUCT_CHANGED_DURING_VERIFICATION'}
[ordered]@{receiptKind='distribution-validation';distributionValidated=$true;status='passed';productDirectory=[IO.Path]::GetFullPath($product);productInventorySha256=(Get-FileHash -LiteralPath $after -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json|Set-Content -LiteralPath $receipt -Encoding utf8
With-Gpu "new-$Run-package" {Measure-Process "new-$Run-package" 'pwsh' @('-NoProfile','-File',"$sdk/package-game.ps1",'-ProductDirectory',$product,'-Receipt',$receipt,'-OutputZip',$zip,'-FullValidationScript',"$scripts/new-validation-adapter.ps1",'-PackageVerificationScript',"$scripts/new-package-adapter.ps1")}
