# The source factory is shared with stage 0. Only committed locks are
# accepted here. No initial restore or lock generation in the SDK path.
$physics = @('Engine.Js.Physics','Engine.Physics.SoftStep','Engine.Numerics.Deterministic')
function Invoke-CoreFactory {
    Invoke-Stage downloads @() {
        try { Test-Downloads "$out/downloads.txt" }
        catch {
            # Product-only downloads must not suppress the development checks.
            if ($result.downloads.Count -ne 19 -or @($result.downloads.Keys | Where-Object {
                $result.downloads[$_].status -ne 'passed' -and $_ -notmatch 'ilcompiler|nativeaot'
            }).Count) { throw }
            $stage.missingProductInputs = $_.Exception.Message
        }
    }
    Invoke-Stage molten @() { Expand-Library 'libMoltenVK.dylib' 'MoltenVK-macos.tar' }
    Invoke-Stage node @() { Expand-Library 'libnode.dylib' 'microsoft.javascript.libnode.osx-arm64.26.3.27.nupkg' }
    Invoke-Stage shaderc @() { Expand-Library 'libshaderc_shared.dylib' 'silk.net.shaderc.native.2.23.0.nupkg' }
    if ($IsMacOS) { Invoke-NativeChecks }
    Invoke-Stage dotnet @() {
        [IO.File]::Copy("$repo/global.json","$out/global.json")
        if ($IsMacOS) {
            Invoke-Logged tar @('-xzf',(Get-Verified 'dotnet-sdk-10.0.403-osx-arm64.tar.gz'),'-C',"$out/dotnet") sdk
        }
        Invoke-Logged $dotnet @('--version') version
        $stage.version = (Get-Content "$out/logs/version.log" -Raw).Trim()
        if ($stage.version -cne '10.0.403') { throw 'Requires .NET SDK 10.0.403' }
        Invoke-Logged $dotnet @('--info') dotnet
    }
    Invoke-Stage inputs @() {
        New-Factory
        foreach ($p in $physics) { Copy-Inputs "$repo/src/$p" "$factory/src/$p" }
    }
    Invoke-Stage scene @('dotnet','inputs') {
        Build-Libraries scene Scene ($scene + 'Scene') $scene @() "$PSScriptRoot/locks"
    }
    Invoke-Stage js @('scene') {
        Build-Libraries js Engine.Js.Physics ($js + $physics) ($js + $physics) @("-p:EngineSdkLibraries=$candidate/lib") "$PSScriptRoot/locks"
    }
}
