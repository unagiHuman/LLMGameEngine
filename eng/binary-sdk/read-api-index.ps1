# Full metadata consumers and find-api use the same ordered rows.
function Read-ApiShard([string]$Path) {
    if (![IO.File]::Exists($Path+'.br')) {
        return ,([IO.File]::ReadAllText($Path) | ConvertFrom-Json -NoEnumerate)
    }
    $file=[IO.File]::OpenRead($Path+'.br')
    try {
        $stream=[IO.Compression.BrotliStream]::new($file,[IO.Compression.CompressionMode]::Decompress)
        $reader=[IO.StreamReader]::new($stream)
        try { return ,($reader.ReadToEnd() | ConvertFrom-Json -NoEnumerate) }
        finally { $reader.Dispose() }
    } finally { $file.Dispose() }
}

function Read-ApiIndex([string]$SdkRoot) {
    $legacy=Join-Path $SdkRoot 'docs/api-index.json'
    if ([IO.File]::Exists($legacy)) { return Get-Content -Raw -LiteralPath $legacy | ConvertFrom-Json }
    $directory=Join-Path $SdkRoot 'docs/api-search'
    $lookup=Get-Content -Raw -LiteralPath (Join-Path $directory 'lookup.json') | ConvertFrom-Json
    if ($lookup.shardCount -ne 256) { throw 'Invalid API shard count.' }
    $rows=[Collections.Generic.List[object]]::new()
    for ($i=0; $i -lt $lookup.shardCount; $i++) {
        $rows.AddRange([object[]](Read-ApiShard (Join-Path $directory ('entries-{0:D3}.json' -f $i))))
    }
    [pscustomobject]@{schemaVersion=1;entries=$rows.ToArray();guides=$lookup.guides;templatePaths=$lookup.templatePaths}
}
