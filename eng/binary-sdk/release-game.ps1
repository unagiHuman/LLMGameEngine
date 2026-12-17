#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Project='.',[string]$Declaration,[string]$ProductDirectory,[string]$OutputDirectory,
    [string]$Hook,[string]$Dotnet,[switch]$NoReuse,
    [string]$Deliver,[string[]]$Views,[string[]]$CaptureSeconds=@('0'),
    [string]$Size='1920x1080',[string]$Stats='1',[int]$Frames=0,
    [switch]$Zip,[switch]$FullCheck,[switch]$ProductCaptures,[string]$CheckView='1',
    [ValidateRange(1,64)][int]$CaptureTicksPerSecond,[switch]$LaunchCheck
)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$ErrorActionPreference='Stop'
function Invoke-StandardRelease([string]$OutputDirectory,[string]$ProductDirectory,[bool]$CreateArchive){
$ErrorActionPreference='Stop';$sdk=[IO.Path]::GetFullPath($PSScriptRoot);$project=Resolve-SdkPath $Project;$game=if([IO.Directory]::Exists($project)){$project}else{[IO.Path]::GetDirectoryName($project)};$output=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $OutputDirectory))
if(Test-Path -LiteralPath $output){throw 'DISTRIBUTION_OUTPUT_EXISTS'}
foreach($boundary in @($sdk,$game)+$(if($ProductDirectory){@((Resolve-SdkPath $ProductDirectory))}else{@()})){
    if($boundary -ieq $game -and [IO.Path]::GetRelativePath($game,$output).Replace('\','/') -cmatch '^\.runs/d-[a-f0-9]{12}/release$'){continue}
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'DISTRIBUTION_OUTPUT_EXISTS: output overlaps source, SDK or product'}
}
for($path=$output;$path;$path=[IO.Path]::GetDirectoryName($path)){if((Test-Path -LiteralPath $path) -and (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'DISTRIBUTION_PRODUCT_LINK'}}
[IO.Directory]::CreateDirectory($output)|Out-Null;$resultPath=Join-Path $output 'result.json';$result=[ordered]@{schemaVersion=1;status='failed';stage='declaration';diagnostic=$null;productDirectory=$null;receipt=$null;archive=$null;scope='Product integrity, declared captures and short stats, engine Forward owner resource recovery, logs and optional game hook; excludes gameplay correctness, image quality and long-run 60 FPS.';timings=@{};stages=@{}}
$clock=[Diagnostics.Stopwatch]::StartNew()
$oldDotnetRoot=$env:DOTNET_ROOT;$oldPath=$env:PATH;$dotnetArgs=@()
function Mark([string]$Name,[string]$Action='ran'){$seconds=$clock.Elapsed.TotalSeconds;$result.timings[$Name]=$seconds;$result.stages[$Name]=@{action=$Action;seconds=$seconds};Write-Host ('DISTRIBUTION_STAGE {0} {1} {2:F3}s' -f $Name,$Action,$seconds);$clock.Restart()}
try{
 if($useDotnet){
  . (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk -ExplicitPath $Dotnet
  $env:DOTNET_ROOT=[IO.Path]::GetDirectoryName($Dotnet);$env:PATH=$env:DOTNET_ROOT+[IO.Path]::PathSeparator+$oldPath
  $dotnetArgs=@('-Dotnet',$Dotnet)
 }
 . (Join-Path $sdk 'distribution-product.ps1');. (Join-Path $sdk 'standard-release-common.ps1')
 $manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
 if($manifest.templateId -ceq 'game-skeleton-v1'){
  $material=Test-Path -LiteralPath (Join-Path $game 'AuthorShaders/MaterialModule.cs.txt') -PathType Leaf;$post=Test-Path -LiteralPath (Join-Path $game 'AuthorShaders/PostModule.cs.txt') -PathType Leaf
  if($material -ne $post){throw 'SHADER_DEV_MODULE_PAIR_REQUIRED: both author modules are required.'}
  if($material -and ($manifest.schemaVersion -lt 36 -or -not ([IO.File]::ReadAllText((Join-Path $game 'Program.cs')).Contains('SKELETON_AUTHOR_SHADER_RELEASE_V1')))){throw 'GAME_SHADER_RELEASE_COOK_REQUIRED: regenerate the host with the new SDK before releasing author shaders.'}
 }
 if(-not $manifest.binarySdk -or [IO.Path]::GetFullPath((Join-Path $game $manifest.binarySdk.sdkRoot)) -ine $sdk){throw 'DISTRIBUTION_DECLARATION: project is not bound to this SDK'}

 if($manifest.gameName -cnotmatch '^[A-Za-z][A-Za-z0-9_]{0,63}$'){throw 'DISTRIBUTION_DECLARATION: invalid game name'}
 if(-not $Declaration){$candidate=Join-Path $game 'distribution-validation.json';if(Test-Path -LiteralPath $candidate){$Declaration=$candidate}}
 if($Declaration){$Declaration=Resolve-SdkPath $Declaration}
 $decl=Read-StandardDeclaration $Declaration $manifest.templateId
 if($Hook){$Hook=Resolve-SdkPath $Hook;if(-not(Test-Path -LiteralPath $Hook -PathType Leaf) -or [IO.Path]::GetExtension($Hook) -ine '.ps1'){throw 'DISTRIBUTION_DECLARATION: invalid hook'}}
 Mark 'declaration';$result.stage='build'
 if(-not $ProductDirectory){
  $product=Join-Path $output 'product';$build=@{Project=$game;Runtime='NativeAOT';OutputDirectory=$product};if($Dotnet){$build.Dotnet=$Dotnet}
  & (Join-Path $sdk 'build-game.ps1') @build;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_BUILD_FAILED'}
 }else{$product=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $ProductDirectory))}
 $skeleton=$manifest.templateId -ceq 'game-skeleton-v1'
 if($skeleton){Add-SkeletonRuntimeShaders $sdk $product $manifest.binarySdk.manifestSha256 $false}
 $sdkFiles=@($decl.sdkFiles|Where-Object {$_})
 Add-StandardSdkFiles $sdk $product $manifest.binarySdk.manifestSha256 $sdkFiles (-not [bool]$ProductDirectory) -AllowIdentical:$skeleton
 $result.productDirectory=$product;Mark 'build';$result.stage='identity';$identity=Get-DistributionProductIdentity $product
 $exe=$manifest.gameName+'.exe';if(-not(Test-Path -LiteralPath (Join-Path $product $exe) -PathType Leaf)){throw 'DISTRIBUTION_PRODUCT_REQUIRED: NativeAOT executable missing'}
 $evidence=Join-Path $output 'evidence';[IO.Directory]::CreateDirectory($evidence)|Out-Null;$context=Join-Path $output 'context.json';$latest=Join-Path $output 'latest.txt'
 $declarationHash=if($Declaration){(Get-FileHash -LiteralPath $Declaration -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null}
 $hookHash=if($Hook){(Get-FileHash -LiteralPath $Hook -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null}
 $inputPath=if($decl.input){$decl.input.script}else{$null};$inputHash=if($inputPath){(Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null}
 [ordered]@{productDirectory=$product;productSha256=$identity.sha256;templateId=$manifest.templateId;executable=$exe;declarationPath=$Declaration;declarationSha256=$declarationHash;hook=$Hook;hookSha256=$hookHash;inputPath=$inputPath;inputSha256=$inputHash;evidenceDirectory=$evidence;latestPath=$latest}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $context -Encoding utf8
 Mark 'identity'
 $old=$env:ENGINE_STANDARD_RELEASE_CONTEXT;$env:ENGINE_STANDARD_RELEASE_CONTEXT=$context
 try{
  $fullReceipt=Join-Path $output 'full-validation-receipt.json'
  $adapter=Join-Path $sdk 'standard-release-full.ps1';$cacheRoot=Join-Path $game ('.runs/release-receipts/'+$identity.sha256);$reused=$false
  $cacheAllowed=$cacheRoot -ine $product -and -not $cacheRoot.StartsWith($product+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
  if(-not $cacheAllowed){Write-Host 'DISTRIBUTION_FULL_CHECK_NOT_REUSED: receipt store overlaps product'}
  $result.stage='validation'
  if(-not $NoReuse -and $cacheAllowed -and (Test-Path -LiteralPath $cacheRoot -PathType Container)){
   $key=Get-FullValidationKey $product $adapter
   foreach($entry in @(Get-ChildItem -LiteralPath $cacheRoot -Directory)){
    try{
     $cachedReceipt=Join-Path $entry.FullName 'receipt.json';if(-not (Test-FullValidationReceipt $cachedReceipt $key)){continue}
     $record=Get-Content -LiteralPath $cachedReceipt -Raw|ConvertFrom-Json
     $cachedPath=Join-Path $entry.FullName 'result.json'
     if((Get-FileHash -LiteralPath $cachedPath).Hash.ToLowerInvariant() -cne $record.resultSha256){throw 'validation result missing or changed'}
     $cachedResult=Get-Content -LiteralPath $cachedPath -Raw|ConvertFrom-Json
     if($cachedResult.status -cne 'passed' -or $cachedResult.productSha256 -cne $identity.sha256 -or @($record.references).Count -ne @($decl.views).Count -or @($cachedResult.captures).Count -ne @($decl.views).Count){throw 'capture list differs'}
     foreach($view in $decl.views){
      $ref=@($record.references|Where-Object id -CEQ $view.id);$cap=@($cachedResult.captures|Where-Object id -CEQ $view.id)
      if($ref.Count -ne 1 -or $cap.Count -ne 1 -or $ref[0].file -cne ($view.id+'.'+$view.extension)){throw 'capture entry differs'}
      $image=Join-Path $entry.FullName $ref[0].file
      if(-not (Test-Path -LiteralPath $image -PathType Leaf) -or (Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash.ToLowerInvariant() -cne $ref[0].sha256 -or $cap[0].sha256 -cne $ref[0].sha256){throw 'capture missing or changed'}
      $cap[0].image=$image
     }
     $copyDir=Join-Path $evidence ('reused-'+[guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($copyDir)|Out-Null
     $cachedResult|ConvertTo-Json -Depth 20|Set-Content -LiteralPath (Join-Path $copyDir 'result.json') -Encoding utf8
     [IO.File]::WriteAllText($latest,$copyDir,[Text.UTF8Encoding]::new($false));Copy-Item -LiteralPath $cachedReceipt -Destination $fullReceipt
     Write-Output ('DISTRIBUTION_FULL_CHECK_REUSED: '+$cachedReceipt);$reused=$true;break
    }catch{Write-Host ('DISTRIBUTION_FULL_CHECK_NOT_REUSED: '+$_.Exception.Message)}
   }
  }
  if(-not $reused){& pwsh -NoProfile -File (Join-Path $sdk 'verify-game.ps1') -ProductDirectory $product -FullValidationScript $adapter -ReceiptOut $fullReceipt @dotnetArgs;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_FULL_CHECK_FAILED'}}
  $full=(Get-Content -LiteralPath $latest -Raw).Trim();$validation=Get-Content -LiteralPath (Join-Path $full 'result.json') -Raw|ConvertFrom-Json
  if(-not $reused -and -not $NoReuse -and $cacheAllowed -and (Test-Path -LiteralPath $fullReceipt -PathType Leaf) -and $null -ne (Get-Content -LiteralPath $fullReceipt -Raw|ConvertFrom-Json).key){
   $record=Get-Content -LiteralPath $fullReceipt -Raw|ConvertFrom-Json;$references=@()
   foreach($cap in $validation.captures){$hash=(Get-FileHash -LiteralPath $cap.image -Algorithm SHA256).Hash.ToLowerInvariant();if($hash -cne $cap.sha256){throw 'DISTRIBUTION_CAPTURE_FAILED: reference changed'};$references+=@{id=$cap.id;file=[IO.Path]::GetFileName($cap.image);sha256=$hash}}
   for($p=$cacheRoot;$p;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p) -and ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint)){throw 'DISTRIBUTION_PRODUCT_LINK'}}
   $store=Join-Path $cacheRoot ([guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($store)|Out-Null
   foreach($cap in $validation.captures){Copy-Item -LiteralPath $cap.image -Destination (Join-Path $store ([IO.Path]::GetFileName($cap.image)))}
   $validation|ConvertTo-Json -Depth 20|Set-Content -LiteralPath (Join-Path $store 'result.json') -Encoding utf8
   $record|Add-Member -NotePropertyName resultSha256 -NotePropertyValue (Get-FileHash -LiteralPath (Join-Path $store 'result.json')).Hash.ToLowerInvariant()
   $record|Add-Member -NotePropertyName references -NotePropertyValue $references;$record|ConvertTo-Json -Depth 20|Set-Content -LiteralPath (Join-Path $store 'receipt.json') -Encoding utf8
  }
  $receipt=Join-Path $output 'distribution-validation.json';[ordered]@{receiptKind='distribution-validation';distributionValidated=$true;status='passed';productDirectory=$product;productSha256=$identity.sha256;productHashAlgorithm=$identity.algorithm;productFiles=$identity.files;scope=$result.scope;validation=$validation}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $receipt -Encoding utf8
  $result.receipt=$receipt;Mark 'validation' $(if($reused){'reused'}else{'ran'})
  if($CreateArchive){
  $result.stage='package';$zip=Join-Path $output ($manifest.gameName+'.zip')
  $packageArgs=@();if(-not $NoReuse){$packageArgs=@('-FullValidationReceipt',$fullReceipt)}
  & pwsh -NoProfile -File (Join-Path $sdk 'package-game.ps1') -ProductDirectory $product -Receipt $receipt -OutputZip $zip -FullValidationScript $adapter -PackageVerificationScript (Join-Path $sdk 'standard-release-package.ps1') @packageArgs @dotnetArgs;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_PACKAGE_CHECK_FAILED'}
  $result.archive=$zip;Mark 'package'
  }
  $result.status='passed';$result.stage='completed'
 }finally{$env:ENGINE_STANDARD_RELEASE_CONTEXT=$old}
}catch{$result.diagnostic=$_.Exception.Message;if(-not $result.stages.ContainsKey($result.stage)){Mark $result.stage 'ran';$result.stages[$result.stage].status='failed'};[Console]::Error.WriteLine($_.Exception.Message)}finally{$env:DOTNET_ROOT=$oldDotnetRoot;$env:PATH=$oldPath}
$result|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $resultPath -Encoding utf8
if($result.status -cne 'passed'){throw $result.diagnostic}
Write-Output "Standard distribution verification passed: $resultPath"
}

$useDotnet=$PSBoundParameters.ContainsKey('Dotnet')
if($PSBoundParameters.ContainsKey('Deliver')){
    $checkLaunch=$LaunchCheck -or $Stats -ceq '0' -or $PSBoundParameters.ContainsKey('CheckView')
    . (Join-Path $PSScriptRoot 'standard-delivery.ps1')
    try{Invoke-StandardDelivery;exit 0}
    catch{[Console]::Error.WriteLine(($_.Exception.Message -replace '[\r\n]+',' '));exit 1}
}
if(!$OutputDirectory -or $Views -or $LaunchCheck -or $PSBoundParameters.ContainsKey('Stats') -or $PSBoundParameters.ContainsKey('CaptureSeconds') -or
    $PSBoundParameters.ContainsKey('Size') -or $PSBoundParameters.ContainsKey('Frames') -or
    $Zip -or $FullCheck -or $ProductCaptures -or $PSBoundParameters.ContainsKey('CheckView') -or $CaptureTicksPerSecond){
    throw 'Specify -Deliver <directory> for delivery options or -OutputDirectory <new-directory> for a standalone release.'
}
# Standalone distribution always verifies both the product and the extracted archive.
Invoke-StandardRelease $OutputDirectory $ProductDirectory $true
exit 0
