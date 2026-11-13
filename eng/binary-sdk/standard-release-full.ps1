#Requires -Version 7.0
param([Parameter(Mandatory)][string]$ProductDirectory)
$ErrorActionPreference='Stop';$contextPath=$env:ENGINE_STANDARD_RELEASE_CONTEXT
if(-not $contextPath -or -not(Test-Path -LiteralPath $contextPath)){throw 'DISTRIBUTION_DECLARATION: standard release context missing'}
$c=Get-Content -LiteralPath $contextPath -Raw|ConvertFrom-Json;$product=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory))
if($product -ine $c.productDirectory){throw 'DISTRIBUTION_RECEIPT_PRODUCT'}
. (Join-Path $PSScriptRoot 'distribution-product.ps1');. (Join-Path $PSScriptRoot 'standard-release-common.ps1')
$attempt=Join-Path $c.evidenceDirectory ('full-'+[guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($attempt)|Out-Null
$result=[ordered]@{schemaVersion=1;status='failed';productDirectory=$product;productSha256=$c.productSha256;scope='product file identity; declared captures and short frame statistics; engine Forward renderer and presenter owners; logs; optional hook';captures=@();stats=$null;hook=$null;diagnostic=$null}
try{
 $null=Assert-DistributionProductIdentity $product $c.productSha256;Assert-StandardInputs $c
 $d=Read-StandardDeclaration $c.declarationPath $c.templateId;$exe=Join-Path $product $c.executable;if(-not(Test-Path -LiteralPath $exe -PathType Leaf)){throw 'DISTRIBUTION_PRODUCT_REQUIRED: executable missing'}
 $shader=Join-Path $product 'shaders';if(-not(Test-Path -LiteralPath $shader)){$shader=Join-Path $PSScriptRoot 'shaders'}
 foreach($view in $d.views){
  $image=Join-Path $attempt ($view.id+'.'+$view.extension);$prefix=Join-Path $attempt ('capture-'+$view.id);$runOutput=$prefix+'.output';$values=@{capture=$image;shaders=$shader;runOutput=$runOutput;seconds=$d.stats.seconds.ToString([Globalization.CultureInfo]::InvariantCulture)}
  $args=Expand-StandardArgs $view.args $values;$run=Invoke-StandardRun $exe $product $args $prefix $shader $d.allowedWarnings;Assert-StandardImage $image $view.extension
  $result.captures+=@{id=$view.id;image=$image;sha256=(Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash.ToLowerInvariant();resources=$run.resources}
 }
 $prefix=Join-Path $attempt 'stats';$values=@{capture='';shaders=$shader;runOutput=($prefix+'.output');seconds=$d.stats.seconds.ToString([Globalization.CultureInfo]::InvariantCulture)}
 $args=Expand-StandardArgs $d.stats.args $values;$run=Invoke-StandardRun $exe $product $args $prefix $shader $d.allowedWarnings $d.input
 try{$m=[regex]::Match($run.stdout,$d.stats.pattern,[Text.RegularExpressions.RegexOptions]::CultureInvariant,[TimeSpan]::FromSeconds(2))}catch{throw 'DISTRIBUTION_DECLARATION: invalid stats pattern'}
 if(-not $m.Success){throw 'DISTRIBUTION_STATS_FAILED: missing statistics'}
 try{$frames=[long]::Parse($m.Groups['frames'].Value,[Globalization.CultureInfo]::InvariantCulture);$seconds=[double]::Parse($m.Groups['seconds'].Value,[Globalization.CultureInfo]::InvariantCulture);$mean=[double]::Parse($m.Groups['mean'].Value,[Globalization.CultureInfo]::InvariantCulture);$p95=[double]::Parse($m.Groups['p95'].Value,[Globalization.CultureInfo]::InvariantCulture)}catch{throw 'DISTRIBUTION_STATS_FAILED: invalid statistics'}
 if($frames -lt 2 -or -not [double]::IsFinite($seconds) -or $seconds -lt ([double]$d.stats.seconds-.11) -or $run.wallSeconds -lt ([double]$d.stats.seconds-.11) -or -not [double]::IsFinite($mean) -or -not [double]::IsFinite($p95) -or $mean -le 0 -or $p95 -le 0){throw 'DISTRIBUTION_STATS_FAILED: incomplete statistics'}
 $result.stats=@{frames=$frames;seconds=$seconds;wallSeconds=$run.wallSeconds;meanMs=$mean;p95Ms=$p95;resources=$run.resources;input=$run.input;inputSha256=$c.inputSha256}
 if($c.hook){$hook=[IO.Path]::GetFullPath($c.hook);$hookResult=Join-Path $attempt 'hook.json';& pwsh -NoProfile -File $hook -ProductDirectory $product -OutputJson $hookResult;if($LASTEXITCODE -ne 0 -or -not(Test-Path $hookResult)){throw 'DISTRIBUTION_HOOK_FAILED'};try{$extra=Get-Content $hookResult -Raw|ConvertFrom-Json}catch{throw 'DISTRIBUTION_HOOK_FAILED'};if($extra.status -cne 'passed'){throw 'DISTRIBUTION_HOOK_FAILED'};$result.hook=$extra}
 $null=Assert-DistributionProductIdentity $product $c.productSha256;Assert-StandardInputs $c;$result.status='passed'
 $result|ConvertTo-Json -Depth 20|Set-Content -Encoding utf8 (Join-Path $attempt 'result.json')
 [IO.File]::WriteAllText($c.latestPath,$attempt,[Text.UTF8Encoding]::new($false))
 exit 0
}catch{
 $result.diagnostic=$_.Exception.Message;$result|ConvertTo-Json -Depth 20|Set-Content -Encoding utf8 (Join-Path $attempt 'result.json');[Console]::Error.WriteLine($_.Exception.Message);exit 1
}
