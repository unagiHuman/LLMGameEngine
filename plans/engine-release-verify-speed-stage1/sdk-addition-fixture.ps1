. "$PSScriptRoot/common.ps1"
$fixture="$work/artifacts/rv-full-sdk-fixture";$candidate="$fixture/sdk";$game="$fixture/game";if(Test-Path -LiteralPath $fixture){throw 'fixture exists'}
[IO.Directory]::CreateDirectory($fixture)|Out-Null;Copy-Item -LiteralPath $sdk -Destination $candidate -Recurse;[IO.Directory]::CreateDirectory($game)|Out-Null
$hash=(Get-FileHash -LiteralPath (Join-Path $candidate 'binary-sdk.json') -Algorithm SHA256).Hash.ToLowerInvariant();$relative=[IO.Path]::GetRelativePath($game,$candidate).Replace('\','/')
@{binarySdk=@{sdkRoot=$relative;manifestSha256=$hash;profileId='browser-surface-v1'}}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Encoding utf8
$child=ConvertTo-Json -InputObject @('-Sdk',$candidate,'-Dotnet',$dotnet,'-ManifestSha',$hash,'-Result',"$stage/sdk-addition-result.json") -Compress
Measure-Process 'sdk-addition-fixture' 'pwsh' @('-NoProfile','-File',"$work/eng/binary-sdk/invoke-verified-sdk.ps1",'-Project',$game,'-SdkRoot',$candidate,'-Dotnet',$dotnet,'-Script',"$scripts/sdk-addition-child.ps1",'-ScriptArgumentsJson',$child)
