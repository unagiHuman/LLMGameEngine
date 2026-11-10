#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$Receipt,
    [Parameter(Mandatory)][string]$OutputZip,
    [Parameter(Mandatory)][string]$FullValidationScript,
    [Parameter(Mandatory)][string]$PackageVerificationScript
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
if(Test-Path -LiteralPath $zip){throw 'DISTRIBUTION_OUTPUT_EXISTS: choose a new archive path.'}
foreach($script in @($FullValidationScript,$PackageVerificationScript)){
    if(-not [IO.File]::Exists([IO.Path]::GetFullPath($script)) -or [IO.Path]::GetExtension($script) -ine '.ps1'){throw 'DISTRIBUTION_FULL_CHECK_REQUIRED'}
}
# These game-owned adapters must fail on any audit, input, ZIP or post-ZIP check failure.
# They are mandatory: daily checks and receipt flags cannot replace either invocation.
& pwsh -NoProfile -File ([IO.Path]::GetFullPath($FullValidationScript)) -ProductDirectory $product
if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_FULL_CHECK_FAILED'}
& pwsh -NoProfile -File ([IO.Path]::GetFullPath($PackageVerificationScript)) -ProductDirectory $product -OutputZip $zip
if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_PACKAGE_CHECK_FAILED'}
if(-not [IO.File]::Exists($zip)){throw 'DISTRIBUTION_ARCHIVE_MISSING'}
Write-Output ('Distribution archive checked by game-owned adapters: '+$zip)
