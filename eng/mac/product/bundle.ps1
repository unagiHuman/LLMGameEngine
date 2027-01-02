$nativeFiles = @('libnode.dylib','libshaderc_shared.dylib','libMoltenVK.dylib')

function Get-AppSettings($Game,$Name) {
    $settings = @{name=$Name;bundleId='local.llmgameengine.'+$Name.Replace('_','-').ToLowerInvariant()
        version='1.0.0';minimumOS='15.0';icon=''}
    if ([IO.File]::Exists("$Game/macos.json")) {
        Assert-Plain "$Game/macos.json"
        $inputSettings = Read-Record "$Game/macos.json"
        if ($inputSettings -isnot [Collections.IDictionary]) { throw 'SDK_APP_SETTINGS: expected an object' }
        foreach ($key in $inputSettings.Keys) {
            if ($key -cnotin $settings.Keys -or $inputSettings[$key] -isnot [string]) { throw "SDK_APP_SETTINGS: $key" }
            $settings[$key] = $inputSettings[$key]
        }
    }
    Assert-PathName $settings.name
    if ($settings.name -match '^\.|/|\.app$|^\s' -or [Text.Encoding]::UTF8.GetByteCount($settings.name) -gt 240 -or
        $settings.bundleId -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9-]*(\.[A-Za-z0-9][A-Za-z0-9-]*)+\z' -or $settings.bundleId.Length -gt 100 -or
        $settings.version -cnotmatch '\A[1-9][0-9]{0,3}(\.[0-9]{1,2}){0,2}\z' -or
        $settings.minimumOS -cnotmatch '\A[1-9][0-9]\.[0-9]{1,2}(\.[0-9]{1,2})?\z' -or [version]$settings.minimumOS -lt [version]'15.0') {
        throw 'SDK_APP_SETTINGS: check name, bundleId, version and minimumOS (15.0 or later)'
    }
    if ($settings.icon) {
        Assert-PathName $settings.icon
        if ($settings.icon -notmatch '^[^/]+\.icns$') { throw 'SDK_APP_ICON: use an .icns file next to macos.json' }
        $icon = "$Game/$($settings.icon)"
        Assert-Plain $icon
        $data = [IO.File]::ReadAllBytes($icon)
        if ($data.Length -lt 16 -or [Text.Encoding]::ASCII.GetString($data,0,4) -cne 'icns' -or
            [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($data,4)) -ne $data.Length) { throw 'SDK_APP_ICON: invalid ICNS' }
    }
    return $settings
}

function Assert-PublicData($Path,$Name) {
    if ($Name -match '(^|/)(\.|obj/|bin/|node_modules/|credentials(?:\.|$))|\.(key|p12|p8|pem|pfx|mobileprovision|cer|dll|dylib|exe|ps1|log|pdb|nupkg|map|csproj|cs|sh|zip|bak)$') {
        throw "SDK_PRODUCT_PRIVATE: $Name"
    }
    $text = [IO.File]::ReadAllText($Path)
    if ($text -match '(?i)BEGIN [A-Z ]*PRIVATE KEY|(?:api[_-]?key|password|access[_-]?token|client[_-]?secret)["'']?\s*[:=]\s*["''][^"'']+["'']|/Users/[^/\s]+/|/private/var/|/Volumes/|/opt/homebrew/|/usr/local/|/home/[^/]+/|/tmp/|file:///|[a-z]:[\\/]Users[\\/]') {
        throw "SDK_PRODUCT_PRIVATE: credentials or local path in $Name"
    }
}

function Copy-Resources($Game,$Sdk,$Tools,$Dest,$Catalog,$Modules,$Include) {
    # Reject links before the Windows JS inclusion policy enumerates the tree.
    $null = Get-Payload "$Game/src"
    Copy-JsProductSource $Game $Dest $Include | Out-Host
    foreach ($f in Get-Payload "$Dest/src") { Assert-PublicData "$Dest/src/$($f.path)" $f.path }
    if (![IO.File]::Exists("$Dest/src/index.html")) { throw 'SDK_APP_PAGE: missing src/index.html' }
    Copy-GameModules $Game $Sdk $Dest $Catalog $Modules
    foreach ($item in $Catalog.files.Values) {
        $path = $item.path
        if ($path -cmatch '^(three|shaders|notices)/|^LICENSE$' -and $path -notmatch '\.nuspec$') {
            $target = $path -creplace '^three/','node_modules/three/'
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$Dest/$target"))
            [IO.File]::Copy("$Sdk/$path","$Dest/$target")
        }
    }
    foreach ($f in Get-Payload "$Tools/notices") {
        $target = "$Dest/notices/$($f.path)"
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy("$Tools/notices/$($f.path)",$target)
    }
    [IO.File]::Copy("$Tools/THIRD-PARTY-NOTICES.txt","$Dest/THIRD-PARTY-NOTICES.txt")
    foreach ($file in 'js/engine/import.cjs','node_modules/three/LICENSE','shaders/material-default/package.json',
        'notices/Microsoft.JavaScript.LibNode.osx-arm64/LICENSE','notices/Microsoft.JavaScript.LibNode.osx-arm64/NOTICE.txt',
        'notices/microsoft.netcore.app.runtime.nativeaot.osx-arm64.10.0.14/LICENSE.TXT') {
        if (![IO.File]::Exists("$Dest/$file")) { throw "SDK_APP_MISSING: $file" }
    }
}

function New-AppResources($App,$Game,$Sdk,$Tools,$Settings,$Catalog,$Modules,$Include) {
    $contents = "$App/Contents"
    $assets = "$contents/Resources"
    foreach ($dir in 'MacOS','Resources','Frameworks') { [void][IO.Directory]::CreateDirectory("$contents/$dir") }
    $icon = ''
    if ($Settings.icon) {
        [IO.File]::Copy("$Game/$($Settings.icon)","$assets/Game.icns")
        $icon = '<key>CFBundleIconFile</key><string>Game.icns</string>'
    }
    $plist = [IO.File]::ReadAllText("$Tools/Info.plist") -f [Security.SecurityElement]::Escape($Settings.name),
        $Settings.bundleId,$Settings.version,$Settings.minimumOS,$icon
    [IO.File]::WriteAllText("$contents/Info.plist",$plist)
    [IO.File]::WriteAllLines("$assets/player.txt",[string[]]@($Settings.name,$Settings.bundleId))
    Copy-Resources $Game $Sdk $Tools $assets $Catalog $Modules $Include
}

function Add-AppPlayer($App,$Work,$Sdk) {
    $contents = "$App/Contents"
    $player = "$Work/native/Product"
    $binary = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($player))
    foreach ($local in $Sdk,$Work,$env:HOME) {
        if ($local -and $binary.Contains("$local/")) { throw 'SDK_APP_PRIVATE: build path in executable' }
    }
    [IO.File]::Copy($player,"$contents/MacOS/Player")
    [IO.File]::SetUnixFileMode("$contents/MacOS/Player",[IO.UnixFileMode]493)
    foreach ($name in $nativeFiles) {
        $target = "$contents/Frameworks/$name"
        if ($name -eq 'libMoltenVK.dylib') { [IO.File]::Copy("$Sdk/$name",$target) }
        else {
            # Take the exact, pinned upstream bytes. The package may contain
            # other architectures. Only the arm64 runtime asset belongs here.
            $file = if ($name -eq 'libnode.dylib') { 'microsoft.javascript.libnode.osx-arm64.26.3.27.nupkg' }
                    else { 'silk.net.shaderc.native.2.23.0.nupkg' }
            $zip = [IO.Compression.ZipFile]::OpenRead("$Sdk/packages/$file")
            try {
                $entry = $zip.GetEntry("runtimes/osx-arm64/native/$name")
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$target)
            } finally { $zip.Dispose() }
            if ((Get-Sha $target) -cne (Get-Sha "$Work/native/$name")) { throw "SDK_APP_NATIVE: $name" }
        }
        [void][IO.File]::CreateSymbolicLink("$contents/MacOS/$name","../Frameworks/$name")
    }
    foreach ($name in 'src','js','node_modules','shaders') {
        [void][IO.Directory]::CreateSymbolicLink("$contents/MacOS/$name","../Resources/$name")
    }
}

function Add-AppPlugins($App,$Plugins,$Work) {
    if (!$Plugins.Count) { return }
    foreach ($p in $Plugins) { [IO.File]::Copy("$Work/plugins/$($p.name).dylib","$App/Contents/Frameworks/$($p.name).dylib") }
    Write-PluginList $Plugins "$App/Contents/Resources/plugins" macos-arm64
}

function Invoke-Apple($Command,[string[]]$Words) {
    $lines = & "/usr/bin/$Command" @Words 2>&1
    if ($LASTEXITCODE) { throw "SDK_APP_TOOL: $Command $Words $lines" }
    $lines | ForEach-Object { $_.ToString() }
}
function Assert-AppDependencies($App) {
    $contents = "$App/Contents"
    $null = Invoke-Apple plutil @('-lint',"$contents/Info.plist")
    foreach ($name in @([IO.Directory]::GetFiles("$contents/Frameworks") | ForEach-Object { [IO.Path]::GetFileName($_) }) + 'Player') {
        $path = if ($name -ceq 'Player') { "$contents/MacOS/Player" } else { "$contents/Frameworks/$name" }
        # A universal library prints one line for each architecture.
        if (!((Invoke-Apple file @($path)) -match 'arm64')) { throw "SDK_APP_ARCH: $name" }
        $deps = @(foreach ($line in Invoke-Apple otool @('-arch','arm64','-L',$path)) {
            if ($line -match '^\s+(.+) \(compatibility version') { $Matches[1] }
        })
        if (!$deps.Count) { throw "SDK_APP_DEPS: $name" }
        foreach ($dep in $deps) {
            if ($dep -cnotmatch '^(/System/Library/|/usr/lib/)' -and $dep -cne "@rpath/$name") { throw "SDK_APP_DEPS: $dep" }
        }
        foreach ($line in Invoke-Apple otool @('-arch','arm64','-l',$path)) {
            if ($line -match '^\s+path (.+) \(offset ' -and $Matches[1] -cnotmatch '^@(loader_path|executable_path)(/\.\./Frameworks)?$|^/usr/lib(/swift)?$') {
                throw "SDK_APP_RPATH: $line"
            }
        }
    }
}
function Assert-AppSignature($App) {
    $null = Invoke-Apple codesign @('--verify','--deep','--strict',$App)
    if (!((Invoke-Apple codesign @('-d','--verbose=4',$App)) -cmatch '^Signature=adhoc')) { throw 'SDK_APP_SIGNATURE: expected ad hoc' }
}
function Set-AppSignature($App) {
    $flags = @('--force','--sign','-','--timestamp=none')
    foreach ($file in [IO.Directory]::GetFiles("$App/Contents/Frameworks")) { $null = Invoke-Apple codesign ($flags + $file) }
    $null = Invoke-Apple codesign ($flags + $App)
    Assert-AppSignature $App
}
