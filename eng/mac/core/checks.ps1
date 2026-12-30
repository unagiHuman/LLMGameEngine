# Mutate only short-lived inputs. Never write into the running SDK or game.
function Test-CoreRejections($Box,$Store,$Game,$Work) {
    $current = Get-Sha "$Store/current.json"
    $source = Get-Sha "$Game/src/index.js"
    $d = Read-Record "$Box/distribution.json"
    $id = $d.id
    $sdk = "$Store/versions/$id/EngineSdk"
    $manifest = Read-Record "$Game/game-sdk-manifest.json"
    $passed = [Collections.Generic.List[string]]::new()
    function Reject($Name,$Code,$Action) {
        try { & $Action } catch {
            if ($_.Exception.Message -notlike "$Code*") { throw }
            $passed.Add($Name)
            return
        }
        throw "Accepted invalid input: $Name"
    }
    Reject host SDK_DISTRIBUTION { $other = Read-Record "$Box/distribution.json"; $other.host = 'win-x64'; Assert-Distribution $other $id }
    Reject version SDK_DISTRIBUTION { Assert-Distribution $d '20000101-000000-0000000' }
    Reject parent SDK_PATH { Assert-PathName 'a/../b' }
    Reject absolute SDK_PATH { Assert-PathName '/escape' }
    Reject collision SDK_INVENTORY {
        $one = @{path='a';sha256=$source;bytes=1}
        $two = @{path='A';sha256=$source;bytes=1}
        $null = Get-Inventory @($one,$two)
    }
    Reject unicode SDK_PATH {
        $one = @{path='é';sha256=$source;bytes=1}
        $two = @{path='é'.Normalize([Text.NormalizationForm]::FormD);sha256=$source;bytes=1}
        $null = Get-Inventory @($one,$two)
    }
    Reject differentGame SDK_GAME_BINDING { $manifest.binarySdk.binarySdkJsonSha256 = '0'*64; Assert-CoreGame $Game $sdk $manifest }
    Reject gameExists SDK_GAME_EXISTS { New-CoreGame $sdk Lake $Game }
    Reject wrongTarget SDK_MODULE_TARGET {
        $request = Read-Record "$Game/engine.modules.json"
        $request.targets = @('win-x64-dev')
        $null = Resolve-ModuleLock (Get-ModuleCatalog $sdk -MacCore) $request
    }
    $boxCopy = "$Work/rejected"
    [void][IO.Directory]::CreateDirectory("$boxCopy/bin")
    foreach ($f in $d.tools) { [IO.File]::Copy("$Box/$($f.path)","$boxCopy/$($f.path)") }
    [IO.File]::Copy("$Box/distribution.json","$boxCopy/distribution.json")
    $digest = Get-Sha "$boxCopy/distribution.json"
    $badInstall = { Install-Core $boxCopy $Store '' '' '' $digest }
    [IO.File]::WriteAllText("$boxCopy/core.zip",'corrupted')
    Reject archive SDK_ARCHIVE_HASH $badInstall
    [IO.File]::Delete("$boxCopy/bin/engine")
    Reject missing SDK_MISSING $badInstall
    $bytes = [IO.File]::ReadAllBytes("$Box/bin/engine")
    $bytes[0] = $bytes[0] -bxor 1
    [IO.File]::WriteAllBytes("$boxCopy/bin/engine",$bytes)
    Reject sameSize SDK_FILE $badInstall
    if ($current -cne (Get-Sha "$Store/current.json") -or $source -cne (Get-Sha "$Game/src/index.js")) { throw 'Failed install changed current or source' }
    Assert-Core $sdk $d
    Assert-CoreGame $Game $sdk (Read-Record "$Game/game-sdk-manifest.json")
    return $passed
}
