#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
& pwsh -NoProfile -File eng/verify-sdk-entry-doc-codes.ps1 -SdkRoot (Join-Path $work 'artifacts/api-discovery-sdk')
exit $LASTEXITCODE
