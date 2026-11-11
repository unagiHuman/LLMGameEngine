param([switch]$Candidate,[switch]$Final)
. "$PSScriptRoot/common.ps1"
if($Candidate){$sdk="$work/artifacts/rv-candidate-sdk"}
if($Final){$sdk="$work/artifacts/rv-candidate-sdk-final"}
$original='C:/Users/tiger/UnityProj/games/cmp-B-1';$copy="$work/artifacts/rv-b1";$left=Join-Path $original 'src/CoastalShallows';$right=Join-Path $copy 'src/CoastalShallows';$different=@();$count=0
foreach($f in Get-ChildItem -LiteralPath $left -Filter '*.cs' -File -Recurse){$rel=[IO.Path]::GetRelativePath($left,$f.FullName);if($rel -match '(^|[\\/])(bin|obj)([\\/]|$)'){continue};$target=Join-Path $right $rel;$count++;if(-not [IO.File]::Exists($target) -or (Get-FileHash -LiteralPath $f.FullName).Hash -cne (Get-FileHash -LiteralPath $target).Hash){$different+=$rel}}
foreach($name in @('build-product.ps1','verify.ps1','package-zip.ps1')){$old="`$sdk = [IO.Path]::GetFullPath((Join-Path `$root '../sdk-cmp/20261107-015646-ac8107c/EngineSdk'))";$new="`$sdk = '"+$sdk.Replace("'","''")+"'";$expected=[IO.File]::ReadAllText((Join-Path $original "scripts/$name")).Replace($old,$new);$actual=[IO.File]::ReadAllText((Join-Path $copy "scripts/$name"));if($expected -cne $actual){$different+="scripts/$name"}}
if($different.Count){throw "B_COPY_CHANGED: $($different -join ',')"};$name=if($Final){'b-copy-validation-final.json'}elseif($Candidate){'b-copy-validation-candidate.json'}else{'b-copy-validation.json'};@{csharpFiles=$count;csharpIdentical=$true;scriptsOnlySdkReferenceChanged=$true}|ConvertTo-Json|Set-Content (Join-Path $stage $name) -Encoding utf8
