#Requires -Version 7
$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$source='C:/Users/tiger/UnityProj/games/cmp-B-1';$dest="$work/artifacts/rv-b1"
$sdk=(Get-Content -LiteralPath "$root/artifacts/engine-sdk/current.json" -Raw|ConvertFrom-Json).sdk
if(Test-Path -LiteralPath $dest){throw 'B copy already exists'}
foreach($area in @('src/CoastalShallows','scripts','docs')){
 $folder=Join-Path $source $area
 foreach($f in Get-ChildItem -LiteralPath $folder -Recurse -File -Force){
  $relative=[IO.Path]::GetRelativePath($source,$f.FullName).Replace('\','/')
  if($relative -match '(^|/)(bin|obj|\.cache)(/|$)'){continue}
  if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "B_SOURCE_LINK: $relative"}
  $target=Join-Path $dest $relative;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null;Copy-Item -LiteralPath $f.FullName -Destination $target
 }
}
$game=Join-Path $dest 'src/CoastalShallows';$manifestPath=Join-Path $game 'game-sdk-manifest.json';$manifest=Get-Content -LiteralPath $manifestPath -Raw|ConvertFrom-Json
$oldRoot=$manifest.binarySdk.sdkRoot;$oldHash=$manifest.binarySdk.manifestSha256;$newRoot=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/');$newHash=(Get-FileHash -LiteralPath (Join-Path $sdk 'binary-sdk.json') -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest.binarySdk.sdkRoot=$newRoot;$manifest.binarySdk.manifestSha256=$newHash;[IO.File]::WriteAllText($manifestPath,($manifest|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false))
foreach($name in @('CoastalShallows.csproj','NuGet.Config','sdk-path.txt')){$p=Join-Path $game $name;$s=[IO.File]::ReadAllText($p).Replace($oldRoot,$newRoot).Replace($oldHash,$newHash);[IO.File]::WriteAllText($p,$s,[Text.UTF8Encoding]::new($false))}
foreach($name in @('build-product.ps1','verify.ps1','package-zip.ps1')){
 $p=Join-Path $dest "scripts/$name";$s=[IO.File]::ReadAllText($p);$old="`$sdk = [IO.Path]::GetFullPath((Join-Path `$root '../sdk-cmp/20261107-015646-ac8107c/EngineSdk'))";$new="`$sdk = '"+$sdk.Replace("'","''")+"'"
 if(-not $s.Contains($old)){throw "SDK reference missing: $name"};[IO.File]::WriteAllText($p,$s.Replace($old,$new),[Text.UTF8Encoding]::new($false))
}
# These are the only recursive-delete targets in the unchanged B scripts used below.
foreach($relative in @('work/product-build/tool','work/product-build/render','work/product-build/render.work','work/product-build/aot','work/zip check','deliverables/verification/audit')){
 $p=[IO.Path]::GetFullPath((Join-Path $dest $relative));if(-not $p.StartsWith([IO.Path]::GetFullPath($dest)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "B_COPY_BOUNDARY: $p"};Write-Host "B_COPY_DELETE_TARGET $p"
}
[ordered]@{source=$source;copy=$dest;sdk=$sdk;sdkManifestSha256=$newHash;game=$game} | ConvertTo-Json | Set-Content -LiteralPath "$root/artifacts/engine-release-verify-speed/stage1/b-copy.json" -Encoding utf8
