# Gets the newest published engine SDK and installs it. In a Windows terminal:
#   powershell -c "irm https://raw.githubusercontent.com/unagiHuman/LLMGameEngine/main/get.ps1 | iex"
# With options, in PowerShell:
#   & ([scriptblock]::Create((irm https://raw.githubusercontent.com/unagiHuman/LLMGameEngine/main/get.ps1))) -WhatIf
# It downloads engine-sdk-<id>-windows-x64.zip and SHA256SUMS.txt from the repository's releases, checks the SHA-256, unpacks
# to a temporary folder and runs install.bat there, which asks before it installs anything else (docs/distribution.md in the SDK).
# Run it again to get a newer SDK. Runs in Windows PowerShell 5.1 and PowerShell 7; keep this file ASCII.
param(
    [switch]$WhatIf,
    [switch]$Yes,
    [switch]$NativeAot,
    [switch]$NoPath,
    [string]$InstallDir,
    # A release's id (20261227-055611-cc5a152) instead of the newest.
    [string]$Id,
    # For tests: a folder that holds the archives and SHA256SUMS.txt.
    [string]$From
)
# In a block of its own: with "irm | iex" this text runs in the user's session, so it must not exit it or change its settings.
& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue' # Windows PowerShell 5.1 downloads many times slower with the progress bar.
    $repository = 'unagiHuman/LLMGameEngine'
    $page = "https://github.com/$repository/releases"
    function Stop-Get([string]$Code, [string]$Text, [string]$Next) {
        Write-Host "  FAIL  $Code`: $Text" -ForegroundColor Red
        Write-Host "        Next: $Next" -ForegroundColor Red
        $global:LASTEXITCODE = 1
    }
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $work = Join-Path ([IO.Path]::GetTempPath()) ('engine-sdk-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    $null = New-Item -ItemType Directory -Path $work
    try {
        if ($From) {
            $name = @(Get-ChildItem -LiteralPath $From -Filter 'engine-sdk-*-windows-x64.zip' | ForEach-Object { $_.Name })[0]
            $zip = Join-Path $From $name
            $sums = Join-Path $From 'SHA256SUMS.txt'
        } else {
            try { $releases = Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/releases?per_page=50" -UseBasicParsing }
            catch { Stop-Get 'ENGINE_INSTALL_DOWNLOAD_FAILED' "GitHub cannot be reached: $($_.Exception.Message)" "Check the connection, or download the zip from $page."; return }
            $release = @($releases | ForEach-Object { $_ } | Where-Object { $(if ($Id) { $_.tag_name -eq "sdk-$Id" } else { $_.tag_name -like 'sdk-*' }) })[0]
            $asset = $null
            if ($release) { $asset = @($release.assets | Where-Object { $_.name -like 'engine-sdk-*-windows-x64.zip' })[0] }
            $list = $null
            if ($release) { $list = @($release.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' })[0] }
            if (-not $asset -or -not $list) { Stop-Get 'ENGINE_INSTALL_NO_RELEASE' 'No published SDK was found.' "Look at $page, or build the SDK from source."; return }
            $name = $asset.name
            $zip = Join-Path $work $name
            $sums = Join-Path $work 'SHA256SUMS.txt'
            Write-Host ("Downloading {0} ({1:N0} MB)..." -f $name, ($asset.size / 1MB))
            try {
                Invoke-WebRequest -Uri $list.browser_download_url -OutFile $sums -UseBasicParsing
                Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -UseBasicParsing
            } catch { Stop-Get 'ENGINE_INSTALL_DOWNLOAD_FAILED' $_.Exception.Message "Run it again, or download the zip from $page."; return }
        }
        $want = @(Get-Content -LiteralPath $sums | Where-Object { $_.EndsWith("  $name") } | ForEach-Object { $_.Split(' ')[0] })[0]
        if (-not $want -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $want) {
            Stop-Get 'ENGINE_INSTALL_DOWNLOAD_HASH' "$name differs from SHA256SUMS.txt. Nothing was run." 'Run it again; if it repeats, a proxy may be changing the file.'
            return
        }
        Write-Host 'Checked (SHA-256). Unpacking...'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $unpacked = Join-Path $work 'p'
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $unpacked)
        $installer = Join-Path (Get-ChildItem -LiteralPath $unpacked -Directory | Select-Object -First 1).FullName 'install.bat'
        $options = @()
        if ($WhatIf) { $options += '-WhatIf' }
        if ($Yes) { $options += '-Yes' }
        if ($NoPath) { $options += '-NoPath' }
        if ($NativeAot) {
            $options += '-NativeAot'
            $folder = Split-Path -Parent $installer
            $part = (Get-Content -LiteralPath (Join-Path $folder 'distribution.json') -Raw | ConvertFrom-Json).windowsNative
            if ($part -and -not $WhatIf) {
                $moduleZip = Join-Path $folder $part.package
                try {
                    if ($From) { Copy-Item -LiteralPath (Join-Path $From $part.package) -Destination $moduleZip }
                    else {
                        $asset = @($release.assets | Where-Object { $_.name -ceq $part.package })[0]
                        Write-Host ("Downloading {0} ({1:N1} MB)..." -f $part.package, ($part.packageBytes / 1000000))
                        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $moduleZip -UseBasicParsing
                    }
                } catch { Stop-Get 'ENGINE_INSTALL_DOWNLOAD_FAILED' $_.Exception.Message "Get $($part.package) from the same release."; return }
                if ((Get-FileHash -LiteralPath $moduleZip).Hash -ne $part.packageSha256) {
                    Stop-Get 'ENGINE_INSTALL_DOWNLOAD_HASH' "$($part.package) differs from distribution.json." 'Download the matching version again.'
                    return
                }
            }
        }
        if ($InstallDir) { $options += '-InstallDir', $InstallDir }
        & $installer @options
        # "engine" in this window too, when the installer put it on the user's PATH.
        $user = [Environment]::GetEnvironmentVariable('Path', 'User')
        foreach ($folder in @("$user".Split(';') | Where-Object { $_ -and (Test-Path -LiteralPath (Join-Path $_ 'engine.cmd')) })) {
            if (-not ($env:Path.Split(';') -contains $folder)) { $env:Path += ";$folder" }
        }
    } finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}
