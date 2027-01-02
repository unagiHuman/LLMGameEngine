# The ios-arm64 pack without a source checkout, a phone or the maker's certificates: the test HOME has no keychain,
# so a release must stop there and keep what was delivered. Signing and the phone are checked by hand (eng/ios/module/README.md).
function Get-LateMaterial($Frame,$Print) {
    "`nlet played = 0; const count = () => { requestAnimationFrame(count); if (++played !== $Frame) return; const late = new THREE.Mesh(new THREE.SphereGeometry(0.4), new THREE.MeshPhongMaterial({color: 0x29ed55, name: 'late'})); late.position.set(1.4, 0.4, 0); scene.add(late); $Print }; requestAnimationFrame(count);"
}
function Invoke-IosExercise {
    if ($result.stages.iosInputs.status -cne 'passed') { return }
    $versionDir = "$store/versions/$id"
    $zip = "$out/ios-arm64-$id.zip"
    $dest = "$test/deliverables/ios-arm64"
    $original = [IO.File]::ReadAllText("$test/src/index.js")
    $release = @('release','-Target','ios-arm64')
    Invoke-Stage iosPack @('productPack') {
        Assert-Refusal ($release + @('--source',"$out/missing.zip")) SDK_PRODUCT_SOURCE iosMissing
        Assert-Refusal @('add','ios-arm64','--source',"$out/macos-arm64-$id.zip") SDK_PRODUCT_ARCHIVE_HASH iosWrong
        Assert-Refusal @('release','-Run') SDK_RELEASE_ARGUMENT iosRunOnMac
        Invoke-Logged $engine @('add','ios-arm64','--source',$zip) iosAdd 60 $test
        $d = Read-Record "$versionDir/distribution.json"
        # Each target's files stay when the other's are removed, damaged or installed again.
        Invoke-Logged $engine @('remove','macos-arm64') iosRemoveMac 60 $test
        Assert-ProductFiles $versionDir $d $d.packs.'ios-arm64'
        Invoke-Logged $engine @('add','macos-arm64','--source',$out) iosAddMac 60 $test
        [IO.File]::AppendAllText("$(Get-ProductRoot $versionDir $d ios-arm64)/ios.ps1",'damaged')
        Invoke-Logged $engine @('add','ios-arm64','--source',$out) iosRepair 60 $test
        foreach ($target in 'macos-arm64','ios-arm64') { Assert-ProductFiles $versionDir $d $d.packs.$target }
        Invoke-Logged $engine @('list') iosList 60 $test
        $stage.bytes = $d.packs.'ios-arm64'.packageBytes
    }
    try {
        Invoke-Stage iosScenes @('iosPack') {
            Save-Page ($original + (Get-LateMaterial 90 "console.log('late-ready');"))
            Save-Json "$test/ios.json" @{version='1.2';scenes=@(@{name='late';query='?late=1';frames=300;checkFrames=600;ready='late-ready'})}
            Invoke-Logged $engine ($release + '-CheckOnly') iosScenes 180 $test
            if (!(Select-String -LiteralPath "$out/logs/iosScenes.log" -SimpleMatch 'scenes: 2 of 2 reached, 0 shaders missing' -Quiet)) { throw 'Unexpected scene result' }
            if ([IO.Directory]::Exists("$dest/product")) { throw 'A check delivered something' }
        }
        Invoke-Stage iosMissingShader @('iosPack') {
            [IO.File]::Delete("$test/ios.json")
            Save-Page ($original + (Get-LateMaterial 700 ''))
            Assert-IosStop JS_SHADER_MISSING iosLate
        }
        Invoke-Stage iosNotReached @('iosPack') {
            Save-Page $original
            Save-Json "$test/ios.json" @{scenes=@(@{name='boss';query='?scene=boss';frames=60;checkFrames=60;ready='boss-ready'})}
            Assert-IosStop IOS_SCENE_NOT_REACHED iosBoss
        }
        Invoke-Stage iosUnsigned @('iosPack') {
            [IO.File]::Delete("$test/ios.json")
            Assert-IosStop IOS_CERTIFICATE iosNoCertificate @()
            if ([IO.Directory]::Exists("$dest/product")) { throw 'An unsigned app was delivered' }
        }
    } finally {
        Save-Page $original
        [IO.File]::Delete("$test/ios.json")
    }
    Invoke-Stage iosPlugins @('iosPack','plugins') {
        $shoal = "$homeDir/Shoal"
        Invoke-Logged $engine ($release + '-CheckOnly') iosPlugins 180 $shoal
        if (!(Select-String -LiteralPath "$out/logs/iosPlugins.log" -SimpleMatch 'JS_PLUGINS_OK' -Quiet)) { throw 'The plugins were not compared' }
    }
    # The app itself: assembled and linked by the pack's own script, with the ad hoc signature that needs no certificate.
    Invoke-Stage iosApp @('iosPack') {
        $d = Read-Record "$versionDir/distribution.json"
        $script = @'
param($Sdk,$Tools,$Game,$Work)
$ErrorActionPreference = 'Stop'
. "$Sdk/verify.ps1"
. "$Tools/ios.ps1"
[void][IO.Directory]::CreateDirectory("$Work/packed/src")
[IO.File]::WriteAllText("$Work/packed/src/index.html",'<html></html>')
$settings = Get-IosSettings $Game 'Lake'
"iPhone SDK $(Assert-IosTools (Read-Record "$Tools/parts.json"))"
New-IosApp "$Work/Lake.app" "$Work/packed" $Game $Tools $settings
. "$Sdk/plugins.ps1"
$plugins = @(Get-GamePlugins "$Game/../Shoal")
$quiet = New-NativeWork # the linker takes no spaces
try { Build-NativePlugins $plugins ios-arm64 $quiet (Get-Command dotnet).Source "$Tools/packages" '16.0'; Add-IosPlugins "$Work/Lake.app" $plugins $quiet $settings $Tools } finally { [IO.Directory]::Delete($quiet,$true) }
foreach ($p in $plugins) { $null = Invoke-Apple codesign @('--force','--sign','-',"$Work/Lake.app/Frameworks/$($p.name).framework") }
$null = Invoke-Apple codesign @('--force','--sign','-',"$Work/Lake.app/Frameworks/MoltenVK.framework")
$null = Invoke-Apple codesign @('--force','--sign','-',"$Work/Lake.app")
Assert-AppSignature "$Work/Lake.app"
'@
        New-Folder "$out/ios 試し"
        [IO.File]::WriteAllText("$out/ios 試し/app.ps1",$script)
        Invoke-Logged "$out/powershell/pwsh" @('-NoProfile','-NonInteractive','-File',"$out/ios 試し/app.ps1",$sdk,(Get-ProductRoot $versionDir $d ios-arm64),$test,"$out/ios 試し") iosApp 120 $test
        $app = "$out/ios 試し/Lake.app"
        Invoke-Logged /bin/bash @("$repo/eng/ios/sdk/check-app.sh",$app) iosContent 60 $test
        Invoke-Logged /usr/bin/xcrun @('lipo','-archs',"$app/Player") iosArchitecture 30 $test
        $stage.playerBytes = [IO.FileInfo]::new("$app/Player").Length
        $stage.appBytes = Get-Bytes $app
        if (@(Get-ChildItem -LiteralPath $app -Recurse -File | Where-Object Name -match 'libnode|shaderc|slang|\.dylib$').Count) { throw 'A Mac library is in the iPhone app' }
    }
}
function Assert-IosStop($Code,$Label,$More=@('-CheckOnly')) {
    try { Invoke-Logged $engine ($release + $More) $Label 180 $test }
    catch {
        if ($_.Exception.Message -notlike 'Exit 1,*' -or !(Select-String -LiteralPath "$out/logs/$Label.stderr.log" -SimpleMatch $Code -Quiet)) { throw }
        return
    }
    throw "Accepted: $Label"
}
