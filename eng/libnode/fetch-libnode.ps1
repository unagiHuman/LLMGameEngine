#Requires -Version 7.0
# Puts the engine's libnode package (J27) into .tools/libnode-feed, so that a fresh clone can build the JS backend and the SDK.
#   pwsh -NoProfile -File eng/libnode/fetch-libnode.ps1
# A package that is already there is checked, never replaced. Otherwise it is downloaded from libnode.json's "download"
# (a release of this repository) and kept only when its SHA-512 is libnode.json's, which the lock files also name.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$spec = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'libnode.json') -Raw | ConvertFrom-Json
$feed = Join-Path $root $spec.feed
$name = "$($spec.package).$($spec.version).nupkg".ToLowerInvariant()
$package = Join-Path $feed $name
function Get-Sha512([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream)) } finally { $stream.Dispose() }
}
if (Test-Path -LiteralPath $package) {
    if ((Get-Sha512 $package) -cne $spec.nupkg_sha512) { throw "LIBNODE_PACKAGE_HASH: $package is not the package libnode.json names. Move it away and run this again." }
    Write-Output "libnode already available: $name"
    exit 0
}
$null = New-Item -ItemType Directory -Force -Path $feed
$partial = Join-Path $feed ('.download-' + [Guid]::NewGuid().ToString('N'))
try {
    Write-Output "Downloading $($spec.download)"
    try { Invoke-WebRequest -Uri $spec.download -OutFile $partial }
    catch { throw "LIBNODE_DOWNLOAD_FAILED: $($_.Exception.Message) Check the connection, copy $name into $feed, or build it (eng/libnode/README.md)." }
    if ((Get-Sha512 $partial) -cne $spec.nupkg_sha512) { throw 'LIBNODE_PACKAGE_HASH: the download differs from libnode.json. Nothing was kept.' }
    Move-Item -LiteralPath $partial -Destination $package
} finally { if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force } }
Write-Output "libnode ready: $name (SHA-512 verified)"
