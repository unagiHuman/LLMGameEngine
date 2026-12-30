#Requires -Version 7.5
# Used by the installed launcher and (through pwsh) the Windows PowerShell installer.
param(
    [ValidateSet('Install','List','Add','Remove','Require','Restore')][string]$Action,
    [string]$Sdk, [string]$Store, [string]$DistributionPath, [string]$Source,
    [switch]$NativeAot, [string]$BundleStore, [string]$Game, [string]$Module="windows-native"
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

# A pack extends this build's immutable inventory. Do not overlay a different
# release, even if some of its individual files happen to be identical.
function Test-Pack([string]$Pack,[switch]$Resume) {
    $entries=@($manifest.files | Where-Object pack -CEQ $Pack)
    if (!$entries.Count) { return $false }
    $found=0
    foreach ($entry in $entries) {
        $file=Join-Path $Sdk $entry.path
        if (![IO.File]::Exists($file)) { continue }
        if ((Get-ModuleHash $file) -cne $entry.sha256) { throw "SDK_MODULE_HASH: $($entry.path)" }
        $found++
    }
    if ($found -and $found -ne $entries.Count) {
        if ($Resume) { return $false }
        throw "SDK_MODULE_INCOMPLETE: engine modules add $Pack --source <folder-or-zip>"
    }
    if ($found -and $Pack -eq 'csharp-web') {
        foreach ($webPin in $manifest.components | Where-Object name -CNE windows-native) { $null=Confirm-SdkComponent $Store $webPin }
    }
    return $found -gt 0
}

function Get-ArchiveSource($Archive) {
    if ($Source) {
        if ([IO.Directory]::Exists($Source)) { return Join-Path $Source $Archive.package }
        return $Source
    }
    if ($catalog.sourceFolder) {
        foreach ($folder in $catalog.sourceFolder,(Split-Path -Parent $catalog.sourceFolder)) {
            if ($folder -and [IO.File]::Exists((Join-Path $folder $Archive.package))) { return Join-Path $folder $Archive.package }
        }
    }
}

function Install-Pack([string]$Pack) {
    $archive=$catalog.packs.$Pack
    if (!$archive) { throw "SDK_MODULE_UNAVAILABLE: $Pack is not part of this release." }
    $guard=[IO.File]::Open((Join-Path (Split-Path -Parent $Sdk) 'modules.guard'),'OpenOrCreate','ReadWrite','None')
    $pending=Join-Path (Split-Path -Parent $Sdk) ('.pending-'+[guid]::NewGuid().ToString('N').Substring(0,8))
    $moved=[Collections.Generic.List[string]]::new()
    try {
        $installed=Test-Pack $Pack -Resume
        if ($installed -and !$Source) { return }
        $path=Get-ArchiveSource $archive
        if (![IO.File]::Exists($path)) {
            throw "SDK_MODULE_SOURCE: get $($archive.package) ($($archive.packageBytes) B). engine modules add $Module --source <folder-or-zip>"
        }
        $stream=[IO.File]::OpenRead($path)
        try {
            if ($stream.Length -ne $archive.packageBytes -or [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream)) -cne $archive.packageSha256) {
                throw "SDK_MODULE_ARCHIVE_HASH: damaged or different release. Expected $($archive.package)."
            }
            if ($installed) { return }
            $stream.Position=0
            $zip=[IO.Compression.ZipArchive]::new($stream,'Read',$true)
            try {
                $names=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
                $total=0L
                foreach ($item in $zip.Entries) {
                    $total+=$item.Length
                    if (!$names.Add($item.FullName) -or $item.FullName -cmatch '(^|/)\.{1,2}(/|$)|[\\:]|^/' -or
                        $total -gt $archive.unpackedBytes+1024 -or
                        ($item.FullName -cne 'module.json' -and $item.FullName -cnotmatch '^(EngineSdk/|components/(web|browser-wasm)-[a-f0-9]{16}/)')) {
                        throw "SDK_MODULE_ENTRY: $($item.FullName)"
                    }
                }
                [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip,$pending)
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
        $binding=Get-Content -Raw -LiteralPath (Join-Path $pending 'module.json') | ConvertFrom-Json
        if ($binding.id -cne $catalog.id -or $binding.pack -cne $Pack -or $binding.binarySdkJsonSha256 -cne $catalog.binarySdkJsonSha256) {
            throw "SDK_MODULE_VERSION: $Pack"
        }
        $entries=@($manifest.files | Where-Object pack -CEQ $Pack)
        $first=@{}
        foreach ($entry in $entries) {
            $file=Join-Path $pending ('EngineSdk/'+$entry.path)
            if ($first[$entry.sha256]) {
                $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
                try { $null=New-Item -ItemType HardLink -Path $file -Target $first[$entry.sha256] -ErrorAction Stop }
                catch { [IO.File]::Copy($first[$entry.sha256],$file) }
            } else {
                if (!$names.Remove('EngineSdk/'+$entry.path) -or (Get-ModuleHash $file) -cne $entry.sha256 -or ([IO.FileInfo]$file).Length -ne $entry.bytes) {
                    throw "SDK_MODULE_HASH: $($entry.path)"
                }
                $first[$entry.sha256]=$file
            }
        }
        $parts=@{}
        if ($Pack -ceq 'csharp-web') {
            foreach ($webPin in $manifest.components | Where-Object name -CNE windows-native) {
                $dir=Confirm-SdkComponent (Join-Path $pending 'components') $webPin
                foreach ($f in Get-ChildItem -LiteralPath $dir -File -Recurse -Force) {
                    $null=$names.Remove([IO.Path]::GetRelativePath($pending,$f.FullName).Replace('\','/'))
                }
                $dest=Join-Path $Store (Split-Path -Leaf $dir)
                if ([IO.Directory]::Exists($dest)) { $null=Confirm-SdkComponent $Store $webPin }
                else { $parts[$dir]=$dest }
            }
        }
        if ($names.Count -ne 1 -or !$names.Contains('module.json')) { throw 'SDK_MODULE_EXTRA' }
        $null=[IO.Directory]::CreateDirectory($Store)
        if ([IO.File]::GetAttributes($Store) -band [IO.FileAttributes]::ReparsePoint) { throw 'SDK_MODULE_LINK' }
        foreach ($dir in $parts.Keys) { [IO.Directory]::Move($dir,$parts[$dir]) }
        foreach ($entry in $entries) {
            $dest=$Sdk
            foreach ($part in $entry.path.Split('/')) {
                if ([IO.File]::GetAttributes($dest) -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_MODULE_LINK: $dest" }
                $dest=Join-Path $dest $part
                if ($dest -ne (Join-Path $Sdk $entry.path)) { $null=[IO.Directory]::CreateDirectory($dest) }
            }
            if ([IO.File]::Exists($dest)) {
                # Only resume a previously interrupted move when bytes still match.
                if (([IO.File]::GetAttributes($dest) -band [IO.FileAttributes]::ReparsePoint) -or
                    (Get-ModuleHash $dest) -cne $entry.sha256) { throw "SDK_MODULE_HASH: $dest" }
                continue
            }
            [IO.File]::Move((Join-Path $pending ('EngineSdk/'+$entry.path)),$dest)
            $moved.Add($dest)
        }
        Write-Output "$Pack installed and verified."
    } catch {
        foreach ($dest in $moved) { [IO.File]::Delete($dest) }
        throw
    } finally {
        $guard.Dispose()
        if ([IO.Directory]::Exists($pending)) { [IO.Directory]::Delete($pending,$true) }
    }
}

if ($Action -eq 'Remove') {
    if (!$catalog.packs -or !$Game) { throw 'SDK_MODULE_GAME: remove requires a modular js-three game.' }
    . (Join-Path $Sdk 'game-modules.ps1')
    if (!(Get-Command Get-GameModules -CommandType Function).Parameters.ContainsKey('Remove')) {
        throw 'SDK_MODULE_UNAVAILABLE: this pinned SDK predates modules remove.'
    }
    $selection=Get-GameModules $Game (Get-ModuleCatalog $Sdk) -Remove $Module
    if (!$selection) { throw 'SDK_MODULE_GAME: legacy games have no selection to remove.' }
    $remaining=if ($selection.resolved.Count) { $selection.resolved.Keys -join ', ' } else { 'core only' }
    Write-Output ("Removed $Module. Game: "+$remaining+'. Restart an open session with engine dev update.')
    return
}

if ($catalog.packs -and $Action -in 'List','Add','Restore') {
    . (Join-Path $Sdk 'game-modules.ps1')
    $index=Get-ModuleCatalog $Sdk
    $selection=if ($Game) { Get-GameModules $Game $index }
    if ($Action -eq 'Restore') {
        if (!$selection) { throw 'SDK_MODULE_GAME: restore requires the game declaration and lock.' }
        if ($selection.resolved.Count) { Install-Pack 'addons' }
        Write-Output ("Locked game verified: " + ($selection.resolved.Keys -join ', '))
        return
    }
    if ($Action -eq 'List') {
        Write-Output "core $($catalog.id): installed"
        foreach ($key in $catalog.packs.PSObject.Properties.Name) {
            $state=if(Test-Pack $key){'installed'}else{'missing'}
            $info=$catalog.packs.$key
            $hintText=if ($state -eq 'missing') { ". Get $($info.package) and run: engine modules add $key --source <folder-or-zip>" } else { '' }
            if ($state -eq 'missing' -and $key -eq 'csharp-web') { $hintText += ' Requires csharp first.' }
            Write-Output ("{0} ({1:N1} MB): {2}{3}" -f $key,($info.packageBytes / 1e6),$state,$hintText)
        }
        if ($Game -and !$selection) { Write-Output 'Game: legacy (all add-ons available)' }
        foreach ($key in $index.addons.Keys | Sort-Object) {
            $use=if($selection -and $key -cin $selection.direct){'direct'}elseif($selection -and $selection.resolved.Contains($key)){'dependency'}else{'-'}
            Write-Output ("  {0,-15} {1,-12} {2}" -f $key,$use,($index.addons[$key].requires -join ', '))
        }
    } elseif ($Module -cne 'windows-native') {
        if ($Module -cin $index.addons.Keys) {
            if (!$selection) { throw 'SDK_MODULE_GAME: run in a modular js-three game. For legacy games use engine modules add addons.' }
            Install-Pack 'addons'
            $selection=Get-GameModules $Game $index -Add $Module
            Write-Output ("Game: "+($selection.resolved.Keys -join ', ')+'. Restart an open session with engine dev update.')
        } elseif ($Module -cin 'addons','csharp','csharp-web') {
            if ($Module -ceq 'csharp-web' -and !(Test-Pack 'csharp')) { throw 'SDK_MODULE_DEPENDENCY: first run engine modules add csharp' }
            Install-Pack $Module
        } else { throw "SDK_MODULE_UNKNOWN: $Module. engine modules list" }
        return
    } elseif (!$Source) { $Source=Get-ArchiveSource $archive }
}

$present = Test-Path -LiteralPath $target
if ($present) { $null = Confirm-SdkComponent $Store $pin }
if ($Action -eq 'List') {
    Write-Output "SDK: $Sdk"
    if (!$catalog.packs) { Write-Output "main: installed" }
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
