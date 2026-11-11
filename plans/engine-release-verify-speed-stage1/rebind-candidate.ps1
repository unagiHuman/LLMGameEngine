param([ValidateSet('Both','New','B')][string]$Target='Both',[switch]$Final)
. "$PSScriptRoot/common.ps1"
$oldScriptSdk=$sdk;$candidate="$work/artifacts/rv-candidate-sdk"
if($Final){$oldScriptSdk=$candidate;$candidate="$work/artifacts/rv-candidate-sdk-final"}
$newManifest=Get-Content -LiteralPath "$candidate/binary-sdk.json" -Raw|ConvertFrom-Json;$newHash=(Get-FileHash -LiteralPath "$candidate/binary-sdk.json").Hash.ToLowerInvariant()
function Rebind-Game([string]$game){
 $path=Join-Path $game 'game-sdk-manifest.json';$g=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json;$oldRoot=$g.binarySdk.sdkRoot;$oldHash=$g.binarySdk.manifestSha256;$newRoot=[IO.Path]::GetRelativePath($game,$candidate).Replace('\','/')
 $g.binarySdk.sdkRoot=$newRoot;$g.binarySdk.manifestSha256=$newHash;$g.binarySdk.sourceRevision=$newManifest.sourceRevision;$g.binarySdk.sourceFingerprint=$newManifest.sourceFingerprint
 [IO.File]::WriteAllText($path,($g|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false))
 foreach($name in @(($g.gameName+'.csproj'),'NuGet.Config','sdk-path.txt')){$p=Join-Path $game $name;if([IO.File]::Exists($p)){$s=[IO.File]::ReadAllText($p).Replace($oldRoot,$newRoot).Replace($oldHash,$newHash);[IO.File]::WriteAllText($p,$s,[Text.UTF8Encoding]::new($false))}}
}
$b="$work/artifacts/rv-b1"
if($Target -in @('Both','New')){Rebind-Game "$root/artifacts/rv-new"}
if($Target -in @('Both','B')){
 Rebind-Game "$b/src/CoastalShallows"
 foreach($name in @('build-product.ps1','verify.ps1','package-zip.ps1')){$p=Join-Path $b "scripts/$name";$s=[IO.File]::ReadAllText($p);if(-not $s.Contains($oldScriptSdk)){throw "SDK reference missing: $name"};[IO.File]::WriteAllText($p,$s.Replace($oldScriptSdk,$candidate),[Text.UTF8Encoding]::new($false))}
}
$tag=if($Final){'final'}else{'candidate'}
@{target=$Target;candidate=$candidate;manifestSha256=$newHash;sourceRevision=$newManifest.sourceRevision}|ConvertTo-Json|Set-Content "$stage/$tag-binding-$Target.json" -Encoding utf8
