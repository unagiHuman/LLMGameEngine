# Caller holds the installation guard. Publish the whole verified directory
# before allowing Get-GameModules to commit the new declaration and lock.
function Install-Addons($Sdk,$Distribution,$Folder,$Source) {
    $pack = $Distribution.packs.addons
    $installed = [IO.Directory]::Exists("$Sdk/addons")
    if ($installed -and !$Source) { return }
    $path = $Source
    if ($Source) {
        if ([IO.Directory]::Exists($Source)) { $path = Join-Path $Source $pack.package }
    } elseif ($Folder) {
        foreach ($dir in $Folder,(Split-Path $Folder)) {
            if ($dir -and [IO.File]::Exists("$dir/$($pack.package)")) { $path = "$dir/$($pack.package)"; break }
        }
    }
    if (!$path -or ![IO.File]::Exists($path)) {
        throw "SDK_MODULE_SOURCE: get $($pack.package) ($($pack.packageBytes) B). engine modules add addons --source <folder-or-zip>"
    }
    $pending = [IO.Path]::GetFullPath("$Sdk/../../../.addons-$([guid]::NewGuid().ToString('N'))")
    $stream = [IO.File]::OpenRead($path)
    try {
        if ($stream.Length -ne $pack.packageBytes -or
            [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream)) -cne $pack.packageSha256) {
            throw "SDK_MODULE_ARCHIVE_HASH: expected $($pack.package) for this SDK."
        }
        if ($installed) { return }
        Expand-Verified $path $pack.entries $pending
        $binding = Read-Record "$pending/module.json"
        if ($binding.pack -cne 'addons' -or $binding.host -cne 'osx-arm64' -or $binding.target -cne 'macos-arm64' -or
            $binding.id -cne $Distribution.id -or $binding.binarySdkJsonSha256 -cne $Distribution.binarySdkJsonSha256) {
            throw 'SDK_MODULE_VERSION: expected matching macos-arm64 addons'
        }
        $entries = @((Read-Record "$Sdk/binary-sdk.json").files | Where-Object pack -CEQ addons)
        Assert-Inventory $entries @(Get-Payload "$pending/EngineSdk")
        if ($pack.entries.Count -ne $entries.Count+1) { throw 'SDK_MODULE_EXTRA' }
        [IO.Directory]::Move("$pending/EngineSdk","$Sdk/addons")
        'addons installed and verified.'
    } finally {
        $stream.Dispose()
        if ([IO.Directory]::Exists($pending)) { [IO.Directory]::Delete($pending,$true) }
    }
}

function Invoke-MacModules($Words,$Sdk,$Game,$Manifest,$Distribution,$Folder) {
    if (!$Distribution.packs.addons) { throw 'SDK_MODULE_UNAVAILABLE: this game pins a core-only SDK.' }
    $usage = 'engine modules list | add <id> [--source <folder-or-zip>] | remove <id> | restore --locked [--source <folder-or-zip>]'
    $pos = @()
    $source = $null
    for ($i=0; $i -lt $Words.Count; $i++) {
        if ($Words[$i] -in '--source','-Source') {
            $i++
            if ($source -or !$Words[$i]) { throw $usage }
            $source = [IO.Path]::GetFullPath($Words[$i],$Game)
        } else { $pos += $Words[$i] }
    }
    $action,$module = $pos
    if ($pos.Count -gt 2 -or $action -notin 'list','add','remove','restore' -or
        ($action -in 'list','remove' -and $source) -or ($action -eq 'list' -and $module) -or
        ($action -in 'add','remove' -and !$module) -or ($action -eq 'restore' -and $module -and $module -cne '--locked')) { throw $usage }
    $index = Get-ModuleCatalog $Sdk -MacCore
    $selection = if ($Manifest) { Assert-CoreGame $Game $Sdk $Manifest -SelectionOnly }
    if ($action -eq 'list') {
        "core $($Distribution.id): installed"
        Get-ProductStatus (Split-Path $Sdk) $Distribution
        $info = $Distribution.packs.addons
        $state = if ([IO.Directory]::Exists($index.addonRoot)) { 'installed' }
                 else { "missing. Get $($info.package) and run: engine modules add addons --source <folder-or-zip>" }
        "addons ({0:N1} MB): {1}" -f ($info.packageBytes / 1e6),$state
        foreach ($key in $index.addons.Keys | Sort-Object) {
            $use = if ($selection -and $key -cin $selection.direct) { 'direct' }
                   elseif ($selection -and $selection.resolved.Contains($key)) { 'dependency' } else { '-' }
            "  {0,-15} {1,-12} {2}" -f $key,$use,($index.addons[$key].requires -join ', ')
        }
        return
    }
    if ($module -ceq 'macos-arm64') {
        $version = Split-Path $Sdk
        if ($action -eq 'add') { Install-ProductPack $version $Distribution $Folder $source }
        elseif ([IO.Directory]::Exists("$version/components")) {
            Assert-ProductFiles $version $Distribution $Distribution.packs['macos-arm64']
            [IO.Directory]::Delete("$version/components",$true)
            'Removed macos-arm64 from this SDK. Existing products and saves remain.'
        }
        return
    }
    if ($action -eq 'add' -and $module -ceq 'addons') {
        Install-Addons $Sdk $Distribution $Folder $source
        return
    }
    if ($action -ne 'restore' -and $module -cnotin $index.addons.Keys) {
        switch ($module) {
            { $_ -in 'ecs','ecs-fast' } { throw "SDK_MODULE_UNAVAILABLE: $module requires a C# game bridge outside js-three." }
            { $_ -in 'compute','offload','split','bake','effect','languages','ts2cs' } { throw "SDK_MODULE_UNAVAILABLE: $module authoring tools are not shipped for macOS." }
            { $_ -in 'windows-native','csharp','csharp-web','macos-arm64','ios-arm64' } { throw "SDK_MODULE_UNAVAILABLE: $module is not a macOS js-three development module." }
            default { throw "SDK_MODULE_UNKNOWN: $module. engine modules list" }
        }
    }
    if (!$selection) { throw 'SDK_MODULE_GAME: run in a modular js-three game.' }
    switch ($action) {
        restore {
            if ($selection.resolved.Count) { Install-Addons $Sdk $Distribution $Folder $source }
            "Locked game verified: " + ($selection.resolved.Keys -join ', ')
            return
        }
        add {
            Install-Addons $Sdk $Distribution $Folder $source
            $selection = Get-GameModules $Game $index -Add $module
        }
        remove {
            $selection = Get-GameModules $Game $index -Remove $module
            "Removed $module."
        }
    }
    $remaining = if ($selection.resolved.Count) { $selection.resolved.Keys -join ', ' } else { 'core only' }
    "Game: $remaining. Restart an open session with engine dev update."
}
