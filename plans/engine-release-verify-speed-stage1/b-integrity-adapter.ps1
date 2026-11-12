#Requires -Version 7
param([Parameter(Mandatory)][string]$ProductDirectory)
$ErrorActionPreference='Stop';$bad=@();$listed=0
foreach($line in Get-Content -LiteralPath (Join-Path $ProductDirectory 'product-files.sha256')){if(-not $line.Trim()){continue};$hash,$rel=$line -split '  ',2;$listed++;$f=Join-Path $ProductDirectory $rel;if(-not(Test-Path -LiteralPath $f) -or (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant() -cne $hash){$bad+=$rel}}
if($listed -eq 0 -or $bad.Count){throw "RV_PRODUCT_CORRUPT: $($bad -join ',')"}
