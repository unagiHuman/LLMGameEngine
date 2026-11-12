#Requires -Version 7
param([string]$Sdk,[string]$Dotnet,[string]$ManifestSha)
$ErrorActionPreference='Stop'
foreach($i in 1..2){& $Dotnet (Join-Path $Sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $Sdk --profile browser-surface-v1 --manifest-sha256 $ManifestSha --use-receipt 1;if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}}
