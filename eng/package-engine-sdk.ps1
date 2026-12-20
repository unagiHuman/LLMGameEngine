# Makes the external distribution package from a published engine SDK (J26, spec/engine-distribution-v1.md).
#   pwsh -NoProfile -File eng/package-engine-sdk.ps1 [-Sdk <EngineSdk>] [-OutputDirectory <dir>]
# Input: the SDK named by artifacts/engine-sdk/current.json (or -Sdk) and the components it pins.
# Output (nothing is uploaded): <out>/engine-sdk-<id>-windows-x64.zip, which holds install.bat, install.ps1, engine.cmd,
# engine.ps1, README.txt, distribution.json and engine-sdk-<id>.zip (the SDK; files the SDK keeps twice are stored once
# and listed in links.json), plus <out>/SHA256SUMS.txt and <out>/package-check.json.
# Before writing it checks that nothing unwanted is inside: the builder's local paths and user name, secret-like
# strings, GIF recordings, PDBs, DLSS / Streamline files and the excluded sample assets. Any hit stops it with a list.
param(
    [string]$Sdk,
    [string]$OutputDirectory,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

# ------------------------------------------------------------------ input
if (-not $Sdk) {
    $common = (& git -c safe.directory=* -C $taskRoot rev-parse --path-format=absolute --git-common-dir).Trim()
    $current = Join-Path (Split-Path -Parent $common) 'artifacts/engine-sdk/current.json'
    if (-not [IO.File]::Exists($current)) { throw "PACKAGE_NO_SDK: $current is missing; publish an SDK or pass -Sdk." }
    $Sdk = (Get-Content -LiteralPath $current -Raw | ConvertFrom-Json).sdk
}
$Sdk = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Sdk))
$manifestPath = Join-Path $Sdk 'binary-sdk.json'
if (-not [IO.File]::Exists($manifestPath)) { throw "PACKAGE_NO_SDK: $manifestPath is missing." }
$manifestText = [IO.File]::ReadAllText($manifestPath)
$manifest = $manifestText | ConvertFrom-Json -AsHashtable
if ($manifest.browser) { throw 'PACKAGE_BROWSER_SDK: package the default (non-browser) SDK; the browser parts are not part of the distribution.' }
$buildId = Split-Path -Leaf (Split-Path -Parent $Sdk)
if ($buildId -cnotmatch '^\d{8}-\d{6}-[0-9a-f]{7}$') { $buildId = 'local-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') }
$parent = Split-Path -Parent $Sdk
$store = if ((Split-Path -Leaf (Split-Path -Parent $parent)) -ceq 'builds') { Join-Path (Split-Path -Parent (Split-Path -Parent $parent)) 'components' } else { Join-Path $parent 'components' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskRoot 'artifacts/engine-package' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)

# ------------------------------------------------------------------ what goes in
# Sample assets left out of the package (THIRD-PARTY-NOTICES.md, docs/distribution.md): CesiumMan carries the Cesium
# logo, whose terms give no rights to use it beyond the model's own Guidelines, so the scene-skeletal template is not
# distributed. The rest of the SDK is unchanged.
$excludedPrefixes = @('templates/scene-skeletal/', 'build/profiles/scene-skeletal-v1.props')
$excludedProfiles = @('scene-skeletal-v1')
$excluded = [Collections.Generic.List[object]]::new()
$files = [Collections.Generic.List[object]]::new()
foreach ($entry in $manifest.files) {
    $path = [string]$entry.path
    if ($excludedPrefixes | Where-Object { $path.StartsWith($_, [StringComparison]::Ordinal) }) { $excluded.Add([ordered]@{ path = $path; bytes = $entry.bytes }); continue }
    $files.Add($entry)
}
$manifest.files = @($files)
$manifest.profiles = @($manifest.profiles | Where-Object { $_.templateId -cnotin $excludedProfiles })
$manifestBytes = [Text.UTF8Encoding]::new($false).GetBytes(($manifest | ConvertTo-Json -Depth 12))
$manifestSha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($manifestBytes)).ToLowerInvariant()

# Every file in the zip: (zip path, source path, sha256, bytes).
$items = [Collections.Generic.List[object]]::new()
foreach ($entry in $files) {
    $items.Add([pscustomobject]@{ Zip = 'EngineSdk/' + $entry.path; Source = Join-Path $Sdk $entry.path; Sha = [string]$entry.sha256; Bytes = [long]$entry.bytes })
}
$componentBytes = 0L
foreach ($pin in @($manifest.components)) {
    $dir = Join-Path $store ($pin.name + '-' + $pin.sha256.Substring(0, 16))
    if (-not [IO.Directory]::Exists($dir)) { throw "PACKAGE_COMPONENT_MISSING: $dir" }
    foreach ($file in [IO.Directory]::EnumerateFiles($dir, '*', [IO.SearchOption]::AllDirectories)) {
        $relative = [IO.Path]::GetRelativePath($store, $file).Replace('\', '/')
        $bytes = (Get-Item -LiteralPath $file).Length
        $componentBytes += $bytes
        $items.Add([pscustomobject]@{ Zip = 'components/' + $relative; Source = $file; Sha = $null; Bytes = $bytes })
    }
}

# ------------------------------------------------------------------ checks
$problems = [Collections.Generic.List[string]]::new()
$profile = [Environment]::GetFolderPath('UserProfile')
$userName = Split-Path -Leaf $profile
# Each pattern starts with a literal, so .NET finds candidates with a vectorized search; the UTF-16 forms are matched
# on the same one-byte-per-char text (no copy per file).
function ConvertTo-Utf16Pattern([string]$Literal) { return (($Literal.ToCharArray() | ForEach-Object { [regex]::Escape([string]$_) + '\x00' }) -join '') }
$sep = '[\\/]'
$localPatterns = @(
    "(?i):$sep{1,2}users$sep{1,2}[^\\/\x00`"<>|]{1,64}$sep",
    "(?i):\x00$sep\x00(?:$sep\x00)?u\x00s\x00e\x00r\x00s\x00$sep\x00",
    ('(?i)' + [regex]::Escape($userName) + $sep),
    ('(?i)' + (ConvertTo-Utf16Pattern $userName) + $sep + '\x00')
) | ForEach-Object { [regex]::new($_, [Text.RegularExpressions.RegexOptions]::Compiled) }
$secretPatterns = @(
    'PRIVATE KEY-----', 'ghp_[A-Za-z0-9]{36}', 'github_pat_[A-Za-z0-9_]{40,}', 'sk-ant-[A-Za-z0-9_-]{20,}', 'sk-proj-[A-Za-z0-9_-]{20,}',
    'sk_live_[A-Za-z0-9]{24,}', 'AKIA[0-9A-Z]{16}', 'xox[abprs]-[0-9]{6,}-[A-Za-z0-9-]{10,}', 'AIza[0-9A-Za-z_-]{35}'
) | ForEach-Object { [regex]::new($_, [Text.RegularExpressions.RegexOptions]::Compiled) }
$namePatterns = @('(?i)\.gif$', '(?i)\.pdb$', '(?i)nvngx', '(?i)dlss', '(?i)(^|/)sl\.[a-z_]+\.dll$', '(?i)streamline', '(?i)\.(pfx|snk|p12|key)$', '(?i)(^|/)\.env$', '(?i)(^|/)CesiumMan')
$latin1 = [Text.Encoding]::Latin1
$scanned = 0L
foreach ($item in $items) {
    foreach ($pattern in $namePatterns) { if ($item.Zip -match $pattern) { $problems.Add("file name: $($item.Zip)") } }
    # .nupkg components are compressed: their file list is checked by name above; their contents come from nuget.org.
    if ($item.Zip -like '*.nupkg') { continue }
    $data = [IO.File]::ReadAllBytes($item.Source)
    $scanned += $data.Length
    $text = $latin1.GetString($data)
    foreach ($pattern in $localPatterns) {
        $m = $pattern.Match($text)
        if ($m.Success) { $problems.Add("local path in $($item.Zip): $($m.Value.Replace([string][char]0, ''))"); break }
    }
    foreach ($pattern in $secretPatterns) {
        $m = $pattern.Match($text)
        if ($m.Success) { $problems.Add("secret-like text in $($item.Zip): $($m.Value.Substring(0, [Math]::Min(12, $m.Value.Length)))...") }
    }
}
$problems = @($problems | Select-Object -Unique)
$check = [ordered]@{
    sdk = $buildId; files = $items.Count; scannedBytes = $scanned; excluded = @($excluded); excludedProfiles = $excludedProfiles
    problems = $problems
}
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'package-check.json'), ($check | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
if ($problems.Count) {
    $problems | Select-Object -First 40 | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    throw "PACKAGE_CHECK_FAILED: $($problems.Count) problem(s); the list is in $(Join-Path $OutputDirectory 'package-check.json'). Nothing was packaged."
}
Write-Host "Check: $($items.Count) files, $([Math]::Round($scanned / 1MB)) MB scanned, nothing unwanted; $($excluded.Count) sample files left out."
if ($CheckOnly) { return }

# ------------------------------------------------------------------ the SDK zip (identical files stored once)
$name = "engine-sdk-$buildId"
$stage = Join-Path $OutputDirectory $name
if ([IO.Directory]::Exists($stage)) { [IO.Directory]::Delete($stage, $true) }
[IO.Directory]::CreateDirectory($stage) | Out-Null
$inner = Join-Path $stage "$name.zip"
$links = [Collections.Generic.List[object]]::new()
$seen = @{}
$unpacked = 0L
$longest = 0
$zip = [IO.Compression.ZipFile]::Open($inner, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in $items) {
        $installedPath = "builds\$buildId\" + $item.Zip.Replace('/', '\')
        if ($item.Zip.StartsWith('components/')) { $installedPath = $item.Zip.Replace('/', '\') }
        $longest = [Math]::Max($longest, $installedPath.Length)
        $unpacked += $item.Bytes
        if ($item.Zip -ceq 'EngineSdk/binary-sdk.json') {
            $e = $zip.CreateEntry($item.Zip, [IO.Compression.CompressionLevel]::Optimal)
            $s = $e.Open(); try { $s.Write($manifestBytes, 0, $manifestBytes.Length) } finally { $s.Dispose() }
            continue
        }
        $sha = $item.Sha
        if (-not $sha) { $sha = (Get-FileHash -LiteralPath $item.Source -Algorithm SHA256).Hash.ToLowerInvariant() }
        if ($seen.ContainsKey($sha)) { $links.Add([ordered]@{ path = $item.Zip; target = $seen[$sha] }); continue }
        $seen[$sha] = $item.Zip
        $level = if ($item.Zip -match '(?i)\.(nupkg|zip|png|jpg|glb|ktx2)$') { [IO.Compression.CompressionLevel]::NoCompression } else { [IO.Compression.CompressionLevel]::Optimal }
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $item.Source, $item.Zip, $level)
    }
    $e = $zip.CreateEntry('links.json')
    $s = $e.Open(); try { $b = [Text.UTF8Encoding]::new($false).GetBytes((@{ links = @($links) } | ConvertTo-Json -Depth 4)); $s.Write($b, 0, $b.Length) } finally { $s.Dispose() }
} finally { $zip.Dispose() }
$innerSha = (Get-FileHash -LiteralPath $inner -Algorithm SHA256).Hash.ToLowerInvariant()
$innerBytes = (Get-Item -LiteralPath $inner).Length

# ------------------------------------------------------------------ installer files and the outer zip
foreach ($file in 'install.bat', 'install.ps1', 'engine.cmd', 'engine.ps1') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot "distribution/$file") -Destination (Join-Path $stage $file) }
$distribution = [ordered]@{
    schemaVersion = 1; id = $buildId; sourceRevision = $manifest.sourceRevision; dotnetSdk = $manifest.sdkVersion
    binarySdkJsonSha256 = $manifestSha; package = "$name.zip"; packageSha256 = $innerSha; packageBytes = $innerBytes
    unpackedBytes = $unpacked; files = $items.Count; storedOnce = $links.Count; longestInstalledPath = $longest
    excluded = @($excluded | ForEach-Object { $_.path }); excludedProfiles = $excludedProfiles
}
[IO.File]::WriteAllText((Join-Path $stage 'distribution.json'), ($distribution | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
$readme = @"
Engine SDK $buildId for Windows x64

1. Unpack this whole folder (for example to your Downloads folder).
2. Double-click install.bat, or run it from a terminal. It checks this PC, offers to install what is missing
   (PowerShell 7, .NET SDK $($manifest.sdkVersion); Visual Studio C++ tools only for native products with -NativeAot),
   unpacks the SDK to C:\EngineSdk, adds the 'engine' command and builds a small test game.
   install.bat -WhatIf only checks and lists what it would install. install.bat -Uninstall removes the SDK.
3. In a new terminal:  engine new js-three MyGame C:\games\MyGame   then   cd C:\games\MyGame   and   engine dev

The files are not signed: Windows may warn before running install.bat (More info > Run anyway).
Licenses: EngineSdk\THIRD-PARTY-NOTICES.md inside $name.zip; games get THIRD-PARTY-NOTICES.txt beside the exe.
"@
[IO.File]::WriteAllText((Join-Path $stage 'README.txt'), $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"), [Text.UTF8Encoding]::new($false))
$outer = Join-Path $OutputDirectory "$name-windows-x64.zip"
if ([IO.File]::Exists($outer)) { [IO.File]::Delete($outer) }
$zip = [IO.Compression.ZipFile]::Open($outer, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in [IO.Directory]::GetFiles($stage)) {
        $level = if ($file -like '*.zip') { [IO.Compression.CompressionLevel]::NoCompression } else { [IO.Compression.CompressionLevel]::Optimal }
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file, "$name/" + [IO.Path]::GetFileName($file), $level)
    }
} finally { $zip.Dispose() }
$outerSha = (Get-FileHash -LiteralPath $outer -Algorithm SHA256).Hash.ToLowerInvariant()
$sums = @("$outerSha  $([IO.Path]::GetFileName($outer))", "$innerSha  $name/$name.zip")
foreach ($file in 'install.bat', 'install.ps1', 'engine.cmd', 'engine.ps1', 'distribution.json') { $sums += "$((Get-FileHash -LiteralPath (Join-Path $stage $file) -Algorithm SHA256).Hash.ToLowerInvariant())  $name/$file" }
[IO.File]::WriteAllLines((Join-Path $OutputDirectory 'SHA256SUMS.txt'), $sums)
$summary = [ordered]@{
    package = $outer; packageBytes = (Get-Item -LiteralPath $outer).Length; sha256 = $outerSha
    sdkZipBytes = $innerBytes; unpackedBytes = $unpacked; files = $items.Count; storedOnce = $links.Count
    sdkApparentBytes = ($items | Where-Object { $_.Zip.StartsWith('EngineSdk/') } | Measure-Object Bytes -Sum).Sum; componentBytes = $componentBytes
    longestInstalledPath = $longest; folder = $stage
}
$summary | ConvertTo-Json | Write-Output
