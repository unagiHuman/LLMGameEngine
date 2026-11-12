#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture'
if(Test-Path -LiteralPath $fixture){throw 'FIXTURE_EXISTS'}
Copy-Item -LiteralPath $sdk -Destination $fixture -Recurse
$replace=[ordered]@{
 'dev-game.ps1'='eng/binary-sdk/dev-game.ps1'
 'dev-skeleton.ps1'='eng/binary-sdk/dev-skeleton.ps1'
 'build-game.ps1'='eng/binary-sdk/build-game.ps1'
 'new-game.ps1'='eng/binary-sdk/new-game.ps1'
 'game-product.ps1'='eng/binary-sdk/game-product.ps1'
 'templates/game-skeleton/Program.cs.template'='assets/templates/game-skeleton/Program.cs.template'
 'templates/game-skeleton/GameShell.cs.template'='assets/templates/game-skeleton/GameShell.cs.template'
 'templates/game-skeleton/README.md'='assets/templates/game-skeleton/README.md'
 'QUICKSTART.md'='eng/binary-sdk/QUICKSTART.md'
 'docs/fast-edit-and-delivery.md'='eng/binary-sdk/docs/fast-edit-and-delivery.md'
}
foreach($entry in $replace.GetEnumerator()){Copy-Item -LiteralPath (Join-Path $work $entry.Value) -Destination (Join-Path $fixture $entry.Key) -Force}
$manifestPath=Join-Path $fixture 'binary-sdk.json';$manifest=Get-Content -LiteralPath $manifestPath -Raw|ConvertFrom-Json
$manifest.sourceRevision='test-fixture-9cdd7c6-plus-uncommitted'
$manifest.sourceFingerprint=$null
if(@($manifest.files|Where-Object path -CEQ 'dev-skeleton.ps1').Count -ne 0){throw 'FIXTURE_ENTRY_EXISTS'}
$manifest.files+=([pscustomobject]@{path='dev-skeleton.ps1';sha256='';bytes=0})
foreach($file in $manifest.files){if($replace.Contains($file.path)){$path=Join-Path $fixture $file.path;$file.bytes=(Get-Item -LiteralPath $path).Length;$file.sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}}
$manifest.files=@($manifest.files|Sort-Object path -CaseSensitive)
[IO.File]::WriteAllText($manifestPath,($manifest|ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false))
Write-Host "Test fixture only: $fixture"
