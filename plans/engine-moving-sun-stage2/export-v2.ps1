#Requires -Version 7
$ErrorActionPreference='Stop'
$env:GIT_CONFIG_COUNT='1'
$env:GIT_CONFIG_KEY_0='safe.directory'
$env:GIT_CONFIG_VALUE_0='*'
& pwsh -NoProfile -File eng/engine.ps1 sdk build --output artifacts/moving-sun-stage2-private-sdk-v2
exit $LASTEXITCODE
