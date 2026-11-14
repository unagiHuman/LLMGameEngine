#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[string]$Declaration,[string]$ProductDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Hook,[string]$Dotnet)
$ErrorActionPreference='Stop';$sdk=[IO.Path]::GetFullPath($PSScriptRoot);$project=[IO.Path]::GetFullPath($Project);$game=if([IO.Directory]::Exists($project)){$project}else{[IO.Path]::GetDirectoryName($project)};$output=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory))
if(Test-Path -LiteralPath $output){throw 'DISTRIBUTION_OUTPUT_EXISTS'}
foreach($boundary in @($sdk,$game)+$(if($ProductDirectory){@([IO.Path]::GetFullPath($ProductDirectory))}else{@()})){if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'DISTRIBUTION_OUTPUT_EXISTS: output overlaps source, SDK or product'}}
for($path=$output;$path;$path=[IO.Path]::GetDirectoryName($path)){if((Test-Path -LiteralPath $path) -and (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'DISTRIBUTION_PRODUCT_LINK'}}
[IO.Directory]::CreateDirectory($output)|Out-Null;$resultPath=Join-Path $output 'result.json';$result=[ordered]@{schemaVersion=1;status='failed';stage='declaration';diagnostic=$null;productDirectory=$null;receipt=$null;archive=$null;scope='Product integrity, declared captures and short stats, engine Forward owner resource recovery, logs and optional game hook; excludes gameplay correctness, image quality and long-run 60 FPS.';timings=@{}}
$clock=[Diagnostics.Stopwatch]::StartNew()
$oldDotnetRoot=$env:DOTNET_ROOT;$oldPath=$env:PATH;$dotnetArgs=@()
function Mark([string]$Name){$result.timings[$Name]=$clock.Elapsed.TotalSeconds;$clock.Restart()}
try{
 if($PSBoundParameters.ContainsKey('Dotnet')){
  . (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk -ExplicitPath $Dotnet
  $env:DOTNET_ROOT=[IO.Path]::GetDirectoryName($Dotnet);$env:PATH=$env:DOTNET_ROOT+[IO.Path]::PathSeparator+$oldPath
  $dotnetArgs=@('-Dotnet',$Dotnet)
 }
 . (Join-Path $sdk 'distribution-product.ps1');. (Join-Path $sdk 'standard-release-common.ps1')
 $manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
 if(-not $manifest.binarySdk -or [IO.Path]::GetFullPath((Join-Path $game $manifest.binarySdk.sdkRoot)) -ine $sdk){throw 'DISTRIBUTION_DECLARATION: project is not bound to this SDK'}
 if($manifest.templateId -ceq 'game-skeleton-v1' -and ((Test-Path -LiteralPath (Join-Path $game 'AuthorShaders/MaterialModule.cs.txt')) -or (Test-Path -LiteralPath (Join-Path $game 'AuthorShaders/PostModule.cs.txt')))){throw 'GAME_SHADER_RELEASE_COOK_REQUIRED: skeleton author modules need a shipping Cook and runtime binding.'}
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
 if($manifest.templateId -ceq 'game-skeleton-v1'){$sdkFiles+=@('shaders/forward.vert.spv','shaders/forward.frag.spv','shaders/shadow.vert.spv','shaders/ui.vert.spv','shaders/ui.frag.spv','shaders/forward.frag.spv.reflection.json','shaders/ui-overlay.vert.spv','shaders/ui-overlay.frag.spv','shaders/material-default')}
 Add-StandardSdkFiles $sdk $product $manifest.binarySdk.manifestSha256 $sdkFiles (-not [bool]$ProductDirectory)
 $result.productDirectory=$product;Mark 'build';$result.stage='identity';$identity=Get-DistributionProductIdentity $product
 $exe=$manifest.gameName+'.exe';if(-not(Test-Path -LiteralPath (Join-Path $product $exe) -PathType Leaf)){throw 'DISTRIBUTION_PRODUCT_REQUIRED: NativeAOT executable missing'}
 $evidence=Join-Path $output 'evidence';[IO.Directory]::CreateDirectory($evidence)|Out-Null;$context=Join-Path $output 'context.json';$latest=Join-Path $output 'latest.txt'
 $declarationHash=if($Declaration){(Get-FileHash -LiteralPath $Declaration -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null}
 $hookHash=if($Hook){(Get-FileHash -LiteralPath $Hook -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null}
 $inputPath=if($decl.input){$decl.input.script}else{$null};$inputHash=if($inputPath){(Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null}
 [ordered]@{productDirectory=$product;productSha256=$identity.sha256;templateId=$manifest.templateId;executable=$exe;declarationPath=$Declaration;declarationSha256=$declarationHash;hook=$Hook;hookSha256=$hookHash;inputPath=$inputPath;inputSha256=$inputHash;evidenceDirectory=$evidence;latestPath=$latest}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $context -Encoding utf8
 $old=$env:ENGINE_STANDARD_RELEASE_CONTEXT;$env:ENGINE_STANDARD_RELEASE_CONTEXT=$context
 try{
  $fullReceipt=Join-Path $output 'full-validation-receipt.json'
  $result.stage='validation';& pwsh -NoProfile -File (Join-Path $sdk 'verify-game.ps1') -ProductDirectory $product -FullValidationScript (Join-Path $sdk 'standard-release-full.ps1') -ReceiptOut $fullReceipt @dotnetArgs;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_FULL_CHECK_FAILED'}
  $full=(Get-Content -LiteralPath $latest -Raw).Trim();$validation=Get-Content -LiteralPath (Join-Path $full 'result.json') -Raw|ConvertFrom-Json
  $receipt=Join-Path $output 'distribution-validation.json';[ordered]@{receiptKind='distribution-validation';distributionValidated=$true;status='passed';productDirectory=$product;productSha256=$identity.sha256;productHashAlgorithm=$identity.algorithm;productFiles=$identity.files;scope=$result.scope;validation=$validation}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $receipt -Encoding utf8
  $result.receipt=$receipt;Mark 'validation';$result.stage='package';$zip=Join-Path $output ($manifest.gameName+'.zip')
  & pwsh -NoProfile -File (Join-Path $sdk 'package-game.ps1') -ProductDirectory $product -Receipt $receipt -OutputZip $zip -FullValidationScript (Join-Path $sdk 'standard-release-full.ps1') -PackageVerificationScript (Join-Path $sdk 'standard-release-package.ps1') -FullValidationReceipt $fullReceipt @dotnetArgs;if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_PACKAGE_CHECK_FAILED'}
  $result.archive=$zip;Mark 'package';$result.status='passed';$result.stage='completed'
 }finally{$env:ENGINE_STANDARD_RELEASE_CONTEXT=$old}
}catch{$result.diagnostic=$_.Exception.Message;[Console]::Error.WriteLine($_.Exception.Message)}finally{$env:DOTNET_ROOT=$oldDotnetRoot;$env:PATH=$oldPath}
$result|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $resultPath -Encoding utf8
if($result.status -cne 'passed'){exit 1};Write-Output "Standard distribution verification passed: $resultPath";exit 0
