#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage 'state-proof/Game';$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if(-not $env:ENGINE_BINARY_SDK_RECEIPT_NONCE){throw 'SESSION_RECEIPT_MISSING'}
try{$handle=[IO.File]::Open((Join-Path $sdk 'binary-sdk.json'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$handle.Dispose();throw 'SDK_LOCK_NOT_HELD'}catch [IO.IOException]{Write-Host 'SDK_READ_LOCK_PASS'}
$result=& $dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $manifest.binarySdk.profileId --manifest-sha256 $manifest.binarySdk.manifestSha256 --use-receipt 1
if($LASTEXITCODE -ne 0 -or ($result -join "`n") -notmatch 'SDK_BINARY_RECEIPT_MATCH'){throw 'SESSION_RECEIPT_NOT_MATCHED'}
Write-Host ($result -join "`n");Write-Host 'SDK_SESSION_RECEIPT_PASS'
