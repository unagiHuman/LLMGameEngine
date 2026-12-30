# Engine SDK installer (J26). Runs on Windows PowerShell 5.1 (built into Windows); PowerShell 7 is not needed to start.
# install.bat beside this file calls it. Steps: check the PC -> check (and with consent install) the prerequisites ->
# check Vulkan -> unpack the SDK -> record it and add the `engine` command -> self-test (a js-three game: create, build,
# --self-test, delete). Running it again reports what is installed. -Uninstall removes the SDK and the record.
# Every failure prints ENGINE_INSTALL_<REASON> and the next step. Keep this file ASCII (Windows PowerShell 5.1 reads a
# script without a BOM in the system code page).
#
# Test hook (not for users): ENGINE_INSTALL_SIMULATE=<comma list> makes a check behave as if something were missing:
#   arm64, low-disk, no-pwsh, old-pwsh, no-dotnet, no-vulkan, no-vulkan-device, no-msvc, no-winget, offline.
[CmdletBinding()]
param(
    [string]$InstallDir,
    [string]$Package,
    [switch]$Yes,
    [switch]$WhatIf,
    [switch]$Uninstall,
    [switch]$AddToPath,
    [switch]$NoPath,
    [switch]$SelfTest,
    [switch]$SkipSelfTest,
    [switch]$NativeAot,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'

$script:DotnetVersion = '10.0.403'
$script:PwshMinimum = [version]'7.5.0'
$script:Simulate = @()
# -WhatIf and -Check only report: nothing is downloaded, installed or written.
$ReportOnly = [bool]($WhatIf -or $Check)
if ($env:ENGINE_INSTALL_SIMULATE) { $script:Simulate = @($env:ENGINE_INSTALL_SIMULATE.Split(',') | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ }) }
function Test-Simulated([string]$Name) { return ($script:Simulate -contains $Name) }

$script:Problems = New-Object System.Collections.Generic.List[string]
function Write-Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "  ok    $Text" -ForegroundColor Green }
function Write-Info([string]$Text) { Write-Host "        $Text" }
function Write-Warn([string]$Code, [string]$Text, [string]$Next) {
    Write-Host "  warn  $Code`: $Text" -ForegroundColor Yellow
    if ($Next) { Write-Host "        Next: $Next" -ForegroundColor Yellow }
}
function Stop-Install([string]$Code, [string]$Text, [string]$Next) {
    Write-Host ''
    Write-Host "  FAIL  $Code`: $Text" -ForegroundColor Red
    if ($Next) { Write-Host "        Next: $Next" -ForegroundColor Red }
    exit 1
}
function Confirm-Action([string]$Question) {
    if ($Yes) { Write-Info "$Question yes (-Yes)"; return $true }
    if ($ReportOnly) { return $false }
    try { $answer = Read-Host "  ?     $Question [y/N]" } catch { return $false }
    return ($answer -match '^(y|yes)$')
}
# Native programs: Windows PowerShell 5.1 turns their stderr into errors under 'Stop', so they run through these.
function Invoke-Quiet([scriptblock]$Block) {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { return (& $Block 2>$null) } catch { return $null } finally { $ErrorActionPreference = $old }
}
function ConvertTo-Argument([string]$Value) {
    if ($Value -eq '') { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }
    return '"' + ($Value -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
}
# Runs a program in this console (no new window), output appended to $Log (UTF-8). Returns the exit code.
function Invoke-Logged([string]$Exe, [string[]]$Arguments, [string]$Log) {
    $out = [IO.Path]::GetTempFileName(); $err = [IO.Path]::GetTempFileName()
    try {
        $line = ($Arguments | ForEach-Object { ConvertTo-Argument $_ }) -join ' '
        [IO.File]::AppendAllText($Log, "> $Exe $line`r`n", (Get-Utf8NoBom))
        $p = Start-Process -FilePath $Exe -ArgumentList $line -NoNewWindow -Wait -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
        [IO.File]::AppendAllText($Log, [IO.File]::ReadAllText($out) + [IO.File]::ReadAllText($err), (Get-Utf8NoBom))
        return $p.ExitCode
    } finally { Remove-Item -LiteralPath $out, $err -Force -ErrorAction SilentlyContinue }
}
function Get-Utf8NoBom { return (New-Object System.Text.UTF8Encoding $false) }
function Save-Json($Object, [string]$Path) { [IO.File]::WriteAllText($Path, ($Object | ConvertTo-Json -Depth 6), (Get-Utf8NoBom)) }
function Get-Sha256([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { $sha = [Security.Cryptography.SHA256]::Create(); return (-join ($sha.ComputeHash($stream) | ForEach-Object { $_.ToString('x2') })) } finally { $stream.Dispose() }
}

# ---------------------------------------------------------------- where things are
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$installedCopy = (Split-Path -Leaf $here) -eq 'bin' -and (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $here) 'current.json'))
if (-not $InstallDir) {
    if ($installedCopy) { $InstallDir = Split-Path -Parent $here }
    elseif ($env:ENGINE_SDK_HOME) { $InstallDir = $env:ENGINE_SDK_HOME }
    else { $InstallDir = Join-Path $env:SystemDrive 'EngineSdk' }
}
$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$record = Join-Path $InstallDir 'current.json'

function Read-Record {
    if (-not (Test-Path -LiteralPath $record)) { return $null }
    return (Get-Content -LiteralPath $record -Raw | ConvertFrom-Json)
}

# ---------------------------------------------------------------- uninstall
if ($Uninstall) {
    Write-Step "Uninstall the engine SDK from $InstallDir"
    $current = Read-Record
    if (-not $current) { Write-Ok "Nothing to remove: no $record."; exit 0 }
    $items = @('builds', 'components', 'bin', 'logs', 'selftest', 'current.json') | ForEach-Object { Join-Path $InstallDir $_ } | Where-Object { Test-Path -LiteralPath $_ }
    Write-Info 'Removes:'
    foreach ($item in $items) { Write-Info "  $item" }
    Write-Info 'Games made with this SDK refer to it by path and stop building until an SDK is installed at the same place.'
    if ($WhatIf) { Write-Info '(-WhatIf: nothing removed)'; exit 0 }
    if (-not (Confirm-Action 'Remove these?')) { Write-Info 'Nothing removed.'; exit 0 }
    $bin = Join-Path $InstallDir 'bin'
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    if ($userPath -and ($userPath.Split(';') -contains $bin)) {
        [Environment]::SetEnvironmentVariable('Path', (($userPath.Split(';') | Where-Object { $_ -and $_ -ne $bin }) -join ';'), 'User')
        Write-Ok "Removed $bin from your user PATH."
    }
    # When this runs from bin (engine uninstall), engine.cmd is still running: bin goes a moment after it ends.
    $later = @()
    foreach ($item in $items) {
        if ($installedCopy -and $item -eq $bin) { $later += $item; continue }
        Remove-Item -LiteralPath $item -Recurse -Force
    }
    if ($later.Count) {
        $quoted = '"' + $bin + '"'
        $root = '"' + $InstallDir + '"'
        Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\cmd.exe') -ArgumentList ('/d /c ping -n 3 127.0.0.1 >nul & rd /s /q ' + $quoted + ' & rd ' + $root + ' 2>nul') -WindowStyle Hidden
        Write-Info "$bin is removed when this command ends."
    } elseif (-not (Get-ChildItem -LiteralPath $InstallDir -Force | Select-Object -First 1)) { Remove-Item -LiteralPath $InstallDir -Force }
    Write-Ok 'The SDK and its record are removed.'
    Write-Info 'Prerequisites stay installed. To remove them:'
    Write-Info "  .NET SDK $($script:DotnetVersion): delete $env:LOCALAPPDATA\Microsoft\dotnet if this installer put it there, else Settings > Apps."
    Write-Info '  PowerShell 7, Visual Studio Build Tools: Settings > Apps (or winget uninstall Microsoft.PowerShell / Microsoft.VisualStudio.2022.BuildTools).'
    Write-Info '  Packages restored for JS games (libnode, shaderc): %USERPROFILE%\.nuget\packages (shared with other .NET projects).'
    exit 0
}

# ---------------------------------------------------------------- the package
function Find-Package {
    if ($Package) { return [IO.Path]::GetFullPath($Package) }
    $candidates = @(Get-ChildItem -LiteralPath $here -Filter 'engine-sdk-*.zip' -File -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
    if ($candidates.Count -gt 0) { return $candidates[0].FullName }
    return $null
}
$packagePath = $null
$distribution = $null
$alreadyInstalled = $false
if (-not $Check) {
    $packagePath = Find-Package
    if (-not $packagePath -and -not $installedCopy) {
        Stop-Install 'ENGINE_INSTALL_PACKAGE_MISSING' "No engine-sdk-*.zip beside $here." 'Unpack the whole download into one folder and run install.bat there, or pass -Package <path to engine-sdk-*.zip>.'
    }
    if ($packagePath) {
        if (-not (Test-Path -LiteralPath $packagePath)) { Stop-Install 'ENGINE_INSTALL_PACKAGE_MISSING' "$packagePath does not exist." 'Pass -Package <path to engine-sdk-*.zip>.' }
        $sidecar = Join-Path (Split-Path -Parent $packagePath) 'distribution.json'
        if (-not (Test-Path -LiteralPath $sidecar)) { Stop-Install 'ENGINE_INSTALL_PACKAGE_MISSING' "No distribution.json beside $packagePath." 'Unpack the whole download into one folder.' }
        $distribution = Get-Content -LiteralPath $sidecar -Raw | ConvertFrom-Json
    }
}

Write-Host "Engine SDK installer: $InstallDir"
if ($WhatIf) { Write-Host '(-WhatIf: checks only; nothing is downloaded, installed or written)' -ForegroundColor Yellow }
if ($script:Simulate.Count) { Write-Host "(test: simulating $($script:Simulate -join ', '))" -ForegroundColor Yellow }

# ---------------------------------------------------------------- 1. this PC
Write-Step '1. This PC'
$arch = $env:PROCESSOR_ARCHITECTURE
if ($env:PROCESSOR_ARCHITEW6432) { $arch = $env:PROCESSOR_ARCHITEW6432 }
if (Test-Simulated 'arm64') { $arch = 'ARM64' }
if ($arch -ne 'AMD64' -or -not [Environment]::Is64BitOperatingSystem) {
    Stop-Install 'ENGINE_INSTALL_NOT_X64' "This SDK is for Windows x64; this PC is $arch." 'Use a Windows x64 PC.'
}
Write-Ok "Windows x64 ($([Environment]::OSVersion.Version))"

$drive = [IO.Path]::GetPathRoot($InstallDir)
$free = (New-Object IO.DriveInfo $drive).AvailableFreeSpace
if (Test-Simulated 'low-disk') { $free = 1GB }
$needGb = 4
if ($free -lt $needGb * 1GB) {
    Stop-Install 'ENGINE_INSTALL_DISK_SPACE' ("{0:N1} GB free on {1}; about {2} GB is needed for the SDK, tools, packages and builds." -f ($free / 1GB), $drive, $needGb) 'Free disk space, or pass -InstallDir on another drive.'
}
Write-Ok ("{0:N0} GB free on {1}" -f ($free / 1GB), $drive)

# Paths: Windows' 260-character limit applies to the SDK's deepest file and to games that refer to it.
# distribution.json: the longest path below the install folder (builds\<id>\EngineSdk\...).
$deepest = 160
if ($distribution) { $deepest = [int]$distribution.longestInstalledPath }
if ($InstallDir.Length + 1 + $deepest -gt 250) {
    Stop-Install 'ENGINE_INSTALL_PATH_TOO_LONG' "$InstallDir is $($InstallDir.Length) characters; the SDK's files would pass Windows' 260-character limit." 'Pass a short -InstallDir such as C:\EngineSdk.'
}
$longPaths = $false
try { $longPaths = ((Get-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem' -Name LongPathsEnabled -ErrorAction Stop).LongPathsEnabled -eq 1) } catch { }
Write-Ok "Install folder $InstallDir (deepest SDK file: $($InstallDir.Length + 1 + $deepest) of 260 characters)"
if (-not $longPaths) { Write-Info 'Long paths are off in Windows (the default). Keep games in short folders such as C:\games\MyGame.' }

# ---------------------------------------------------------------- 2. prerequisites
Write-Step '2. Prerequisites'
function Find-Pwsh {
    if (Test-Simulated 'no-pwsh') { return $null }
    $candidates = @()
    $cmd = Get-Command pwsh -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    $candidates += (Join-Path $env:ProgramFiles 'PowerShell\7\pwsh.exe')
    $candidates += (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerShell\7\pwsh.exe')
    foreach ($path in $candidates) {
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $text = Invoke-Quiet { & $path -NoProfile -NonInteractive -Command '$PSVersionTable.PSVersion.ToString()' }
        if (-not $text) { continue }
        $v = $null
        if (-not [version]::TryParse(([string]$text).Trim().Split('-')[0], [ref]$v)) { continue }
        if (Test-Simulated 'old-pwsh') { $v = [version]'7.2.0' }
        return [pscustomobject]@{ Path = $path; Version = $v }
    }
    return $null
}
function Test-DotnetSdk([string]$Dotnet) {
    if (-not (Test-Path -LiteralPath $Dotnet)) { return $false }
    $sdks = Invoke-Quiet { & $Dotnet --list-sdks }
    return [bool]($sdks | Where-Object { $_ -match ('^' + [regex]::Escape($script:DotnetVersion) + ' ') })
}
function Find-Dotnet {
    if (Test-Simulated 'no-dotnet') { return $null }
    $candidates = @()
    $current = Read-Record
    if ($current -and ($current.PSObject.Properties.Name -contains 'dotnet') -and $current.dotnet) { $candidates += $current.dotnet }
    if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT 'dotnet.exe') }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    $candidates += (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    $candidates += (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
    foreach ($path in $candidates) { if (Test-DotnetSdk $path) { return [IO.Path]::GetFullPath($path) } }
    return $null
}
function Find-Msvc {
    if (Test-Simulated 'no-msvc') { return $null }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere)) { return $null }
    $path = Invoke-Quiet { & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath }
    if ($path) { return ([string]$path).Trim() }
    return $null
}
function Find-Winget {
    if (Test-Simulated 'no-winget') { return $null }
    $cmd = Get-Command winget -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}
$winget = Find-Winget
$installed = @()
$planned = @()

# PowerShell 7 (the SDK's scripts run in it).
$pwsh = Find-Pwsh
if ($pwsh -and $pwsh.Version -ge $script:PwshMinimum) {
    Write-Ok "PowerShell $($pwsh.Version) ($($pwsh.Path))"
} else {
    $what = 'PowerShell 7 (latest stable, Microsoft.PowerShell) from winget (Microsoft); about 110 MB; Windows asks for administrator approval.'
    if ($pwsh) { Write-Warn 'ENGINE_INSTALL_PWSH_OLD' "PowerShell $($pwsh.Version) is older than $($script:PwshMinimum)." '' } else { Write-Warn 'ENGINE_INSTALL_PWSH_MISSING' 'PowerShell 7 is not installed.' '' }
    $planned += "PowerShell 7: $what"
    $script:Problems.Add('pwsh')
    if ($ReportOnly) { Write-Info "Would install: $what" }
    elseif (-not $winget) {
        Stop-Install 'ENGINE_INSTALL_PWSH_MISSING' 'PowerShell 7 is needed and winget is not available to install it.' 'Install PowerShell 7 from https://aka.ms/powershell (Microsoft), then run install.bat again.'
    } else {
        Write-Info "Install $what"
        Write-Info "Command: winget install --id Microsoft.PowerShell --exact --source winget"
        if (-not (Confirm-Action 'Install PowerShell 7 now?')) { Stop-Install 'ENGINE_INSTALL_PWSH_MISSING' 'PowerShell 7 was not installed.' 'Install it yourself (https://aka.ms/powershell) and run install.bat again.' }
        $null = Invoke-Quiet { & $winget install --id Microsoft.PowerShell --exact --source winget --accept-package-agreements --accept-source-agreements | Out-Host }
        $pwsh = Find-Pwsh
        if (-not $pwsh -or $pwsh.Version -lt $script:PwshMinimum) { Stop-Install 'ENGINE_INSTALL_PWSH_FAILED' 'PowerShell 7 is still not found after winget.' 'Open a new window and run install.bat again, or install from https://aka.ms/powershell.' }
        $installed += 'PowerShell 7 (winget)'
        Write-Ok "PowerShell $($pwsh.Version) installed"
    }
}

# .NET SDK (fixed version: the SDK refuses others).
$dotnet = Find-Dotnet
if ($dotnet) {
    Write-Ok ".NET SDK $($script:DotnetVersion) ($dotnet)"
} else {
    $target = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    $what = ".NET SDK $($script:DotnetVersion) from Microsoft (https://dot.net/v1/dotnet-install.ps1) into $target; about 301 MB to download, 800 MB on disk; no administrator rights."
    Write-Warn 'ENGINE_INSTALL_DOTNET_MISSING' ".NET SDK $($script:DotnetVersion) is not found (DOTNET_ROOT, PATH, Program Files, $target)." ''
    $planned += ".NET SDK: $what"
    $script:Problems.Add('dotnet')
    if ($ReportOnly) { Write-Info "Would install: $what" }
    else {
        Write-Info "Install $what"
        if (-not (Confirm-Action ".NET SDK $($script:DotnetVersion) now?")) { Stop-Install 'ENGINE_INSTALL_DOTNET_MISSING' ".NET SDK $($script:DotnetVersion) was not installed." "Install it from https://dotnet.microsoft.com/download/dotnet/10.0 (SDK $($script:DotnetVersion)) and run install.bat again." }
        if (Test-Simulated 'offline') { Stop-Install 'ENGINE_INSTALL_OFFLINE' 'No connection to dot.net.' 'Connect to the internet, or install the .NET SDK offline and run install.bat again.' }
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $script = Join-Path ([IO.Path]::GetTempPath()) ('dotnet-install-' + [Guid]::NewGuid().ToString('N') + '.ps1')
        try {
            Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script -UseBasicParsing
            & $script -Version $script:DotnetVersion -InstallDir $target -NoPath
        } catch {
            Stop-Install 'ENGINE_INSTALL_DOTNET_FAILED' "dotnet-install failed: $($_.Exception.Message)" 'Check the connection, or install the .NET SDK yourself and run install.bat again.'
        } finally { Remove-Item -LiteralPath $script -Force -ErrorAction SilentlyContinue }
        $dotnet = Join-Path $target 'dotnet.exe'
        if (-not (Test-DotnetSdk $dotnet)) { Stop-Install 'ENGINE_INSTALL_DOTNET_FAILED' "$dotnet does not list SDK $($script:DotnetVersion)." 'Run install.bat again, or install the .NET SDK yourself.' }
        $installed += ".NET SDK $($script:DotnetVersion) ($target)"
        Write-Ok ".NET SDK $($script:DotnetVersion) installed ($dotnet)"
    }
}

# Visual Studio C++ tools: only for NativeAOT products (engine release). Development and CoreCLR builds work without them.
$msvc = Find-Msvc
if ($msvc) {
    Write-Ok "Visual Studio C++ tools ($msvc). Native builds also need the windows-native component."
} else {
    $what = 'Visual Studio 2022 Build Tools with the C++ workload, from winget (Microsoft); about 3 to 6 GB; Windows asks for administrator approval.'
    $command = 'winget install --id Microsoft.VisualStudio.2022.BuildTools --exact --source winget --override "--passive --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"'
    Write-Warn 'ENGINE_INSTALL_MSVC_MISSING' 'Visual Studio C++ tools are not found: native products (engine release, NativeAOT) cannot be built. Development (engine dev) and CoreCLR builds work.' "Only for native products: $command"
    $planned += "Visual Studio C++ tools (optional, -NativeAot): $what"
    if ($NativeAot -and -not $ReportOnly) {
        if (-not $winget) { Write-Warn 'ENGINE_INSTALL_MSVC_MISSING' 'winget is not available.' 'Install Visual Studio Build Tools with "Desktop development with C++" from https://visualstudio.microsoft.com/downloads/.' }
        elseif (Confirm-Action "Install $what") {
            $null = Invoke-Quiet { & $winget install --id Microsoft.VisualStudio.2022.BuildTools --exact --source winget --accept-package-agreements --accept-source-agreements --override '--passive --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended' | Out-Host }
            $msvc = Find-Msvc
            if ($msvc) { $installed += 'Visual Studio C++ tools (winget)'; Write-Ok "Visual Studio C++ tools installed ($msvc)" }
            else { Write-Warn 'ENGINE_INSTALL_MSVC_FAILED' 'The C++ tools are still not found.' 'Open Visual Studio Installer and add "Desktop development with C++".' }
        }
    } elseif ($ReportOnly) { Write-Info "With -NativeAot would install: $what" }
}

# ---------------------------------------------------------------- 3. Vulkan
Write-Step '3. Vulkan (GPU driver)'
$vulkanDll = Join-Path $env:SystemRoot 'System32\vulkan-1.dll'
if ((Test-Simulated 'no-vulkan') -or -not (Test-Path -LiteralPath $vulkanDll)) {
    $vk = $null
    Write-Warn 'ENGINE_INSTALL_VULKAN_MISSING' "No Vulkan loader ($vulkanDll): games cannot draw." 'Install the current graphics driver from your GPU maker (NVIDIA, AMD or Intel); it includes Vulkan. Then run install.bat again.'
    $script:Problems.Add('vulkan')
} else {
    if (-not ('EngineInstallVulkan' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class EngineInstallVulkan {
    [StructLayout(LayoutKind.Sequential)] struct AppInfo { public int sType; public IntPtr pNext; public IntPtr pApplicationName; public uint applicationVersion; public IntPtr pEngineName; public uint engineVersion; public uint apiVersion; }
    [StructLayout(LayoutKind.Sequential)] struct CreateInfo { public int sType; public IntPtr pNext; public uint flags; public IntPtr pApplicationInfo; public uint enabledLayerCount; public IntPtr ppEnabledLayerNames; public uint enabledExtensionCount; public IntPtr ppEnabledExtensionNames; }
    [DllImport("vulkan-1.dll")] static extern int vkCreateInstance(ref CreateInfo info, IntPtr allocator, out IntPtr instance);
    [DllImport("vulkan-1.dll")] static extern int vkEnumeratePhysicalDevices(IntPtr instance, ref uint count, [Out] IntPtr[] devices);
    [DllImport("vulkan-1.dll")] static extern void vkGetPhysicalDeviceProperties(IntPtr device, IntPtr properties);
    [DllImport("vulkan-1.dll")] static extern void vkDestroyInstance(IntPtr instance, IntPtr allocator);
    // Each device: "name|major.minor|type" (type 1 integrated, 2 discrete, 3 virtual, 4 cpu).
    public static string[] Devices(out int result) {
        var app = new AppInfo { sType = 0, apiVersion = (1u << 22) | (1u << 12) };
        IntPtr appPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(AppInfo)));
        IntPtr props = Marshal.AllocHGlobal(1024);
        try {
            Marshal.StructureToPtr(app, appPtr, false);
            var info = new CreateInfo { sType = 1, pApplicationInfo = appPtr };
            IntPtr instance;
            result = vkCreateInstance(ref info, IntPtr.Zero, out instance);
            if (result != 0) return new string[0];
            try {
                uint count = 0;
                result = vkEnumeratePhysicalDevices(instance, ref count, null);
                if (result != 0 || count == 0) return new string[0];
                var devices = new IntPtr[count];
                result = vkEnumeratePhysicalDevices(instance, ref count, devices);
                var names = new string[count];
                for (int i = 0; i < count; i++) {
                    vkGetPhysicalDeviceProperties(devices[i], props);
                    uint api = (uint)Marshal.ReadInt32(props, 0);
                    int type = Marshal.ReadInt32(props, 16);
                    names[i] = Marshal.PtrToStringAnsi(IntPtr.Add(props, 20)) + "|" + (api >> 22) + "." + ((api >> 12) & 0x3FF) + "|" + type;
                }
                return names;
            } finally { vkDestroyInstance(instance, IntPtr.Zero); }
        } finally { Marshal.FreeHGlobal(appPtr); Marshal.FreeHGlobal(props); }
    }
}
'@
    }
    $vkResult = 0
    $vk = @()
    try { $vk = @([EngineInstallVulkan]::Devices([ref]$vkResult)) } catch { $vkResult = -999 }
    if (Test-Simulated 'no-vulkan-device') { $vk = @(); $vkResult = -9 }
    if ($vk.Count -eq 0) {
        Write-Warn 'ENGINE_INSTALL_VULKAN_NO_DEVICE' "The Vulkan loader found no GPU (result $vkResult)." 'Install the current graphics driver from your GPU maker (NVIDIA, AMD or Intel), then run install.bat again. Remote desktop sessions may hide the GPU.'
        $script:Problems.Add('vulkan')
    } else {
        $good = $false
        $older = 0
        # One line per GPU (several drivers can report the same one); devices below 1.3 (such as the D3D12 mapping layer) are only counted.
        foreach ($d in @($vk | Select-Object -Unique)) {
            $parts = $d.Split('|')
            $kind = switch ($parts[2]) { '1' { 'integrated' } '2' { 'discrete' } '3' { 'virtual' } '4' { 'CPU' } default { 'other' } }
            if ([version]$parts[1] -ge [version]'1.3') { $good = $true; Write-Ok "$($parts[0]) (Vulkan $($parts[1]), $kind)" } else { $older++ }
        }
        if ($older -and $good) { Write-Info "($older more device(s) below Vulkan 1.3, not used)" }
        if ($older -and -not $good) { foreach ($d in @($vk | Select-Object -Unique)) { $parts = $d.Split('|'); Write-Info "$($parts[0]) (Vulkan $($parts[1])): JS games need Vulkan 1.3" } }
        if (-not $good) {
            Write-Warn 'ENGINE_INSTALL_VULKAN_OLD' 'No GPU with Vulkan 1.3.' 'Update the graphics driver from your GPU maker.'
            $script:Problems.Add('vulkan')
        }
    }
}

if ($Check) {
    Write-Step 'Installed SDK'
    $current = Read-Record
    if ($current) { Write-Ok "$($current.id) ($($current.sdk))" } else { Write-Info "No SDK installed at $InstallDir." }
    if ($script:Problems.Count) { Write-Info "Missing: $(($script:Problems | Select-Object -Unique) -join ', ') (see above)."; exit 1 }
    exit 0
}

# ---------------------------------------------------------------- 4. the SDK
Write-Step '4. Engine SDK'
$current = Read-Record
$sdkDir = $null
function Install-NativeComponent([string]$Sdk, [string]$BundleStore) {
    $arguments = @('-Action','Install','-Sdk',$Sdk,'-Store',(Join-Path $InstallDir 'components'),
        '-DistributionPath',$sidecar,'-Source',(Split-Path -Parent $packagePath))
    if ($NativeAot) { $arguments += '-NativeAot' }
    if ($BundleStore) { $arguments += '-BundleStore', $BundleStore }
    & $pwsh.Path -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'modules.ps1') @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Native component verification failed. Check the matching windows-native ZIP or existing component.' }
}
if ($distribution) {
    $sdkDir = Join-Path $InstallDir ('builds\' + $distribution.id + '\EngineSdk')
    $manifestPath = Join-Path $sdkDir 'binary-sdk.json'
    $alreadyInstalled = (Test-Path -LiteralPath $manifestPath) -and ((Get-Sha256 $manifestPath) -eq $distribution.binarySdkJsonSha256)
    if ((Test-Path -LiteralPath $sdkDir) -and -not $alreadyInstalled) {
        Stop-Install 'ENGINE_INSTALL_SDK_CONFLICT' "Different or damaged SDK at $sdkDir." 'Keep the existing installation and use a separate -InstallDir.'
    }
    $extractBundle = $false
    if ($distribution.windowsNative) {
        Write-Info ("Only needed for native builds: {0} ({1:N1} MB). Check with engine modules list." -f $distribution.windowsNative.package, ($distribution.windowsNative.packageBytes / 1000000))
    } elseif ($alreadyInstalled) {
        $pin = (Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json).components[0]
        $extractBundle = -not (Test-Path -LiteralPath (Join-Path $InstallDir ('components\windows-native-' + $pin.sha256.Substring(0,16))))
    }
    if ($alreadyInstalled -and -not $extractBundle) {
        Write-Ok "SDK $($distribution.id) is already installed ($sdkDir)."
        if (-not $WhatIf) {
            try { Install-NativeComponent $sdkDir }
            catch { Stop-Install 'ENGINE_INSTALL_COMPONENT_FAILED' $_.Exception.Message 'Check the component and the ZIP from the same release.' }
        }
    } else {
        Write-Info "Package $packagePath"
        Write-Info ("SDK $($distribution.id): {0:N0} MB to unpack into $sdkDir" -f ($distribution.unpackedBytes / 1000000))
        if ($WhatIf) { Write-Info '(-WhatIf: not unpacked)' }
        else {
            Write-Info 'Checking the package (SHA-256)...'
            if ((Get-Sha256 $packagePath) -ne $distribution.packageSha256) { Stop-Install 'ENGINE_INSTALL_PACKAGE_HASH' "$packagePath differs from the one this installer was made with." 'Download the package again.' }
            try { $null = New-Item -ItemType Directory -Path $InstallDir -Force } catch { Stop-Install 'ENGINE_INSTALL_DIR_NOT_WRITABLE' "Cannot create $InstallDir ($($_.Exception.Message))." 'Pass -InstallDir with a folder you can write, for example %LOCALAPPDATA%\EngineSdk.' }
            $staging = Join-Path $InstallDir ('.unpack-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
            try {
                Write-Info 'Unpacking...'
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                [IO.Compression.ZipFile]::ExtractToDirectory($packagePath, $staging)
                # Files the SDK shares between folders are stored once; make the other names (hard links, else copies).
                $links = Get-Content -LiteralPath (Join-Path $staging 'links.json') -Raw | ConvertFrom-Json
                foreach ($link in @($links.links)) {
                    $to = Join-Path $staging ($link.path.Replace('/', '\'))
                    $from = Join-Path $staging ($link.target.Replace('/', '\'))
                    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $to) -Force
                    try { $null = New-Item -ItemType HardLink -Path $to -Target $from -ErrorAction Stop } catch { Copy-Item -LiteralPath $from -Destination $to }
                }
                Remove-Item -LiteralPath (Join-Path $staging 'links.json') -Force
                if ((Get-Sha256 (Join-Path $staging 'EngineSdk\binary-sdk.json')) -ne $distribution.binarySdkJsonSha256) { throw 'binary-sdk.json differs from distribution.json' }
                Install-NativeComponent (Join-Path $staging 'EngineSdk') (Join-Path $staging 'components')
                $null = New-Item -ItemType Directory -Path (Split-Path -Parent $sdkDir) -Force
                if (-not $alreadyInstalled) { [IO.Directory]::Move((Join-Path $staging 'EngineSdk'), $sdkDir) }
            } catch {
                Stop-Install 'ENGINE_INSTALL_EXTRACT_FAILED' "Unpacking failed: $($_.Exception.Message)" 'Check free space and that no program holds files in the folder, then run install.bat again.'
            } finally {
                if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
            }
            Write-Ok "SDK $($distribution.id) unpacked ($sdkDir)"
        }
    }
} elseif ($current) {
    $sdkDir = $current.sdk
    Write-Ok "SDK $($current.id) ($sdkDir)"
}

# ---------------------------------------------------------------- 5. record, command, PATH
Write-Step '5. The engine command'
$bin = Join-Path $InstallDir 'bin'
if (-not $WhatIf -and $sdkDir) {
    $null = New-Item -ItemType Directory -Path $bin -Force
    if ($distribution) {
        $catalog = Join-Path (Split-Path -Parent $sdkDir) 'distribution.json'
        if ($distribution.packs) { $distribution | Add-Member -NotePropertyName sourceFolder -NotePropertyValue (Split-Path -Parent $packagePath) -Force }
        if ($distribution.windowsNative -or -not (Test-Path -LiteralPath $catalog)) { Save-Json $distribution $catalog }
    }
    foreach ($name in 'engine.cmd', 'engine.ps1', 'install.ps1', 'install.bat', 'modules.ps1') {
        $source = Join-Path $here $name
        $target = Join-Path $bin $name
        if ((Test-Path -LiteralPath $source) -and ([IO.Path]::GetFullPath($source) -ne [IO.Path]::GetFullPath($target))) { Copy-Item -LiteralPath $source -Destination $target -Force }
    }
    $old = Read-Record
    $state = [ordered]@{
        schemaVersion = 1
        id = $(if ($distribution) { $distribution.id } else { $old.id })
        sdk = $sdkDir
        binarySdkJsonSha256 = (Get-Sha256 (Join-Path $sdkDir 'binary-sdk.json'))
        dotnet = $dotnet
        pwsh = $(if ($pwsh) { $pwsh.Path } else { $null })
        installedAtUtc = $(if ($old -and $distribution -and $old.id -eq $distribution.id) { $old.installedAtUtc } else { [DateTime]::UtcNow.ToString('o') })
        package = $(if ($distribution) { [ordered]@{ name = [IO.Path]::GetFileName($packagePath); sha256 = $distribution.packageSha256 } } else { $old.package })
        prerequisitesInstalled = @($(if ($old) { @($old.prerequisitesInstalled) } else { @() }) + $installed | Where-Object { $_ } | Select-Object -Unique)
        pathAdded = $(if ($old) { [bool]$old.pathAdded } else { $false })
    }
    Save-Json $state $record
    Write-Ok "Recorded in $record"
}
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
$onPath = $userPath -and ($userPath.Split(';') -contains $bin)
if ($onPath) { Write-Ok "$bin is on your user PATH: run engine from any folder." }
elseif ($NoPath -or $WhatIf) { Write-Info "Run $bin\engine.cmd (or add $bin to PATH: install.bat -AddToPath)." }
else {
    $add = $AddToPath
    if (-not $add) { $add = Confirm-Action "Add $bin to your user PATH (so 'engine' works in new windows)?" }
    if ($add) {
        [Environment]::SetEnvironmentVariable('Path', ((@($userPath.Split(';') | Where-Object { $_ }) + $bin) -join ';'), 'User')
        $state = Read-Record; $state.pathAdded = $true; Save-Json $state $record
        Write-Ok "Added $bin to your user PATH (open a new window to use 'engine')."
    } else { Write-Info "Not added. Run $bin\engine.cmd, or later: install.bat -AddToPath." }
}

# ---------------------------------------------------------------- 6. self-test
Write-Step '6. Self-test (a js-three game: create, build, --self-test, delete)'
$fresh = $distribution -and -not $alreadyInstalled
$runTest = ($fresh -or $SelfTest) -and -not $SkipSelfTest
if ($WhatIf) {
    Write-Info 'Would create a js-three game in a temporary folder, build it (the native shaderc, about 21 MB, comes from nuget.org on the first build), run it with --self-test and delete it.'
} elseif (-not $runTest) {
    Write-Info 'Skipped (already installed; install.bat -SelfTest runs it again).'
} elseif (-not $pwsh -or -not $dotnet) {
    Write-Warn 'ENGINE_INSTALL_SELFTEST_SKIPPED' 'PowerShell 7 or the .NET SDK is missing.' 'Install them and run install.bat -SelfTest.'
} elseif ($script:Problems.Contains('vulkan')) {
    Write-Warn 'ENGINE_INSTALL_SELFTEST_SKIPPED' 'Vulkan is not ready: the game could not draw.' 'Fix the driver, then run install.bat -SelfTest.'
} else {
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $shadercCached = Test-Path -LiteralPath (Join-Path $cache 'silk.net.shaderc.native\2.23.0\.nupkg.metadata') -PathType Leaf
    $online = $false
    if (-not $shadercCached -and -not (Test-Simulated 'offline')) {
        Write-Info 'Checking nuget.org for the first JS build (native shaderc, about 21 MB)...'
        try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12; $null = Invoke-WebRequest -Uri 'https://api.nuget.org/v3/index.json' -Method Head -UseBasicParsing -TimeoutSec 15; $online = $true } catch { $online = $false }
    }
    if (-not $online -and -not $shadercCached) {
        Write-Warn 'ENGINE_INSTALL_NUGET_OFFLINE' 'nuget.org cannot be reached: JS games get the native shaderc (Silk.NET.Shaderc.Native) from there on their first build (libnode is in the SDK).' 'Connect to the internet (or allow https://api.nuget.org through the proxy), then run install.bat -SelfTest.'
    } else {
        $logs = Join-Path $InstallDir 'logs'
        $null = New-Item -ItemType Directory -Path $logs -Force
        $stamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss')
        $log = Join-Path $logs "selftest-$stamp.log"
        $work = Join-Path $InstallDir ('selftest\' + $stamp)
        $game = Join-Path $work 'SelfTest'
        $out = Join-Path $work 'out'
        $env:DOTNET_ROOT = Split-Path -Parent $dotnet
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $step = 'create'
        $passed = $false
        $clock = [Diagnostics.Stopwatch]::StartNew()
        try {
            Write-Info 'Creating the game...'
            $code = Invoke-Logged $pwsh.Path @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $sdkDir 'new-game.ps1'), '-Template', 'js-three', '-Name', 'SelfTest', '-OutputDirectory', $game, '-Dotnet', $dotnet) $log
            if ($code -ne 0) { throw "new-game exit $code" }
            $step = 'build'
            Write-Info 'Building it (the first build restores packages; about 1 to 3 minutes)...'
            $code = Invoke-Logged $pwsh.Path @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $sdkDir 'build-game.ps1'), '-Project', $game, '-OutputDirectory', $out, '-Dotnet', $dotnet) $log
            if ($code -ne 0) { throw "build-game exit $code" }
            $step = 'run'
            Write-Info 'Running it with --self-test (a window opens for a moment)...'
            $before = (Get-Item -LiteralPath $log).Length
            $code = Invoke-Logged (Join-Path $out 'SelfTest.exe') @('--self-test') $log
            $text = [IO.File]::ReadAllText($log).Substring([int]$before)
            $passed = ($code -eq 0) -and ($text -match 'JS_GAME_SELF_TEST PASS')
            if (-not $passed) { throw 'the game did not report JS_GAME_SELF_TEST PASS' }
        } catch {
            [IO.File]::AppendAllText($log, "installer: $step failed: $($_.Exception.Message)`r`n", (Get-Utf8NoBom))
        } finally {
            Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
            $parent = Join-Path $InstallDir 'selftest'
            if ((Test-Path -LiteralPath $parent) -and -not (Get-ChildItem -LiteralPath $parent -Force | Select-Object -First 1)) { Remove-Item -LiteralPath $parent -Force }
        }
        if ($passed) { Write-Ok ("Self-test passed: js-three game created, built and drawn ({0:N0} s). Log: $log" -f $clock.Elapsed.TotalSeconds) }
        else {
            $hint = 'See the log; build-game prints the reason and the fix on its last lines.'
            if ($step -eq 'build' -and (Select-String -LiteralPath $log -Pattern 'NU1301|api.nuget.org' -Quiet)) { $hint = 'The build could not reach nuget.org for the native shaderc: connect, then run install.bat -SelfTest.' }
            if ($step -eq 'run') { $hint = 'The game did not draw: update the graphics driver; see the log for the reason.' }
            Stop-Install 'ENGINE_INSTALL_SELFTEST_FAILED' "Self-test failed at $step. Log: $log" $hint
        }
    }
}

Write-Step 'Done'
if ($WhatIf) {
    if ($planned.Count) { Write-Info 'Would install:'; foreach ($p in $planned) { Write-Info "  $p" } } else { Write-Info 'Nothing to install.' }
    exit 0
}
if ($installed.Count) { Write-Info "Installed now: $($installed -join '; ')" }
if ($script:Problems.Contains('vulkan')) { Write-Info 'The SDK is in place, but games cannot draw until the Vulkan problem above is fixed.' }
Write-Info 'Make a game:'
Write-Info '  engine new js-three MyGame C:\games\MyGame'
Write-Info '  cd C:\games\MyGame'
Write-Info '  engine build'
if (-not $script:Problems.Contains('vulkan')) { Write-Info '  engine dev          (window; saving src\*.js reloads the page)' }
Write-Info '  engine modules list'
if ($distribution.windowsNative) {
    Write-Info 'If windows-native is missing, get the matching ZIP. Replace D:\Downloads with its folder:'
    Write-Info '  engine modules add windows-native --source D:\Downloads'
}
if ($script:Problems.Contains('vulkan')) { Write-Info '  engine build -Runtime NativeAOT  (build only; needs windows-native and C++ tools)' }
else { Write-Info '  engine release      (needs windows-native, C++ tools and a working GPU)' }
Write-Info "Guide: $sdkDir\QUICKSTART.md"
exit 0
