#Requires -Version 7
$ErrorActionPreference='Stop'
$game='C:/Users/tiger/UnityProj/games/rp-b1-cache/src/CoastalShallows'
$sdk=[IO.Path]::GetFullPath('artifacts/cache-budget-default-sdk')
$path=Join-Path $game 'game-sdk-manifest.json';$manifest=Get-Content $path -Raw|ConvertFrom-Json
$old=$manifest.binarySdk.sdkRoot;$oldHash=$manifest.binarySdk.manifestSha256;$new=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/');$newHash=(Get-FileHash "$sdk/binary-sdk.json" -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest.binarySdk.sdkRoot=$new;$manifest.binarySdk.manifestSha256=$newHash
[IO.File]::WriteAllText($path,($manifest|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false))
foreach($name in @('CoastalShallows.csproj','NuGet.Config','sdk-path.txt')){$path=Join-Path $game $name;$s=[IO.File]::ReadAllText($path);if(-not $s.Contains($old)){throw "Missing previous SDK: $path"};[IO.File]::WriteAllText($path,$s.Replace($old,$new).Replace($oldHash,$newHash),[Text.UTF8Encoding]::new($false))}
Write-Output "B copy bound to private SDK: $sdk manifest=$newHash"
