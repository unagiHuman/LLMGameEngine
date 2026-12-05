function Get-SdkCommandWarnings([string]$Log, [long]$FromByte = 0) {
    if (![IO.File]::Exists($Log)) { return }
    $file = [IO.File]::Open($Log, 'Open', 'Read', 'ReadWrite,Delete')
    try {
        $file.Position = $FromByte
        $reader = [IO.StreamReader]::new($file)
        try {
            $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            while ($null -ne ($line = $reader.ReadLine())) {
                if ($line -match '(?i)^\s*(ERROR: )?(WARNING:|\[render warning\]|GAME_RENDER_WARNING |GAME_FIRST_FRAME_UNANSWERED:)|\bwarning\s+(?:[^\s:]+\s*)?:' -and
                    $seen.Add($line.Trim())) { $line.Trim() }
            }
        } finally { $reader.Dispose() }
    } finally { $file.Dispose() }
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
