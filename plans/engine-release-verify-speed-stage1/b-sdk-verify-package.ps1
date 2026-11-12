#Requires -Version 7
param([Parameter(Mandatory)][ValidateSet('before1','before2','after1','after2')][string]$Run)
. "$PSScriptRoot/common.ps1"
$copy="$work/artifacts/rv-b1";$product="$copy/deliverables/$Run/CoastalShallows";$env:RV_B_COPY=$copy;$env:RV_EVIDENCE="$stage/b-$Run-sdk-evidence";$env:RV_SDK=$sdk
if($Run.StartsWith('after')){$sdk="$work/artifacts/rv-candidate-sdk";$env:RV_SDK=$sdk}
$before="$stage/b-$Run-sdk-hash-before.json";$after="$stage/b-$Run-sdk-hash-after.json";$receipt="$stage/b-$Run-sdk-receipt.json";$zip="$stage/b-$Run-sdk.zip"
Measure-Process "b-$Run-sdk-hash-before" 'pwsh' @('-NoProfile','-File',"$scripts/product-hashes.ps1",'-Product',$product,'-Output',$before)
With-Gpu "b-$Run-sdk-verify" {Measure-Process "b-$Run-sdk-verify" 'pwsh' @('-NoProfile','-File',"$sdk/verify-game.ps1",'-ProductDirectory',$product,'-FullValidationScript',"$scripts/b-validation-adapter.ps1")}
Measure-Process "b-$Run-sdk-hash-after" 'pwsh' @('-NoProfile','-File',"$scripts/product-hashes.ps1",'-Product',$product,'-Output',$after)
if([IO.File]::ReadAllText($before) -cne [IO.File]::ReadAllText($after)){throw 'RV_B_PRODUCT_CHANGED_DURING_VERIFICATION'}
[ordered]@{receiptKind='distribution-validation';distributionValidated=$true;status='passed';productDirectory=[IO.Path]::GetFullPath($product);productInventorySha256=(Get-FileHash -LiteralPath $after -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json|Set-Content -LiteralPath $receipt -Encoding utf8
With-Gpu "b-$Run-sdk-package" {Measure-Process "b-$Run-sdk-package" 'pwsh' @('-NoProfile','-File',"$sdk/package-game.ps1",'-ProductDirectory',$product,'-Receipt',$receipt,'-OutputZip',$zip,'-FullValidationScript',"$scripts/b-validation-adapter.ps1",'-PackageVerificationScript',"$scripts/b-package-adapter.ps1")}
