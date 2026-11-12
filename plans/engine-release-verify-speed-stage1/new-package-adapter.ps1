#Requires -Version 7
param([Parameter(Mandatory)][string]$ProductDirectory,[Parameter(Mandatory)][string]$OutputZip)
$ErrorActionPreference='Stop';Add-Type -AssemblyName System.IO.Compression.FileSystem
$product=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory));$zip=[IO.Path]::GetFullPath($OutputZip);$parent=$env:RV_EVIDENCE;$sdk=$env:RV_SDK
if(-not $parent -or -not $sdk -or (Test-Path -LiteralPath $zip)){throw 'RV_PACKAGE_INPUT'}
$run=Join-Path $parent ('new-package-'+[guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($run)|Out-Null
Write-Host 'RV_PACKAGE_START zip';[IO.Compression.ZipFile]::CreateFromDirectory($product,$zip,[IO.Compression.CompressionLevel]::Optimal,$true);Write-Host 'RV_PACKAGE_END zip'
Write-Host 'RV_PACKAGE_START extract';[IO.Compression.ZipFile]::ExtractToDirectory($zip,$run);Write-Host 'RV_PACKAGE_END extract'
$copy=Join-Path $run ([IO.Path]::GetFileName($product));if(-not [IO.Directory]::Exists($copy)){throw 'RV_PACKAGE_TOP'}
Write-Host 'RV_PACKAGE_START hashes'
$expected=@(Get-ChildItem -LiteralPath $product -File -Recurse|ForEach-Object {[IO.Path]::GetRelativePath($product,$_.FullName).Replace('\','/')}|Sort-Object -CaseSensitive)
$actual=@(Get-ChildItem -LiteralPath $copy -File -Recurse|ForEach-Object {[IO.Path]::GetRelativePath($copy,$_.FullName).Replace('\','/')}|Sort-Object -CaseSensitive)
if(($expected -join "`n") -cne ($actual -join "`n")){throw 'RV_PACKAGE_INVENTORY'}
foreach($name in $expected){$a=Get-FileHash -LiteralPath (Join-Path $product $name) -Algorithm SHA256;$b=Get-FileHash -LiteralPath (Join-Path $copy $name) -Algorithm SHA256;if($a.Hash -cne $b.Hash){throw "RV_PACKAGE_HASH $name"}}
Write-Host 'RV_PACKAGE_END hashes';Write-Host 'RV_PACKAGE_START extracted-window'
& (Join-Path $copy 'ReleaseVerify.exe') --window (Join-Path $sdk 'shaders') (Join-Path $run 'window') --self-test
if($LASTEXITCODE -ne 0){throw 'RV_PACKAGE_EXTRACTED_WINDOW'}
$window=Get-Content -LiteralPath (Join-Path $run 'window/window.json') -Raw|ConvertFrom-Json;if($window.status -cne 'passed' -or $window.presents -ne 180){throw 'RV_PACKAGE_EXTRACTED_WINDOW'}
Write-Host 'RV_PACKAGE_END extracted-window'
