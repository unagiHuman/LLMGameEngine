. "$PSScriptRoot/game-product.ps1"
. "$PSScriptRoot/build.ps1"
. "$PSScriptRoot/bundle.ps1"

function Get-AppTree($Root,$Prefix='') {
    foreach ($entry in [IO.DirectoryInfo]::new($Root).EnumerateFileSystemInfos()) {
        if ($entry.Name -ceq '.DS_Store') { continue }
        $path = $Prefix+$entry.Name
        Assert-PathName $path
        if ($entry.LinkTarget) {
            $folder = if ($entry.Name -cin $nativeFiles) { 'Frameworks' }
                      elseif ($entry.Name -cin 'src','js','node_modules','shaders') { 'Resources' }
            if (!$folder -or $path -cne "Contents/MacOS/$($entry.Name)" -or
                $entry.LinkTarget -cne "../$folder/$($entry.Name)") { throw "SDK_APP_LINK: $path" }
            "link $path $($entry.LinkTarget)"
        } elseif ($entry -is [IO.DirectoryInfo]) {
            "dir $path"
            Get-AppTree $entry.FullName "$path/"
        } else { "$(Get-Sha $entry.FullName) $path" }
    }
}
function Get-AppHash($App) {
    Assert-Plain $App
    $lines = [string[]]@(Get-AppTree $App)
    [array]::Sort($lines,[StringComparer]::Ordinal)
    Get-ModuleDigest ($lines -join [char]10)
}

function Assert-PlayerEvidence($Output,$Ticket,$Stats,$Elapsed) {
    $lines = $Output -split '\r?\n'
    foreach ($name in $nativeFiles) {
        if ($lines -cnotcontains "PRODUCT_IMAGE $name") { throw "SDK_APP_LOAD: $name" }
    }
    if (!$Stats) {
        $pass = @($lines -cmatch '^JS_GAME_SELF_TEST PASS frames=120 draws=[1-9]\d* errors=0$')
        if ($pass.Count -ne 1 -or $lines -cnotcontains "PRODUCT_OK $Ticket self") { throw 'ENGINE_RELEASE_SELF_TEST_FAILED' }
        return $pass[0]
    }
    Assert-Plain $Stats
    $data = Read-Record $Stats
    if ($lines -cnotcontains "PRODUCT_OK $Ticket $(Get-Sha $Stats)" -or $Elapsed -lt 10 -or
        $data.mode -cne 'stats' -or $data.runtime -cne 'NativeAOT' -or $data.scriptEngine -cne 'libnode' -or
        $data.frames -isnot [long] -or $data.frames -lt 1 -or $data.draws -isnot [long] -or $data.draws -lt 1 -or
        $data.output -cnotmatch '^[1-9]\d*x[1-9]\d*$' -or !$data.presentPath -or !$data.frameIntervalMs) {
        throw 'ENGINE_RELEASE_STATS_FAILED: expected fresh NativeAOT libnode frames'
    }
    return $data
}
function Invoke-PlayerCheck($App,$Work,$Stats) {
    $ticket = [guid]::NewGuid().ToString('N')
    $info = [Diagnostics.ProcessStartInfo]::new("$App/Contents/MacOS/Player")
    $info.WorkingDirectory = $Work
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $info.RedirectStandardError = $true
    $info.Environment.Clear()
    foreach ($key in 'HOME','CFFIXED_USER_HOME','TMPDIR','LANG') {
        $value = [Environment]::GetEnvironmentVariable($key)
        if ($value) { $info.Environment[$key] = $value }
    }
    $info.Environment['PATH'] = '/usr/bin:/bin:/usr/sbin:/sbin'
    $info.Environment['ENGINE_PRODUCT_CHECK'] = $ticket
    if ($Stats) {
        if (Test-Path -LiteralPath $Stats) { throw 'ENGINE_RELEASE_STALE_STATS' }
        foreach ($arg in '--stats',$Stats,'--seconds','10') { $info.ArgumentList.Add($arg) }
    } else { $info.ArgumentList.Add('--self-test') }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        if (!$p.WaitForExit(180000)) { $p.Kill($true); $p.WaitForExit(); throw 'SDK_APP_TIMEOUT' }
        if (!$stdout.Wait(5000) -or !$stderr.Wait(5000)) { throw 'SDK_APP_OUTPUT' }
        [Console]::Error.Write($stderr.Result)
        Write-Host $stdout.Result
        if ($p.ExitCode) { throw "SDK_APP_EXIT: $($p.ExitCode) during $($info.ArgumentList[0])" }
        Assert-PlayerEvidence $stdout.Result $ticket $Stats $timer.Elapsed.TotalSeconds
    } finally { $p.Dispose() }
}

# ios.ps1 loads this file and sets these three for itself.
$deliveryFiles = @('product','stats.json','summary.txt','delivery.json')
$deliveryKind = 'js-nativeaot'
$deliveryTarget = 'macos-arm64'
# What an earlier release left here. Its app may have been moved to another
# folder or deleted since: that is ordinary use, and nothing is lost then.
# A changed app or files of another origin are never replaced.
function Get-PreviousDelivery($Dest,$GameName) {
    $existing = @($deliveryFiles | Where-Object { Test-Path -LiteralPath "$Dest/$_" })
    if (!$existing.Count) { return }
    $unknown = "ENGINE_RELEASE_UNKNOWN: $Dest has a changed app or files from elsewhere. Move them away or choose another -Deliver folder."
    foreach ($item in $existing) { Assert-Plain "$Dest/$item" }
    if ('delivery.json' -cnotin $existing) { throw $unknown }
    $old = Read-Record "$Dest/delivery.json"
    if ($old.receiptKind -cne 'sdk-delivery-v1' -or $old.game -cne $GameName -or $old.kind -cne $deliveryKind -or
        $old.target -cne $deliveryTarget -or $old.status -cne 'passed' -or $old.app -cnotlike '*.app') { throw $unknown }
    foreach ($pair in @('stats.json',$old.statsSha256),@('summary.txt',$old.summarySha256)) {
        if ($pair[0] -cin $existing -and (Get-Sha "$Dest/$($pair[0])") -cne $pair[1]) { throw $unknown }
    }
    if ('product' -cin $existing) {
        $children = @([IO.Directory]::GetFileSystemEntries("$Dest/product") | Where-Object { [IO.Path]::GetFileName($_) -cne '.DS_Store' })
        if ($children.Count) {
            if ($children.Count -ne 1 -or [IO.Path]::GetFileName($children[0]) -cne $old.app -or
                $old.appSha256 -cne (Get-AppHash $children[0])) { throw $unknown }
            Assert-AppSignature $children[0]
        }
    }
    return $existing
}

# A receipt never substitutes for running the candidate. Only replace our four
# entries and keep the rollback copy outside the candidate cleanup boundary.
function Publish-AppDelivery($Dest,$Stage,$GameName) {
    $entries = $deliveryFiles
    $existing = @(Get-PreviousDelivery $Dest $GameName)
    $backup = "$Stage.previous"
    [void][IO.Directory]::CreateDirectory($backup)
    function Move-Entry($From,$To,$Item) {
        if ([IO.Directory]::Exists("$From/$Item")) { [IO.Directory]::Move("$From/$Item","$To/$Item") }
        else { [IO.File]::Move("$From/$Item","$To/$Item") }
    }
    $saved = @()
    $placed = @()
    try {
        foreach ($item in $existing) { Move-Entry $Dest $backup $item; $saved += $item }
        foreach ($item in $entries) { Move-Entry $Stage $Dest $item; $placed += $item }
    } catch {
        foreach ($item in $placed) { Move-Entry $Dest $Stage $item }
        foreach ($item in $saved) { Move-Entry $backup $Dest $item }
        throw
    }
    [IO.Directory]::Delete($backup,$true)
}

function Invoke-MacRelease($Game,$Sdk,$Manifest,$Dotnet,$Tools,$Options) {
    $modules = Assert-CoreGame $Game $Sdk $Manifest -SelectionOnly
    $catalog = Get-ModuleCatalog $Sdk -MacCore
    Assert-GameModules $Game $catalog $modules 'macos-arm64'
    $settings = Get-AppSettings $Game $Manifest.gameName
    $appName = "$($settings.name).app"
    $plugins = @(Get-GamePlugins $Game)
    $dest = $Options.Deliver
    $stage = "$dest/.release-$([guid]::NewGuid().ToString('N'))"
    $app = "$stage/product/$appName"
    $stats = "$stage/stats.json"
    if ($dest -eq "$Game/src" -or $dest.StartsWith("$Game/src/",[StringComparison]::OrdinalIgnoreCase)) { throw 'SDK_RELEASE_DESTINATION: outside src required' }
    [void][IO.Directory]::CreateDirectory($dest)
    Assert-Plain $dest
    $guard = [IO.FileStream]::new("$dest/.release.lock",'OpenOrCreate','Write','None',1,[IO.FileOptions]::DeleteOnClose)
    $work = ''
    try {
        $work = New-NativeWork
        # Say so before the long build, not after it.
        $null = Get-PreviousDelivery $dest $Manifest.gameName
        $include = $Options.Include + @($modules.include)
        New-AppResources $app $Game $Sdk $Tools $settings $catalog $modules $include
        Write-Host 'Building a local NativeAOT .app. Compiling and linking can take several minutes.'
        Build-NativePlayer $work $Sdk $Tools $Dotnet $modules $settings.minimumOS
        Build-NativePlugins $plugins macos-arm64 $work $Dotnet "$Tools/packages" $settings.minimumOS
        Add-AppPlayer $app $work $Sdk
        Add-AppPlugins $app $plugins $work
        if (Test-TypeScript $Game) {
            & "$app/Contents/MacOS/Player" --typescript $Game --typescript-tools "$Sdk/tools/typescript" | Out-Host
            if ($LASTEXITCODE) { throw 'JS_TYPESCRIPT_FAILED: see the lines above.' }
        }
        Assert-AppDependencies $app
        Set-AppSignature $app
        $digest = Get-AppHash $app
        $same = if ($plugins.Count) {
            Write-Host 'Comparing the plugins with their TypeScript versions in the signed app...'
            Test-GamePlugins $plugins @("$app/Contents/MacOS/Player")
        }
        Write-Host 'Checking the signed app (--self-test, then one 10 second --stats window)...'
        $pass = Invoke-PlayerCheck $app $work $null
        $data = Invoke-PlayerCheck $app $work $stats
        Assert-AppSignature $app
        if ((Get-AppHash $app) -cne $digest) { throw 'SDK_APP_CHANGED' }
        $summary = @($pass,"stats: $($data.frames) frames in 10 s (NativeAOT, $($data.output), $($data.presentPath))",
            "product: product/$appName (ad hoc, local use only, not notarized)")
        if ($same) { $summary += $same }
        [IO.File]::WriteAllLines("$stage/summary.txt",[string[]]$summary)
        Save-Json "$stage/delivery.json" ([ordered]@{
            receiptKind='sdk-delivery-v1';kind='js-nativeaot';game=$Manifest.gameName;status='passed'
            target='macos-arm64';sdk=$catalog.id;manifest=$catalog.manifest;modules=@($modules.resolved.Keys)
            app=$appName;bundleId=$settings.bundleId;version=$settings.version;minimumOS=$settings.minimumOS
            signature='adhoc';notarized=$false;selfTest=$pass;seconds=10;createdUtc=[DateTime]::UtcNow.ToString('o')
            appSha256=$digest;statsSha256=Get-Sha $stats;summarySha256=Get-Sha "$stage/summary.txt"
        })
        Publish-AppDelivery $dest $stage $Manifest.gameName
        $summary
        "$dest/product/$appName"
    } finally {
        $guard.Dispose()
        foreach ($dir in $stage,$work) { if ($dir -and [IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir,$true) } }
    }
}
