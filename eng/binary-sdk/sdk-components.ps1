# Optional offline payloads. A local export has a sibling components/ directory.
# In the publication store it is shared by builds/<id>/EngineSdk.
[CmdletBinding()]
param([ValidateSet('web','browser-wasm','windows-native')][string]$Check,[string]$ManifestSha256)

function Get-SdkComponentStore([string]$Sdk) {
    $parent=[IO.Directory]::GetParent($Sdk)
    if ($parent.Parent.Name -ieq 'builds') { $parent=$parent.Parent.Parent }
    return Join-Path $parent.FullName 'components'
}

function Get-SdkComponentDigest([string]$Directory) {
    $paths=[Collections.Generic.List[string]]::new()
    $pending=[Collections.Generic.Stack[string]]::new()
    $pending.Push($Directory)
    while ($pending.Count) {
        $dir=$pending.Pop()
        if ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_COMPONENT_LINK: $dir" }
        foreach ($item in Get-ChildItem -Force -LiteralPath $dir) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_COMPONENT_LINK: $item" }
            if ($item.PSIsContainer) { $pending.Push($item.FullName) }
            else { $paths.Add([IO.Path]::GetRelativePath($Directory,$item.FullName).Replace('\','/')) }
        }
    }
    $paths.Sort([StringComparer]::Ordinal)
    $table=[Text.StringBuilder]::new()
    $seen=[Collections.Generic.HashSet[string]]::new()
    [long]$bytes=0
    foreach ($path in $paths) {
        $file=Join-Path $Directory $path
        $hash=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($seen.Add($hash)) { $bytes+=([IO.FileInfo]$file).Length }
        [void]$table.Append($hash).Append(' ').Append($path).Append([char]10)
    }
    $digest=[Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($table.ToString()))
    [pscustomobject]@{sha256=[Convert]::ToHexStringLower($digest);bytes=$bytes}
}

function Confirm-SdkComponent([string]$Store,$Pin) {
    if ($Pin.name -cnotin 'web','browser-wasm','windows-native' -or $Pin.sha256 -cnotmatch '^[0-9a-f]{64}$') { throw 'SDK_COMPONENT_PIN' }
    $directory=Join-Path $Store ($Pin.name+'-'+$Pin.sha256.Substring(0,16))
    if (![IO.Directory]::Exists($directory)) {
        if ($Pin.name -ceq 'windows-native') {
            throw "SDK_COMPONENT_MISSING: windows-native ($([math]::Ceiling($Pin.bytes / 1e6)) MB). Installed SDK: engine modules add windows-native --source <folder-or-zip>. Local SDK: copy the matching component to $directory"
        }
        throw "SDK_COMPONENT_MISSING: copy the $($Pin.name) component (SHA-256 $($Pin.sha256)) to $directory"
    }
    if ([IO.File]::GetAttributes($Store) -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_COMPONENT_LINK: $Store" }
    $actual=Get-SdkComponentDigest $directory
    if ($actual.sha256 -cne $Pin.sha256 -or $actual.bytes -ne $Pin.bytes) {
        throw "SDK_COMPONENT_HASH: expected $($Pin.sha256) at $directory"
    }
    return $directory
}

function Get-VerifiedSdkComponent([string]$Sdk,[string]$Name,[string]$ExpectedHash) {
    $bytes=[IO.File]::ReadAllBytes((Join-Path $Sdk 'binary-sdk.json'))
    if ([Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes)) -cne $ExpectedHash) {
        throw 'SDK_BINARY_MANIFEST_HASH'
    }
    $manifest=[Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
    if ($Name -in 'web','browser-wasm' -and $manifest.browser -eq $false) { throw 'SDK_BROWSER_REQUIRED: この SDK にはブラウザ向けが入っていません。sdk build --browser で作った SDK を使ってください。' }
    $pin=@($manifest.components | Where-Object name -CEQ $Name)
    if ($pin.Count -ne 1) { throw "SDK_COMPONENT_PIN: $Name" }
    Confirm-SdkComponent (Get-SdkComponentStore $Sdk) $pin[0]
}

if ($Check) {
    $ErrorActionPreference='Stop'
    $null=Get-VerifiedSdkComponent $PSScriptRoot $Check $ManifestSha256
}
