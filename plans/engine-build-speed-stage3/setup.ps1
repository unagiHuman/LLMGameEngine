$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration"
$sdk="$work/artifacts/build-speed-stage3-sdk";$source="$work/artifacts/build-speed-stage2b-sdk"
if(Test-Path -LiteralPath $sdk){throw 'stage3 SDK already exists'}
Copy-Item -LiteralPath $source -Destination $sdk -Recurse
Copy-Item -LiteralPath "$work/assets/templates/browser-surface/Desktop.cs.template" -Destination "$sdk/templates/browser-surface/Desktop.cs.template" -Force
foreach($name in @('build-game.ps1','dev-game.ps1')){Copy-Item -LiteralPath "$work/eng/binary-sdk/$name" -Destination "$sdk/$name" -Force}
$path="$sdk/binary-sdk.json";$manifest=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
$manifest.files+=([pscustomobject]@{path='dev-game.ps1';sha256='';bytes=0})
foreach($file in $manifest.files){if($file.path -in @('build-game.ps1','dev-game.ps1','templates/browser-surface/Desktop.cs.template')){$p=Join-Path $sdk $file.path;$file.bytes=(Get-Item -LiteralPath $p).Length;$file.sha256=(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant()}}
[IO.File]::WriteAllText($path,($manifest|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false))
Write-Host "Private SDK: $sdk"
