$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$out="$root/artifacts/engine-standard-release-verify/stage1/hash-fixture-v2"
if(Test-Path $out){throw 'output exists'};New-Item -ItemType Directory "$out/product/dir" -Force|Out-Null
. "$work/eng/binary-sdk/distribution-product.ps1"
[IO.File]::WriteAllText("$out/product/a.txt",'alpha');[IO.File]::WriteAllText("$out/product/dir/b.txt",'beta')
$one=Get-DistributionProductIdentity "$out/product";$same=Get-DistributionProductIdentity "$out/product";if($one.sha256 -cne $same.sha256 -or $one.files.Count -ne 2){throw 'stable tree failed'}
function Must-Reject([scriptblock]$action){try{& $action;throw 'accepted changed product'}catch{if($_.Exception.Message -notmatch 'DISTRIBUTION_RECEIPT_PRODUCT'){throw}}}
[IO.File]::WriteAllText("$out/product/a.txt",'alphA');Must-Reject {$null=Assert-DistributionProductIdentity "$out/product" $one.sha256}
[IO.File]::WriteAllText("$out/product/a.txt",'alpha');[IO.File]::WriteAllText("$out/product/extra.txt",'x');Must-Reject {$null=Assert-DistributionProductIdentity "$out/product" $one.sha256}
[IO.File]::Delete("$out/product/extra.txt");[IO.File]::Delete("$out/product/dir/b.txt");Must-Reject {$null=Assert-DistributionProductIdentity "$out/product" $one.sha256}
Must-Reject {$null=Assert-DistributionProductIdentity "$out/product" 'not-a-hash'}
'PASS stable identity, modified, extra, removed and malformed hash rejection' | Set-Content -Encoding utf8 "$out/result.txt"
