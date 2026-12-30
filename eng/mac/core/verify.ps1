# Common to the packer, installer and installed command. Only ordinary files.
function Read-Record($Path) { [IO.File]::ReadAllText($Path) | ConvertFrom-Json -AsHashtable -DateKind String }
function Save-Json($Path,$Value) {
    $tmp = "$Path.$([guid]::NewGuid().ToString('N'))"
    try {
        [IO.File]::WriteAllText($tmp,($Value | ConvertTo-Json -Depth 16))
        [IO.File]::Move($tmp,$Path,$true)
    } finally { [IO.File]::Delete($tmp) }
}
function Get-Sha($Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream)) }
    finally { $stream.Dispose() }
}
function Assert-Name($Name) {
    if ($Name -cnotmatch '\A[0-9]{8}-[0-9]{6}-[0-9a-f]{7,40}\z') { throw "SDK_ID: $Name" }
}
function Assert-PathName([string]$Name) {
    if (!$Name -or $Name -match '[\\:\x00-\x1f]|(^|/)(\.{0,2}|[^/]*[. ])(/|$)' -or
        !$Name.IsNormalized() -or $Name.Length -gt 400) { throw "SDK_PATH: $Name" }
}
function Assert-Plain($Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_LINK: $Path" }
}
function Get-Payload($Root, $Prefix='') {
    Assert-Plain $Root
    foreach ($item in [IO.DirectoryInfo]::new($Root).EnumerateFileSystemInfos()) {
        # Finder leaves its own view settings in any folder it has shown.
        if ($item.Name -ceq '.DS_Store') { continue }
        $name = $Prefix + $item.Name
        Assert-PathName $name
        Assert-Plain $item.FullName
        if ($item -is [IO.DirectoryInfo]) { Get-Payload $item.FullName "$name/" }
        else { [ordered]@{path=$name;bytes=$item.Length;sha256=Get-Sha $item.FullName} }
    }
}
function Get-Inventory($Files) {
    $map = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $total = 0L
    foreach ($f in $Files) {
        Assert-PathName $f.path
        $total += [long]$f.bytes
        if ($f.bytes -lt 0 -or $total -gt 256MB -or $f.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
            !$map.TryAdd($f.path.Normalize(),$f)) { throw "SDK_INVENTORY: $($f.path)" }
    }
    return $map
}
function Assert-Inventory($Expected,$Actual) {
    $map = Get-Inventory $Expected
    foreach ($item in $Actual) {
        $f = $map[$item.path]
        if (!$f -or $item.path -cne $f.path -or $item.bytes -ne $f.bytes -or $item.sha256 -cne $f.sha256) {
            throw "SDK_FILE: $($item.path). Reinstall the matching archive."
        }
        [void]$map.Remove($item.path)
    }
    if ($map.Count) { throw "SDK_MISSING: $($map.Keys -join ', ')" }
}
function Assert-Distribution($D,$Id) {
    Assert-Name $Id
    if ($D.schemaVersion -ne 2 -or $D.id -cne $Id -or $D.host -cne 'osx-arm64' -or
        $D.pack -cne 'core' -or $D.target -cne 'macos-arm64' -or $D.profile -cne 'js-three-v1' -or
        $D.binarySdkJsonSha256 -cnotmatch '^[a-f0-9]{64}$' -or $D.archiveBytes -gt 160MB) {
        throw "SDK_DISTRIBUTION: expected $Id macos-arm64 core js-three-v1"
    }
}
function Assert-Core($Sdk,$D) {
    Assert-Plain $Sdk
    if ((Get-Sha "$Sdk/binary-sdk.json") -cne $D.binarySdkJsonSha256) { throw 'SDK_BINARY_HASH' }
    $index = Read-Record "$Sdk/binary-sdk.json"
    if ($index.schemaVersion -ne 2 -or $index.contract -cne 'engine-binary-sdk-v2' -or
        $index.sdkVersion -cne '10.0.403' -or $index.targetFramework -cne 'net10.0' -or $index.id -cne $D.id -or $index.runtimeIdentifier -cne 'osx-arm64' -or
        $index.browser -isnot [bool] -or $index.browser -or $index.components -isnot [array] -or
        $index.components.Count -ne 1 -or $index.components[0].name -cne 'macos-arm64' -or
        $index.profiles.Count -ne 1 -or $index.profiles[0].templateId -cne 'js-three-v1' -or
        $index.developmentTarget -cne 'osx-arm64-dev' -or $index.javascript -cne 'libnode' -or
        $index.shaderPolicy -cne 'shaderc') { throw 'SDK_PROFILE: expected macos-arm64 js-three-v1' }
    $files = @(Get-Payload $Sdk | Where-Object path -CNE 'binary-sdk.json')
    $core = @($index.files | Where-Object { !$_.pack })
    $extra = @($index.files | Where-Object pack -CEQ 'addons')
    if ($core.Count + $extra.Count -ne $index.files.Count) { throw 'SDK_PACK' }
    if ($extra.Count) {
        $archive = $D.packs.addons
        if ($archive.package -cne "addons-$($D.id)-macos-arm64.zip" -or
            $archive.packageSha256 -cnotmatch '^[0-9a-f]{64}$' -or $archive.packageBytes -le 0 -or
            $archive.packageBytes -gt 32MB) { throw 'SDK_MODULE_ARCHIVE' }
        if ([IO.Directory]::Exists("$Sdk/addons")) {
            $installed = @(foreach ($item in $extra) {
                @{path='addons/'+$item.path;sha256=$item.sha256;bytes=$item.bytes}
            })
            Assert-Inventory ($core + $installed) $files
        } else { Assert-Inventory $core $files }
    } else { Assert-Inventory $core $files }
    $pin = $index.components[0]
    $component = "$Sdk/build/macos-arm64.json"
    if ($pin.path -cne 'build/macos-arm64.json' -or $pin.sha256 -cne (Get-Sha $component) -or
        $pin.bytes -ne [IO.FileInfo]::new($component).Length -or (Read-Record $component).id -cne $D.id) { throw 'SDK_COMPONENT' }
    $catalog = Read-Record "$Sdk/modules.json"
    $template = Read-Record "$Sdk/template/sdk-template.json"
    $lock = Read-Record "$Sdk/template/packages.binary-coreclr.osx-arm64.lock.json"
    if ($template.runtime -cne 'osx-arm64' -or $template.id -cne 'js-three-v1' -or $template.schemaVersion -ne 37 -or
        $catalog.id -cne $D.id -or [bool]$catalog.addons.Count -ne [bool]$extra.Count -or $catalog.files.Count -ne ($index.files.Count-1) -or
        !$lock.dependencies.Contains('net10.0/osx-arm64') -or $lock.dependencies.Count -ne 2) { throw 'SDK_CATALOG' }
    $owned = Get-Inventory $extra
    foreach ($item in $catalog.addons.Values) {
        foreach ($path in $item.files) {
            if ($owned[$path].path -cne $path -or !$owned.Remove($path)) { throw "SDK_OWNER: $path" }
        }
    }
    if ($owned.Count) { throw 'SDK_OWNER: unassigned add-on' }
    foreach ($f in $index.files) {
        if ($f.path -cne 'modules.json' -and $catalog.files[$f.path] -cne ($f.pack ?? 'core')) { throw "SDK_OWNER: $($f.path)" }
    }
    $material = Read-Record "$Sdk/shaders/material-default/package.json"
    if ($material.compilerSha256 -cne 'd1d7dd986a765023b269efae76442107e521f2497f5145245dd87cd6e25e22cc') {
        throw 'SDK_SHADER: expected material-default cooked with Mac Slang 2026.19'
    }
}
function Expand-Core($Archive,$D,$Destination) {
    if ([IO.FileInfo]::new($Archive).Length -ne $D.archiveBytes -or (Get-Sha $Archive) -cne $D.archiveSha256) { throw 'SDK_ARCHIVE_HASH' }
    Expand-Verified $Archive $D.entries $Destination
    if ([IO.File]::ReadAllText("$Destination/links.json") -cne '[]') { throw 'SDK_ZIP_CONTENTS' }
}
function Expand-Verified($Archive,$Entries,$Destination) {
    $map = Get-Inventory $Entries
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            Assert-PathName $name
            $expected = $map[$name]
            if (!$expected -or $name -cne $expected.path -or $entry.Length -ne $expected.bytes -or
                (($entry.ExternalAttributes -shr 16) -band 0xf000) -notin 0,0x8000) { throw "SDK_ZIP_ENTRY: $name" }
            $path = "$Destination/$name"
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path)
            if ((Get-Sha $path) -cne $expected.sha256) { throw "SDK_ZIP_HASH: $name" }
            [void]$map.Remove($name)
        }
        if ($map.Count) { throw 'SDK_ZIP_CONTENTS' }
    } finally { $zip.Dispose() }
}

function Get-LauncherHash($Store,$Current) {
    Assert-Name $Current.id
    $dist = "$Store/versions/$($Current.id)/distribution.json"
    if ((Get-Sha $dist) -cne $Current.versions[$Current.id]) { throw 'SDK_VERSION' }
    $tool = @((Read-Record $dist).tools | Where-Object path -CEQ 'bin/engine')
    if ($tool.Count -ne 1) { throw 'SDK_LAUNCHER_CONFLICT' }
    $tool[0].sha256
}
function Assert-ActiveLauncher($Store,$Current) {
    Assert-Plain "$Store/bin"
    Assert-Plain "$Store/bin/engine"
    if ((Get-Sha "$Store/bin/engine") -cne (Get-LauncherHash $Store $Current)) { throw 'SDK_LAUNCHER_CONFLICT' }
}
function Write-Launcher($Path,$Bytes,$Digest) {
    $tmp = "$Path.$([guid]::NewGuid().ToString('N'))"
    try {
        [IO.File]::WriteAllBytes($tmp,$Bytes)
        if ((Get-Sha $tmp) -cne $Digest) { throw 'SDK_LAUNCHER_CONFLICT' }
        if ($IsMacOS) { [IO.File]::SetUnixFileMode($tmp,[IO.UnixFileMode]493) }
        [IO.File]::Move($tmp,$Path,$true)
    } finally { [IO.File]::Delete($tmp) }
}
function Set-CoreCurrent($Store,$Current) {
    $path = "$Store/bin/engine"
    Assert-Plain "$Store/bin"
    $previous = if ([IO.File]::Exists($path)) {
        Assert-Plain $path
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
        $digest = Get-Sha $path
    }
    $next = $Current.launchers[$Current.id]
    Write-Launcher $path ([Convert]::FromBase64String($next)) (Get-LauncherHash $Store $Current)
    try { Save-Json "$Store/current.json" $Current }
    catch {
        if ($previous) {
            Write-Launcher $path ([Convert]::FromBase64String($previous)) $digest
        } else { [IO.File]::Delete($path) }
        throw
    }
}
function Remove-CoreVersion($Store,$Current,$Id,$D) {
    Assert-Distribution $D $Id
    Assert-Plain "$Store/versions"
    $dir = "$Store/versions/$Id"
    if (Test-Path -LiteralPath "$store/sessions") {
        Assert-Plain "$store/sessions"
        foreach ($file in [IO.Directory]::GetFiles("$store/sessions",'*.json')) {
            $s = Read-Record $file
            if ($s.id -cne $id) { continue }
            if (Test-Window $s) { throw "SDK_IN_USE: run engine dev stop in $($s.game)" }
            [IO.File]::Delete($file)
        }
    }
    Assert-Plain $dir
    $owned = @($d.entries) + @(
        @{path='distribution.json';bytes=[IO.FileInfo]::new("$dir/distribution.json").Length;sha256=$current.versions[$id]}
        @{path='EngineSdk/packages/silk.net.shaderc.native.2.23.0.nupkg';bytes=$d.shaderc.bytes;sha256=$d.shaderc.digest}
    )
    if ($D.packs.addons -and [IO.Directory]::Exists("$dir/EngineSdk/addons")) {
        foreach ($f in (Read-Record "$dir/EngineSdk/binary-sdk.json").files | Where-Object pack -CEQ addons) {
            $owned += @{path='EngineSdk/addons/'+$f.path;bytes=$f.bytes;sha256=$f.sha256}
        }
    }
    if ($D.packs.'macos-arm64' -and [IO.Directory]::Exists("$dir/components")) {
        Assert-ProductFiles $dir $D $D.packs.'macos-arm64'
        $owned += $D.packs.'macos-arm64'.entries
    }
    Assert-Inventory $owned @(Get-Payload $dir)
    Assert-ActiveLauncher $store $current
    $current.versions.Remove($id)
    $current.launchers.Remove($id)
    $current.sources.Remove($id)
    if ($current.versions.Count) {
        if ($current.id -ceq $id) {
            $current.id = @($current.versions.Keys)[-1]
            Assert-Name $current.id
            $other = "$store/versions/$($current.id)"
            if ((Get-Sha "$other/distribution.json") -cne $current.versions[$current.id]) { throw 'SDK_VERSION' }
            Assert-Core "$other/EngineSdk" (Read-Record "$other/distribution.json")
        }
        Set-CoreCurrent $store $current
    } else {
        Assert-Plain "$store/bin"
        [IO.File]::Delete("$store/current.json")
        [IO.File]::Delete("$store/bin/engine")
    }
    [IO.Directory]::Delete($dir,$true)
}
# Product files are a sibling of EngineSdk. The version guard covers both.
function Get-ProductRoot($Version,$D) {
    "$Version/components/macos-arm64-"+$D.binarySdkJsonSha256.Substring(0,16)
}
function Assert-ProductFiles($Version,$D,$Pack) {
    $root = Get-ProductRoot $Version $D
    $prefix = [IO.Path]::GetFileName($root)
    if ($Pack.package -cne "macos-arm64-$($D.id).zip" -or $Pack.packageBytes -le 0 -or
        $Pack.packageBytes -gt 120MB -or $Pack.packageSha256 -cnotmatch '^[a-f0-9]{64}$' -or
        @($Pack.entries | Where-Object path -CNotLike "components/$prefix/*").Count) { throw 'SDK_PRODUCT_ARCHIVE' }
    Assert-Inventory $Pack.entries @(Get-Payload "$Version/components" 'components/')
    $binding = Read-Record "$root/module.json"
    if ($binding.pack -cne 'macos-arm64' -or $binding.id -cne $D.id -or $binding.host -cne 'osx-arm64' -or
        $binding.target -cne 'macos-arm64' -or $binding.binarySdkJsonSha256 -cne $D.binarySdkJsonSha256) {
        throw 'SDK_PRODUCT_VERSION: expected matching macos-arm64 component'
    }
}
function Get-ProductStatus($Version,$D) {
    $pack = $D.packs.'macos-arm64'
    if (!$pack) { return 'macos-arm64: unavailable in this SDK' }
    $state = 'missing'
    if ([IO.Directory]::Exists("$Version/components")) {
        try { Assert-ProductFiles $Version $D $pack; $state = 'installed, verified' }
        catch { $state = "damaged ($($_.Exception.Message))" }
    }
    "macos-arm64 (local ad hoc .app): $state. $($pack.package) ($($pack.packageBytes) B). engine add macos-arm64 --source <folder-or-zip>"
}
function Install-ProductPack($Version,$D,$Folder,$Source) {
    $pack = $D.packs.'macos-arm64'
    if (!$pack) { throw 'SDK_PRODUCT_UNAVAILABLE: this SDK has no macos-arm64 product pack.' }
    $installed = [IO.Directory]::Exists("$Version/components")
    if ($installed) {
        Assert-Plain "$Version/components"
        try { Assert-ProductFiles $Version $D $pack; if (!$Source) { return } }
        catch { if (!$Source) { Write-Host 'Damaged macos-arm64 component. Rechecking original ZIP.' } }
    }
    $path = $Source
    if ($Source) {
        if ([IO.Directory]::Exists($Source)) { $path = Join-Path $Source $pack.package }
    } elseif ($Folder) {
        foreach ($dir in $Folder,(Split-Path $Folder)) {
            if ($dir -and [IO.File]::Exists("$dir/$($pack.package)")) { $path = "$dir/$($pack.package)"; break }
        }
    }
    if (!$path -or ![IO.File]::Exists($path)) { throw "SDK_PRODUCT_SOURCE: $(Get-ProductStatus $Version $D)" }
    if ([IO.FileInfo]::new($path).Length -ne $pack.packageBytes -or (Get-Sha $path) -cne $pack.packageSha256) {
        throw "SDK_PRODUCT_ARCHIVE_HASH: expected $($pack.package) for this SDK."
    }
    $pending = "$Version/.product-$([guid]::NewGuid().ToString('N'))"
    $old = "$pending.previous"
    try {
        Expand-Verified $path $pack.entries $pending
        Assert-ProductFiles $pending $D $pack
        if ($installed) { [IO.Directory]::Move("$Version/components",$old) }
        try { [IO.Directory]::Move("$pending/components","$Version/components") }
        catch { if ($installed) { [IO.Directory]::Move($old,"$Version/components") }; throw }
        if ($installed) { [IO.Directory]::Delete($old,$true) }
        Write-Host 'macos-arm64 installed and verified.'
    } finally { if ([IO.Directory]::Exists($pending)) { [IO.Directory]::Delete($pending,$true) } }
}
