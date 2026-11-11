. "$PSScriptRoot/common.ps1"
$source="$work/artifacts/rv-b1/deliverables/before1/CoastalShallows";$fixture="$work/artifacts/rv-negative";if(Test-Path -LiteralPath $fixture){throw 'negative fixture exists'}
foreach($item in Get-ChildItem -LiteralPath $source -Force -Recurse){if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'RV_SOURCE_LINK'}}
New-Item -ItemType Directory -Path $fixture|Out-Null;$bad="$fixture/corrupt-product";$iter="$fixture/iteration-product";Copy-Item -LiteralPath $source -Destination $bad -Recurse;Copy-Item -LiteralPath $source -Destination $iter -Recurse
$file=Join-Path $bad 'README.txt';$bytes=[IO.File]::ReadAllBytes($file);$bytes[0]=$bytes[0] -bxor 1;[IO.File]::WriteAllBytes($file,$bytes)
$log="$stage/negative-product.log";& pwsh -NoProfile -File "$sdk/verify-game.ps1" -ProductDirectory $bad -FullValidationScript "$scripts/b-integrity-adapter.ps1" *> $log
if($LASTEXITCODE -eq 0 -or (Get-Content -LiteralPath $log -Raw) -notmatch 'RV_PRODUCT_CORRUPT'){throw 'RV_CORRUPT_PRODUCT_NOT_REJECTED'}
$wgsl=Get-ChildItem -LiteralPath "$root/artifacts/engine-build-speed/stage3/session-two/generation-00004" -Filter '*.wgsl' -File -Recurse|Where-Object {[IO.File]::ReadAllText($_.FullName).StartsWith("// engine.shader-iteration`n")}|Select-Object -First 1
if(-not $wgsl){throw 'RV_ITERATION_FIXTURE_MISSING'};Copy-Item -LiteralPath $wgsl.FullName -Destination (Join-Path $iter 'iteration.wgsl')
$log="$stage/negative-iteration.log";& pwsh -NoProfile -File "$sdk/verify-game.ps1" -ProductDirectory $iter -FullValidationScript "$scripts/b-integrity-adapter.ps1" *> $log
if($LASTEXITCODE -eq 0 -or (Get-Content -LiteralPath $log -Raw) -notmatch 'GAME_SHADER_ITERATION_NOT_RELEASABLE'){throw 'RV_ITERATION_NOT_REJECTED'}
Add-Type -AssemblyName System.IO.Compression.FileSystem;$zip="$fixture/tampered.zip";Copy-Item -LiteralPath "$stage/b-zip-breakdown.zip" -Destination $zip
$archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Update)
try{$entry=$archive.GetEntry('CoastalShallows/README.txt');if(-not $entry){throw 'RV_ZIP_ENTRY'};$stream=$entry.Open();try{$stream.Position=0;$byte=$stream.ReadByte();$stream.Position=0;$stream.WriteByte($byte -bxor 1)}finally{$stream.Dispose()}}finally{$archive.Dispose()}
$extract="$fixture/extracted";[IO.Compression.ZipFile]::ExtractToDirectory($zip,$extract)
$log="$stage/negative-zip.log";& pwsh -NoProfile -File "$scripts/b-zip-step.ps1" -Step hash -Product $source -Zip $zip -ExtractRoot $extract *> $log
if($LASTEXITCODE -eq 0 -or (Get-Content -LiteralPath $log -Raw) -notmatch 'RV_ZIP_HASH'){throw 'RV_TAMPERED_ZIP_NOT_REJECTED'}
@{corruptProductRejected=$true;iterationShaderRejected=$true;modifiedZipRejected=$true}|ConvertTo-Json|Set-Content "$stage/negative-fixtures.json" -Encoding utf8
