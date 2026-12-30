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
    Assert-Inventory $index.files @(Get-Payload $Sdk | Where-Object path -CNE 'binary-sdk.json')
    $pin = $index.components[0]
    $component = "$Sdk/build/macos-arm64.json"
    if ($pin.path -cne 'build/macos-arm64.json' -or $pin.sha256 -cne (Get-Sha $component) -or
        $pin.bytes -ne [IO.FileInfo]::new($component).Length -or (Read-Record $component).id -cne $D.id) { throw 'SDK_COMPONENT' }
    $catalog = Read-Record "$Sdk/modules.json"
    $template = Read-Record "$Sdk/template/sdk-template.json"
    $lock = Read-Record "$Sdk/template/packages.binary-coreclr.osx-arm64.lock.json"
    if ($template.runtime -cne 'osx-arm64' -or $template.id -cne 'js-three-v1' -or $template.schemaVersion -ne 37 -or
        $catalog.id -cne $D.id -or $catalog.addons.Count -or $catalog.files.Count -ne ($index.files.Count-1) -or
        !$lock.dependencies.Contains('net10.0/osx-arm64') -or $lock.dependencies.Count -ne 2) { throw 'SDK_CATALOG' }
    foreach ($f in $index.files) {
        if ($f.path -cne 'modules.json' -and $catalog.files[$f.path] -cne 'core') { throw "SDK_OWNER: $($f.path)" }
    }
    $material = Read-Record "$Sdk/shaders/material-default/package.json"
    if ($material.compilerSha256 -cne 'd1d7dd986a765023b269efae76442107e521f2497f5145245dd87cd6e25e22cc') {
        throw 'SDK_SHADER: expected material-default cooked with Mac Slang 2026.19'
    }
}
function Expand-Core($Archive,$D,$Destination) {
    if ([IO.FileInfo]::new($Archive).Length -ne $D.archiveBytes -or (Get-Sha $Archive) -cne $D.archiveSha256) { throw 'SDK_ARCHIVE_HASH' }
    $map = Get-Inventory $D.entries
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
        if ($map.Count -or [IO.File]::ReadAllText("$Destination/links.json") -cne '[]') { throw 'SDK_ZIP_CONTENTS' }
    } finally { $zip.Dispose() }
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
    Assert-Inventory $owned @(Get-Payload $dir)
    $current.versions.Remove($id)
    if ($current.versions.Count) {
        if ($current.id -ceq $id) {
            $current.id = @($current.versions.Keys)[-1]
            Assert-Name $current.id
            $other = "$store/versions/$($current.id)"
            if ((Get-Sha "$other/distribution.json") -cne $current.versions[$current.id]) { throw 'SDK_VERSION' }
            Assert-Core "$other/EngineSdk" (Read-Record "$other/distribution.json")
        }
        Save-Json "$store/current.json" $current
    } else {
        Assert-Plain "$store/bin"
        $launcher = $D.tools | Where-Object path -CEQ 'bin/engine'
        if ((Get-Sha "$store/bin/engine") -cne $launcher.sha256) { throw 'SDK_LAUNCHER_CONFLICT' }
        [IO.File]::Delete("$store/current.json")
        [IO.File]::Delete("$store/bin/engine")
    }
    [IO.Directory]::Delete($dir,$true)
}
