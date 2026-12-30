param([string]$Store,[string]$Dotnet,[string]$Downloads,[string]$Expected)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/verify.ps1"
function Install-Core($Box,$Store,$Dotnet,$Pwsh,$Downloads,$Expected) {
    $hash = Get-Sha "$Box/distribution.json"
    if ($hash -cne $Expected) { throw 'SDK_DISTRIBUTION_HASH: unpack the original archive again.' }
    $d = Read-Record "$Box/distribution.json"
    $id = $d.id
    Assert-Distribution $d $id
    Assert-Inventory $d.tools @(Get-Payload $Box | Where-Object { $_.path -cnotin 'distribution.json','core.zip','install.sh' })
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
        if ([IO.File]::Exists($current)) {
            $old = Read-Record $current
            if ($old.host -cne 'osx-arm64' -or !$old.versions.Contains($old.id)) { throw 'SDK_STORE_HOST' }
            $versions = $old.versions
            if ($versions.Contains($id) -and $versions[$id] -cne $hash) { throw "SDK_VERSION_CONFLICT: $id" }
        }
        $version = "$Store/versions/$id"
        $launcher = "$Store/bin/engine"
        if ([IO.File]::Exists($launcher)) {
            Assert-Plain $launcher
            if ((Get-Sha $launcher) -cne (Get-Sha "$Box/bin/engine")) { throw "SDK_LAUNCHER_CONFLICT: $launcher" }
        }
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
            # Installing the same version again repairs it: the checked copy
            # takes the place of a damaged one, which comes back if that fails.
            $damage = try { Assert-Inventory @(Get-Payload $stageDir) @(Get-Payload $version) } catch { $_.Exception.Message }
            if ($damage) {
                Write-Host "Replacing the damaged copy of ${id}: $damage"
                $old = "$Store/.damaged-$([guid]::NewGuid().ToString('N'))"
                [IO.Directory]::Move($version,$old)
                try { [IO.Directory]::Move($stageDir,$version) } catch { [IO.Directory]::Move($old,$version); throw }
                [IO.Directory]::Delete($old,$true)
            }
        } else { [IO.Directory]::Move($stageDir,$version) }
        if (![IO.File]::Exists($launcher)) {
            $newLauncher = "$launcher.$([guid]::NewGuid().ToString('N'))"
            [IO.File]::Copy("$Box/bin/engine",$newLauncher)
            if ($IsMacOS) { [IO.File]::SetUnixFileMode($newLauncher,[IO.UnixFileMode]493) }
            [IO.File]::Move($newLauncher,$launcher)
        }
        $versions[$id] = $hash
        Save-Json $current ([ordered]@{host='osx-arm64';id=$id;dotnet=$Dotnet;pwsh=$Pwsh;versions=$versions})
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
