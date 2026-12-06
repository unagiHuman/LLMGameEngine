function Get-SdkCommandLogLines([string]$Log, [long]$FromByte = 0) {
    if (![IO.File]::Exists($Log)) { return }
    $file = [IO.File]::Open($Log, 'Open', 'Read', 'ReadWrite,Delete')
    try {
        $file.Position = $FromByte
        $reader = [IO.StreamReader]::new($file)
        try {
            while ($null -ne ($line = $reader.ReadLine())) { $line }
        } finally { $reader.Dispose() }
    } finally { $file.Dispose() }
}
function Get-SdkCommandWarnings([string]$Log, [long]$FromByte = 0) {
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    Get-SdkCommandLogLines $Log $FromByte | Where-Object {
        !$_.StartsWith('GAME_DEV_RESULT ') -and
        $_ -match '(?i)^\s*(ERROR: )?(WARNING:|\[render warning\]|GAME_RENDER_WARNING |GAME_FIRST_FRAME_UNANSWERED:)|\bwarning\s+(?:[^\s:]+\s*)?:' -and
        $seen.Add($_.Trim())
    } | ForEach-Object { $_.Trim() }
}

function Write-SdkCommandSummary([string]$Log, [Diagnostics.Stopwatch]$Clock, [switch]$Detailed) {
    if ($Detailed) {
        Get-Content -LiteralPath $Log | ForEach-Object { Write-Host $_ }
        return
    }
    $warnings = @(Get-SdkCommandWarnings $Log)
    $seconds = $Clock.Elapsed.TotalSeconds.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
    $label = if ($warnings.Count -eq 1) { 'warning' } else { 'warnings' }
    Write-Host "Succeeded in ${seconds}s ($($warnings.Count) $label). Log: $Log"
    $warnings | Select-Object -First 8 | ForEach-Object { Write-Host $_ }
}
