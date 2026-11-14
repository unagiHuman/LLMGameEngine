#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$Receipt,
    [Parameter(Mandatory)][string]$OutputZip,
    [Parameter(Mandatory)][string]$FullValidationScript,
    [Parameter(Mandatory)][string]$PackageVerificationScript,
    [string]$Dotnet,
    [string]$FullValidationReceipt
)
$ErrorActionPreference='Stop'
$product=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory))
$receiptPath=[IO.Path]::GetFullPath($Receipt)
$zip=[IO.Path]::GetFullPath($OutputZip)
if(-not [IO.File]::Exists($receiptPath)){throw 'DISTRIBUTION_RECEIPT_REQUIRED'}
try {$receiptData=Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json} catch {throw 'DISTRIBUTION_RECEIPT_INVALID'}
if($receiptData.receiptKind -cne 'distribution-validation' -or $receiptData.distributionValidated -isnot [bool] -or $receiptData.distributionValidated -ne $true -or $receiptData.status -cne 'passed'){
    throw 'DISTRIBUTION_RECEIPT_REQUIRED: daily Build/check receipts do not validate distribution.'
}
if($receiptData.productDirectory -isnot [string] -or [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($receiptData.productDirectory)) -ine $product){throw 'DISTRIBUTION_RECEIPT_PRODUCT'}
if(-not [IO.Directory]::Exists($product)){throw 'DISTRIBUTION_PRODUCT_REQUIRED'}
# Existing game-owned receipts remain supported. A receipt that supplies a
# product hash is bound to all product files at every acceptance boundary.
$hasProductHash=$null -ne $receiptData.PSObject.Properties['productSha256']
if($hasProductHash){
    . (Join-Path $PSScriptRoot 'distribution-product.ps1')
    $null=Assert-DistributionProductIdentity $product $receiptData.productSha256
}
. (Join-Path $PSScriptRoot 'dotnet-host.ps1')
$dotnet=if($PSBoundParameters.ContainsKey('Dotnet')){Resolve-BinarySdkDotnet -SdkRoot $PSScriptRoot -ExplicitPath $Dotnet}else{Resolve-BinarySdkDotnet -SdkRoot $PSScriptRoot}
$generator=Join-Path $PSScriptRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'
& $dotnet $generator --verify-release-shaders $product
if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: product Shader scan failed.'}
if(Test-Path -LiteralPath $zip){throw 'DISTRIBUTION_OUTPUT_EXISTS: choose a new archive path.'}
foreach($script in @($FullValidationScript,$PackageVerificationScript)){
    if(-not [IO.File]::Exists([IO.Path]::GetFullPath($script)) -or [IO.Path]::GetExtension($script) -ine '.ps1'){throw 'DISTRIBUTION_FULL_CHECK_REQUIRED'}
}
# All package checks remain mandatory even when the full check is reused.
. (Join-Path $PSScriptRoot 'distribution-product.ps1')
$reuse=$false
if($FullValidationReceipt){$key=Get-FullValidationKey $product $FullValidationScript;$reuse=Test-FullValidationReceipt $FullValidationReceipt $key}
if($reuse){Write-Output ('DISTRIBUTION_FULL_CHECK_REUSED: '+[IO.Path]::GetFullPath($FullValidationReceipt))}else{
    & pwsh -NoProfile -File ([IO.Path]::GetFullPath($FullValidationScript)) -ProductDirectory $product
    if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_FULL_CHECK_FAILED'}
}
if($hasProductHash){$null=Assert-DistributionProductIdentity $product $receiptData.productSha256}
& $dotnet $generator --verify-release-shaders $product
if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: product changed during verification.'}
& pwsh -NoProfile -File ([IO.Path]::GetFullPath($PackageVerificationScript)) -ProductDirectory $product -OutputZip $zip
if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_PACKAGE_CHECK_FAILED'}
if(-not [IO.File]::Exists($zip)){throw 'DISTRIBUTION_ARCHIVE_MISSING'}
if($hasProductHash){$null=Assert-DistributionProductIdentity $product $receiptData.productSha256}
& $dotnet $generator --verify-release-shader-zip $zip
if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: archive Shader scan failed.'}
if($hasProductHash){$null=Assert-DistributionProductIdentity $product $receiptData.productSha256}
Write-Output ('Distribution archive checked by game-owned adapters: '+$zip)
