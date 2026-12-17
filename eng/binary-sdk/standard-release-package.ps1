#Requires -Version 7.0
param([Parameter(Mandatory)][string]$ProductDirectory,[Parameter(Mandatory)][string]$OutputZip)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$ErrorActionPreference='Stop';$contextPath=$env:ENGINE_STANDARD_RELEASE_CONTEXT
if(-not $contextPath -or -not(Test-Path -LiteralPath $contextPath)){throw 'DISTRIBUTION_DECLARATION: standard release context missing'}
$c=Get-Content -LiteralPath $contextPath -Raw|ConvertFrom-Json;$product=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $ProductDirectory));$zip=Resolve-SdkPath $OutputZip
if($product -ine $c.productDirectory){throw 'DISTRIBUTION_RECEIPT_PRODUCT'}
. (Join-Path $PSScriptRoot 'distribution-product.ps1');. (Join-Path $PSScriptRoot 'standard-release-common.ps1')
$attempt=Join-Path $c.evidenceDirectory ('package-'+[guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($attempt)|Out-Null
$result=[ordered]@{schemaVersion=1;status='failed';productSha256=$c.productSha256;archive=$zip;captures=@();diagnostic=$null}
try{
 if(Test-Path -LiteralPath $zip){throw 'DISTRIBUTION_OUTPUT_EXISTS'}
 $null=Assert-DistributionProductIdentity $product $c.productSha256;Assert-StandardInputs $c;$d=Read-StandardDeclaration $c.declarationPath $c.templateId
 if(-not(Test-Path -LiteralPath $c.latestPath)){throw 'DISTRIBUTION_FULL_CHECK_REQUIRED'}
 $full=(Get-Content -LiteralPath $c.latestPath -Raw).Trim();$previous=Get-Content -LiteralPath (Join-Path $full 'result.json') -Raw|ConvertFrom-Json
 if($previous.status -cne 'passed' -or $previous.productSha256 -cne $c.productSha256){throw 'DISTRIBUTION_RECEIPT_PRODUCT'}
 Add-Type -AssemblyName System.IO.Compression.FileSystem;[IO.Compression.ZipFile]::CreateFromDirectory($product,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
 $archive=[IO.Compression.ZipFile]::OpenRead($zip);try{foreach($entry in $archive.Entries){$stream=$entry.Open();try{$buffer=[byte[]]::new(1048576);while($stream.Read($buffer,0,$buffer.Length) -gt 0){}}finally{$stream.Dispose()}}}finally{$archive.Dispose()}
 $extract=Join-Path $attempt 'extracted product';[IO.Compression.ZipFile]::ExtractToDirectory($zip,$extract)
 $null=Assert-DistributionProductIdentity $extract $c.productSha256;$null=Assert-DistributionProductIdentity $product $c.productSha256;Assert-StandardInputs $c
 $exe=Join-Path $extract $c.executable;$shader=Join-Path $extract 'shaders';if(-not(Test-Path -LiteralPath $shader)){$shader=Join-Path $PSScriptRoot 'shaders'}
 foreach($view in @($d.views|Where-Object package)){
  $reference=@($previous.captures|Where-Object id -CEQ $view.id);if($reference.Count -ne 1){throw 'DISTRIBUTION_CAPTURE_FAILED: reference missing'}
  if((Get-FileHash -LiteralPath $reference[0].image -Algorithm SHA256).Hash.ToLowerInvariant() -cne $reference[0].sha256){throw 'DISTRIBUTION_CAPTURE_FAILED: reference changed'}
  $image=Join-Path $attempt ($view.id+'.'+$view.extension);$prefix=Join-Path $attempt ('capture-'+$view.id);$values=@{capture=$image;shaders=$shader;runOutput=($prefix+'.output');seconds=$d.stats.seconds.ToString([Globalization.CultureInfo]::InvariantCulture)}
  $args=Expand-StandardArgs $view.args $values;$run=Invoke-StandardRun $exe $extract $args $prefix $shader $d.allowedWarnings;Assert-StandardImage $image $view.extension
  $hash=(Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash.ToLowerInvariant();if($hash -cne $reference[0].sha256){throw 'DISTRIBUTION_ARCHIVE_MISMATCH: captured image differs'}
  $result.captures+=@{id=$view.id;sha256=$hash;resources=$run.resources}
 }
 $null=Assert-DistributionProductIdentity $extract $c.productSha256;$null=Assert-DistributionProductIdentity $product $c.productSha256
 $result.archiveSha256=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant();$result.status='passed';$result|ConvertTo-Json -Depth 20|Set-Content -Encoding utf8 (Join-Path $attempt 'result.json');exit 0
}catch{$result.diagnostic=$_.Exception.Message;$result|ConvertTo-Json -Depth 20|Set-Content -Encoding utf8 (Join-Path $attempt 'result.json');[Console]::Error.WriteLine($_.Exception.Message);exit 1}
