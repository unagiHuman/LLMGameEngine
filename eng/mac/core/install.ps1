param([string]$Store,[string]$Dotnet,[string]$Downloads,[string]$Expected)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/verify.ps1"
function Install-Core($Box,$Store,$Dotnet,$Pwsh,$Downloads,$Expected) {
    $hash = Get-Sha "$Box/distribution.json"
    if ($hash -cne $Expected) { throw 'SDK_DISTRIBUTION_HASH: unpack the original archive again.' }
    $d = Read-Record "$Box/distribution.json"
    $id = $d.id
    Assert-Distribution $d $id
    # Like Windows, the user may keep the optional ZIP next to the installer.
    # It is checked against the pinned hash at first use.
    Assert-Inventory $d.tools @(Get-Payload $Box | Where-Object {
        $_.path -cnotin 'distribution.json','core.zip','install.sh',$d.packs.addons.package,$d.packs.'macos-arm64'.package,$d.packs.'ios-arm64'.package
    })
    [void][IO.Directory]::CreateDirectory($Store)
    Assert-Plain $Store
    $guard = [IO.File]::Open("$Store/guard",'OpenOrCreate','ReadWrite','None')
    $stageDir = "$Store/.stage-$([guid]::NewGuid().ToString('N'))"
    try {
        foreach ($dir in 'versions','bin') {
            [void][IO.Directory]::CreateDirectory("$Store/$dir")
            Assert-Plain "$Store/$dir"
        }
        $current = "$Store/current.json"
        $versions = [ordered]@{}
        $launchers = [ordered]@{}
        $sources = [ordered]@{}
        $launcher = "$Store/bin/engine"
        if ([IO.File]::Exists($current)) {
            $old = Read-Record $current
            if ($old.host -cne 'osx-arm64' -or !$old.versions.Contains($old.id)) { throw 'SDK_STORE_HOST' }
            $versions = $old.versions
            $sources = $old.sources ?? $sources
            $launchers = $old.launchers ?? $launchers
            # Stage 1 used one launcher for all installed versions. Keep it for
            # each of them if it is intact. The version installed now brings its
            # own, so installing it again repairs a damaged launcher or record.
            foreach ($key in @($versions.Keys)) {
                if ($key -ceq $id -or $launchers.Contains($key)) { continue }
                $intact = try { Assert-ActiveLauncher $Store @{id=$key;versions=$versions}; $true } catch { $false }
                if (!$intact) { throw "SDK_LAUNCHER_CONFLICT: reinstall $key first" }
                $launchers[$key] = [Convert]::ToBase64String([IO.File]::ReadAllBytes($launcher))
            }
            if ($versions.Contains($id) -and $versions[$id] -cne $hash) { throw "SDK_VERSION_CONFLICT: $id" }
        }
        $version = "$Store/versions/$id"
        if (![IO.File]::Exists($current) -and [IO.File]::Exists($launcher)) { throw "SDK_LAUNCHER_CONFLICT: $launcher" }
        $sources[$id] = [IO.Path]::GetFullPath($Box)
        $launchers[$id] = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$Box/bin/engine"))
        Expand-Core "$Box/core.zip" $d $stageDir
        $sdk = "$stageDir/EngineSdk"
        $file = 'silk.net.shaderc.native.2.23.0.nupkg'
        $url = "https://api.nuget.org/v3-flatcontainer/silk.net.shaderc.native/2.23.0/$file"
        $dest = "$sdk/packages/$file"
        $shaderc = '50f67d5ebaefe97bd55f9b0eed4044f57c925675d55100d35a51718ccab948be'
        $local = if ($Downloads) { "$Downloads/$file" } else { "$version/EngineSdk/packages/$file" }
        if ([IO.File]::Exists($local) -and (Get-Sha $local) -ceq $shaderc) { [IO.File]::Copy($local,$dest) }
        else {
            Write-Host "shaderc 2.23.0 (21247781 B) $url"
            Invoke-WebRequest -Uri $url -OutFile $dest -MaximumRetryCount 1 -ConnectionTimeoutSeconds 20 -OperationTimeoutSeconds 180
        }
        if ([IO.FileInfo]::new($dest).Length -ne 21247781 -or
            (Get-Sha $dest) -cne $shaderc) {
            throw "SDK_SHADERC: replace $file from $url"
        }
        Assert-Core $sdk $d
        [IO.File]::Copy("$Box/distribution.json","$stageDir/distribution.json")
        if ($IsMacOS) { [IO.File]::SetUnixFileMode("$sdk/devices",[IO.UnixFileMode]493) }
        if ([IO.Directory]::Exists($version)) {
            if ($d.packs.addons -and [IO.Directory]::Exists("$version/EngineSdk/addons")) {
                $entries = @((Read-Record "$sdk/binary-sdk.json").files | Where-Object pack -CEQ addons)
                $valid = try { Assert-Inventory $entries @(Get-Payload "$version/EngineSdk/addons"); $true } catch { $false }
                if ($valid) {
                    foreach ($entry in $entries) {
                        $path = "addons/$($entry.path)"
                        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$sdk/$path"))
                        [IO.File]::Copy("$version/EngineSdk/$path","$sdk/$path")
                    }
                    Assert-Core $sdk $d
                } else { Write-Host 'Damaged addons removed during repair. Run engine restore --locked.' }
            }
            foreach ($target in $productTargets.Keys) {
                $product = $d.packs.$target
                if (!$product -or ![IO.Directory]::Exists((Get-ProductRoot $version $d $target))) { continue }
                $valid = try { Assert-ProductFiles $version $d $product; $true } catch { $false }
                if ($valid) {
                    foreach ($entry in $product.entries) {
                        $path = $entry.path
                        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$stageDir/$path"))
                        [IO.File]::Copy("$version/$path","$stageDir/$path")
                    }
                    Assert-ProductFiles $stageDir $d $product
                } else {
                    try { Install-ProductPack $stageDir $d $Box $null $target }
                    catch { Write-Host "Damaged $target component removed. $_" }
                }
            }
            # Installing the same version again repairs it: the checked copy
            # takes the place of a damaged one, which comes back if that fails.
            $damage = try { Assert-Inventory @(Get-Payload $stageDir) @(Get-Payload $version) 768MB } catch { $_.Exception.Message }
            if ($damage) {
                Write-Host "Replacing the damaged copy of ${id}: $damage"
                $old = "$Store/.damaged-$([guid]::NewGuid().ToString('N'))"
                [IO.Directory]::Move($version,$old)
                try { [IO.Directory]::Move($stageDir,$version) } catch { [IO.Directory]::Move($old,$version); throw }
                [IO.Directory]::Delete($old,$true)
            }
        } else { [IO.Directory]::Move($stageDir,$version) }
        $versions[$id] = $hash
        Set-CoreCurrent $Store ([ordered]@{host='osx-arm64';id=$id;dotnet=$Dotnet;pwsh=$Pwsh;versions=$versions
            launchers=$launchers;sources=$sources})
        Write-Host "Installed $id. Run: ""$launcher"" doctor"
        Write-Host ('Optional for this shell: export PATH="'+$Store+'/bin:$PATH"')
    } finally {
        $guard.Dispose()
        if ([IO.Directory]::Exists($stageDir)) { [IO.Directory]::Delete($stageDir,$true) }
    }
}
if ($MyInvocation.InvocationName -ne '.') {
    if (!$IsMacOS -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'Arm64' -or
        $PSVersionTable.PSVersion -lt [version]'7.5') { throw 'SDK_HOST: native Apple Silicon PowerShell 7.5+ required' }
    Install-Core $PSScriptRoot $Store $Dotnet "$PSHOME/pwsh" $Downloads $Expected
}
