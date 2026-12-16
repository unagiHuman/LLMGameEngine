# Shared by export and publication. Only replace files in newly created output
# trees. NTFS file hard links retain ordinary .NET probing, XML sidecars and
# template paths. Never link two independently installed components or versions.
. (Join-Path $PSScriptRoot '../binary-sdk/sdk-components.ps1')

function Join-SdkPayloadFiles([string]$Root,$Files,$Linked=@{}) {
    $first=@{}
    [long]$bytes=0
    foreach ($file in $Files) {
        $path=Join-Path $Root $file.path
        if (!$first.ContainsKey($file.sha256)) {
            $first[$file.sha256]=$path
            $bytes+=$file.bytes
        } elseif ($Linked[$path] -cne $file.sha256 -or $Linked[$first[$file.sha256]] -cne $file.sha256) {
            [IO.File]::Delete($path)
            $null=New-Item -ItemType HardLink -Path $path -Target $first[$file.sha256] -ErrorAction Stop
        }
    }
    return $bytes
}

function Get-SdkComponentFiles([string]$Directory) {
    foreach ($item in Get-ChildItem -LiteralPath $Directory -Recurse -File -Force) {
        [pscustomobject]@{path=[IO.Path]::GetRelativePath($Directory,$item.FullName)
            sha256=(Get-FileHash -LiteralPath $item.FullName).Hash;bytes=$item.Length}
    }
}

function Install-SdkComponent([string]$Directory,[string]$Store,$Pin) {
    $target=Join-Path $Store ($Pin.name+'-'+$Pin.sha256.Substring(0,16))
    $null=[IO.Directory]::CreateDirectory($Store)
    if ([IO.File]::GetAttributes($Store) -band [IO.FileAttributes]::ReparsePoint) { throw "SDK_COMPONENT_LINK: $Store" }
    if (![IO.Directory]::Exists($target)) {
        $pending=Join-Path $Store ('.pending-'+[Guid]::NewGuid().ToString('N'))
        try {
            Copy-Item -LiteralPath $Directory -Destination $pending -Recurse -Force
            $null=Join-SdkPayloadFiles $pending (Get-SdkComponentFiles $pending)
            $actual=Get-SdkComponentDigest $pending
            if ($actual.sha256 -cne $Pin.sha256 -or $actual.bytes -ne $Pin.bytes) { throw "SDK_COMPONENT_HASH: $pending" }
            try { [IO.Directory]::Move($pending,$target) }
            catch [IO.IOException] { if (![IO.Directory]::Exists($target)) { throw } }
        } finally {
            if ([IO.Directory]::Exists($pending)) { Remove-Item -LiteralPath $pending -Force -Recurse }
        }
    }
    $null=Confirm-SdkComponent $Store $Pin
}

function Split-SdkComponents([string]$Sdk,[string]$Work,[switch]$Browser) {
    $store=Get-SdkComponentStore $Sdk
    $web=Join-Path $Work 'web'
    $wasm=Join-Path $Work 'browser-wasm'
    $native=Join-Path $Work 'windows-native'
    $parts=if ($Browser) { $web,$wasm,$native } else { $native }
    foreach ($dir in $parts | Where-Object { $_ -ne $web }) { $null=[IO.Directory]::CreateDirectory((Join-Path $dir 'packages')) }
    if ($Browser) {
        # The logical assembly names in the search index remain stable. Verify
        # every runtime variant before substituting a single shared HintPath.
        $runtime='Engine.Gameplay.Browser.Runtime'
        $shared=Join-Path $Sdk 'lib/scene-window/coreclr'
        $null=[IO.Directory]::CreateDirectory((Join-Path $web 'lib'))
        foreach ($ext in 'dll','xml') {
            Copy-Item -LiteralPath (Join-Path $Sdk "lib/browser-host/coreclr/$runtime.$ext") -Destination (Join-Path $web 'lib')
        }
        foreach ($family in 'browser-host','browser-scene','browser-surface') {
            $directory=Join-Path $Sdk "lib/$family"
            foreach ($item in Get-ChildItem -LiteralPath $directory -Recurse -File) {
                $root=if ($item.BaseName -ceq $runtime) { Join-Path $web 'lib' } else { $shared }
                $peer=Join-Path $root $item.Name
                if ((Get-FileHash -LiteralPath $item.FullName).Hash -cne (Get-FileHash -LiteralPath $peer).Hash) {
                    throw "SDK_BROWSER_ASSEMBLY_MISMATCH: $item"
                }
            }
            Remove-Item -LiteralPath $directory -Recurse -Force
        }
        Move-Item -LiteralPath (Join-Path $Sdk 'web') -Destination $web
    }
    foreach ($item in Get-ChildItem -LiteralPath (Join-Path $Sdk 'packages') -File) {
        if ($item.Name -match '\.ilcompiler\.llvm\.') { if (!$Browser) { throw 'Unexpected Wasm package in Windows SDK.' }; $dest=$wasm }
        elseif ($item.Name -match '^microsoft\.windows\.sdk\.cpp\.|\.ilcompiler\.|\.runtime\.nativeaot\.') { $dest=$native }
        else { continue }
        Move-Item -LiteralPath $item.FullName -Destination (Join-Path $dest 'packages')
    }
    $props=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '../binary-sdk/components.props'))
    foreach ($dir in $parts) {
        $name=Split-Path $dir -Leaf
        $digest=Get-SdkComponentDigest $dir
        $pin=[ordered]@{name=$name;sha256=$digest.sha256;bytes=$digest.bytes}
        Install-SdkComponent $dir $store $pin
        $token=if ($dir -eq $web) { '@WEB@' } elseif ($dir -eq $wasm) { '@WASM@' } else { '@NATIVE@' }
        $props=$props.Replace($token,($name+'-'+$digest.sha256.Substring(0,16)))
        $pin
    }
    if (!$Browser) {
        [xml]$windows=$props
        foreach ($node in $windows.SelectNodes('//_SdkWeb | //_SdkWasm | //RestoreAdditionalProjectSources[contains(@Condition,"browser-wasm")] | //Exec[contains(@Command,"-Check web ") or contains(@Command,"-Check browser-wasm ")]')) {
            $null=$node.ParentNode.RemoveChild($node)
        }
        $props=$windows.OuterXml
    }
    Write-SdkText 'build/components.props' $props
}

function Assert-SdkSize([string]$Root,[long]$PayloadBytes,$Components) {
    $size=$PayloadBytes+([IO.FileInfo](Join-Path $Root 'binary-sdk.json')).Length
    Write-Host "SDK body: $size bytes (shared file data counted once)"
    foreach ($pin in $Components) { Write-Host "SDK component $($pin.name): $($pin.bytes) bytes, SHA-256 $($pin.sha256)" }
    if ($size -gt 460000000) { throw "SDK_SIZE_BUDGET: $size > 460000000 bytes" }
}
