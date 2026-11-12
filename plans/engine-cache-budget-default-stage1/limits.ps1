#Requires -Version 7
$ErrorActionPreference='Stop'
& pwsh -NoProfile -File eng/verify-engine-limits-phase1c.ps1 -Runtime CoreCLR -OutputDirectory artifacts/cache-budget-limits -ShaderDirectory artifacts/cache-budget-default-sdk/shaders
exit $LASTEXITCODE
