#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ProductDirectory,[Parameter(Mandatory)][string]$FullValidationScript,[string]$Dotnet,[string]$ReceiptOut)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$ErrorActionPreference='Stop'
$product=Resolve-SdkPath $ProductDirectory;$adapter=Resolve-SdkPath $FullValidationScript
if(-not [IO.Directory]::Exists($product)){throw 'DISTRIBUTION_PRODUCT_REQUIRED'}
for($p=$product;$p;$p=[IO.Path]::GetDirectoryName($p)){if(([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'DISTRIBUTION_PRODUCT_LINK'}}
if(-not [IO.File]::Exists($adapter) -or [IO.Path]::GetExtension($adapter) -ine '.ps1'){throw 'DISTRIBUTION_FULL_CHECK_REQUIRED'}
if($ReceiptOut){
    $ReceiptOut=Resolve-SdkPath $ReceiptOut;$prefix=[IO.Path]::TrimEndingDirectorySeparator($product)+[IO.Path]::DirectorySeparatorChar
    if($ReceiptOut -ieq $product -or $ReceiptOut.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw 'DISTRIBUTION_RECEIPT_PRODUCT: receipt must be outside product'}
    for($p=[IO.Path]::GetDirectoryName($ReceiptOut);$p;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p) -and ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint)){throw 'DISTRIBUTION_PRODUCT_LINK'}}
    if(Test-Path -LiteralPath $ReceiptOut){throw 'DISTRIBUTION_OUTPUT_EXISTS: receipt already exists'}
}
. (Join-Path $PSScriptRoot 'distribution-product.ps1')
$keyBefore=if($ReceiptOut){Get-FullValidationKey $product $adapter}else{$null}
. (Join-Path $PSScriptRoot 'dotnet-host.ps1')
$dotnet=if($PSBoundParameters.ContainsKey('Dotnet')){Resolve-BinarySdkDotnet -SdkRoot $PSScriptRoot -ExplicitPath $Dotnet}else{Resolve-BinarySdkDotnet -SdkRoot $PSScriptRoot}
$generator=Join-Path $PSScriptRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'
function Confirm-ReleasableShaders {
    & $dotnet $generator --verify-release-shaders $product
    if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: product Shader scan failed.'}
}
Confirm-ReleasableShaders
& pwsh -NoProfile -File $adapter -ProductDirectory $product
if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_FULL_CHECK_FAILED'}
Confirm-ReleasableShaders
if($ReceiptOut){
    $keyAfter=if($keyBefore){Get-FullValidationKey $product $adapter}else{$null}
    if($keyBefore -and (-not $keyAfter -or (ConvertTo-Json -InputObject $keyBefore -Depth 10 -Compress) -cne (ConvertTo-Json -InputObject $keyAfter -Depth 10 -Compress))){
        Write-Host 'DISTRIBUTION_FULL_CHECK_NOT_REUSED: inputs changed during validation';$keyAfter=$null
    }
    $json=[ordered]@{receiptKind='full-validation-receipt';status='passed';key=$keyAfter}|ConvertTo-Json -Depth 10
    $stream=[IO.File]::Open($ReceiptOut,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$writer=[IO.StreamWriter]::new($stream,[Text.UTF8Encoding]::new($false));try{$writer.Write($json)}finally{$writer.Dispose()}}finally{$stream.Dispose()}
}
Write-Output ('Game full verification passed: '+$product)
