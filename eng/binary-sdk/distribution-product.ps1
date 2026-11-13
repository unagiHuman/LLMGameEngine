# Shared product identity for distribution validation. No path or file is omitted.
function Get-DistributionProductIdentity([string]$ProductDirectory) {
    $root=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ProductDirectory))
    if(-not [IO.Directory]::Exists($root)){throw 'DISTRIBUTION_PRODUCT_REQUIRED'}
    if(([IO.File]::GetAttributes($root) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'DISTRIBUTION_PRODUCT_LINK'}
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
