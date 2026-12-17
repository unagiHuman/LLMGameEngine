# Rebuild host.bundle.js (committed, so building the sample needs no Node tools).
# esbuild: any esbuild.exe; pass its path. three.js r174 subset under ./three (unmodified files).
param([Parameter(Mandatory)][string]$Esbuild)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  & $Esbuild js/host-entry.js --bundle --platform=neutral --format=iife --alias:three=./three --main-fields=module --outfile=host.bundle.js --log-level=warning
  if ($LASTEXITCODE) { exit $LASTEXITCODE }
} finally { Pop-Location }
