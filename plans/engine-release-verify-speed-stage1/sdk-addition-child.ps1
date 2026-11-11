#Requires -Version 7
param([string]$Sdk,[string]$Dotnet,[string]$ManifestSha,[string]$Result)
$ErrorActionPreference='Stop';$payload=Join-Path $Sdk 'build-game.ps1';$bytes=[IO.File]::ReadAllBytes($payload);$mtime=[IO.File]::GetLastWriteTimeUtc($payload);$original=$bytes[0];$bytes[0]=$bytes[0] -bxor 1
$denied=$false;try{[IO.File]::WriteAllBytes($payload,$bytes)}catch [IO.IOException]{$denied=$true}
if(-not $denied -or [IO.File]::ReadAllBytes($payload)[0] -ne $original -or [IO.File]::GetLastWriteTimeUtc($payload) -ne $mtime){throw 'RV_SDK_WRITE_NOT_DENIED'}
$extra=Join-Path $Sdk 'rv-unlisted-payload.bin';[IO.File]::WriteAllText($extra,'extra')
$messages=& $Dotnet (Join-Path $Sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $Sdk --profile browser-surface-v1 --manifest-sha256 $ManifestSha --use-receipt 1 2>&1|Out-String
if($LASTEXITCODE -eq 0 -or $messages -notmatch 'SDK_BINARY_FILE_INVENTORY'){throw "RV_SDK_EXTRA_NOT_REJECTED $messages"}
@{lockedWriteDenied=$true;existingBytesAndMtimePreserved=$true;addedFileRejected=$true;diagnostic='SDK_BINARY_FILE_INVENTORY'}|ConvertTo-Json|Set-Content -LiteralPath $Result -Encoding utf8
