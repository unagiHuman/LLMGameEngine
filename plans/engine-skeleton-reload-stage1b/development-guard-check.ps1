#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$scriptPath=Join-Path $work 'eng/binary-sdk/build-game.ps1';$game=Join-Path $root 'artifacts/engine-skeleton-reload/stage1/browser/BrowserCheck'
try{& $scriptPath -Project $game -Development -OutputDirectory (Join-Path $stage 'guard-browser-build') -Dotnet $dotnet;throw 'BROWSER_ITERATION_GUARD_MISSING'}catch{if($_.Exception.Message -notmatch '^GAME_DEVELOPMENT_REQUIRES_ITERATION:'){throw}}
try{& $scriptPath -Project $game -Development -ShaderIteration -Runtime NativeAOT -OutputDirectory (Join-Path $stage 'guard-native-build') -Dotnet $dotnet;throw 'NATIVE_ITERATION_GUARD_MISSING'}catch{if($_.Exception.Message -notmatch '^GAME_SHADER_ITERATION_NOT_RELEASABLE:'){throw}}
Write-Host 'BROWSER_AND_NATIVE_DEVELOPMENT_GUARDS_PASS'
