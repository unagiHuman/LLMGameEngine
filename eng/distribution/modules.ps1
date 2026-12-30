#Requires -Version 7.5
# Used by the installed launcher and (through pwsh) the Windows PowerShell installer.
param(
    [ValidateSet('Install','List','Add','Require')][string]$Action,
    [string]$Sdk, [string]$Store, [string]$DistributionPath, [string]$Source,
    [switch]$NativeAot, [string]$BundleStore
)
$ErrorActionPreference = 'Stop'
$manifestPath = Join-Path $Sdk 'binary-sdk.json'
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
$pin = @($manifest.components | Where-Object name -CEQ windows-native)
if ($pin.Count -ne 1 -or $pin[0].sha256 -cnotmatch '^[a-f0-9]{64}$') { throw 'SDK_COMPONENT_PIN: windows-native' }
$pin = $pin[0]
$id = 'windows-native-' + $pin.sha256.Substring(0,16)
$target = Join-Path $Store $id
$catalog = if (Test-Path -LiteralPath $DistributionPath) { Get-Content -Raw -LiteralPath $DistributionPath | ConvertFrom-Json }
if ($catalog -and $catalog.binarySdkJsonSha256 -ne (Get-FileHash -LiteralPath $manifestPath).Hash) { throw 'SDK_BINARY_MANIFEST_HASH: reinstall the pinned SDK.' }
$archive = $catalog.windowsNative
$size = if ($archive) { $archive.packageBytes } else { $pin.bytes }
$label = "windows-native ($([Math]::Round($size / 1e6, 1)) MB)"
$hint = if ($archive) { "Get $($archive.package) and run: engine modules add windows-native --source <folder-or-zip>" }
        else { 'Reinstall the matching all-in-one SDK.' }
. (Join-Path $Sdk 'sdk-components.ps1')

$present = Test-Path -LiteralPath $target
if ($present) { $null = Confirm-SdkComponent $Store $pin }
if ($Action -eq 'List') {
    Write-Output "SDK: $Sdk"
    Write-Output "main: installed"
    if ($present) { Write-Output "${label}: installed" }
    else { Write-Output "${label}: missing. $hint" }
    return
}
if ($Action -eq 'Require') {
    if (!$present) { throw "SDK_COMPONENT_MISSING: $label. $hint" }
    return
}
if ($Action -eq 'Install' -and ($present -or ($archive -and !$NativeAot))) { return }

# A second installation may already own this immutable directory. Never replace it.
function Publish-Component([string]$CandidateStore) {
    $candidate = Confirm-SdkComponent $CandidateStore $pin
    if (!$present) {
        try { [IO.Directory]::Move($candidate, $target) }
        catch [IO.IOException] {
            if (![IO.Directory]::Exists($target)) { throw }
            $null = Confirm-SdkComponent $Store $pin
        }
    }
    Write-Output "${label}: installed and verified."
}

$null = [IO.Directory]::CreateDirectory($Store)
if ([IO.File]::GetAttributes($Store) -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_COMPONENT_LINK: $Store" }
if (!$archive) {
    if ($BundleStore) { Publish-Component $BundleStore; return }
    throw 'SDK_MODULE_BUNDLED: reinstall this all-in-one SDK from its original package.'
}

if ([IO.Directory]::Exists($Source)) { $Source = Join-Path $Source $archive.package }
if (![IO.File]::Exists($Source)) { throw "SDK_MODULE_SOURCE: expected $($archive.package) ($label). $hint" }
# Hold the same file open from verification through extraction.
$stream = [IO.File]::OpenRead($Source)
$pending = Join-Path $Store ('.pending-' + [guid]::NewGuid().ToString('N'))
try {
    if ($stream.Length -ne $archive.packageBytes -or
        [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream)) -cne $archive.packageSha256) {
        throw "SDK_MODULE_ARCHIVE_HASH: damaged or different release. Expected $($archive.package) SHA-256 $($archive.packageSha256)."
    }
    if (!$present) {
        $stream.Position = 0
        [IO.Compression.ZipFile]::ExtractToDirectory($stream, $pending)
        $binding = Get-Content -LiteralPath (Join-Path $pending 'module.json') -Raw | ConvertFrom-Json
        if ($binding.id -cne $catalog.id -or $binding.binarySdkJsonSha256 -cne $catalog.binarySdkJsonSha256) {
            throw "SDK_MODULE_VERSION: expected $($archive.package)."
        }
        Publish-Component (Join-Path $pending 'components')
    } else { Write-Output "${label}: already installed and verified." }
} finally {
    $stream.Dispose()
    if ([IO.Directory]::Exists($pending)) { Remove-Item -LiteralPath $pending -Recurse -Force }
}
