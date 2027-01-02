function Copy-Payload($From,$To) {
    Assert-Plain $From
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($To))
    [IO.File]::Copy($From,$To)
}
function Copy-Shaders($Sdk,$Material) {
    $fixture = "$PSScriptRoot/../probe/shaders.zip"
    if ((Get-Sha $fixture) -cne 'b741ff7e2574d2b42e363859924412fb46319e2652705d6365606c16ec6207ea') { throw 'SDK_SHADER_FIXTURE' }
    $zip = [IO.Compression.ZipFile]::OpenRead($fixture)
    try {
        New-Folder "$Sdk/shaders/material-default"
        foreach ($entry in $zip.Entries) {
            if (!$entry.FullName.Contains('/')) {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$Sdk/shaders/$($entry.Name)")
            }
        }
    } finally { $zip.Dispose() }
    $m = Read-Record "$Material/package.json"
    if ($m.schemaVersion -ne 1 -or $m.bindingAbi -cne 'engine-opaque-material-v1' -or
        $m.fragmentIrSha256 -cne '81259d3037d2d1d50ee36726c5c52b52c11bb0d76af2dd26c1bab202c37f5989' -or
        $m.vertexIrSha256 -cne '61ab9eda27f504c26feab83c0a301edfba22a9b7236f6ca469420e36ba9e4ad6' -or
        $m.products.Count -ne 4) { throw 'SDK_SHADER: expected default material' }
    foreach ($file in 'package.json','material.slang','fixed-forward.slang','fixed-hdr.slang','vertex.ir.json','fragment.ir.json') {
        Copy-Payload "$Material/$file" "$Sdk/shaders/material-default/$file"
    }
    foreach ($product in $m.products) {
        if ($product.name -cnotin 'vertex','fragment','hdr','shadow') { throw 'SDK_SHADER_PRODUCT' }
        foreach ($ext in 'spv','reflection.json') {
            $file = "$($product.name).$ext"
            $expected = if ($ext -eq 'spv') { $product.binarySha256 } else { $product.reflectionSha256 }
            if ((Get-Sha "$Material/$file") -cne $expected) { throw "SDK_SHADER_HASH: $file" }
            Copy-Payload "$Material/$file" "$Sdk/shaders/material-default/$file"
        }
    }
}
function New-AddonPayload($Root,$Owners) {
    $lock = Read-Record "$PSScriptRoot/locks/imports.json"
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash('SHA256')
    try {
        $hash.AppendData([IO.File]::ReadAllBytes("$repo/eng/modules/js.json"))
        $paths = [string[]]@(Get-Payload "$candidate/js" 'js/' | ForEach-Object path)
        [array]::Sort($paths,[StringComparer]::Ordinal)
        foreach ($path in $paths) {
            $hash.AppendData([Text.Encoding]::UTF8.GetBytes("$path`n"))
            $hash.AppendData([Convert]::FromHexString((Get-Sha "$candidate/$path")))
        }
        if ([Convert]::ToHexStringLower($hash.GetHashAndReset()) -cne $lock.sha256) {
            throw 'SDK_IMPORTS: review and regenerate locks/imports.json with node eng/modules/check.cjs --mac-lock'
        }
    } finally { $hash.Dispose() }
    $addons = [ordered]@{}
    foreach ($key in $Owners.Keys -clike 'addons/*') {
        $name = $key.Substring(7)
        # No TypeScript conversion pipeline or game-provided C# ECS bridge here.
        if ($name -cin 'compute','ecs') { continue }
        if (!$lock.requires.Contains($name)) { throw "SDK_IMPORTS: $name" }
        $paths = @(foreach ($f in $Owners[$key]) {
            $path = "js/engine/$f"
            Copy-Payload "$candidate/$path" "$Root/$path"
            $path
        })
        $addons[$name] = [ordered]@{requires=$lock.requires[$name];files=$paths}
    }
    foreach ($entry in $addons.Values) {
        foreach ($dep in $entry.requires) {
            if (!$addons.Contains($dep)) { throw "SDK_MODULE_UNAVAILABLE: $dep" }
        }
    }
    $paths = @(foreach ($dll in $physics) {
        foreach ($ext in 'dll','xml') {
            $path = "lib/$dll.$ext"
            Copy-Payload "$candidate/$path" "$Root/$path"
            $path
        }
    })
    $addons.physics = [ordered]@{requires=@();files=$paths}
    return $addons
}
# The ZIPs are public: no file may name a folder of the Mac that made them.
function Assert-NoMakerPath([string[]]$Roots,[string[]]$Folders) {
    $latin = [Text.Encoding]::Latin1
    $words = @(foreach ($folder in $Folders) {
        $latin.GetString([Text.Encoding]::UTF8.GetBytes("$($folder.TrimEnd('/'))/"))
        $latin.GetString([Text.Encoding]::Unicode.GetBytes("$($folder.TrimEnd('/'))/"))
    })
    $bad = @(foreach ($root in $Roots) {
        foreach ($file in [IO.Directory]::EnumerateFiles($root,'*',[IO.SearchOption]::AllDirectories)) {
            $text = $latin.GetString([IO.File]::ReadAllBytes($file))
            foreach ($word in $words) {
                if ($text.Contains($word,[StringComparison]::Ordinal)) { [IO.Path]::GetRelativePath($root,$file); break }
            }
        }
    })
    if ($bad.Count) { throw "SDK_MAKER_PATH: $($bad.Count) files name a folder of this Mac: $($bad[0..4] -join ', ')" }
}
function New-CorePayload($Sdk,$Id,$Material) {
    Assert-Name $Id
    foreach ($dll in $scene + $js) { Copy-Payload "$candidate/lib/$dll.dll" "$Sdk/lib/$dll.dll" }
    $owners = Read-Record "$repo/eng/modules/js.json"
    foreach ($file in $owners.core + $owners['core/web']) {
        Copy-Payload "$candidate/js/engine/$file" "$Sdk/js/engine/$file"
    }
    Copy-Inputs "$repo/third_party/three/r174" "$Sdk/three"
    Copy-Shaders $Sdk $Material
    # TypeScript beyond types (enum, ...) and the check of types: development tools, in no product.
    foreach ($file in 'run.mjs','erasable.mjs','check.mjs') { Copy-Payload "$repo/tools/typescript/$file" "$Sdk/tools/typescript/$file" }
    Copy-Payload "$repo/third_party/typescript-5.7.3/typescript.js" "$Sdk/tools/typescript/typescript.js"
    foreach ($file in 'typescript-lib-5.9.3.tgz','types-three-0.174.0.tgz') { Copy-Payload "$repo/third_party/typescript-types/$file" "$Sdk/tools/typescript/$file" }
    foreach ($file in 'LICENSE.txt','ThirdPartyNoticeText.txt') { Copy-Payload "$repo/third_party/typescript-5.7.3/$file" "$Sdk/notices/typescript-5.7.3/$file" }
    Copy-Payload "$repo/third_party/typescript-types/types-three-LICENSE.txt" "$Sdk/notices/types-three-0.174.0/LICENSE.txt"
    foreach ($file in 'LICENSE','global.json') { Copy-Payload "$repo/$file" "$Sdk/$file" }
    foreach ($file in 'game-modules.ps1','explain-error.ps1','docs/errors.md') {
        Copy-Payload "$repo/eng/binary-sdk/$file" "$Sdk/$file"
    }
    foreach ($file in 'verify.ps1','game.ps1','plugins.ps1','dev.ps1','engine.ps1','modules.ps1','release-options.ps1','window.sh') { Copy-Payload "$PSScriptRoot/$file" "$Sdk/$file" }
    Copy-Payload "$out/native/libMoltenVK.dylib" "$Sdk/libMoltenVK.dylib"
    Copy-Payload "$out/devices" "$Sdk/devices"
    Copy-Payload "$out/native/MoltenVK/LICENSE" "$Sdk/notices/MoltenVK/LICENSE"
    Copy-Payload "$repo/src/Engine.Rendering/Fonts/OFL.txt" "$Sdk/notices/lato/OFL.txt"
    Copy-Payload "$repo/src/Engine.Rendering/Ltc/THREE-LICENSE.txt" "$Sdk/notices/three-r187/LICENSE.txt"
    foreach ($lib in 'amd-fidelityfx-fsr2-2.2.1','silk.net-2.23.0') {
        Copy-Payload "$repo/third_party/$lib/LICENSE.md" "$Sdk/notices/$lib/LICENSE.md"
    }
    Copy-Payload "$PSScriptRoot/NodeApi-LICENSE.txt" "$Sdk/notices/NodeApi-LICENSE.txt"
    Copy-Payload "$Sdk/three/examples/jsm/libs/Apache-2.0.txt" "$Sdk/notices/shaderc/Apache-2.0.txt"
    $template = "$repo/assets/templates/js-three"
    $profile = Read-Record "$template/sdk-template.json"
    if ($profile.schemaVersion -ne 37 -or $profile.id -cne 'js-three-v1' -or $profile.runtime -cne 'win-x64') { throw 'SDK_TEMPLATE' }
    $profile.runtime = 'osx-arm64'
    New-Folder "$Sdk/template"
    New-Folder "$Sdk/build"
    Save-Json "$Sdk/template/sdk-template.json" $profile
    foreach ($file in $profile.contentFiles) { Copy-Payload "$template/$file" "$Sdk/template/$file" }
    Copy-Payload "$template/AGENTS.md" "$Sdk/template/AGENTS.md"
    $program = [IO.File]::ReadAllText("$template/Program.cs.template")
    $check = @"
#if ENGINE_JS_PHYSICS
Engine.Js.Physics.JsPhysics.Enable();
#endif
if (args is ["--validate-material"]) {
    Engine.Rendering.Vulkan.MaterialShaderPackage.Load(Path.Combine(AppContext.BaseDirectory, "shaders/material-default/package.json"));
    return 0;
}
"@
    [IO.File]::WriteAllText("$Sdk/template/Program.cs.template",$check+[Environment]::NewLine+$program)
    foreach ($file in 'Game.csproj','README.md') { Copy-Payload "$PSScriptRoot/$file" "$Sdk/template/$file" }
    $gameLock = "$PSScriptRoot/locks/test.packages.core.osx-arm64.lock.json"
    Copy-Payload $gameLock "$Sdk/template/packages.binary-coreclr.osx-arm64.lock.json"
    $packages = (Read-Record $gameLock).dependencies['net10.0']
    foreach ($name in $packages.Keys) {
        $file = $name.ToLowerInvariant()+'.'+$packages[$name].resolved+'.nupkg'
        $source = Get-Verified $file
        Copy-Payload $source "$Sdk/packages/$file"
        $zip = [IO.Compression.ZipFile]::OpenRead($source)
        try {
            $folder = "$Sdk/notices/$name"
            New-Folder $folder
            foreach ($item in $zip.Entries) {
                if ($item.FullName -match '^(LICENSE[^/]*|(?:THIRD-PARTY-)?NOTICE[^/]*|[^/]+\.nuspec)$') {
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($item,"$folder/$($item.Name)")
                }
            }
        } finally { $zip.Dispose() }
    }
    $packs = @(foreach ($file in $result.downloads.Keys -match '^microsoft\.(aspnetcore|netcore)\.app\.(?!runtime\.nativeaot)') {
        $info = $result.downloads[$file]
        if ($info.status -ne 'passed') { throw $file }
        [ordered]@{name=$file;url=$info.url;bytes=$info.bytes;sha256=$info.digest}
    })
    $component = 'build/macos-arm64.json'
    Save-Json "$Sdk/$component" ([ordered]@{name='macos-arm64';id=$Id;runtimeIdentifier='osx-arm64'
        developmentTarget='osx-arm64-dev';javascript='libnode';shaderPolicy='shaderc';profile='js-three-v1'})
    Save-Json "$Sdk/build/framework-downloads.json" (@{rid='osx-arm64';version='10.0.14';factory=$packs;game=@()})
    $addonRoot = "$out/pack/EngineSdk"
    $addons = New-AddonPayload $addonRoot $owners
    $files = @(Get-Payload $Sdk | Sort-Object path)
    foreach ($entry in Get-Payload $addonRoot | Sort-Object path) {
        $entry.pack = 'addons'
        $files += $entry
    }
    $null = Get-Inventory $files
    $table = [ordered]@{}
    foreach ($file in $files) {
        $root = if ($file.pack) { $addonRoot } else { $Sdk }
        if ($file.path -match '\.(pem|key|pfx|pdb|log)$|(^|/)(\.git|\.env|obj|bin|\.cache)/') { throw "SDK_EXCLUDED: $($file.path)" }
        if ($file.path -match '\.(json|ps1|sh|csproj|template|md|txt|slang|js|cjs)$' -and
            [IO.File]::ReadAllText("$root/$($file.path)") -match '(/Users/[^/\s]+/|/private/var/folders/|[A-Za-z]:[\\/]Users[\\/]|BEGIN [A-Z ]*PRIVATE KEY)') {
            throw "SDK_PRIVATE_PATH: $($file.path)"
        }
        $table[$file.path] = $file.pack ?? 'core'
    }
    Save-Json "$Sdk/modules.json" ([ordered]@{schemaVersion=1;id=$Id;files=$table;addons=$addons})
    $files += @(Get-Payload $Sdk | Where-Object path -CEQ modules.json)
    $pin = $files | Where-Object path -CEQ $component
    Save-Json "$Sdk/binary-sdk.json" ([ordered]@{schemaVersion=2;contract='engine-binary-sdk-v2';id=$Id
        sdkVersion='10.0.403';targetFramework='net10.0';runtimeIdentifier='osx-arm64';browser=$false
        profiles=@([ordered]@{templateId='js-three-v1';projectPath='template/Game.csproj';publicAssemblies=$js;binariesPathCoreClr='lib'})
        components=@([ordered]@{name='macos-arm64';path=$component;sha256=$pin.sha256;bytes=$pin.bytes})
        developmentTarget='osx-arm64-dev'
        javascript='libnode';shaderPolicy='shaderc';files=$files})
}
function Write-Archive($Root,$Files,$Path) {
    $zip = [IO.Compression.ZipFile]::Open($Path,'Create')
    try {
        foreach ($f in $Files) {
            $level = if ($f.path -match '\.(zip|nupkg)$') { 'NoCompression' } else { 'Optimal' }
            $entry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$Root/$($f.path)",$f.path,$level)
            if ($f.path -cin 'bin/engine','install.sh','EngineSdk/devices') { $entry.ExternalAttributes = 0x81ed0000 }
        }
    } finally { $zip.Dispose() }
}
function New-CoreArchive($Inner,$Outer,$Id,$ZipPath) {
    $sdk = "$Inner/EngineSdk"
    $shader = 'silk.net.shaderc.native.2.23.0.nupkg'
    [IO.File]::WriteAllText("$Inner/links.json",'[]')
    $entries = @(Get-Payload $Inner | Where-Object path -CNE "EngineSdk/packages/$shader" | Sort-Object path)
    $null = Get-Inventory $entries
    $archive = "$Outer/core.zip"
    foreach ($file in 'bin/engine','install.ps1','verify.ps1','QUICKSTART.md') { Copy-Payload "$PSScriptRoot/$file" "$Outer/$file" }
    $tools = @(Get-Payload $Outer | Sort-Object path)
    Write-Archive $Inner $entries $archive
    $dist = [ordered]@{schemaVersion=2;id=$Id;host='osx-arm64';pack='core';target='macos-arm64';profile='js-three-v1'
        archiveBytes=[IO.FileInfo]::new($archive).Length;archiveSha256=Get-Sha $archive;binarySdkJsonSha256=Get-Sha "$sdk/binary-sdk.json"
        shaderc=$result.downloads[$shader];entries=$entries;tools=$tools}
    $pack = "$out/pack"
    Save-Json "$pack/module.json" ([ordered]@{id=$Id;host=$dist.host;target=$dist.target;pack='addons';binarySdkJsonSha256=$dist.binarySdkJsonSha256})
    $name = "addons-$Id-macos-arm64.zip"
    $path = Join-Path (Split-Path $ZipPath) $name
    $items = @(Get-Payload $pack | Sort-Object path)
    Write-Archive $pack $items $path
    $dist.packs = @{addons=[ordered]@{package=$name;packageSha256=Get-Sha $path;packageBytes=[IO.FileInfo]::new($path).Length
        unpackedBytes=($items.bytes | Measure-Object -Sum).Sum;entries=$items}}
    [IO.File]::WriteAllText("$path.sha256",$dist.packs.addons.packageSha256+'  '+$name+[Environment]::NewLine)
    if ($result.stages.productInputs.status -eq 'passed') {
        $dist.packs['macos-arm64'] = New-ProductArchive $dist (Split-Path $ZipPath) macos-arm64 "$out/product-inputs"
    }
    if ($result.stages.iosInputs.status -eq 'passed') {
        $dist.packs['ios-arm64'] = New-ProductArchive $dist (Split-Path $ZipPath) ios-arm64 "$out/ios-inputs"
    }
    Assert-Distribution $dist $Id
    Assert-Core $sdk $dist
    Save-Json "$Outer/distribution.json" $dist
    $pins = Get-Content -LiteralPath "$PSScriptRoot/../probe/downloads.txt"
    $script = [IO.File]::ReadAllText("$PSScriptRoot/install.sh").Replace('__DIST__',(Get-Sha "$Outer/distribution.json"))
    $script = $script.Replace('__PWSH__',[string]($pins -match 'powershell-7.6.6-osx')).Replace('__DOTNET__',[string]($pins -match 'dotnet-sdk-10.0.403-osx'))
    [IO.File]::WriteAllText("$Outer/install.sh",$script)
    Write-Archive $Outer @(Get-Payload $Outer) $ZipPath
    [IO.File]::WriteAllText("$ZipPath.sha256",(Get-Sha $ZipPath)+'  '+[IO.Path]::GetFileName($ZipPath)+[Environment]::NewLine)
}
