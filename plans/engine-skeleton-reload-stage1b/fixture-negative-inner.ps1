#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'cpu-fixture/ProbeCpu';$author=Join-Path $game 'guard.material.json'
if(Test-Path -LiteralPath $author){throw 'GUARD_FIXTURE_EXISTS'}
try{
 [IO.File]::WriteAllText($author,'{}')
 $output=& pwsh -NoProfile -File (Join-Path $fixture 'build-game.ps1') -Project $game -OutputDirectory (Join-Path $stage 'cpu-fixture/should-not-build') -Dotnet $dotnet -Development 2>&1
 if($LASTEXITCODE -eq 0 -or ($output -join "`n") -notmatch 'GAME_DEV_AUTHORING_UNSUPPORTED.*guard.material.json'){throw 'FIXTURE_AUTHORING_GUARD_FAILED'}
 if(Test-Path -LiteralPath (Join-Path $stage 'cpu-fixture/should-not-build')){throw 'FIXTURE_REJECTED_PRODUCT_CREATED'}
 Write-Host 'FIXTURE_AUTHORING_GUARD_PASS'
}finally{if(Test-Path -LiteralPath $author){Remove-Item -LiteralPath $author}}
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
$entry=@($manifest.files|Where-Object path -CEQ 'AGENTS.md')
if($entry.Count -ne 1 -or $entry[0].sha256 -ine (Get-FileHash -LiteralPath (Join-Path $game 'AGENTS.md') -Algorithm SHA256).Hash){throw 'FIXTURE_AGENTS_MANIFEST_MISMATCH'}
Write-Host 'FIXTURE_AGENTS_MANIFEST_PASS'
