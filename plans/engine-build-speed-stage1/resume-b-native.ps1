#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$run=Join-Path $stage 'b-run';$project=Join-Path $root 'artifacts/bs1-b/CoastalShallows.csproj';$output=Join-Path $run 'native-retry'
Measure-Process 'b-native-publish-retry' $dotnet @('publish',$project,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$output,'-p:NuGetAudit=false','-clp:PerformanceSummary')
$template=Join-Path $root 'artifacts/engine-speed-parts-integration/I2/b-distribution-20261110-184249/new-product';$product=Join-Path $run 'product';Copy-Item -LiteralPath $template -Destination $product -Recurse
Copy-Item -LiteralPath (Join-Path $output 'CoastalShallows.exe') -Destination (Join-Path $product 'CoastalShallows.exe') -Force;Copy-Item -LiteralPath (Join-Path $run 'changed/coast.dpv') -Destination (Join-Path $product 'render/coast.dpv') -Force
$hashes=Get-Content (Join-Path $product 'product-files.sha256')|ForEach-Object {$hash,$rel=$_ -split '  ',2;((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $product $rel)).Hash.ToLowerInvariant()+'  '+$rel)};Set-Content -LiteralPath (Join-Path $product 'product-files.sha256') -Value $hashes -Encoding utf8
