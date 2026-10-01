#Requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskLock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'shader-toolchain.json') -Raw | ConvertFrom-Json
$taskArchive = Join-Path $taskRoot ('.tools/downloads/' + $taskLock.archive)
$taskInstall = Join-Path $taskRoot ('.tools/slang-' + $taskLock.version)
New-Item -ItemType Directory -Path (Split-Path $taskArchive -Parent) -Force | Out-Null
if (-not (Test-Path -LiteralPath $taskArchive)) {
    Invoke-WebRequest -Uri $taskLock.downloadUrl -OutFile $taskArchive
}
if ((Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash -ine $taskLock.sha256) {
    throw 'Shader compiler archive SHA256 differs from the locked official release digest.'
}
if (-not (Test-Path -LiteralPath $taskInstall)) {
    Expand-Archive -LiteralPath $taskArchive -DestinationPath $taskInstall
}
$taskCompiler = Join-Path $taskInstall 'bin/slangc.exe'
if (-not (Test-Path -LiteralPath $taskCompiler)) { throw 'The locked compiler distribution has no bin/slangc.exe.' }
$taskVersion = & $taskCompiler -version 2>&1
if ($LASTEXITCODE -ne 0 -or ($taskVersion -join "`n") -notmatch [regex]::Escape($taskLock.version)) {
    throw 'Shader compiler version differs from the lock.'
}
Write-Output ('Shader compiler available: ' + $taskVersion)
