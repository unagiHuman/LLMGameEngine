#Requires -Version 7.0
[CmdletBinding()]
param([string]$InstallDirectory)

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
$taskLock = Get-WebGpuShaderToolchain $taskRoot
$taskArchive = Join-Path $taskRoot ('.tools/downloads/' + $taskLock.archive)
$taskInstall = if ($InstallDirectory) { [IO.Path]::GetFullPath($InstallDirectory) } else { Join-Path $taskRoot $taskLock.installDirectory }
New-Item -ItemType Directory -Path (Split-Path $taskArchive -Parent) -Force | Out-Null
if (-not (Test-Path -LiteralPath $taskArchive)) {
    Invoke-WebRequest -Uri $taskLock.downloadUrl -OutFile $taskArchive
}
if ((Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash -ine $taskLock.sha256) {
    throw 'Shader compiler archive SHA256 differs from the locked official release digest.'
}
if (-not (Test-Path -LiteralPath $taskInstall)) {
    if ($taskLock.archive.EndsWith('.tar.gz', [StringComparison]::Ordinal)) {
        New-Item -ItemType Directory -Path $taskInstall -Force | Out-Null
        & tar -xzf $taskArchive -C $taskInstall
        if ($LASTEXITCODE -ne 0) { throw 'The fixed Shader compiler archive could not be extracted.' }
    } else { Expand-Archive -LiteralPath $taskArchive -DestinationPath $taskInstall }
}
$taskCompiler = Join-Path $taskInstall $taskLock.compiler
if (-not (Test-Path -LiteralPath $taskCompiler)) { throw ('The locked compiler distribution has no ' + $taskLock.compiler + '.') }
$taskVersion = & $taskCompiler -version 2>&1
if ($LASTEXITCODE -ne 0 -or ($taskVersion -join "`n") -notmatch [regex]::Escape($taskLock.version)) {
    throw 'Shader compiler version differs from the lock.'
}
Write-Output ('Shader compiler available: ' + $taskVersion)
