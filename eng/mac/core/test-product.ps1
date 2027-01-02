function Get-SaveExercise {
    "`nif (localStorage.getItem('softStepSaved') === 'yes') box.material.color.set(0x167cff); localStorage.setItem('softStepSaved', 'yes');"
}

function Invoke-ProductExercise {
    $versionDir = "$store/versions/$id"
    $zip = "$out/macos-arm64-$id.zip"
    $dest = "$test/deliverables"
    $app = "$dest/product/Lake.app"
    Invoke-Stage productRejected @('new','productInputs') {
        Assert-Refusal @('release','--source',"$out/missing.zip") SDK_PRODUCT_SOURCE missingProduct
        Assert-Refusal @('add','macos-arm64','--source',$archive) SDK_PRODUCT_ARCHIVE_HASH wrongProduct
        Assert-Refusal @('release','-Sign','identity') SDK_RELEASE_ARGUMENT distributionSigning
        if ([IO.Directory]::Exists("$versionDir/components")) { throw 'Unexpected product installation' }
    }
    Invoke-Stage product @('new','physics','stop','productInputs') {
        $original = [IO.File]::ReadAllText("$test/src/index.js")
        try {
            $setup = [IO.File]::ReadAllText("$PSScriptRoot/physics.js")
            Save-Page ($original.Replace('scene.add(ground);',$setup)+(Get-SaveExercise))
            Save-Json "$test/macos.json" @{bundleId="local.llmgameengine.test.$id";version='1.2.3'}
            Invoke-Logged $engine @('release') release 600 $test
            $stage.receipt = Read-Record "$dest/delivery.json"
            $stage.stats = Read-Record "$dest/stats.json" | Select-Object runtime,scriptEngine,frames,draws,output,frameIntervalMs,gpuFrameMs
            $stage.memory = @(Select-String -LiteralPath "$out/logs/release.stderr.log" -Pattern 'GPU memory still allocated' | ForEach-Object Line)
            $resources = "$app/Contents/Resources"
            $stage.source = Get-Sha "$resources/src/index.js"
            $stage.files = Read-Record "$resources/js/engine/selection.json"
            if ($stage.source -cne (Get-Sha "$test/src/index.js") -or $stage.receipt.signature -cne 'adhoc' -or
                $stage.receipt.version -cne '1.2.3' -or $stage.receipt.modules -cnotcontains 'physics' -or
                $stage.files.hashes.Contains('sky.js') -or [IO.File]::Exists("$resources/js/engine/sky.js") -or
                ![IO.File]::Exists("$resources/THIRD-PARTY-NOTICES.txt")) { throw 'Wrong app contents' }
            foreach ($file in 'stats.json','summary.txt','delivery.json') { [IO.File]::Copy("$dest/$file","$out/logs/$file") }
        } finally {
            Save-Page $original
            [IO.File]::Delete("$test/macos.json")
        }
    }
    Invoke-Stage productPlugins @('product','plugins') {
        $shoal = "$homeDir/Shoal"
        Invoke-Logged $engine @('release') releasePlugins 600 $shoal
        if (!(Select-String -LiteralPath "$shoal/deliverables/summary.txt" -SimpleMatch 'JS_PLUGINS_OK' -Quiet)) { throw 'The plugins of the app were not compared' }
        $frameworks = "$shoal/deliverables/product/Shoal.app/Contents/Frameworks"
        foreach ($name in 'boids','wander') { if (![IO.File]::Exists("$frameworks/$name.dylib")) { throw "Missing plugin $name" } }
    }
    Invoke-Stage productPreserved @('product') {
        . "$sdk/game-modules.ps1"
        $distribution = Read-Record "$versionDir/distribution.json"
        $root = Get-ProductRoot $versionDir $distribution
        Assert-ProductFiles $versionDir $distribution $distribution.packs.'macos-arm64'
        . "$root/release.ps1"
        $before = @(foreach ($file in 'delivery.json','stats.json','summary.txt') { Get-Sha "$dest/$file" })
        [IO.File]::WriteAllText("$test/src/private.pem",'fixture')
        try { Assert-Refusal @('release','-Include','src/private.pem') SDK_PRODUCT_PRIVATE unsafeSource }
        finally { [IO.File]::Delete("$test/src/private.pem") }
        $after = @(foreach ($file in 'delivery.json','stats.json','summary.txt') { Get-Sha "$dest/$file" })
        if (($before -join '') -cne ($after -join '') -or (Get-AppHash $app) -cne $result.stages.product.receipt.appSha256) {
            throw 'Failed release changed the product'
        }
        Assert-AppSignature $app
        $stage.retained = $true
    }
    Invoke-Stage productPack @('new','productInputs') {
        Invoke-Logged $engine @('add','macos-arm64','--source',$zip) installProduct 60 $test
        Invoke-Logged $engine @('remove','macos-arm64') removeProduct 60 $test
        if ([IO.Directory]::Exists("$versionDir/components")) { throw 'Product pack retained' }
        Invoke-Logged $engine @('restore','--locked') selectionOnly 60 $test
        if ([IO.Directory]::Exists("$versionDir/components")) { throw 'Restore installed product tools' }
        Invoke-Logged $engine @('add','macos-arm64','--source',$out) restoreProduct 60 $test
        Invoke-Logged $engine @('list') listProduct 60 $test
    }
}

function Invoke-MovedProduct {
    $player = "$out/遊ぶ 人"
    $app = "$player/移動した ゲーム.app"
    $exe = "$app/Contents/MacOS/Player"
    $vars = @('-i',"HOME=$player","CFFIXED_USER_HOME=$player","TMPDIR=$env:TMPDIR",'LANG=en_US.UTF-8','PATH=/usr/bin:/bin:/usr/sbin:/sbin')
    Invoke-Stage relocated @('product','uninstall') {
        New-Folder $player
        [IO.Directory]::Move("$test/deliverables/product/Lake.app",$app)
        Invoke-Logged /usr/bin/codesign @('--verify','--deep','--strict',$app) movedSignature 45 $player
    }
    foreach ($label in 'firstPlay','resume') {
        $needs = if ($label -eq 'resume') { 'firstPlay' } else { 'relocated' }
        Invoke-Stage $label @($needs) {
            $png = "$out/logs/$label.png"
            Invoke-Logged /usr/bin/env ($vars + @($exe,'--capture',$png,'--frames','60','--use-saves')) $label 120 $player
            $stage.centerRgb = Get-Center $png
            $capture = Read-Record "$png.json"
            if ($capture.runtime -cne 'NativeAOT' -or $capture.draws -lt 1) { throw 'Expected NativeAOT capture' }
            $rgb = $stage.centerRgb
            if ($label -eq 'firstPlay') {
                if ($rgb[1] -le $rgb[0]+15 -or $rgb[1] -le $rgb[2]+15) { throw 'Expected green SoftStep box' }
            } elseif ($rgb[2] -le $rgb[0]+15 -or $rgb[2] -le $rgb[1]+15) { throw 'Save not restored: expected blue box' }
            Invoke-Logged /usr/bin/codesign @('--verify','--deep','--strict',$app) "$label-signature" 45 $player
        }
    }
    Invoke-Stage sameGame @('physicsWindow','firstPlay') {
        if ($result.stages.physicsWindow.source -cne $result.stages.product.source) { throw 'Different JS source' }
        $stage.development = 'logs/physics.png'
        $stage.product = 'logs/firstPlay.png'
    }
    Invoke-Stage launchServices @('relocated') {
        $png = "$out/logs/launch.png"
        Invoke-Logged /usr/bin/open @('-n','-W',$app,'--args','--capture',$png,'--frames','60') openApp 120 $player
        $stage.centerRgb = Get-Center $png
        $capture = Read-Record "$png.json"
        if ($capture.runtime -cne 'NativeAOT' -or $capture.draws -lt 1) { throw 'No LaunchServices capture' }
        Invoke-Logged /usr/bin/codesign @('--verify','--deep','--strict',$app) launchSignature 45 $player
    }
}
