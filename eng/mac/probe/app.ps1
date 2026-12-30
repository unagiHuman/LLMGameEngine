function Inspect-MachO($File,$Label) {
    Invoke-Logged file @($File) "$Label-file"
    $stage.file = (Get-Content -Raw -LiteralPath "$out/logs/$Label-file.log").Trim()
    if ($stage.file -notmatch 'arm64') { throw "Missing arm64: $File" }
    Invoke-Logged otool @('-arch','arm64','-L',$File) "$Label-libs"
    Invoke-Logged otool @('-arch','arm64','-l',$File) "$Label-load"
    $stage.dependencies = @(foreach ($line in Get-Content -LiteralPath "$out/logs/$Label-libs.log") {
        if ($line -match '^\s+(.+) \(compatibility version') { $Matches[1] }
    })
    $stage.rpaths = @(foreach ($line in Get-Content -LiteralPath "$out/logs/$Label-load.log") {
        if ($line -match '^\s+path (.+) \(offset ') { $Matches[1] }
    })
    if (!$stage.dependencies.Count) { throw 'Cannot read Mach-O dependencies' }
    foreach ($path in $stage.dependencies) {
        if ($path -match '^(/System/Library/|/usr/lib/)' -or $path -ceq ('@rpath/' + [IO.Path]::GetFileName($File))) { continue }
        throw "Unexpected non-system dependency: $path"
    }
    foreach ($path in $stage.rpaths) {
        if ($path -notmatch '^@(loader_path|executable_path)(/\.\./Frameworks)?$|^/usr/lib(/swift)?$') { throw "Unexpected rpath: $path" }
    }
}

function Read-Images($Label,$Folder) {
    $stage.loaded = @(foreach ($line in Get-Content -LiteralPath "$out/logs/$Label.log") {
        if ($line.StartsWith('PROBE_IMAGE ')) { $line.Substring(12) }
    })
    foreach ($name in $files) {
        if ($stage.loaded -cnotcontains "$Folder/$name") { throw "Missing dyld observation for $Folder/$name" }
    }
}

function Invoke-NativeChecks {
    Invoke-Stage system @() {
        Invoke-Logged sw_vers @('-productVersion') os
        Invoke-Logged sysctl @('-n','machdep.cpu.brand_string') chip
        $stage.macos = (Get-Content "$out/logs/os.log" -Raw).Trim()
        $stage.chip = (Get-Content "$out/logs/chip.log" -Raw).Trim()
    }
    Invoke-Stage tools @() {
        Invoke-Logged xcode-select @('-p') xcode
        Invoke-Logged xcrun @('--find','clang') compiler
        Invoke-Logged xcrun @('clang','--version') clang
        Invoke-Logged xcrun @('--sdk','macosx','--show-sdk-path') sdkPath
        $stage.clang = Get-Content "$out/logs/clang.log" -First 1
        $stage.sdk = Get-Content "$out/logs/sdkPath.log" -First 1
    }
    for ($i=0; $i -lt 3; $i++) {
        Invoke-Stage "inspect-$($libraries[$i])" @($libraries[$i],'tools') {
            Inspect-MachO "$out/native/$($files[$i])" $libraries[$i]
        }
    }
    Invoke-Stage gpu @('molten','tools') {
        Invoke-Logged xcrun @('clang',"$PSScriptRoot/devices.c",'-o',"$out/devices") devicesBuild
        Invoke-Logged "$out/devices" @("$out/native/libMoltenVK.dylib") devices 60
        $stage.enumeration = Get-Content "$out/logs/devices.log" -Tail 1 | ConvertFrom-Json
        if ($stage.enumeration.deviceCount -lt 1) { throw 'No Vulkan device' }
    }
}

function New-Bundle($App,$Label) {
    $contents = "$App/Contents"
    foreach ($folder in 'MacOS','Frameworks','Resources') { New-Folder "$contents/$folder" }
    Copy-Item -LiteralPath "$PSScriptRoot/Info.plist" -Destination $contents
    Invoke-Logged plutil @('-lint',"$contents/Info.plist") "$Label-plist"
    Copy-Item -LiteralPath "$out/aot/Lake" -Destination "$contents/MacOS"
    Invoke-Logged chmod @('u+x',"$contents/MacOS/Lake") "$Label-mode"
    # Keep the engine's BaseDirectory lookup, using only relative, internal links.
    $resources = @('src','js','node_modules','shaders')
    if ([IO.File]::Exists("$out/aot/import.cjs")) { $resources += 'import.cjs' }
    foreach ($file in $files + $resources) {
        $folder = if ($file -in $files) { 'Frameworks' } else { 'Resources' }
        Copy-Item -LiteralPath "$out/aot/$file" -Destination "$contents/$folder" -Recurse
        Invoke-Logged ln @('-s',"../$folder/$file","$contents/MacOS/$file") "$Label-link-$file"
    }
    if ((Get-Digest "$contents/MacOS/src/index.js") -ne $result.stages.candidate.source) { throw 'Page differs after move' }
    $stage.expandedBytes = Get-Bytes $App
}

function Set-ProbeSignature($App,$Label) {
    $flags = @('--force','--sign','-','--timestamp=none')
    foreach ($name in $files) {
        Invoke-Logged codesign ($flags + "$App/Contents/Frameworks/$name") "$Label-sign-$name"
    }
    if ($Label -eq 'hardened') { $flags += @('--options','runtime','--entitlements',"$PSScriptRoot/jit.plist") }
    Invoke-Logged codesign ($flags + $App) "$Label-sign"
    Invoke-Logged codesign @('--verify','--deep','--strict','--verbose=2',$App) "$Label-verify"
    Invoke-Logged codesign @('-d','--verbose=4',$App) "$Label-details"
    $stage.signature = Get-Content -LiteralPath "$out/logs/$Label-details.stderr.log"
    if (!($stage.signature -match '^Signature=adhoc')) { throw 'Expected ad hoc signature' }
    if ($Label -eq 'hardened') {
        if (!($stage.signature -match 'flags=.*runtime')) { throw 'Hardened Runtime missing' }
        Invoke-Logged codesign @('-d','--entitlements','-',$App) jit-entitlements
        $stage.entitlements = Get-Content -LiteralPath "$out/logs/jit-entitlements.log" -Raw
        if ($stage.entitlements -notmatch 'com.apple.security.cs.allow-jit') { throw 'JIT entitlement missing' }
    }
}

function Test-Player($Label,$Exe,$Folder,$Requires) {
    Invoke-Stage "$Label-self" $Requires {
        Invoke-Logged $Exe @('--self-test') "$Label-self" 180
        if (!(Select-String -LiteralPath "$out/logs/$Label-self.log" -SimpleMatch 'JS_GAME_SELF_TEST PASS' -Quiet)) { throw 'No self-test PASS' }
        Read-Images "$Label-self" $Folder
    }
    Invoke-Stage "$Label-window" $Requires {
        $stats = "$out/logs/$Label.json"
        Invoke-Logged $Exe @('--stats',$stats,'--seconds','10') "$Label-window" 180
        $data = Get-Content -Raw -LiteralPath $stats | ConvertFrom-Json -AsHashtable
        $stage.stats = $data | Select-Object -Property runtime,frames,draws,scriptEngine,output,shadersCompiled
        if ($data.mode -ne 'stats' -or $data.runtime -ne 'NativeAOT' -or $data.scriptEngine -ne 'libnode' -or
            $data.frames -lt 1 -or $data.draws -lt 1) { throw 'Missing NativeAOT libnode frames' }
        Read-Images "$Label-window" $Folder
    }
}

function Invoke-Products {
    Invoke-Stage aotBuild @('aotRestore','tools') { Build-Lake aot }
    Invoke-Stage executable @('aotBuild') { Inspect-MachO "$out/aot/Lake" Lake }
    Invoke-Stage payload @('aotBuild','molten','node','shaderc') {
        for ($i=0; $i -lt 3; $i++) {
            if ((Get-Digest "$out/aot/$($files[$i])") -ne $result.stages[$libraries[$i]].sha256) { throw "Unexpected $($files[$i])" }
        }
    }
    Test-Player flat "$out/aot/Lake" "$out/aot" @('payload')
    foreach ($label in 'adhoc','hardened') {
        $app = "$out/$label/Lake.app"
        Invoke-Stage "$label-bundle" @('payload') { New-Bundle $app $label }
        Invoke-Stage "$label-sign" @("$label-bundle") { Set-ProbeSignature $app $label }
        Test-Player $label "$app/Contents/MacOS/Lake" "$app/Contents/Frameworks" @("$label-sign")
        Invoke-Stage "$label-after" @("$label-sign") {
            Invoke-Logged codesign @('--verify','--deep','--strict',$app) "$label-after"
            Invoke-Logged ditto @('-c','-k','--keepParent',$app,"$out/$label.zip") "$label-zip"
            $stage.zipBytes = (Get-Item -LiteralPath "$out/$label.zip").Length
        }
    }
}
