$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$sdk="$work/artifacts/build-speed-stage3-sdk";$game="$root/artifacts/bs3-new"
foreach($name in @('build-game.ps1','dev-game.ps1')){Copy-Item -LiteralPath "$work/eng/binary-sdk/$name" -Destination "$sdk/$name" -Force}
Copy-Item -LiteralPath "$work/assets/templates/browser-surface/Desktop.cs.template" -Destination "$sdk/templates/browser-surface/Desktop.cs.template" -Force
$path="$sdk/binary-sdk.json";$manifest=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
foreach($file in $manifest.files){if($file.path -in @('build-game.ps1','dev-game.ps1','templates/browser-surface/Desktop.cs.template')){$p=Join-Path $sdk $file.path;$file.bytes=(Get-Item -LiteralPath $p).Length;$file.sha256=(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant()}}
[IO.File]::WriteAllText($path,($manifest|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false));$hash=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()
$path="$game/game-sdk-manifest.json";$manifest=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json;$old=$manifest.binarySdk.manifestSha256;$manifest.binarySdk.manifestSha256=$hash
[IO.File]::WriteAllText($path,($manifest|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false));$project="$game/$($manifest.gameName).csproj"
[IO.File]::WriteAllText($project,([IO.File]::ReadAllText($project).Replace($old,$hash)),[Text.UTF8Encoding]::new($false))
$entry=$manifest.files|Where-Object path -CEQ ($manifest.gameName+'.csproj');$entry.sha256=(Get-FileHash -LiteralPath $project).Hash.ToLowerInvariant();$entry.bytes=(Get-Item -LiteralPath $project).Length
[IO.File]::WriteAllText($path,($manifest|ConvertTo-Json -Depth 30),[Text.UTF8Encoding]::new($false))
