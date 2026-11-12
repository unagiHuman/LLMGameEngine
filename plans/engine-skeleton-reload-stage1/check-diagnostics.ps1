#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$dev=Join-Path $work 'eng/binary-sdk/dev-game.ps1'
foreach($name in @('EmptySkeleton','RigidSkeleton')){
    $game=Join-Path $stage "baseline/$name"
    $session=Join-Path $stage "diagnostic-$name"
    try { & $dev -Project $game -SessionDirectory $session -Dotnet $dotnet; throw 'DIAGNOSTIC_NOT_REJECTED' }
    catch { if($_.Exception.Message -notmatch '^GAME_DEV_SKELETON_UNSUPPORTED:.*including -Physics') { throw } }
    if(Test-Path -LiteralPath $session){throw 'DIAGNOSTIC_CREATED_SESSION'}
    Write-Output "$name GAME_DEV_SKELETON_UNSUPPORTED PASS"
}
$stub=Join-Path $stage ('diagnostic-browser-stub-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $stub
[IO.File]::WriteAllText((Join-Path $stub 'game-sdk-manifest.json'),'{"templateId":"browser-surface-v1","binarySdk":{"profileId":"browser-surface-v1"}}')
try { & $dev -Project $stub -SessionDirectory (Join-Path $stage 'diagnostic-browser-session') -Dotnet $dotnet; throw 'DIAGNOSTIC_NOT_REJECTED' }
catch { if($_.Exception.Message -notmatch '^GAME_DEV_HOST_UNSUPPORTED:') { throw } }
Write-Output 'browser-surface host guard unchanged PASS'
