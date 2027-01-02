# Use only the extracted installer, then the installed command. Keep the
# bootstrap tools on PATH but give the consumer its own HOME and empty cache.
function Invoke-CoreExercise {
    $homeDir = "$out/利用者 1"
    $store = "$homeDir/Library/Application Support/LLMGameEngine/SDK"
    $test = "$homeDir/Lake"
    $control = "$test/.cache/js-dev"
    $engine = "$store/bin/engine"
    $env:PATH = "$out/powershell:$out/dotnet:/usr/bin:/bin:/usr/sbin:/sbin"
    $env:HOME = $env:CFFIXED_USER_HOME = $env:DOTNET_CLI_HOME = $homeDir
    $env:NUGET_PACKAGES = "$homeDir/packages"
    $env:NUGET_HTTP_CACHE_PATH = "$homeDir/http"
    $env:XDG_CACHE_HOME = "$homeDir/cache"
    $env:XDG_DATA_HOME = "$homeDir/data"
    $env:XDG_CONFIG_HOME = "$homeDir/config"
    $install = @('./install.sh','--downloads',"$out/downloads")
    Invoke-Stage install @('extract') {
        New-Folder $homeDir
        Invoke-Logged /bin/sh $install install 180 "$out/unpacked"
        $stage.current = Read-Record "$store/current.json"
        if ($stage.current.id -cne $id) { throw 'Unexpected current version' }
    }
    if ($env:ENGINE_TEST_FRESH -eq '1') {
        Invoke-Stage freshInstall @('extract') {
            $fresh = "$out/fresh"
            New-Folder $fresh
            $vars = @('-i','PATH=/usr/bin:/bin:/usr/sbin:/sbin',"HOME=$fresh","CFFIXED_USER_HOME=$fresh",
                "DOTNET_CLI_HOME=$fresh","TMPDIR=$env:TMPDIR",'LANG=en_US.UTF-8','DOTNET_GENERATE_ASPNET_CERTIFICATE=false')
            Invoke-Logged /usr/bin/env ($vars + @('/bin/sh','./install.sh','--root',"$fresh/SDK")) freshInstall 1050 "$out/unpacked"
            $stage.tools = Read-Record "$fresh/SDK/current.json"
            foreach ($tool in 'pwsh','dotnet') {
                if (!$stage.tools[$tool].StartsWith("$fresh/SDK/tools/")) { throw "Unexpected existing $tool" }
            }
            Invoke-Logged /usr/bin/env ($vars + @("$fresh/SDK/bin/engine",'new','js-three','Cold')) freshNew 60 $fresh
            Invoke-Logged /usr/bin/env ($vars + @("$fresh/SDK/bin/engine",'build')) freshBuild 180 "$fresh/Cold"
        }
    }
    Invoke-Stage doctor @('install') { Invoke-Logged $engine @('doctor') doctor 60 $homeDir }
    Invoke-Stage explain @('install') { Invoke-Logged $engine @('explain','JS_FORM_INVALID') explain 30 $homeDir }
    Invoke-Stage new @('install') {
        Invoke-Logged $engine @('new','js-three','Lake') new 60 $homeDir
        $stage.binding = Read-Record "$test/game-sdk-manifest.json"
        $stage.modules = Read-Record "$test/engine.modules.lock.json"
        $stage.source = Get-Sha "$test/src/index.js"
        if ($stage.binding.binarySdk.binarySdkJsonSha256 -cne $result.stages.package.manifest) { throw 'Wrong pinned SDK' }
    }
    Invoke-Stage check @('new') { Invoke-Logged $engine @('check') check 30 $test }
    Invoke-Stage plugins @('new') {
        # A game of its own: C# and C beside the TypeScript, then a C# that calculates something else.
        Invoke-Logged $engine @('new','js-three','Shoal') pluginsNew 60 $homeDir
        $shoal = "$homeDir/Shoal"
        foreach ($f in Get-Payload "$PSScriptRoot/plugin-example") { [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$shoal/$($f.path)")); [IO.File]::Copy("$PSScriptRoot/plugin-example/$($f.path)","$shoal/$($f.path)",$true) }
        Invoke-Logged $engine @('check') pluginsCheck 90 $shoal
        if (!(Select-String -LiteralPath "$out/logs/pluginsCheck.log" -SimpleMatch 'JS_PLUGINS_OK' -Quiet)) { throw 'The plugins were not compared' }
        $source = "$shoal/plugins/boids/Boids.cs"
        $right = [IO.File]::ReadAllText($source)
        [IO.File]::WriteAllText($source,$right.Replace('far = 9','far = 9.1'))
        try { Invoke-Logged $engine @('check') pluginsWrong 90 $shoal; throw 'Accepted a wrong plugin' }
        catch { if (!(Select-String -LiteralPath "$out/logs/pluginsWrong.stderr.log" -SimpleMatch 'JS_PLUGIN_DIFFERENT: boids.step' -Quiet)) { throw } }
        finally { [IO.File]::WriteAllText($source,$right) }
    }
    Invoke-Stage rejections @('new') {
        . "$PSScriptRoot/install.ps1" -Store $store -Dotnet $dotnet
        . "$PSScriptRoot/checks.ps1"
        . "$store/versions/$id/EngineSdk/game-modules.ps1"
        . "$store/versions/$id/EngineSdk/game.ps1"
        $stage.rejected = @(Test-CoreRejections "$out/unpacked" $store $test $out)
    }
    Invoke-Stage devStart @('new') {
        Invoke-Logged $engine @('dev') devStart 200 $test
        $stage.session = Read-Record "$test/.cache/js-dev-session.json"
        $stage.lockSha256 = Get-Sha "$test/packages.binary-coreclr.osx-arm64.lock.json"
        if ($stage.lockSha256 -cne (Get-Sha "$PSScriptRoot/locks/test.packages.core.osx-arm64.lock.json")) { throw 'Game lock changed' }
    }
    $dev = @{}
    try {
        $previous = 'devStart'
        foreach ($step in 'initial','edit','invalid','repair') {
            $check = "page-$step"
            Invoke-Stage $check @($previous) {
                switch ($step) {
                    initial {
                        $dev.original = [IO.File]::ReadAllText("$test/src/index.js")
                        $dev.blue = $dev.original.Replace('0xe2703a','0x167cff')
                        if ($dev.blue -eq $dev.original) { throw 'Box colour missing' }
                        $good=0; $bad=0
                    }
                    edit { $good=1; $bad=0; Save-Page $dev.blue }
                    invalid { $good=1; $bad=1; Save-Page ($dev.blue+[Environment]::NewLine+'const broken = ;') }
                    repair { $good=2; $bad=1; Save-Page $dev.original }
                }
                $timer = [Diagnostics.Stopwatch]::StartNew()
                do {
                    $state = Read-Record "$control/status.json"
                    if ($state.reloads -eq $good -and $state.failedReloads -eq $bad) { break }
                    if ($timer.Elapsed.TotalSeconds -gt 45) { throw "Timeout waiting for $step" }
                    Start-Sleep -Milliseconds 100
                } while ($true)
                Invoke-Logged $engine @('dev','status') $check 30 $test
                $page = $stage.page = Read-Record "$out/logs/$check.log"
                if ($page.processId -ne $result.stages.devStart.session.processId -or $page.generation -ne ($good+1) -or
                    $page.ok -ne ($step -ne 'invalid') -or ($step -eq 'invalid' -and $page.error -notmatch 'syntax|unexpected token')) {
                    throw 'Unexpected page, process or generation'
                }
            }
            Invoke-Stage "image-$step" @($check) {
                $png = "$out/logs/$step.png"
                Invoke-Logged $engine @('dev','iterate','-Capture',$png) "image-$step" 60 $test
                $answer = $stage.capture = Read-Record "$out/logs/image-$step.log"
                $page = $result.stages[$check].page
                if (!$answer.ok -or $answer.generation -ne $page.generation -or $answer.pageOk -ne $page.ok -or
                    $answer.frame -le $page.frame) { throw 'No new frame from the expected generation' }
                $rgb = $stage.centerRgb = Get-Center $png
                $blue = $step -in 'edit','invalid'
                if (($blue -and $rgb[2] -le $rgb[0]) -or (!$blue -and $rgb[0] -le $rgb[2])) { throw 'Unexpected box colour' }
            }
            $previous = $check
        }
        Invoke-Stage update @('page-repair') {
            Invoke-Logged $engine @('dev','update') update 200 $test
            $stage.session = Read-Record "$test/.cache/js-dev-session.json"
            if ($stage.session.processId -eq $result.stages.devStart.session.processId) { throw 'No restart' }
        }
    } finally {
        Invoke-Stage stop @('new') { Invoke-Logged $engine @('dev','stop') stop 40 $test }
        Invoke-Stage evidence @('new') {
            if ($dev.original -and (Get-Sha "$test/src/index.js") -ne $result.stages.new.source) { Save-Page $dev.original }
            $stage.runs = @(foreach ($dir in Get-ChildItem -LiteralPath "$test/.cache/runs" -Directory) {
                foreach ($stream in 'output','errors') {
                    Copy-Item -LiteralPath "$($dir.FullName)/$stream.log" -Destination "$out/logs/$($dir.Name)-$stream.log"
                }
                $code = Get-Content "$($dir.FullName)/exit"
                if ($code -ne '0' -or (Select-String -LiteralPath "$($dir.FullName)/errors.log" -Pattern 'JS_GAME_FRAME_FAILED' -Quiet)) {
                    throw "Window failure: $($dir.Name)"
                }
                $stderr = "$($dir.FullName)/errors.log"
                @{name=$dir.Name;exit=$code
                  blendWarnings=@(Select-String -LiteralPath $stderr -Pattern 'Blending is enabled.*VK_FORMAT_R32_UINT').Count
                  memory=@(Select-String -LiteralPath $stderr -Pattern 'GPU memory still allocated' | ForEach-Object Line)}
            })
        }
    }
    Invoke-AddonExercise
    Invoke-Stage productRepair @('productPack') {
        $versionDir = "$store/versions/$id"
        $distribution = Read-Record "$versionDir/distribution.json"
        $root = Get-ProductRoot $versionDir $distribution
        [IO.File]::AppendAllText("$root/build.ps1",'damaged')
        Invoke-Logged /bin/sh $install repairProduct 180 "$out/unpacked"
        Assert-ProductFiles $versionDir $distribution $distribution.packs.'macos-arm64'
    }
    Invoke-Stage reinstall @('install') {
        # A damaged file is repaired. What Finder leaves behind is not damage.
        [IO.File]::AppendAllText("$store/versions/$id/EngineSdk/LICENSE",'damaged')
        foreach ($dir in "$out/unpacked","$store/versions/$id/EngineSdk") { [IO.File]::WriteAllText("$dir/.DS_Store",'') }
        Invoke-Logged /bin/sh $install reinstall 180 "$out/unpacked"
        if (!(Select-String -LiteralPath "$out/logs/reinstall.log" -Pattern 'Replacing the damaged copy' -Quiet)) { throw 'Damage not noticed' }
        [IO.File]::WriteAllText("$store/versions/$id/EngineSdk/.DS_Store",'')
        if ((Read-Record "$store/current.json").id -cne $id) { throw 'Unexpected reinstallation' }
    }
    Invoke-Stage pinned @('new','reinstall') { Invoke-Logged $engine @('check') pinned 30 $test }
    Invoke-Stage upgrade @('extract','previousBox') { Test-Upgrade }
    Invoke-Stage uninstall @('install') {
        Invoke-Logged $engine @('uninstall','--yes') uninstall 60 $homeDir
        if ([IO.Directory]::Exists("$store/versions/$id") -or [IO.File]::Exists($engine) -or [IO.File]::Exists("$store/current.json")) { throw 'SDK retained' }
        if ($result.stages.new.status -eq 'passed' -and (Get-Sha "$test/src/index.js") -cne $result.stages.new.source) { throw 'Game changed' }
    }
    Invoke-MovedProduct
}
