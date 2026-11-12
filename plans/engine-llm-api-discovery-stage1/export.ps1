#Requires -Version 7
$ErrorActionPreference='Stop'
& pwsh -NoProfile -File eng/engine.ps1 sdk build --output artifacts/api-discovery-sdk
exit $LASTEXITCODE
