. "$PSScriptRoot/common.ps1"
$fixture="$work/artifacts/rv-sdk-corruption";$candidate="$fixture/sdk";$game="$fixture/game";if(Test-Path -LiteralPath $fixture){throw 'fixture exists'}
[IO.Directory]::CreateDirectory("$candidate/tools")|Out-Null;[IO.Directory]::CreateDirectory($game)|Out-Null
Copy-Item -LiteralPath "$sdk/tools/generator" -Destination "$candidate/tools/generator" -Recurse
foreach($name in @('binary-sdk.json','build-game.ps1')){Copy-Item -LiteralPath (Join-Path $sdk $name) -Destination (Join-Path $candidate $name)}
$payload=Join-Path $candidate 'build-game.ps1';$oldTime=[IO.File]::GetLastWriteTimeUtc($payload);$bytes=[IO.File]::ReadAllBytes($payload);$oldLength=$bytes.Length;$bytes[0]=$bytes[0] -bxor 1;[IO.File]::WriteAllBytes($payload,$bytes);[IO.File]::SetLastWriteTimeUtc($payload,$oldTime)
if((Get-Item -LiteralPath $payload).Length -ne $oldLength -or [IO.File]::GetLastWriteTimeUtc($payload) -ne $oldTime){throw 'RV_FIXTURE_MTIME'}
$manifestHash=(Get-FileHash -LiteralPath (Join-Path $candidate 'binary-sdk.json') -Algorithm SHA256).Hash.ToLowerInvariant();$rel=[IO.Path]::GetRelativePath($game,$candidate).Replace('\','/')
@{binarySdk=@{sdkRoot=$rel;manifestSha256=$manifestHash;profileId='browser-surface-v1'}}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Encoding utf8
$marker="$fixture/child-ran.txt";$child="$fixture/child.ps1";[IO.File]::WriteAllText($child,"[IO.File]::WriteAllText('$marker','unexpected')")
$log="$stage/sdk-corruption.log";& pwsh -NoProfile -File "$work/eng/binary-sdk/invoke-verified-sdk.ps1" -Project $game -SdkRoot $candidate -Dotnet $dotnet -Script $child *> $log
if($LASTEXITCODE -eq 0 -or (Get-Content -LiteralPath $log -Raw) -notmatch 'SDK_BINARY_FILE_HASH' -or (Test-Path -LiteralPath $marker)){throw 'RV_CORRUPT_SDK_NOT_REJECTED'}
@{sameSize=$true;sameMtime=$true;corruptSdkRejected=$true;childNotRun=$true;scope='deliberately incomplete SDK fixture; first manifest payload corrupted'}|ConvertTo-Json|Set-Content "$stage/sdk-corruption-result.json" -Encoding utf8
