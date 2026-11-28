#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[string]$Declaration,[string]$ProductDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Hook,[string]$Dotnet,[switch]$NoReuse)
$ErrorActionPreference='Stop';$sdk=[IO.Path]::GetFullPath($PSScriptRoot);$project=[IO.Path]::GetFullPath($Project);$game=if([IO.Directory]::Exists($project)){$project}else{[IO.Path]::GetDirectoryName($project)};$output=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory))
if(Test-Path -LiteralPath $output){throw 'DISTRIBUTION_OUTPUT_EXISTS'}
foreach($boundary in @($sdk,$game)+$(if($ProductDirectory){@([IO.Path]::GetFullPath($ProductDirectory))}else{@()})){if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'DISTRIBUTION_OUTPUT_EXISTS: output overlaps source, SDK or product'}}
for($path=$output;$path;$path=[IO.Path]::GetDirectoryName($path)){if((Test-Path -LiteralPath $path) -and (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'DISTRIBUTION_PRODUCT_LINK'}}
[IO.Directory]::CreateDirectory($output)|Out-Null;$resultPath=Join-Path $output 'result.json';$result=[ordered]@{schemaVersion=1;status='failed';stage='declaration';diagnostic=$null;productDirectory=$null;receipt=$null;archive=$null;scope='Product integrity, declared captures and short stats, engine Forward owner resource recovery, logs and optional game hook; excludes gameplay correctness, image quality and long-run 60 FPS.';timings=@{};stages=@{}}
$clock=[Diagnostics.Stopwatch]::StartNew()
$oldDotnetRoot=$env:DOTNET_ROOT;$oldPath=$env:PATH;$dotnetArgs=@()
function Mark([string]$Name,[string]$Action='ran'){$seconds=$clock.Elapsed.TotalSeconds;$result.timings[$Name]=$seconds;$result.stages[$Name]=@{action=$Action;seconds=$seconds};Write-Host ('DISTRIBUTION_STAGE {0} {1} {2:F3}s' -f $Name,$Action,$seconds);$clock.Restart()}
try{
 if($PSBoundParameters.ContainsKey('Dotnet')){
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
 if($Declaration){$Declaration=[IO.Path]::GetFullPath($Declaration)}
 $decl=Read-StandardDeclaration $Declaration $manifest.templateId
 if($Hook){$Hook=[IO.Path]::GetFullPath($Hook);if(-not(Test-Path -LiteralPath $Hook -PathType Leaf) -or [IO.Path]::GetExtension($Hook) -ine '.ps1'){throw 'DISTRIBUTION_DECLARATION: invalid hook'}}
 Mark 'declaration';$result.stage='build'
 if(-not $ProductDirectory){
  $product=Join-Path $output 'product';$build=@{Project=$game;Runtime='NativeAOT';OutputDirectory=$product};if($Dotnet){$build.Dotnet=$Dotnet}
  & (Join-Path $sdk 'build-game.ps1') @build;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_BUILD_FAILED'}
 }else{$product=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory))}
 $sdkFiles=@($decl.sdkFiles|Where-Object {$_})
 if($manifest.templateId -ceq 'game-skeleton-v1'){
  $sdkFiles+=@('shaders/forward.vert.spv','shaders/forward.frag.spv','shaders/shadow.vert.spv','shaders/ui.vert.spv','shaders/ui.frag.spv','shaders/forward.frag.spv.reflection.json','shaders/ui-overlay.vert.spv','shaders/ui-overlay.frag.spv','shaders/material-default')
  if($manifest.shaderFiles -ccontains 'forward-fxaa.comp.spv'){
   $sdkFiles+=@('shaders/forward-fxaa.comp.spv','shaders/forward-fxaa.comp.spv.reflection.json')
  }
 }
 if($manifest.templateId -ceq 'game-skeleton-v1' -and
    ((Test-Path -LiteralPath (Join-Path $product 'shaders/author/author-shaders.json')) -or
     (Test-Path -LiteralPath (Join-Path $product 'skeleton-render-profile.txt')))){
  $sdkFiles+=@('shaders/hdr.frag.spv','shaders/effects.comp.spv','shaders/finite-validation.comp.spv',
   'shaders/hdr-surface-lights.frag.spv','shaders/hdr-surface-facing-lights.frag.spv',
   'shaders/render-cube-downsample.comp.spv','shaders/render-cube-prefilter.comp.spv',
   'shaders/scene-environment.frag.spv','shaders/scene-environment-background.vert.spv','shaders/scene-environment-background.frag.spv',
   'shaders/scene-environment-mask-shadow.vert.spv','shaders/scene-environment-mask-shadow.frag.spv',
   'shaders/standard-pbr.vert.spv','shaders/standard-pbr-tangent.vert.spv','shaders/standard-pbr-hdr.frag.spv',
   'shaders/standard-pbr-ldr.frag.spv','shaders/standard-pbr-mask.frag.spv',
   'shaders/standard-pbr-color.vert.spv','shaders/standard-pbr-color-tangent.vert.spv',
   'shaders/standard-pbr-color-mask.vert.spv','shaders/standard-pbr-color-mask.frag.spv',
   'shaders/standard-transmission.vert.spv','shaders/standard-transmission-tangent.vert.spv',
   'shaders/standard-transmission-color.vert.spv','shaders/standard-transmission-color-tangent.vert.spv',
   'shaders/standard-transmission-hdr.frag.spv','shaders/standard-transmission-hdr-facing.frag.spv',
   'shaders/standard-transmission-hdr-lights.frag.spv','shaders/standard-transmission-hdr-facing-lights.frag.spv',
   'shaders/standard-transmission-hdr-local-shadows.frag.spv','shaders/standard-transmission-hdr-facing-local-shadows.frag.spv')
  foreach ($shader in 'fused-output-pack.comp.spv','fused-tone-fxaa.comp.spv','fused-extract-bloom.comp.spv') {
   $relativeShader = "shaders/$shader"
   if (Test-Path -LiteralPath (Join-Path $sdk $relativeShader)) { $sdkFiles += $relativeShader }
  }
  foreach ($prefix in 'standard-pbr-sheen-hdr','standard-pbr-sheen-ldr','standard-transmission-sheen-hdr',
      'standard-pbr-extras-hdr','standard-pbr-extras-ldr','standard-transmission-extras-hdr') {
   foreach ($suffix in '','-facing','-lights','-facing-lights','-local-shadows','-facing-local-shadows') {
    $sdkFiles += "shaders/$prefix$suffix.frag.spv"
   }
  }
 }
 Add-StandardSdkFiles $sdk $product $manifest.binarySdk.manifestSha256 $sdkFiles (-not [bool]$ProductDirectory)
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
     $record=Get-Content -LiteralPath $cachedReceipt -Raw|ConvertFrom-Json;$cachedResult=Get-Content -LiteralPath (Join-Path $entry.FullName 'result.json') -Raw|ConvertFrom-Json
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
   $record|Add-Member -NotePropertyName references -NotePropertyValue $references;$record|ConvertTo-Json -Depth 20|Set-Content -LiteralPath (Join-Path $store 'receipt.json') -Encoding utf8
  }
  $receipt=Join-Path $output 'distribution-validation.json';[ordered]@{receiptKind='distribution-validation';distributionValidated=$true;status='passed';productDirectory=$product;productSha256=$identity.sha256;productHashAlgorithm=$identity.algorithm;productFiles=$identity.files;scope=$result.scope;validation=$validation}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $receipt -Encoding utf8
  $result.receipt=$receipt;Mark 'validation' $(if($reused){'reused'}else{'ran'});$result.stage='package';$zip=Join-Path $output ($manifest.gameName+'.zip')
  $packageArgs=@();if(-not $NoReuse){$packageArgs=@('-FullValidationReceipt',$fullReceipt)}
  & pwsh -NoProfile -File (Join-Path $sdk 'package-game.ps1') -ProductDirectory $product -Receipt $receipt -OutputZip $zip -FullValidationScript $adapter -PackageVerificationScript (Join-Path $sdk 'standard-release-package.ps1') @packageArgs @dotnetArgs;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_PACKAGE_CHECK_FAILED'}
  $result.archive=$zip;Mark 'package';$result.status='passed';$result.stage='completed'
 }finally{$env:ENGINE_STANDARD_RELEASE_CONTEXT=$old}
}catch{$result.diagnostic=$_.Exception.Message;if(-not $result.stages.ContainsKey($result.stage)){Mark $result.stage 'ran';$result.stages[$result.stage].status='failed'};[Console]::Error.WriteLine($_.Exception.Message)}finally{$env:DOTNET_ROOT=$oldDotnetRoot;$env:PATH=$oldPath}
$result|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $resultPath -Encoding utf8
if($result.status -cne 'passed'){exit 1};Write-Output "Standard distribution verification passed: $resultPath";exit 0
