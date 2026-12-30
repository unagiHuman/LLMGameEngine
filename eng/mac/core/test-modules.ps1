# Repackage the real stage 1 installer, template and launcher with the same
# compiled inputs. Do not trust a different executable next to the downloads.
function New-PreviousBox {
    $revision = '5057c7d84616c1db7c1ca3f7f0042f3b89d91530'
    $source = "$out/previous"
    $files = @('eng/mac/core','eng/mac/probe/shaders.zip','eng/mac/probe/downloads.txt',
        'eng/binary-sdk/game-modules.ps1','eng/binary-sdk/explain-error.ps1','eng/binary-sdk/docs/errors.md',
        'eng/modules/js.json','assets/templates/js-three','third_party/three/r174','LICENSE','global.json',
        'third_party/amd-fidelityfx-fsr2-2.2.1/LICENSE.md','third_party/silk.net-2.23.0/LICENSE.md',
        'src/Engine.Rendering/Fonts/OFL.txt','src/Engine.Rendering/Ltc/THREE-LICENSE.txt')
    Invoke-Logged git (@('-c','safe.directory=*','-C',$repo,'archive','--format=zip','-o',"$source.zip",$revision,'--')+$files) previousSource
    [IO.Compression.ZipFile]::ExtractToDirectory("$source.zip",$source)
    $repo = $source
    . "$source/eng/mac/core/verify.ps1"
    . "$source/eng/mac/core/package.ps1"
    $stage.id = '20261230-102405-5057c7d'
    New-CorePayload "$source/inner/EngineSdk" $stage.id $Material
    New-CoreArchive "$source/inner" "$source/box" $stage.id "$source/sdk.zip"
    if ((Get-Sha "$source/box/bin/engine") -ceq (Get-Sha "$out/box/bin/engine")) { throw 'Expected a launcher change' }
}

function Test-Upgrade {
    $place = "$out/upgrade"
    $store = "$place/SDK"
    $command = "$store/bin/engine"
    New-Folder $place
    $setup = $install + @('--root',$store)
    Invoke-Logged /bin/sh $setup oldInstall 120 "$out/previous/box"
    Invoke-Logged $command @('new','js-three','First') oldNew 60 $place
    Invoke-Logged /bin/sh $setup upgrade 120 "$out/unpacked"
    Invoke-Logged $command @('build') oldBuild 180 "$place/First"
    $stage.previous = (Read-Record "$place/First/game-sdk-manifest.json").binarySdk.id
    if ($stage.previous -cne $result.stages.previousBox.id) { throw 'Changed game pin' }
    Invoke-Logged $command @('uninstall','--yes') removeNew 60 $place
    if ((Get-Sha $command) -cne (Get-Sha "$out/previous/box/bin/engine")) { throw 'Wrong old launcher' }
    Invoke-Logged $command @('check') oldCheck 60 "$place/First"
    Invoke-Logged /bin/sh $setup upgradeAgain 120 "$out/unpacked"
    Invoke-Logged $command @('uninstall','--yes') removeOld 60 "$place/First"
    if ((Get-Sha $command) -cne (Get-Sha "$out/unpacked/bin/engine")) { throw 'Wrong new launcher' }
    Invoke-Logged $command @('modules','list') remaining 60 $place
    Invoke-Logged $command @('uninstall','--yes') removeLast 60 $place
    if ([IO.File]::Exists($command) -or [IO.File]::Exists("$store/current.json")) { throw 'Launcher retained' }
}

function Assert-Refusal($Words,$Code,$Label) {
    $before = @(Get-Sha "$test/engine.modules.json"; Get-Sha "$test/engine.modules.lock.json")
    try { Invoke-Logged $engine $Words $Label 30 $test; throw "Accepted $Words" }
    catch {
        if ($_.Exception.Message -notlike 'Exit 1,*' -or !(Select-String -LiteralPath "$out/logs/$Label.stderr.log" -SimpleMatch $Code -Quiet)) { throw }
    }
    if ($before[0] -cne (Get-Sha "$test/engine.modules.json") -or $before[1] -cne (Get-Sha "$test/engine.modules.lock.json")) {
        throw "Selection changed on $Label"
    }
}

function Test-AddonWindow($Name) {
    $original = [IO.File]::ReadAllText("$test/src/index.js")
    $png = "$out/logs/$Name.png"
    try {
        $setup = [IO.File]::ReadAllText("$PSScriptRoot/$Name.js")
        $page = $original.Replace('scene.add(ground);',$setup)
        if ($Name -eq 'sea') {
            $page = $page.Replace('renderer.render(scene, camera);','sea.update(time / 1000); renderer.render(scene, camera);')
        }
        if ($Name -eq 'physics') { $page += Get-SaveExercise }
        Save-Page $page
        $stage.source = Get-Sha "$test/src/index.js"
        Invoke-Logged $engine @('dev','start') "$Name-start" 150 $test
        Invoke-Logged $engine @('dev','iterate','-Capture',$png) "$Name-frame" 60 $test
        $session = Read-Record "$test/.cache/js-dev-session.json"
        $stage.capture = Read-Record "$out/logs/$Name-frame.log"
        $stage.files = Read-Record "$($session.run)/js/engine/selection.json"
        if (!$stage.capture.pageOk -or $stage.files.hashes.Contains('sky.js')) { throw 'Bad page or selection' }
        $rgb = $stage.centerRgb = Get-Center $png
        if ($Name -eq 'sea') {
            foreach ($file in 'ocean.js','distort.js','haze.js') {
                if (!$stage.files.hashes.Contains($file)) { throw "Missing $file" }
            }
            if ($rgb[1] -le $rgb[0]+15 -or $rgb[2] -le $rgb[0]+15) { throw 'Expected turquoise water at center' }
        } elseif ($rgb[1] -le $rgb[0]+15 -or $rgb[1] -le $rgb[2]+15) { throw 'Expected a green cube after SoftStep' }
    } finally {
        try { Invoke-Logged $engine @('dev','stop') "$Name-stop" 45 $test }
        finally {
            Save-Page $original
            if ([IO.File]::Exists("$test/.cache/js-dev-session.json")) {
                $s = Read-Record "$test/.cache/js-dev-session.json"
                foreach ($stream in 'output','errors') {
                    Copy-Item -LiteralPath "$($s.run)/$stream.log" -Destination "$out/logs/$Name-$stream.log"
                }
            }
        }
    }
}

function Invoke-AddonExercise {
    $sdk = "$store/versions/$id/EngineSdk"
    $archive = "$out/addons-$id-macos-arm64.zip"
    $request = "$test/engine.modules.json"
    $lock = "$test/engine.modules.lock.json"
    Invoke-Stage addonsRejected @('new') {
        $bytes = [IO.File]::ReadAllBytes($archive)
        $bytes[40] = $bytes[40] -bxor 1
        [IO.File]::WriteAllBytes("$out/damaged.zip",$bytes)
        Assert-Refusal @('add','ocean','--source',"$out/damaged.zip") SDK_MODULE_ARCHIVE_HASH brokenZip
        Assert-Refusal @('add','compute') SDK_MODULE_UNAVAILABLE noConverter
        if ([IO.Directory]::Exists("$sdk/addons")) { throw 'Unexpected installed addons' }
    }
    Invoke-Stage ocean @('new') {
        Invoke-Logged $engine @('add','ocean') ocean 60 $test
        $stage.selection = Read-Record $lock
        if (($stage.selection.resolved.Keys -join ',') -cne 'distort,haze,ocean') { throw 'Wrong ocean dependencies' }
        Invoke-Logged $engine @('modules','list') list 30 $test
        Assert-Refusal @('remove','haze') SDK_MODULE_DEPENDENCY inUseByOcean
    }
    Invoke-Stage seaWindow @('ocean','stop') { Test-AddonWindow sea }
    Invoke-Stage physics @('new') {
        Invoke-Logged $engine @('modules','add','physics','--source',$archive) physics 60 $test
        if (!(Read-Record $lock).resolved.Contains('physics')) { throw 'Physics not selected' }
    }
    Invoke-Stage physicsWindow @('physics','stop') { Test-AddonWindow physics }
    Invoke-ProductExercise
    if ($result.stages.iosInputs) {
        Invoke-Stage iosPhysics @('physics','productPack','iosInputs') { Assert-Refusal @('release','-Target','ios-arm64') IOS_MODULE iosPhysics }
    }
    Invoke-Stage interrupted @('ocean','physics') {
        $stage.selection = Read-Record $lock
        foreach ($file in $request,$lock) { [IO.File]::Copy($file,"$file.saved") }
        # Simulate termination between replacing the two files.
        Save-Json "$test/.cache/modules-previous.json" @{request=[IO.File]::ReadAllText($request);lock=[IO.File]::ReadAllText($lock)}
        [IO.File]::WriteAllText($request,'{}')
        Invoke-Logged $engine @('check') recovered 30 $test
        foreach ($file in $request,$lock) {
            if ((Get-Sha $file) -cne (Get-Sha "$file.saved")) { throw "Not recovered: $file" }
        }
    }
    Invoke-Stage imports @('ocean','physics') {
        $original = [IO.File]::ReadAllText("$test/src/index.js")
        try {
            Save-Page "import {Ocean} from 'engine/ocean'; import {World} from 'engine/physics';"
            Assert-Refusal @('remove','ocean') SDK_MODULE_IN_USE importOcean
            Assert-Refusal @('remove','physics') SDK_MODULE_IN_USE importPhysics
        } finally { Save-Page $original }
    }
    Invoke-Stage remove @('ocean','physics') {
        Invoke-Logged $engine @('remove','ocean') removeOcean 30 $test
        Invoke-Logged $engine @('modules','remove','physics') removePhysics 30 $test
        if ((Read-Record $lock).resolved.Count -or ![IO.File]::Exists("$sdk/addons/js/engine/ocean.js")) { throw 'Expected core selection and shared pack' }
    }
    Invoke-IosExercise
    Invoke-Stage restore @('remove','interrupted') {
        foreach ($file in $request,$lock) { [IO.File]::Copy("$file.saved",$file,$true) }
        [IO.Directory]::Move("$sdk/addons","$out/first-addons")
        Assert-Refusal @('restore','--locked','--source',"$out/damaged.zip") SDK_MODULE_ARCHIVE_HASH badRestore
        Invoke-Logged $engine @('modules','restore','--locked','--source',$out) restored 60 $test
        Invoke-Logged $engine @('check') afterRestore 30 $test
        foreach ($file in $request,$lock) {
            if ((Get-Sha $file) -cne (Get-Sha "$file.saved")) { throw "Changed $file" }
        }
    }
}
