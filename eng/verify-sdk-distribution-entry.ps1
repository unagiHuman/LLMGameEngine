#Requires -Version 7.0
param([Parameter(Mandatory)][string]$DailyReceipt,[Parameter(Mandatory)][string]$ProductDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[string]$SdkRoot)
$ErrorActionPreference='Stop'
$out=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $out){throw 'Choose a new verification output.'};$null=New-Item -ItemType Directory -Path $out
$full=Join-Path $out 'full.ps1';$package=Join-Path $out 'package.ps1';$marker=Join-Path $out 'called.txt'
[IO.File]::WriteAllText($full,"param([string]`$ProductDirectory)`n'full' | Add-Content -LiteralPath '$($marker.Replace("'","''"))'`nexit 0`n")
[IO.File]::WriteAllText($package,"param([string]`$ProductDirectory,[string]`$OutputZip)`n'package' | Add-Content -LiteralPath '$($marker.Replace("'","''"))'`n[IO.Compression.ZipFile]::CreateFromDirectory(`$ProductDirectory,`$OutputZip)`nexit 0`n")
$entry=if($SdkRoot){Join-Path ([IO.Path]::GetFullPath($SdkRoot)) 'package-game.ps1'}else{Join-Path $PSScriptRoot 'binary-sdk/package-game.ps1'};$zip=Join-Path $out 'fixture.zip'
$log=Join-Path $out 'daily-rejected.log'
& pwsh -NoProfile -File $entry -ProductDirectory $ProductDirectory -Receipt $DailyReceipt -OutputZip $zip -FullValidationScript $full -PackageVerificationScript $package *> $log
if($LASTEXITCODE-eq0 -or -not(Select-String -LiteralPath $log -Quiet -SimpleMatch 'DISTRIBUTION_RECEIPT_REQUIRED') -or (Test-Path $marker) -or (Test-Path $zip)){throw 'Daily receipt was not rejected before validation and packaging.'}
$product=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory));$receipt=Join-Path $out 'full-fixture.json'
@{receiptKind='distribution-validation';distributionValidated=$true;status='passed';productDirectory=$product}|ConvertTo-Json|Set-Content -LiteralPath $receipt -Encoding utf8
& pwsh -NoProfile -File $entry -ProductDirectory $product -Receipt $receipt -OutputZip $zip -FullValidationScript $full -PackageVerificationScript $package *> (Join-Path $out 'fixture-only.log')
if($LASTEXITCODE-ne0 -or -not(Test-Path $zip) -or ((Get-Content $marker) -join ',') -cne 'full,package'){throw 'Both fixture adapters must run in order.'}
$failure=Join-Path $out 'fail.ps1';[IO.File]::WriteAllText($failure,"param([string]`$ProductDirectory)`nexit 3`n")
$zip2=Join-Path $out 'failed.zip';& pwsh -NoProfile -File $entry -ProductDirectory $product -Receipt $receipt -OutputZip $zip2 -FullValidationScript $failure -PackageVerificationScript $package *> (Join-Path $out 'full-failed.log')
if($LASTEXITCODE-eq0 -or (Test-Path $zip2) -or ((Get-Content $marker) -join ',') -cne 'full,package'){throw 'Failed full validation must stop before packaging.'}
Write-Host 'PASS daily receipt rejected; both fixture adapters required; failed validation stops packaging.'
