#Requires -Version 7
. "$PSScriptRoot/common.ps1"
. (Join-Path $work 'eng/binary-sdk/game-product.ps1')
$fixture=Join-Path $stage 'guard-fixture';if(Test-Path -LiteralPath $fixture){throw 'GUARD_FIXTURE_EXISTS'}
$game=Join-Path $fixture 'game';$testSdk=Join-Path $fixture 'sdk';$templates=Join-Path $testSdk 'templates/game-skeleton'
$null=New-Item -ItemType Directory -Path $game,$templates -Force
foreach($name in @('GameShell.cs','Program.cs')){
 $source=Join-Path $work "assets/templates/game-skeleton/$name.template"
 Copy-Item -LiteralPath $source -Destination (Join-Path $templates "$name.template")
 Copy-Item -LiteralPath $source -Destination (Join-Path $game $name)
}
Assert-SkeletonFixedHost $game $testSdk
$shell=Join-Path $game 'GameShell.cs';$source=[IO.File]::ReadAllText($shell)
[IO.File]::WriteAllText($shell,$source.Replace('public static bool PhysicsEnabled => false;','public static bool PhysicsEnabled => true;'))
Assert-SkeletonFixedHost $game $testSdk
Add-Content -LiteralPath (Join-Path $game 'Program.cs') -Value '// incompatible custom host'
try{Assert-SkeletonFixedHost $game $testSdk;throw 'CUSTOM_HOST_ACCEPTED'}catch{if($_.Exception.Message -notmatch 'GAME_DEV_REBUILD_REQUIRED: Program.cs'){throw}}
Write-Host 'NORMAL_PHYSICS_AND_CUSTOM_HOST_GUARD_PASS'
