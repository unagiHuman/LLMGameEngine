# engine release -Target ios-arm64: the game's files and shaders, packed and played on this Mac, inside an app that the
# owner's own Xcode links and signs. Nothing here needs .NET for iOS, Node.js or the engine's source.
. "$PSScriptRoot/game-product.ps1"
. "$PSScriptRoot/release.ps1"
$deliveryTarget = 'ios-arm64'
$deliveryKind = 'js-ios-nativeaot'
$deliveryFiles = @('product','pictures','summary.txt','delivery.json')
# Without the words of the command: they name this Mac's folders and the signing key.
function Invoke-Apple($Command,[string[]]$Words) {
    $lines = & "/usr/bin/$Command" @Words 2>&1
    if ($LASTEXITCODE) { throw "SDK_APP_TOOL: $Command $($Words[0]): $($lines -join [Environment]::NewLine)" }
    $lines | ForEach-Object { $_.ToString() }
}
function Assert-AppSignature($App) { $null = Invoke-Apple codesign @('--verify','--deep','--strict',$App) }

$iosFrameworks = 'Accelerate','AudioToolbox','AVFoundation','CFNetwork','CoreFoundation','CoreGraphics','CoreText','Foundation','ImageIO',
    'JavaScriptCore','Network','QuartzCore','SystemConfiguration','UIKit','GSS','Security','CryptoKit'

function Get-IosSettings($Game,$Name) {
    $settings = @{name=$Name;bundleId='local.llmgameengine.'+$Name.Replace('_','-').ToLowerInvariant();version='1.0.0';build='1';icon='';orientation='landscape';scenes=@()}
    if ([IO.File]::Exists("$Game/ios.json")) {
        Assert-Plain "$Game/ios.json"
        $own = Read-Record "$Game/ios.json"
        if ($own -isnot [Collections.IDictionary]) { throw 'IOS_SETTINGS: ios.json must be an object' }
        foreach ($key in $own.Keys) {
            if ($key -cnotin $settings.Keys -or ($key -cne 'scenes' -and $own[$key] -isnot [string])) { throw "IOS_SETTINGS: $key" }
            $settings[$key] = $own[$key]
        }
    }
    Assert-PathName $settings.name
    if ($settings.name -match '^\.|/|\.app$|^\s' -or [Text.Encoding]::UTF8.GetByteCount($settings.name) -gt 240 -or
        $settings.bundleId -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9-]*(\.[A-Za-z0-9][A-Za-z0-9-]*)+\z' -or $settings.bundleId.Length -gt 100 -or
        $settings.version -cnotmatch '\A[0-9]{1,4}(\.[0-9]{1,4}){0,2}\z' -or $settings.build -cnotmatch '\A[0-9]{1,8}(\.[0-9]{1,4}){0,2}\z' -or
        $settings.orientation -cnotin 'landscape','portrait','any') {
        throw 'IOS_SETTINGS: check name, bundleId, version, build and orientation (landscape, portrait or any) in ios.json'
    }
    if ($settings.icon) {
        Assert-PathName $settings.icon
        Assert-Plain "$Game/$($settings.icon)"
        $size = (Invoke-Apple sips @('-g','pixelWidth','-g','pixelHeight',"$Game/$($settings.icon)")) -join ' '
        if ($settings.icon -notmatch '^[^/]+\.png$' -or $size -notmatch 'pixelWidth: (\d+).*pixelHeight: (\d+)' -or $Matches[1] -cne $Matches[2] -or [int]$Matches[1] -lt 180) {
            throw 'IOS_ICON: use a square PNG of at least 180 pixels next to ios.json (1024 is best)'
        }
    }
    # The start of the game without a query is always the first scene.
    $scenes = @([ordered]@{name='start';query='';frames=600;checkFrames=1800;input='';ready=''})
    foreach ($own in @($settings.scenes)) {
        if ($own -isnot [Collections.IDictionary] -or $own.name -isnot [string] -or $own.name -cnotmatch '\A[A-Za-z0-9_-]{1,40}\z') { throw 'IOS_SCENES: each scene needs a name of letters, digits, - and _' }
        if ($own.name -ceq 'start') { $scene = $scenes[0] }
        else { $scene = [ordered]@{name=$own.name;query='';frames=600;checkFrames=1800;input='';ready=''}; $scenes += $scene }
        foreach ($key in $own.Keys) {
            $kind = if ($key -cin 'frames','checkFrames') { [long] } else { [string] }
            if (!$scene.Contains($key) -or $own[$key] -isnot $kind) { throw "IOS_SCENES: $($own.name) $key" }
            $scene[$key] = $own[$key]
        }
        if ($scene.name -ceq 'start' -and $scene.query) { throw 'IOS_SCENES: start is the page without a query. Give the other scene another name.' }
        if ($scene.name -cne 'start' -and (!$scene.ready -or (!$scene.query -and !$scene.input))) {
            throw "IOS_SCENES: $($scene.name) needs ready (a text the page prints with console.log when the scene is on screen) and a query or an input file"
        }
        if ($scene.frames -lt 60 -or $scene.frames -gt 36000 -or $scene.checkFrames -lt $scene.frames -or $scene.checkFrames -gt 72000) { throw "IOS_SCENES: $($scene.name) frames 60..36000, checkFrames from frames to 72000" }
        if ($scene.query -and $scene.query -cnotmatch '\A\?[^\s#]*\z') { throw "IOS_SCENES: $($scene.name) query starts with ?" }
        if ($scene.input) { Assert-PathName $scene.input; Assert-Plain "$Game/$($scene.input)" }
    }
    if (@($scenes.name | Select-Object -Unique).Count -ne $scenes.Count) { throw 'IOS_SCENES: two scenes have the same name' }
    $settings.scenes = $scenes
    return $settings
}

function Assert-IosTools($Parts) {
    $text = & /usr/bin/xcrun --sdk iphoneos --show-sdk-version 2>$null
    if ($LASTEXITCODE -or !$text) { throw 'IOS_XCODE: install Xcode from the App Store, open it once and select it (sudo xcode-select -s /Applications/Xcode.app). The Command Line Tools alone have no iPhone SDK.' }
    if ([version]"$text" -lt [version]$Parts.sdk) { throw "IOS_XCODE_VERSION: iPhone SDK $text. This SDK needs $($Parts.sdk) or later (Xcode $($Parts.xcode))." }
    return "$text"
}

# A profile already on this Mac that allows this app, with its certificate's key in the keychain. Nothing is created or renewed.
function Get-IosSigning($BundleId,$Team,$Work,$Udid) {
    $keys = @(foreach ($line in Invoke-Apple security @('find-identity','-v','-p','codesigning')) { if ($line -match '^\s*\d+\) ([0-9A-F]{40}) ') { $Matches[1] } })
    $help = 'In Xcode sign in (Settings > Accounts), open any iPhone project with this bundle ID, choose your team with automatic signing and run it once on your iPhone.'
    if (!$keys.Count) { throw "IOS_CERTIFICATE: no valid Apple Development certificate with its key on this Mac. $help" }
    $found = @()
    $near = ''
    $n = 0
    foreach ($folder in "$HOME/Library/Developer/Xcode/UserData/Provisioning Profiles","$HOME/Library/MobileDevice/Provisioning Profiles") {
        if (![IO.Directory]::Exists($folder)) { continue }
        foreach ($file in [IO.Directory]::GetFiles($folder,'*.mobileprovision')) {
            $plist = "$Work/profile-$($n++).plist"
            & /usr/bin/security cms -D -i $file -o $plist 2>$null
            if ($LASTEXITCODE) { continue }
            $get = { param($path) $v = & /usr/bin/plutil -extract $path raw -o - $plist 2>$null; if (!$LASTEXITCODE) { "$v" } }
            $app = & $get 'Entitlements.application-identifier'
            $id = & $get 'TeamIdentifier.0'
            if ((& $get 'Platform.0') -cne 'iOS' -or (& $get 'Entitlements.get-task-allow') -cne 'true' -or !$app -or !$id -or ($Team -and $id -cne $Team)) { continue }
            $pattern = $app.Substring($app.IndexOf('.')+1)
            if ($pattern -cne $BundleId -and !($pattern.EndsWith('*') -and $BundleId.StartsWith($pattern.TrimEnd('*'),[StringComparison]::Ordinal))) { continue }
            $until = [DateTime]::Parse((& $get 'ExpirationDate'),[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::AdjustToUniversal)
            if ($until -le [DateTime]::UtcNow) { $near = 'The one for this app has expired. '; continue }
            if ($Udid) {
                $count = [int](& $get 'ProvisionedDevices')
                $listed = $false
                for ($i=0; $i -lt $count -and !$listed; $i++) { $listed = (& $get "ProvisionedDevices.$i") -ceq $Udid }
                if (!$listed) { $near = 'The one for this app does not list this iPhone. '; continue }
            }
            $key = ''
            for ($i=0; $i -lt [int](& $get 'DeveloperCertificates') -and !$key; $i++) {
                $sha = [Convert]::ToHexString([Security.Cryptography.SHA1]::HashData([Convert]::FromBase64String((& $get "DeveloperCertificates.$i"))))
                if ($sha -cin $keys) { $key = $sha }
            }
            if (!$key) { $near = 'The one for this app belongs to a certificate whose key is not on this Mac. '; continue }
            $found += [pscustomobject]@{file=$file;app=$app.Substring(0,$app.IndexOf('.'))+".$BundleId";team=$id;key=$key;until=$until;exact=$pattern -ceq $BundleId}
        }
    }
    if (!$found.Count) { throw "IOS_PROFILE: no usable development profile for $BundleId. $near$help" }
    $teams = @($found.team | Select-Object -Unique)
    if ($teams.Count -gt 1) { throw "IOS_TEAM: profiles of several teams allow this app. Add -Team with one of: $($teams -join ', ')" }
    return $found | Sort-Object exact,until -Descending | Select-Object -First 1
}

function Get-IosDevice($Name,$Work) {
    $file = "$Work/devices.json"
    $null = Invoke-Apple xcrun @('devicectl','list','devices','--json-output',$file)
    $all = @((Read-Record $file).result.devices | Where-Object { $_.hardwareProperties.platform -ceq 'iOS' -and $_.connectionProperties.pairingState -ceq 'paired' })
    if ($Name) { $all = @($all | Where-Object { $Name -cin $_.deviceProperties.name,$_.identifier,$_.hardwareProperties.udid }) }
    else {
        $near = @($all | Where-Object { $_.connectionProperties.tunnelState -cne 'unavailable' })
        if ($near.Count) { $all = $near }
    }
    if (!$all.Count) { throw 'IOS_DEVICE: connect the iPhone, unlock it and tap Trust. It was not changed.' }
    if ($all.Count -gt 1) { throw "IOS_DEVICE: several devices. Add -Device with one of: $($all.deviceProperties.name -join ', '). None was changed." }
    $phone = $all[0]
    if ($phone.deviceProperties.developerModeStatus -and $phone.deviceProperties.developerModeStatus -cne 'enabled') { throw 'IOS_DEVELOPER_MODE: on the iPhone turn on Settings > Privacy & Security > Developer Mode and restart it. It was not changed.' }
    return $phone
}

function Invoke-IosTool($Dotnet,$Run,$Log,[string[]]$Words,$Seconds,$NodeOptions) {
    $info = [Diagnostics.ProcessStartInfo]::new($Dotnet)
    $info.WorkingDirectory = $Run
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $info.RedirectStandardError = $true
    $info.Environment['NODE_OPTIONS'] = $NodeOptions ?? ''
    foreach ($w in @("$Run/JsGameTool.dll") + $Words) { $info.ArgumentList.Add($w) }
    $p = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        $late = !$p.WaitForExit(1000*$Seconds)
        if ($late) { $p.Kill($true); $p.WaitForExit() }
        $text = $stdout.Result + $stderr.Result
        [IO.File]::WriteAllText($Log,$text)
        if ($late) { throw "IOS_PLAY_TIMEOUT: $($Words[0]) took more than $Seconds seconds" }
        return @{exit=$p.ExitCode;text=$text}
    } finally { $p.Dispose() }
}
function Get-LogTail($Text) { ($Text.TrimEnd() -split '\r?\n' | Select-Object -Last 12) -join [Environment]::NewLine }

# The page as the Mac runs it, beside the tool: every library comes from the game's own SDK.
function New-IosRun($Run,$Game,$Sdk,$Tools,$Catalog,$Modules,$Include,$Dotnet) {
    $null = Get-Payload "$Game/src"
    Copy-JsProductSource $Game $Run $Include | Out-Host
    foreach ($f in Get-Payload "$Run/src") { Assert-PublicData "$Run/src/$($f.path)" $f.path }
    if (![IO.File]::Exists("$Run/src/index.html")) { throw 'SDK_APP_PAGE: missing src/index.html' }
    Copy-GameModules $Game $Sdk $Run $Catalog $Modules
    foreach ($item in $Catalog.files.Values) {
        if ($item.path -cnotmatch '^(three|shaders)/' -or $item.path -match '\.nuspec$') { continue }
        $target = "$Run/" + ($item.path -creplace '^three/','node_modules/three/')
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy("$Sdk/$($item.path)",$target)
    }
    foreach ($file in [IO.Directory]::GetFiles("$Tools/tool")) { [IO.File]::Copy($file,"$Run/$([IO.Path]::GetFileName($file))") }
    [void][IO.Directory]::CreateDirectory("$Run/js/engine/jsc")
    [IO.File]::Copy("$Tools/web.js","$Run/js/engine/jsc/web.js")
    [IO.File]::Copy("$Sdk/libMoltenVK.dylib","$Run/libMoltenVK.dylib")
    foreach ($pair in @('libnode.dylib','microsoft.javascript.libnode.osx-arm64.26.3.27.nupkg'),@('libshaderc_shared.dylib','silk.net.shaderc.native.2.23.0.nupkg')) {
        $zip = [IO.Compression.ZipFile]::OpenRead("$Sdk/packages/$($pair[1])")
        try { [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry("runtimes/osx-arm64/native/$($pair[0])"),"$Run/$($pair[0])") } finally { $zip.Dispose() }
    }
    Add-DevPlugins $Game $Run $Dotnet # this Mac plays the scenes with them
    if (Test-TypeScript $Game) {
        $r = Invoke-IosTool $Dotnet $Run "$Run-typescript.log" @('--typescript',$Game,'--typescript-tools',"$Sdk/tools/typescript") 120
        if ($r.exit) { throw "JS_TYPESCRIPT_FAILED: $(Get-LogTail $r.text)" }
    }
}

# Every shader of every scene, then each scene again as the phone plays it: with the packed shaders only.
function New-IosGame($Packed,$Run,$Game,$Tools,$Dotnet,$Settings,$Pictures) {
    $logs = "$Run-logs"
    foreach ($dir in $logs,$Pictures,"$Packed/js/engine/jsc") { [void][IO.Directory]::CreateDirectory($dir) }
    $page = "$Packed/page.bundle.js"
    $r = Invoke-IosTool $Dotnet $Run "$logs/bundle.log" @('bundle',"$Tools/bundle.mjs",$Run,$page) 120 '--experimental-import-meta-resolve'
    if ($r.exit -or ![IO.File]::Exists($page)) { throw "IOS_PAGE: the page's scripts do not fit into one file. $(if ($r.text -match 'JS_BUNDLE_[A-Z_]+:[^\r\n]*') { $Matches[0].Replace("$Run/",'') } else { Get-LogTail $r.text })" }
    foreach ($line in $r.text -split '\r?\n' -clike 'warning: *') { Write-Host $line }
    if ([IO.File]::ReadAllText($page).Contains($Run)) { throw 'SDK_PRODUCT_PRIVATE: local path in the page file' }
    [IO.File]::Copy("$Tools/web.js","$Packed/js/engine/jsc/web.js")
    $cache = "$Game/.cache/ios-shaders"
    [void][IO.Directory]::CreateDirectory($cache)
    $size = if ($Settings.orientation -ceq 'portrait') { '720x1280' } else { '1280x720' }
    $rows = @()
    $played = ''
    $plugins = @(Get-GamePlugins $Game)
    foreach ($phase in 'collect','replay') {
        foreach ($scene in $Settings.scenes) {
            $words = if ($phase -ceq 'collect') { @('--capture',"$logs/$($scene.name).png",'--frames',"$($scene.frames)",'--shader-package-out',"$Packed/shaders.pkg",'--collect-scenes','--shader-cache',$cache) }
                     else { @('--self-test','--frames',"$($scene.checkFrames)",'--shader-package',"$Packed/shaders.pkg") }
            $words += '--js-bundle',$page,'--size',$size
            if ($scene.query) { $words += '--query',$scene.query }
            if ($scene.input) { $words += '--input-replay',"$Game/$($scene.input)" }
            if ($phase -ceq 'replay') { $words += '--plugin-check' }
            Write-Host "[$phase] $($scene.name)"
            $r = Invoke-IosTool $Dotnet $Run "$logs/$phase-$($scene.name).log" $words 900
            $lost = @([regex]::Matches($r.text,'(vertex|fragment): WEBGL2_SHADER_NOT_PACKAGED ([^\r\n]*?) is not in') | ForEach-Object { "$($_.Groups[1]) $($_.Groups[2])" } | Select-Object -Unique)
            if ($lost.Count) { throw "JS_SHADER_MISSING: $($scene.name): $($lost -join ', '). The scene shows it after its $($scene.frames) collected frames: raise frames, or add a scene that reaches it. Nothing was signed." }
            if ($plugins.Count -and ($why = Get-PluginFailure $r.text)) { throw "JS_PLUGIN_CHECK: $phase $($scene.name)$([Environment]::NewLine)$why" }
            if ($r.exit) { throw "IOS_PLAY_FAILED: $phase $($scene.name)$([Environment]::NewLine)$(Get-LogTail $r.text)" }
            if ($scene.ready -and !$r.text.Contains($scene.ready)) { throw "IOS_SCENE_NOT_REACHED: $($scene.name) never printed '$($scene.ready)' while it was $(if ($phase -ceq 'collect') { "collected ($($scene.frames) frames)" } else { "replayed ($($scene.checkFrames) frames)" }). Nothing was signed." }
            if ($phase -ceq 'replay') {
                $played += $r.text
                $draws = if ($r.text -match 'JS_GAME_SELF_TEST PASS frames=\d+ draws=([1-9]\d*) errors=0') { [int]$Matches[1] } else { throw "IOS_PLAY_FAILED: $($scene.name) drew nothing or had page errors$([Environment]::NewLine)$(Get-LogTail $r.text)" }
                $rows += [ordered]@{scene=$scene.name;collectedFrames=$scene.frames;replayedFrames=$scene.checkFrames;draws=$draws;missingShaders=0}
            }
        }
    }
    foreach ($f in Get-Payload "$Run/shaders") { Copy-IosFile "$Run/shaders/$($f.path)" "$Packed/shaders/$($f.path)" }
    # The page's files without its scripts, which are in page.bundle.js.
    foreach ($f in Get-Payload "$Run/src") { if ($f.path -notmatch '\.(m?js|cjs|ts|map)$') { Copy-IosFile "$Run/src/$($f.path)" "$Packed/src/$($f.path)" } }
    if ($plugins.Count) { Show-PluginCheck $plugins $played | Write-Host }
    if ([IO.Directory]::Exists("$Run/plugins")) { foreach ($f in Get-Payload "$Run/plugins") { Copy-IosFile "$Run/plugins/$($f.path)" "$Packed/plugins/$($f.path)" } }
    # The runner of the phone, on this Mac: pictures to look at, and the pipelines the app makes while the page loads.
    $pipelines = [Collections.Generic.List[string]]::new()
    foreach ($scene in $Settings.scenes) {
        Write-Host "[screen] $($scene.name)"
        $folder = "$logs/screen-$($scene.name)"
        $words = @('screen',$Packed,$folder,$size,'120')
        if ($scene.query) { $words += $scene.query }
        $r = Invoke-IosTool $Dotnet $Run "$logs/screen-$($scene.name).log" $words 300
        # A scene that lasts a moment may end before the checks of fingers and sound. The start may not.
        if (![IO.File]::Exists("$folder/pipelines.txt") -or $r.text.Contains('WEBGL2_SHADER_NOT_PACKAGED') -or ($scene.name -ceq 'start' -and !$r.text.Contains('JS_SCREEN PASS'))) {
            throw "IOS_SCREEN: $($scene.name) as the phone plays it$([Environment]::NewLine)$(Get-LogTail $r.text)"
        }
        foreach ($line in [IO.File]::ReadAllLines("$folder/pipelines.txt")) { if ($line -and !$pipelines.Contains($line)) { $pipelines.Add($line) } }
        $png = @([IO.Directory]::GetFiles($folder,'*.png') | Sort-Object | Select-Object -First 1)
        if ($png.Count) { [IO.File]::Copy($png[0],"$Pictures/$($scene.name).png") }
    }
    [IO.File]::WriteAllLines("$Packed/pipelines.txt",$pipelines)
    # The phone has the list here and the code in Frameworks/.
    if ($plugins.Count) { [IO.Directory]::Delete("$Packed/plugins",$true); Write-PluginList $plugins "$Packed/plugins" ios-arm64 }
    return $rows
}
function Copy-IosFile($From,$To) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($To))
    [IO.File]::Copy($From,$To)
}

function New-IosApp($App,$Packed,$Game,$Tools,$Settings) {
    [void][IO.Directory]::CreateDirectory("$App/Frameworks/MoltenVK.framework")
    foreach ($f in Get-Payload $Packed) { Copy-IosFile "$Packed/$($f.path)" "$App/js-game/$($f.path)" }
    foreach ($f in Get-Payload "$Tools/MoltenVK.framework") { Copy-IosFile "$Tools/MoltenVK.framework/$($f.path)" "$App/Frameworks/MoltenVK.framework/$($f.path)" }
    [IO.File]::SetUnixFileMode("$App/Frameworks/MoltenVK.framework/MoltenVK",[IO.UnixFileMode]493)
    [IO.File]::Copy("$Tools/player/runtimeconfig.bin","$App/runtimeconfig.bin")
    $own = "$Game/PrivacyInfo.xcprivacy"
    if ([IO.File]::Exists($own)) { Assert-Plain $own; $null = Invoke-Apple plutil @('-lint',$own) } else { $own = "$Tools/PrivacyInfo.xcprivacy" }
    [IO.File]::Copy($own,"$App/PrivacyInfo.xcprivacy")
    $notices = [IO.File]::ReadAllText("$Tools/THIRD-PARTY-NOTICES.txt")
    if ([IO.File]::Exists("$Game/THIRD-PARTY-NOTICES.txt")) { Assert-Plain "$Game/THIRD-PARTY-NOTICES.txt"; $notices += [Environment]::NewLine + [IO.File]::ReadAllText("$Game/THIRD-PARTY-NOTICES.txt") }
    [IO.File]::WriteAllText("$App/THIRD-PARTY-NOTICES.txt",$notices)
    [IO.File]::WriteAllText("$App/PkgInfo",'APPL????')
    $icon = ''
    if ($Settings.icon) {
        foreach ($pair in @(120,'Icon60x60@2x.png'),@(180,'Icon60x60@3x.png')) { $null = Invoke-Apple sips @('-s','format','png','-z',"$($pair[0])","$($pair[0])","$Game/$($Settings.icon)",'--out',"$App/$($pair[1])") }
        $icon = '<key>CFBundleIcons</key><dict><key>CFBundlePrimaryIcon</key><dict><key>CFBundleIconFiles</key><array><string>Icon60x60</string></array></dict></dict>'
    }
    $ways = switch ($Settings.orientation) { landscape { 'LandscapeLeft','LandscapeRight' } portrait { ,'Portrait' } any { 'Portrait','LandscapeLeft','LandscapeRight' } }
    $plist = [IO.File]::ReadAllText("$Tools/Info.plist") -f [Security.SecurityElement]::Escape($Settings.name),$Settings.bundleId,$Settings.version,$Settings.build,
        (($ways | ForEach-Object { "<string>UIInterfaceOrientation$_</string>" }) -join ''),$icon
    [IO.File]::WriteAllText("$App/Info.plist",$plist)
    $null = Invoke-Apple plutil @('-lint',"$App/Info.plist")
    # The link that Apple's license leaves to the owner of the Xcode. A second or two.
    $sdkPath = "$(Invoke-Apple xcrun @('--sdk','iphoneos','--show-sdk-path'))"
    $swift = [IO.Path]::GetFullPath("$(Invoke-Apple xcrun @('--sdk','iphoneos','--find','clang'))/../../lib/swift/iphoneos")
    $words = @('--sdk','iphoneos','clang','-target','arm64-apple-ios16.0','-isysroot',$sdkPath,'-o',"$App/Player")
    foreach ($file in 'Player.o','main.arm64.o','registrar.o','libbootstrapperdll.o') { $words += "$Tools/player/$file" }
    $words += @([IO.Directory]::GetFiles("$Tools/player",'*.a') | Sort-Object)
    $words += "$Tools/MoltenVK.framework/MoltenVK",'-Wl,-rpath,@executable_path/Frameworks','-Wl,-dead_strip',"-L$swift","-L$sdkPath/usr/lib/swift",
        '-lz','-liconv','-lcompression','-licucore','-lobjc','-lswiftCore','-lswiftFoundation','-lm','-lc++',"-Wl,-exported_symbols_list,$Tools/player/symbols.list"
    foreach ($name in $iosFrameworks) { $words += '-framework',$name }
    $lines = @(Invoke-Apple xcrun $words) -notmatch '^ld: warning'
    if ($lines.Count) { Write-Host ($lines -join [Environment]::NewLine) }
    $null = Invoke-Apple xcrun @('strip','-S','-x',"$App/Player")
    [IO.File]::SetUnixFileMode("$App/Player",[IO.UnixFileMode]493)
    $binary = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes("$App/Player"))
    foreach ($local in $Tools,$env:HOME) { if ($binary.Contains("$local/")) { throw 'SDK_APP_PRIVATE: build path in executable' } }
    $load = @(Invoke-Apple otool @('-L',"$App/Player")) -match '^\s+\S' -replace '^\s+(\S+) \(.*','$1'
    foreach ($item in $load) { if ($item -cnotmatch '^(/System/Library/|/usr/lib/)' -and $item -cne '@rpath/MoltenVK.framework/MoltenVK') { throw "SDK_APP_DEPS: $item" } }
}
function Add-IosPlugins($App,$Plugins,$Work,$Settings,$Tools) {
    foreach ($p in $Plugins) {
        $name = $p.name
        $dir = "$App/Frameworks/$name.framework"
        Copy-IosFile "$Work/plugins/$name.dylib" "$dir/$name"
        $null = Invoke-Apple install_name_tool @('-id',"@rpath/$name.framework/$name","$dir/$name")
        [IO.File]::SetUnixFileMode("$dir/$name",[IO.UnixFileMode]493)
        # Apple asks each framework for its own. The .NET inside a C# plugin needs what the app's names.
        if ([IO.File]::Exists("$($p.folder)/PrivacyInfo.xcprivacy")) { Copy-IosFile "$($p.folder)/PrivacyInfo.xcprivacy" "$dir/PrivacyInfo.xcprivacy"; $null = Invoke-Apple plutil @('-lint',"$dir/PrivacyInfo.xcprivacy") }
        elseif ($p.language -ceq 'cs') { Copy-IosFile "$Tools/PrivacyInfo.xcprivacy" "$dir/PrivacyInfo.xcprivacy" }
        $keys = [ordered]@{CFBundleIdentifier="$($Settings.bundleId).plugin.$name";CFBundleExecutable=$name;CFBundleName=$name;CFBundlePackageType='FMWK'
            CFBundleInfoDictionaryVersion='6.0';CFBundleShortVersionString=$Settings.version;CFBundleVersion=$Settings.build;MinimumOSVersion='16.0'}
        [IO.File]::WriteAllText("$dir/Info.plist",'<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict>'+(($keys.Keys | ForEach-Object { "<key>$_</key><string>$($keys[$_])</string>" }) -join '')+
            '<key>CFBundleSupportedPlatforms</key><array><string>iPhoneOS</string></array></dict></plist>')
        $null = Invoke-Apple plutil @('-lint',"$dir/Info.plist")
    }
}
function Set-IosSignature($App,$Signing,$Work) {
    $file = "$Work/entitlements.plist"
    $team = $Signing.team
    [IO.File]::WriteAllText($file,'<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict><key>application-identifier</key><string>'+$Signing.app+
        '</string><key>com.apple.developer.team-identifier</key><string>'+$team+'</string><key>get-task-allow</key><true/></dict></plist>')
    [IO.File]::Copy($Signing.file,"$App/embedded.mobileprovision")
    $flags = @('--force','--sign',$Signing.key,'--timestamp=none')
    try {
        foreach ($dir in [IO.Directory]::GetDirectories("$App/Frameworks")) { $null = Invoke-Apple codesign ($flags + $dir) }
        $null = Invoke-Apple codesign ($flags + @('--entitlements',$file,'--generate-entitlement-der',$App))
    } catch { throw "IOS_SIGN: codesign refused. If macOS asked for the keychain, choose Always Allow and try again. $($_.Exception.Message)" }
    Assert-AppSignature $App
}

# Puts the finished app on the iPhone and waits until its page has drawn 120 frames there.
function Invoke-IosPhone($App,$Settings,$Phone) {
    $id = $Phone.identifier
    Write-Host 'Installing on the iPhone...'
    $lines = & /usr/bin/xcrun devicectl device install app --device $id $App --timeout 120 2>&1
    if ($LASTEXITCODE) { throw "IOS_INSTALL: the iPhone did not take the app. $((($lines -join ' ') -replace '\s+',' ' | Select-String -Pattern 'error:.{0,400}').Matches.Value)" }
    $ticket = [guid]::NewGuid().ToString('N')
    $deadline = [DateTime]::UtcNow.AddSeconds(150)
    $told = $false
    while ($true) {
        $info = [Diagnostics.ProcessStartInfo]::new('/usr/bin/xcrun')
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $info.RedirectStandardError = $true
        foreach ($w in 'devicectl','device','process','launch','--console','--terminate-existing','--device',$id,$Settings.bundleId,'--engine-check',$ticket) { $info.ArgumentList.Add($w) }
        $p = [Diagnostics.Process]::Start($info)
        $answer = ''
        $seen = [Text.StringBuilder]::new()
        try {
            # The app's own lines come through the error stream, devicectl's through the other.
            $streams = @($p.StandardOutput,$p.StandardError)
            $next = [Threading.Tasks.Task[]]@($streams | ForEach-Object { $_.ReadLineAsync() })
            $open = 2
            while ($open -and !$answer -and [DateTime]::UtcNow -lt $deadline) {
                $i = [Threading.Tasks.Task]::WaitAny($next,500)
                if ($i -lt 0) { continue }
                $line = $next[$i].Result
                if ($null -eq $line) { $open--; $next[$i] = [Threading.Tasks.Task]::Delay(-1); continue }
                [void]$seen.AppendLine($line)
                if ($line -match "PLAYER_(OK|FAILED) $ticket .*") { $answer = $Matches[0].Replace(" $ticket",'') }
                $next[$i] = $streams[$i].ReadLineAsync()
            }
            if (!$p.HasExited) { $p.Kill($true); $p.WaitForExit() }
            if ($answer) { break }
            $text = $seen.ToString()
        } finally { $p.Dispose() }
        if ([DateTime]::UtcNow -ge $deadline) { throw 'IOS_NO_ANSWER: the app is on the iPhone, but its page did not draw within the time. State unknown: look at the iPhone.' }
        if ($text -match 'not been explicitly trusted|invalid code signature|Untrusted') { throw 'IOS_TRUST: the app is on the iPhone. Allow it once in Settings > General > VPN & Device Management, then run this again.' }
        if ($text -notmatch 'Locked|could not be unlocked|was not, or could not be, unlocked') { throw "IOS_LAUNCH: the app is on the iPhone but ended before its page drew. $(Get-LogTail ($text -replace [regex]::Escape($id),'<iPhone>'))" }
        if (!$told) { Write-Host 'The iPhone is locked. Unlock it: this waits up to two minutes.'; $told = $true }
        Start-Sleep -Seconds 3
    }
    if ($answer -notmatch '^PLAYER_OK frames=\d+ draws=[1-9]\d* errors=0 size=\d+x\d+ aot=True$') { throw "IOS_PAGE_FAILED: on the iPhone: $answer" }
    # The check ends with its console. Leave the game open for its owner.
    $null = & /usr/bin/xcrun devicectl device process launch --terminate-existing --device $id $Settings.bundleId 2>&1
    return $answer
}

function Invoke-IosRelease($Game,$Sdk,$Manifest,$Dotnet,$Tools,$Options) {
    $modules = Assert-CoreGame $Game $Sdk $Manifest -SelectionOnly
    $catalog = Get-ModuleCatalog $Sdk -MacCore
    Assert-GameModules $Game $catalog $modules 'osx-arm64-dev'
    if ($modules.resolved.Contains('physics')) { throw 'IOS_MODULE: physics is not available on iPhone yet. engine modules remove physics, or calculate it in the page.' }
    $settings = Get-IosSettings $Game $Manifest.gameName
    $plugins = @(Get-GamePlugins $Game)
    $parts = Read-Record "$Tools/parts.json"
    $xcode = Assert-IosTools $parts
    $dest = $Options.Deliver
    if ($dest -eq "$Game/src" -or $dest.StartsWith("$Game/src/",[StringComparison]::OrdinalIgnoreCase)) { throw 'SDK_RELEASE_DESTINATION: outside src required' }
    [void][IO.Directory]::CreateDirectory($dest)
    Assert-Plain $dest
    $guard = [IO.FileStream]::new("$dest/.release.lock",'OpenOrCreate','Write','None',1,[IO.FileOptions]::DeleteOnClose)
    $stage = "$dest/.release-$([guid]::NewGuid().ToString('N'))"
    $app = "$stage/product/$($settings.name).app"
    $work = ''
    try {
        $work = New-NativeWork
        [IO.File]::SetUnixFileMode($work,[IO.UnixFileMode]448)
        $null = Get-PreviousDelivery $dest $Manifest.gameName
        # What only the owner can put right comes before the minutes of work.
        $phone = if ($Options.Run) { Get-IosDevice $Options.Device $work }
        $signing = if (!$Options.CheckOnly) { Get-IosSigning $settings.bundleId $Options.Team $work $phone.hardwareProperties.udid }
        New-IosRun "$work/run" $Game $Sdk $Tools $catalog $modules ($Options.Include + @($modules.include)) $Dotnet
        [void][IO.Directory]::CreateDirectory("$stage/product")
        $rows = @(New-IosGame "$work/game" "$work/run" $Game $Tools $Dotnet $settings "$stage/pictures")
        $summary = @("scenes: $($rows.Count) of $($rows.Count) reached, 0 shaders missing (" + (($rows | ForEach-Object { "$($_.scene) $($_.replayedFrames) frames" }) -join ', ') + ')')
        if ($Options.CheckOnly) { $summary; 'Checked on this Mac only. Not linked, not signed, nothing delivered.'; return }
        New-IosApp $app "$work/game" $Game $Tools $settings
        Build-NativePlugins $plugins ios-arm64 $work $Dotnet "$Tools/packages" '16.0'
        Add-IosPlugins $app $plugins $work $settings $Tools
        Set-IosSignature $app $signing $work
        $digest = Get-AppHash $app
        $summary += "app: product/$($settings.name).app $($settings.bundleId) $($settings.version) ($($settings.build)), signed for development, for your own devices"
        $summary += "signature valid until: $($signing.until.ToString('yyyy-MM-dd')) (UTC)"
        $record = [ordered]@{receiptKind='sdk-delivery-v1';kind=$deliveryKind;game=$Manifest.gameName;status='passed';target=$deliveryTarget
            sdk=$catalog.id;manifest=$catalog.manifest;modules=@($modules.resolved.Keys);app="$($settings.name).app";bundleId=$settings.bundleId
            version=$settings.version;build=$settings.build;minimumOS='16.0';iphoneSdk=$xcode;signature='development';scenes=$rows;device='not checked'
            createdUtc=[DateTime]::UtcNow.ToString('o');appSha256=$digest;summarySha256=''}
        $write = { param($folder) [IO.File]::WriteAllLines("$folder/summary.txt",[string[]]$summary); $record.summarySha256 = Get-Sha "$folder/summary.txt"; Save-Json "$folder/delivery.json" $record }
        $summary += 'iPhone: not checked. engine release -Target ios-arm64 -Run'
        & $write $stage
        Publish-AppDelivery $dest $stage $Manifest.gameName
        if ($phone) {
            $answer = Invoke-IosPhone "$dest/product/$($settings.name).app" $settings $phone
            $summary[-1] = "iPhone: started, $answer"
            $record.device = $answer
            & $write $dest
        }
        $summary
        "$dest/product/$($settings.name).app"
    } finally {
        $guard.Dispose()
        foreach ($dir in $stage,$work) { if ($dir -and [IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir,$true) } }
    }
}
function Get-IosStatus($Tools,$Options) {
    $parts = Read-Record "$Tools/parts.json"
    try { "Xcode: iPhone SDK $(Assert-IosTools $parts) (confirmed with $($parts.sdk), Xcode $($parts.xcode))" } catch { "$_" }
}
