# Makes the external distribution package from a published engine SDK (J26, spec/engine-distribution-v1.md).
#   pwsh -NoProfile -File eng/package-engine-sdk.ps1 [-Sdk <EngineSdk>] [-OutputDirectory <dir>] [-AllInOne | -AndroidRuntime <dir>]
# Modular SDK: core plus addons, csharp, windows-native and (with -Browser export) csharp-web.
# -AllInOne retains the previous non-browser v1 format.
# Input: the SDK named by artifacts/engine-sdk/current.json (or -Sdk) and the components it pins.
# Output (nothing is uploaded): <out>/engine-sdk-<id>-windows-x64.zip, which holds install.bat, install.ps1, engine.cmd,
# engine.ps1, README.txt, distribution.json and engine-sdk-<id>.zip (the SDK; files the SDK keeps twice are stored once
# and listed in links.json), plus <out>/SHA256SUMS.txt and <out>/package-check.json.
# Before writing it checks that nothing unwanted is inside: the builder's local paths and user name, secret-like
# strings, GIF recordings, PDBs, DLSS / Streamline files and the excluded sample assets. Any hit stops it with a list.
param(
    [string]$Sdk,
    [string]$OutputDirectory,
    [switch]$AllInOne,
    [switch]$CheckOnly,
    [ValidateNotNullOrEmpty()][string]$AndroidRuntime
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
    if ($path -match '^(platforms[\\/])?android(-arm64)?[\\/]' -or $entry.pack -eq 'android-arm64') {
        throw 'PACKAGE_ANDROID_SDK: use a plain SDK export and supply the device files separately via -AndroidRuntime.'
    }
    if ($excludedPrefixes | Where-Object { $path.StartsWith($_, [StringComparison]::Ordinal) }) { $excluded.Add([ordered]@{ path = $path; bytes = $entry.bytes }); continue }
    $files.Add($entry)
}
$manifest.files = @($files)
$manifest.profiles = @($manifest.profiles | Where-Object { $_.templateId -cnotin $excludedProfiles })
# v1 SDK exports and -AllInOne retain their original reader and layout.
$modular = !$AllInOne -and (Test-Path -LiteralPath (Join-Path $Sdk 'game-modules.ps1'))
if ($AndroidRuntime -and !$modular) { throw 'PACKAGE_ANDROID_SDK: -AndroidRuntime requires a split v2 package.' }
if ($manifest.browser -and !$modular) { throw 'PACKAGE_BROWSER_SDK: use a modular export for separate C# Web delivery.' }
$generated = @{}
$androidSources = @{}
if ($modular) {
    $catalogArgs = @('--catalog', $Sdk)
    if ($AndroidRuntime) {
        $AndroidRuntime = [IO.Path]::GetFullPath($AndroidRuntime)
        $catalogArgs += $AndroidRuntime
    }
    $map = & node (Join-Path $PSScriptRoot 'modules/check.cjs') @catalogArgs | ConvertFrom-Json -AsHashtable
    if ($LASTEXITCODE -ne 0 -or !$map.addons) { throw 'PACKAGE_MODULE_CATALOG' }
    $manifest.schemaVersion = 2
    $manifest.contract = 'engine-binary-sdk-v2'
    $catalog = [ordered]@{schemaVersion=1;id=$buildId;addons=$map.addons}
    if ($AndroidRuntime) {
        if (!$map.android.node -or !$map.android.registration -or !$map.androidFiles.Count) { throw 'PACKAGE_ANDROID_SDK: missing catalog' }
        $catalog.android = $map.android
        foreach ($entry in $map.androidFiles) {
            if ($map.files[$entry.path] -cne 'android-arm64') { throw "PACKAGE_ANDROID_OWNER: $($entry.path)" }
            $name = $entry.path.Substring('platforms/android-arm64/'.Length)
            $androidSources[$entry.path] = if ($name.StartsWith('runtime/')) {
                Join-Path $AndroidRuntime $name.Substring('runtime/'.Length)
            } else { Join-Path $PSScriptRoot "binary-sdk/android/$name" }
            $files.Add($entry)
        }
    }
    foreach ($file in $files) {
        $pack = $map.files[$file.path]
        if ($pack -cne 'core') { $file.pack = $pack }
    }
    $data = [Text.Encoding]::UTF8.GetBytes(($catalog | ConvertTo-Json -Depth 8))
    $generated['EngineSdk/modules.json'] = $data
    $files.Add([ordered]@{path='modules.json';bytes=$data.Length;sha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($data))})
    $manifest.files = @($files)
}
$manifestBytes = [Text.UTF8Encoding]::new($false).GetBytes(($manifest | ConvertTo-Json -Depth 12))
if ($AndroidRuntime -and ($manifestBytes.Length -gt 1MB -or $files.Count -gt 4096 -or ($files | Measure-Object bytes -Sum).Sum -gt 2GB)) {
    throw 'PACKAGE_ANDROID_SDK: combined inventory exceeds the binary SDK reader bounds.'
}
$manifestSha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($manifestBytes)).ToLowerInvariant()

$generated['EngineSdk/binary-sdk.json'] = $manifestBytes
# Every file in the zip: (zip path, source path, sha256, bytes). The manifest does not list itself; it goes in rewritten.
$items = [Collections.Generic.List[object]]::new()
$items.Add([pscustomobject]@{ Zip = 'EngineSdk/binary-sdk.json'; Source = $manifestPath; Sha = $manifestSha; Bytes = [long]$manifestBytes.Length })
foreach ($entry in $files) {
    $source = if ($entry.pack -ceq 'android-arm64') { $androidSources[$entry.path] } else { Join-Path $Sdk $entry.path }
    $items.Add([pscustomobject]@{ Zip = 'EngineSdk/' + $entry.path; Source = $source; Sha = [string]$entry.sha256; Pack = $entry.pack; Bytes = [long]$entry.bytes })
}
$componentBytes = 0L
. (Join-Path $PSScriptRoot 'binary-sdk/sdk-components.ps1')
if (@($manifest.components | Where-Object name -CEQ windows-native).Count -ne 1) { throw 'PACKAGE_COMPONENT_PIN: expected windows-native.' }
foreach ($pin in @($manifest.components)) {
    $groupName = if ($pin.name -cne 'windows-native') { 'csharp-web' }
    $dir = Confirm-SdkComponent $store $pin
    foreach ($file in [IO.Directory]::EnumerateFiles($dir, '*', [IO.SearchOption]::AllDirectories)) {
        $relative = [IO.Path]::GetRelativePath($store, $file).Replace('\', '/')
        $bytes = (Get-Item -LiteralPath $file).Length
        if (!$groupName) { $componentBytes += $bytes }
        $items.Add([pscustomobject]@{ Zip = 'components/' + $relative; Pack = $groupName; Source = $file; Sha = $null; Bytes = $bytes })
    }
}

# ------------------------------------------------------------------ checks
$clock = [Diagnostics.Stopwatch]::StartNew()
$problems = [Collections.Generic.List[string]]::new()
$profile = [Environment]::GetFolderPath('UserProfile')
$userName = Split-Path -Leaf $profile
# The byte search runs in C#: a lower-cased copy of each file is searched for the literal parts (one byte per char and
# UTF-16), and a regular expression confirms a candidate only around it. PowerShell string matching took 13 minutes.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
public static class PackageScan {
    static byte[][] Forms(string literal) {
        var one = Encoding.Latin1.GetBytes(literal.ToLowerInvariant());
        var two = new byte[one.Length * 2];
        for (int i = 0; i < one.Length; i++) two[i * 2] = one[i];
        return new[] { one, two };
    }
    // Literal needles (lower case) -> the expression that confirms a hit around them (on the original bytes).
    public static List<string> Scan(byte[] data, string[] needles, Regex[] confirm, int limit) {
        var lower = new byte[data.Length];
        for (int i = 0; i < data.Length; i++) { byte b = data[i]; lower[i] = (b >= 65 && b <= 90) ? (byte)(b + 32) : b; }
        var found = new List<string>();
        var span = new ReadOnlySpan<byte>(lower);
        for (int n = 0; n < needles.Length && found.Count < limit; n++) {
            foreach (var form in Forms(needles[n])) {
                int from = 0;
                while (from < span.Length) {
                    int at = span.Slice(from).IndexOf(form);
                    if (at < 0) break;
                    at += from;
                    int a = Math.Max(0, at - 160), b = Math.Min(data.Length, at + form.Length + 320);
                    string window = Encoding.Latin1.GetString(data, a, b - a);
                    if (form.Length != needles[n].Length) window = window.Replace("\0", "");
                    var m = confirm[n].Match(window);
                    if (m.Success) { found.Add(m.Value); break; }
                    from = at + 1;
                }
                if (found.Count >= limit) break;
            }
        }
        return found;
    }
}
'@
$options = [Text.RegularExpressions.RegexOptions]::IgnoreCase -bor [Text.RegularExpressions.RegexOptions]::CultureInvariant
$sep = '[\\/]'
# kind, needle (literal, any case), confirming expression
$rules = @(
    @('local path', ':\users\', ":$sep{1,2}users$sep{1,2}[^\\/`"<>|\r\n]{1,64}$sep"),
    @('local path', ':/users/', ":$sep{1,2}users$sep{1,2}[^\\/`"<>|\r\n]{1,64}$sep"),
    @('local path', ':\\users\\', ":$sep{1,2}users$sep{1,2}[^\\/`"<>|\r\n]{1,64}$sep"),
    @('local path', "$userName\", ([regex]::Escape($userName) + $sep)),
    @('local path', "$userName/", ([regex]::Escape($userName) + $sep)),
    @('secret-like text', 'private key-----', '-----BEGIN [A-Z ]*PRIVATE KEY-----'),
    @('secret-like text', 'ghp_', 'ghp_[A-Za-z0-9]{36}'),
    @('secret-like text', 'github_pat_', 'github_pat_[A-Za-z0-9_]{40,}'),
    @('secret-like text', 'sk-ant-', 'sk-ant-[A-Za-z0-9_-]{20,}'),
    @('secret-like text', 'sk-proj-', 'sk-proj-[A-Za-z0-9_-]{20,}'),
    @('secret-like text', 'sk_live_', 'sk_live_[A-Za-z0-9]{24,}'),
    @('secret-like text', 'akia', '(?-i:AKIA[0-9A-Z]{16})'),
    @('secret-like text', 'xox', '(?-i:xox[abprs]-[0-9]{6,}-[A-Za-z0-9-]{10,})'),
    @('secret-like text', 'aiza', '(?-i:AIza[0-9A-Za-z_-]{35})')
)
$needles = [string[]]@($rules | ForEach-Object { $_[1] })
$confirm = [Text.RegularExpressions.Regex[]]@($rules | ForEach-Object { [regex]::new($_[2], $options) })
$namePatterns = @('(?i)\.gif$', '(?i)\.pdb$', '(?i)nvngx', '(?i)dlss', '(?i)(^|/)sl\.[a-z_]+\.dll$', '(?i)streamline', '(?i)\.(pfx|snk|p12|key)$', '(?i)(^|/)\.env$', '(?i)(^|/)CesiumMan')
$scanned = 0L
foreach ($item in $items) {
    foreach ($pattern in $namePatterns) { if ($item.Zip -match $pattern) { $problems.Add("file name: $($item.Zip)") } }
    # .nupkg components are compressed: their file list is checked by name above; their contents come from nuget.org.
    if ($item.Sha -and !$generated.ContainsKey($item.Zip) -and (Get-FileHash -LiteralPath $item.Source).Hash -ne $item.Sha) { throw "PACKAGE_FILE_HASH: $($item.Zip)" }
    if ($item.Zip -like '*.nupkg') { continue }
    $data = if ($generated.ContainsKey($item.Zip)) { ,$generated[$item.Zip] } else { ,[IO.File]::ReadAllBytes($item.Source) }
    $scanned += $data.Length
    $hits = [PackageScan]::Scan($data, $needles, $confirm, 4)
    $kinds = @{}
    foreach ($hit in $hits) {
        $kind = if ($hit -match '(?i)users|' + [regex]::Escape($userName)) { 'local path' } else { 'secret-like text' }
        $shown = if ($kind -eq 'local path') { $hit } else { $hit.Substring(0, [Math]::Min(12, $hit.Length)) + '...' }
        if ($kinds.ContainsKey($kind)) { continue }
        $kinds[$kind] = $true
        $problems.Add("$kind in $($item.Zip): $shown")
    }
}
$problems = @($problems | Select-Object -Unique)
$scanReport = [ordered]@{
    sdk = $buildId; files = $items.Count; scannedBytes = $scanned; excluded = @($excluded); excludedProfiles = $excludedProfiles
    problems = $problems
}
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'package-check.json'), ($scanReport | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
if ($problems.Count) {
    $problems | Select-Object -First 40 | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    throw "PACKAGE_CHECK_FAILED: $($problems.Count) problem(s); the list is in $(Join-Path $OutputDirectory 'package-check.json'). Nothing was packaged."
}
Write-Host "Check: $($items.Count) files, $([Math]::Round($scanned / 1MB)) MB scanned in $([Math]::Round($clock.Elapsed.TotalSeconds)) s, nothing unwanted; $($excluded.Count) sample files left out."
if ($CheckOnly) { return }

# Only store identical bytes once per archive. The signed-off inventory
# supplies every destination, so the ZIP cannot supply a link destination.
$packs = [ordered]@{}
if ($modular) {
    foreach ($pack in 'addons','csharp','csharp-web','android-arm64') {
        $group = @($items | Where-Object Pack -CEQ $pack)
        if (!$group.Count) { continue }
        $archive = Join-Path $OutputDirectory "$pack-$buildId.zip"
        $pending = $archive + '.' + [guid]::NewGuid().ToString('N')
        $seen = @{}
        try {
            $zip = [IO.Compression.ZipFile]::Open($pending, 'Create')
            try {
                $binding = $zip.CreateEntry('module.json')
                $s = $binding.Open()
                try { $s.Write([Text.Encoding]::UTF8.GetBytes((@{ id=$buildId; pack=$pack; binarySdkJsonSha256=$manifestSha } | ConvertTo-Json))) }
                finally { $s.Dispose() }
                foreach ($item in $group) {
                    if ($item.Sha -and $seen[$item.Sha]) { continue }
                    if ($item.Sha) { $seen[$item.Sha]=$true }
                    $level = if ($item.Zip -like '*.nupkg') { 'NoCompression' } else { 'Optimal' }
                    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$item.Source,$item.Zip,$level)
                }
            } finally { $zip.Dispose() }
            [IO.File]::Move($pending,$archive,$true)
        } finally { [IO.File]::Delete($pending) }
        $packs[$pack]=[ordered]@{
            package=[IO.Path]::GetFileName($archive)
            packageSha256=(Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
            packageBytes=(Get-Item -LiteralPath $archive).Length
            unpackedBytes=($group | Measure-Object Bytes -Sum).Sum
        }
    }
    $items = @($items | Where-Object { !$_.Pack })
}

# The optional archive has no links or dependencies on entries in the SDK archive.
$native = $null
$nativePath = $null
if (-not $AllInOne) {
    $nativePath = Join-Path $OutputDirectory "windows-native-$buildId.zip"
    $pending = $nativePath + '.' + [guid]::NewGuid().ToString('N')
    try {
        $zip = [IO.Compression.ZipFile]::Open($pending, [IO.Compression.ZipArchiveMode]::Create)
        try {
            $binding = $zip.CreateEntry('module.json')
            $binding.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $s = $binding.Open()
            try { $s.Write([Text.Encoding]::UTF8.GetBytes((@{ id=$buildId; binarySdkJsonSha256=$manifestSha } | ConvertTo-Json))) }
            finally { $s.Dispose() }
            foreach ($item in $items | Where-Object Zip -Like 'components/*' | Sort-Object Zip) {
                $entry = $zip.CreateEntry($item.Zip, [IO.Compression.CompressionLevel]::NoCompression)
                $entry.LastWriteTime = $binding.LastWriteTime
                $source = [IO.File]::OpenRead($item.Source)
                try { $s = $entry.Open(); try { $source.CopyTo($s) } finally { $s.Dispose() } }
                finally { $source.Dispose() }
            }
        } finally { $zip.Dispose() }
        [IO.File]::Move($pending, $nativePath, $true)
    } finally { [IO.File]::Delete($pending) }
    $native = [ordered]@{
        package = [IO.Path]::GetFileName($nativePath)
        packageSha256 = (Get-FileHash -LiteralPath $nativePath).Hash.ToLowerInvariant()
        packageBytes = (Get-Item -LiteralPath $nativePath).Length
        unpackedBytes = $componentBytes
    }
    $items = @($items | Where-Object Zip -NotLike 'components/*')
}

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
        if ($generated.ContainsKey($item.Zip)) {
            $e = $zip.CreateEntry($item.Zip, [IO.Compression.CompressionLevel]::Optimal)
            $s = $e.Open(); try { $s.Write($generated[$item.Zip]) } finally { $s.Dispose() }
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
Write-Host "SDK zip written in $([Math]::Round($clock.Elapsed.TotalSeconds)) s (from the start)."
$innerSha = (Get-FileHash -LiteralPath $inner -Algorithm SHA256).Hash.ToLowerInvariant()
$innerBytes = (Get-Item -LiteralPath $inner).Length

# ------------------------------------------------------------------ installer files and the outer zip
$scripts = 'install.bat', 'install.ps1', 'engine.cmd', 'engine.ps1', 'modules.ps1'
foreach ($file in $scripts) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot "distribution/$file") -Destination (Join-Path $stage $file) }
$distribution = [ordered]@{
    schemaVersion = 1; id = $buildId; sourceRevision = $manifest.sourceRevision; dotnetSdk = $manifest.sdkVersion
    binarySdkJsonSha256 = $manifestSha; package = "$name.zip"; packageSha256 = $innerSha; packageBytes = $innerBytes
    unpackedBytes = $unpacked; files = $items.Count; storedOnce = $links.Count; longestInstalledPath = $longest
    excluded = @($excluded | ForEach-Object { $_.path }); excludedProfiles = $excludedProfiles
}
if ($modular) { $distribution.packs = $packs }
if ($native) { $distribution.windowsNative = $native }
[IO.File]::WriteAllText((Join-Path $stage 'distribution.json'), ($distribution | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
$optional = @(
    foreach ($key in $packs.Keys) {
        $purpose = switch ($key) {
            'addons' { 'Extra JS templates and tools. In a js-three game, use "engine modules add ocean" to select ocean.' }
            'csharp' { 'C# templates and reference docs.' }
            'csharp-web' { 'C# browser templates. Add csharp first. Wasm builds also need Emscripten 3.1.56.' }
            'android-arm64' { 'Experimental, not yet run on a real device. Android debug APK for js-three. In the game folder use JDK 21, Android SDK and engine build -Target android-arm64.' }
        }
        "   $($packs[$key].package) - $purpose"
        "     engine modules add $key --source D:\Downloads"
    }
    if ($native) {
        "   $($native.package) - Windows NativeAOT (also needs Visual Studio C++ tools)."
        '     engine modules add windows-native --source D:\Downloads'
    }
)
$readme = @"
Engine SDK $buildId for Windows x64

1. Start with $name-windows-x64.zip alone. Unpack this whole folder. Leave the inner ZIP closed.
2. Double-click install.bat, or run it from a terminal. It checks this PC, offers to install what is missing
   (PowerShell 7.5+, .NET SDK $($manifest.sdkVersion)), unpacks to C:\EngineSdk and offers to add the 'engine' command.
   Drawing and the self-test require Vulkan 1.3. The first JS build gets native shaderc from nuget.org (~21 MB).
   install.bat -WhatIf only checks and lists what it would install. install.bat -Uninstall removes the SDK.
3. In a new terminal:
   engine new js-three MyGame C:\games\MyGame
   cd C:\games\MyGame
   engine build
   engine dev
4. Run engine modules list. Only get missing ZIPs you need from this release. Leave them zipped.
   Run the matching commands in the game folder. Replace D:\Downloads with the folder containing your ZIPs.
$($optional -join "`n")
5. With windows-native and Visual Studio C++ tools, run engine release to build and test on your GPU.
   Share the whole deliverables\product folder. To build without running, use engine build -Runtime NativeAOT.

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
if ($native) { $sums += "$($native.packageSha256)  $($native.package)" }
foreach ($part in $packs.Values) { $sums += "$($part.packageSha256)  $($part.package)" }
foreach ($file in ($scripts + 'distribution.json')) { $sums += "$((Get-FileHash -LiteralPath (Join-Path $stage $file) -Algorithm SHA256).Hash.ToLowerInvariant())  $name/$file" }
[IO.File]::WriteAllLines((Join-Path $OutputDirectory 'SHA256SUMS.txt'), $sums)
$summary = [ordered]@{
    package = $outer; packageBytes = (Get-Item -LiteralPath $outer).Length; sha256 = $outerSha
    sdkZipBytes = $innerBytes; unpackedBytes = $unpacked; files = $items.Count; storedOnce = $links.Count
    sdkApparentBytes = ($items | Where-Object { $_.Zip.StartsWith('EngineSdk/') } | Measure-Object Bytes -Sum).Sum; componentBytes = $componentBytes
    longestInstalledPath = $longest; folder = $stage
    packs = $packs; windowsNative = $native
}
$summary | ConvertTo-Json | Write-Output
