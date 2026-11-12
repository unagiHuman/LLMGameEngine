#Requires -Version 7
. "$PSScriptRoot/common.ps1"
. (Join-Path $work 'eng/binary-sdk/game-product.ps1')
$game=Join-Path $stage 'cpu/SkeletonNext';$project=Join-Path $game 'SkeletonNext.csproj'
Assert-SkeletonFixedBuildInputs $game
$bytes=[IO.File]::ReadAllBytes($project)
try{
 Add-Content -LiteralPath $project -Value '<!-- changed -->'
 try{Assert-SkeletonFixedBuildInputs $game;throw 'CHANGED_BUILD_INPUT_ACCEPTED'}catch{if($_.Exception.Message -notmatch 'GAME_DEV_REBUILD_REQUIRED: SkeletonNext.csproj'){throw}}
}finally{[IO.File]::WriteAllBytes($project,$bytes)}
Assert-SkeletonFixedBuildInputs $game
Write-Host 'BUILD_INPUT_REBUILD_GUARD_PASS'
