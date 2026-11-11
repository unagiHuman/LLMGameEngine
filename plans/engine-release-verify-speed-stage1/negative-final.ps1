param([switch]$Candidate,[switch]$Final)
. "$PSScriptRoot/common.ps1"
if($Candidate){$sdk="$work/artifacts/rv-candidate-sdk"}
if($Final){$sdk="$work/artifacts/rv-candidate-sdk-final"}
$tag=if($Final){'production-candidate'}elseif($Candidate){'candidate'}else{'final'}
$game="$work/artifacts/rv-b1/src/CoastalShallows";$fixture="$work/artifacts/rv-negative";$flow="$work/eng/binary-sdk/invoke-verified-sdk.ps1"
if($Candidate -or $Final){
 $original=Get-Content -LiteralPath "$game/game-sdk-manifest.json" -Raw|ConvertFrom-Json
 $game="$work/artifacts/rv-negative-$tag-game";if(Test-Path -LiteralPath $game){throw 'candidate fixture exists'}
 [IO.Directory]::CreateDirectory($game)|Out-Null
 $original.binarySdk.sdkRoot=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/')
 $original.binarySdk.manifestSha256=(Get-FileHash -LiteralPath "$sdk/binary-sdk.json").Hash.ToLowerInvariant()
 $original|ConvertTo-Json -Depth 30|Set-Content -LiteralPath "$game/game-sdk-manifest.json" -Encoding utf8
 $flow="$sdk/invoke-verified-sdk.ps1"
}
function Check-Failure([string]$name,[string]$scriptPath,[string[]]$childArguments,[string]$code){
 $json=ConvertTo-Json -InputObject $childArguments -Compress;$log=Join-Path $stage "negative-$tag-$name.log"
 & pwsh -NoProfile -File $flow -Project $game -SdkRoot $sdk -Dotnet $dotnet -Script $scriptPath -ScriptArgumentsJson $json *> $log
 if($LASTEXITCODE -eq 0 -or (Get-Content -LiteralPath $log -Raw) -notmatch [regex]::Escape($code)){throw "RV_NEGATIVE_AFTER_FAILED $name"}
}
Check-Failure 'product' "$sdk/verify-game.ps1" @('-ProductDirectory',"$fixture/corrupt-product",'-FullValidationScript',"$scripts/b-integrity-adapter.ps1") 'RV_PRODUCT_CORRUPT'
Check-Failure 'iteration' "$sdk/verify-game.ps1" @('-ProductDirectory',"$fixture/iteration-product",'-FullValidationScript',"$scripts/b-integrity-adapter.ps1") 'GAME_SHADER_ITERATION_NOT_RELEASABLE'
Check-Failure 'zip' "$scripts/b-zip-step.ps1" @('-Step','hash','-Product',"$work/artifacts/rv-b1/deliverables/before1/CoastalShallows",'-Zip',"$fixture/tampered.zip",'-ExtractRoot',"$fixture/extracted") 'RV_ZIP_HASH'
@{corruptProductRejected=$true;iterationShaderRejected=$true;modifiedZipRejected=$true;flow='protected';candidate=[bool]($Candidate -or $Final)}|ConvertTo-Json|Set-Content "$stage/negative-$tag.json" -Encoding utf8
