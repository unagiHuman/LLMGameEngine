# Shared product identity for distribution validation. No path or file is omitted.
function Get-DistributionProductIdentity([string]$ProductDirectory) {
    $root=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory))
    if(-not [IO.Directory]::Exists($root)){throw 'DISTRIBUTION_PRODUCT_REQUIRED'}
    for($p=$root;$p;$p=[IO.Path]::GetDirectoryName($p)){if(([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'DISTRIBUTION_PRODUCT_LINK'}}
    $pending=[Collections.Generic.Queue[string]]::new();$pending.Enqueue($root)
    $files=[Collections.Generic.List[object]]::new();$names=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    while($pending.Count){
        $directory=$pending.Dequeue()
        foreach($entry in [IO.Directory]::EnumerateFileSystemEntries($directory)){
            $attributes=[IO.File]::GetAttributes($entry)
            if(($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'DISTRIBUTION_PRODUCT_LINK'}
            $relative=[IO.Path]::GetRelativePath($root,$entry).Replace('\','/')
            if($relative -match '[\x00-\x1f]' -or -not $names.Add($relative)){throw 'DISTRIBUTION_PRODUCT_PATH'}
            if(($attributes -band [IO.FileAttributes]::Directory) -ne 0){$pending.Enqueue($entry);continue}
            $info=[IO.FileInfo]::new($entry)
            $files.Add([pscustomobject][ordered]@{path=$relative;bytes=$info.Length;sha256=(Get-FileHash -LiteralPath $entry -Algorithm SHA256).Hash.ToLowerInvariant()})
        }
    }
    if($files.Count -eq 0){throw 'DISTRIBUTION_PRODUCT_REQUIRED: product contains no files'}
    $paths=[string[]]@($files | ForEach-Object path);[Array]::Sort($paths,[StringComparer]::Ordinal)
    $byPath=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach($entry in $files){$byPath.Add($entry.path,$entry)}
    $ordered=@(foreach($path in $paths){$byPath[$path]})
    # JSON escapes names unambiguously and includes path, length, and bytes digest.
    $canonical=ConvertTo-Json -InputObject $ordered -Depth 4 -Compress
    $digest=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($canonical)))
    [pscustomobject][ordered]@{algorithm='sha256-tree-v1';sha256=$digest;files=$ordered}
}
function Assert-DistributionProductIdentity([string]$ProductDirectory,[string]$Expected) {
    if($Expected -cnotmatch '^[0-9a-f]{64}$'){throw 'DISTRIBUTION_RECEIPT_PRODUCT: invalid product hash'}
    $actual=Get-DistributionProductIdentity $ProductDirectory
    if($actual.sha256 -cne $Expected){throw 'DISTRIBUTION_RECEIPT_PRODUCT: product hash differs from validated product'}
    return $actual
}

# Unreadable inputs disable reuse and never grant it.
function Get-FullValidationKey([string]$Product,[string]$Adapter) {
    try {
        $adapterPath=[IO.Path]::GetFullPath($Adapter)
        $sdkHash=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk.json') -Algorithm SHA256).Hash.ToLowerInvariant()
        $adapterHash=(Get-FileHash -LiteralPath $adapterPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $standard=$adapterPath -ieq [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'standard-release-full.ps1'))
        if($standard){$folderHash=$sdkHash}else{
            $root=[IO.Path]::GetDirectoryName($adapterPath);$pending=[Collections.Generic.Queue[string]]::new();$pending.Enqueue($root)
            $files=[Collections.Generic.List[object]]::new();$total=0L
            while($pending.Count){foreach($entry in [IO.Directory]::EnumerateFileSystemEntries($pending.Dequeue())){
                $attr=[IO.File]::GetAttributes($entry);if($attr -band [IO.FileAttributes]::ReparsePoint){throw 'adapter folder contains a link'}
                if($attr -band [IO.FileAttributes]::Directory){$pending.Enqueue($entry);continue}
                $info=[IO.FileInfo]::new($entry);$total+=$info.Length;if($total -gt 64MB){throw 'adapter folder exceeds 64 MiB'}
                $files.Add([pscustomobject][ordered]@{path=[IO.Path]::GetRelativePath($root,$entry).Replace('\','/');bytes=$info.Length;sha256=(Get-FileHash -LiteralPath $entry -Algorithm SHA256).Hash.ToLowerInvariant()})
            }}
            $paths=[string[]]@($files|ForEach-Object path);[Array]::Sort($paths,[StringComparer]::Ordinal)
            $byPath=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal);foreach($f in $files){$byPath.Add($f.path,$f)}
            $json=ConvertTo-Json -InputObject @($paths|ForEach-Object {$byPath[$_]}) -Depth 4 -Compress
            $folderHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($json)))
        }
        $inputs=[ordered]@{declaration=$null;hook=$null;input=$null}
        if($standard){
            if(-not $env:ENGINE_STANDARD_RELEASE_CONTEXT){throw 'standard context unavailable'}
            $context=Get-Content -LiteralPath $env:ENGINE_STANDARD_RELEASE_CONTEXT -Raw|ConvertFrom-Json
            foreach($item in @(@('declaration','declarationPath','declarationSha256'),@('hook','hook','hookSha256'),@('input','inputPath','inputSha256'))){
                $path=$context.($item[1]);$expected=$context.($item[2]);if($path){$actual=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant();if($actual -cne $expected){throw "standard $($item[0]) changed"};$inputs[$item[0]]=$actual}elseif($expected){throw "standard $($item[0]) missing"}
            }
        }
        $devices=@(Get-CimInstance Win32_VideoController -ErrorAction Stop | ForEach-Object {
            if(-not $_.Name -or -not $_.DriverVersion -or -not $_.PNPDeviceID){throw 'GPU identity incomplete'}
            [pscustomobject][ordered]@{name=[string]$_.Name;driverVersion=[string]$_.DriverVersion;pnpDeviceId=[string]$_.PNPDeviceID}
        } | Sort-Object -Property name,driverVersion,pnpDeviceId -CaseSensitive)
        if($devices.Count -eq 0){throw 'GPU identity unavailable'}
        return [pscustomobject][ordered]@{schemaVersion=1;product=(Get-DistributionProductIdentity $Product).sha256;adapter=$adapterHash;adapterFolder=$folderHash;standardInputs=$inputs;sdk=$sdkHash;gpu=$devices}
    }catch {Write-Host ('DISTRIBUTION_FULL_CHECK_NOT_REUSED: '+$_.Exception.Message);return $null}
}
function Test-FullValidationReceipt([string]$Path,[object]$Key) {
    if(-not $Key){return $false}
    try{$receipt=Get-Content -LiteralPath $Path -Raw -ErrorAction Stop|ConvertFrom-Json -ErrorAction Stop}catch{Write-Host 'DISTRIBUTION_FULL_CHECK_NOT_REUSED: receipt unreadable';return $false}
    if($receipt.receiptKind -cne 'full-validation-receipt' -or $receipt.status -cne 'passed' -or $null -eq $receipt.key){Write-Host 'DISTRIBUTION_FULL_CHECK_NOT_REUSED: receipt status or kind';return $false}
    foreach($name in @('schemaVersion','product','adapter','adapterFolder','standardInputs','sdk','gpu')){
        $a=ConvertTo-Json -InputObject $Key.$name -Depth 10 -Compress;$b=ConvertTo-Json -InputObject $receipt.key.$name -Depth 10 -Compress
        if($a -cne $b){Write-Host ("DISTRIBUTION_FULL_CHECK_NOT_REUSED: $name differs");return $false}
    }
    return $true
}
