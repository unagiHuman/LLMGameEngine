. "$PSScriptRoot/common.ps1"
$game="$work/artifacts/rv-b1/src/CoastalShallows";$fixture="$work/artifacts/rv-negative";$flow="$work/eng/binary-sdk/invoke-verified-sdk.ps1"
function Check-Failure([string]$name,[string]$scriptPath,[string[]]$childArguments,[string]$code){
 $json=ConvertTo-Json -InputObject $childArguments -Compress;$log=Join-Path $stage "negative-after-$name.log"
 & pwsh -NoProfile -File $flow -Project $game -SdkRoot $sdk -Dotnet $dotnet -Script $scriptPath -ScriptArgumentsJson $json *> $log
 if($LASTEXITCODE -eq 0 -or (Get-Content -LiteralPath $log -Raw) -notmatch [regex]::Escape($code)){throw "RV_NEGATIVE_AFTER_FAILED $name"}
}
Check-Failure 'product' "$sdk/verify-game.ps1" @('-ProductDirectory',"$fixture/corrupt-product",'-FullValidationScript',"$scripts/b-integrity-adapter.ps1") 'RV_PRODUCT_CORRUPT'
Check-Failure 'iteration' "$sdk/verify-game.ps1" @('-ProductDirectory',"$fixture/iteration-product",'-FullValidationScript',"$scripts/b-integrity-adapter.ps1") 'GAME_SHADER_ITERATION_NOT_RELEASABLE'
Check-Failure 'zip' "$scripts/b-zip-step.ps1" @('-Step','hash','-Product',"$work/artifacts/rv-b1/deliverables/before1/CoastalShallows",'-Zip',"$fixture/tampered.zip",'-ExtractRoot',"$fixture/extracted") 'RV_ZIP_HASH'
@{corruptProductRejected=$true;iterationShaderRejected=$true;modifiedZipRejected=$true;flow='protected'}|ConvertTo-Json|Set-Content "$stage/negative-after.json" -Encoding utf8
