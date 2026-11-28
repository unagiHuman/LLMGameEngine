# NativeAOT Windows x64 tool discovery is shared only within this process tree.
# Receipts are rechecked on import/reuse; this is not a persistent toolchain cache.
. (Join-Path $PSScriptRoot '../binary-sdk/nativeaot-toolchain.ps1')
if (-not (Get-Variable taskNativeBuildEnvironments -Scope Script -ErrorAction SilentlyContinue)) {
    $script:taskNativeBuildEnvironments = @{}
}

function Invoke-EngineNativeProcess {
    param([string]$Executable, [string[]]$Arguments, [string]$WorkingDirectory, [hashtable]$Variables = @{}, [string]$RawArguments)
    $taskInfo = [Diagnostics.ProcessStartInfo]::new($Executable)
    $taskInfo.WorkingDirectory = $WorkingDirectory
    $taskInfo.UseShellExecute = $false
    $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true
    $taskInfo.RedirectStandardError = $true
    if ($RawArguments) { $taskInfo.Arguments = $RawArguments }
    else { foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) } }
    foreach ($taskName in $Variables.Keys) { $taskInfo.Environment[$taskName] = [string]$Variables[$taskName] }
    $taskClock = [Diagnostics.Stopwatch]::StartNew()
    $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskOut = $taskProcess.StandardOutput.ReadToEndAsync()
        $taskErr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit()
        $taskClock.Stop()
        [pscustomobject]@{
            ExitCode = $taskProcess.ExitCode
            StandardOutput = $taskOut.GetAwaiter().GetResult()
            StandardError = $taskErr.GetAwaiter().GetResult()
            WallClockMilliseconds = $taskClock.Elapsed.TotalMilliseconds
        }
    } finally { $taskProcess.Dispose() }
}

function Get-EngineNativeSelection {
    param([string]$Vswhere, [string]$WorkingDirectory)
    $taskResult = Invoke-EngineNativeProcess $Vswhere @(
        '-latest', '-prerelease', '-products', '*', '-requires',
        'Microsoft.VisualStudio.Component.VC.Tools.x86.x64', '-format', 'json', '-utf8') $WorkingDirectory
    if ($taskResult.ExitCode -ne 0) { throw 'NativeAOT Visual Studio selection failed.' }
    $taskInstances = @($taskResult.StandardOutput | ConvertFrom-Json)
    if ($taskInstances.Count -ne 1) { throw 'NativeAOT requires one selected Visual Studio C++ installation.' }
    [pscustomobject]@{
        Path = [IO.Path]::GetFullPath($taskInstances[0].installationPath)
        Version = [string]$taskInstances[0].installationVersion
    }
}

function Get-EngineNativeDirectoryKey {
    param([string]$Directory)
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { throw ('NativeAOT directory disappeared: ' + $Directory) }
    $taskEntries = @(Get-ChildItem -LiteralPath $Directory -Force | Sort-Object Name | ForEach-Object {
        $_.Name + '|' + [string]$_.Attributes + '|' + $(if ($_.PSIsContainer) { 'directory' } else { [string]$_.Length }) +
            '|' + [string]$_.LastWriteTimeUtc.Ticks
    })
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes(($taskEntries -join "`n")))).ToLowerInvariant()
}

function Test-EngineNativeToolPath {
    param([string]$ToolsDirectory)
    # PowerShell prepends its own installation directory when a child starts.
    # Accept that only when link/lib still resolve to the checked MSVC tools.
    foreach ($taskName in @('link.exe', 'lib.exe')) {
        $taskFound = $null
        foreach ($taskDirectory in $env:PATH.Split(';', [StringSplitOptions]::RemoveEmptyEntries)) {
            try {
                $taskCandidate = [IO.Path]::GetFullPath((Join-Path $taskDirectory.Trim('"') $taskName))
                if (Test-Path -LiteralPath $taskCandidate -PathType Leaf) { $taskFound = $taskCandidate; break }
            } catch { }
        }
        if ($taskFound -ine (Join-Path $ToolsDirectory $taskName)) { return $false }
    }
    return $true
}

function Get-EngineNativeEnvironmentFingerprint {
    param([object]$State)
    $taskCanonical = [ordered]@{
        schema = 1; architecture = 'x64'; version = $State.Version
        discovery = $State.Discovery.ToLowerInvariant(); targets = $State.Targets.ToLowerInvariant()
        vswhere = $State.Vswhere.ToLowerInvariant()
        selectionPath = $State.Selection.Path.ToLowerInvariant(); selectionVersion = $State.Selection.Version
        toolsDirectory = $State.ToolsDirectory.ToLowerInvariant(); libraryPath = $State.LibraryPath.ToLowerInvariant()
        windowsSdkVersion = $State.WindowsSdkVersion
        packageLibraryDirectories = @($State.PackageLibraryDirectories | Sort-Object | ForEach-Object { $_.ToLowerInvariant() })
        files = @($State.Files | Sort-Object Path | ForEach-Object { [ordered]@{ path = $_.Path.ToLowerInvariant(); sha256 = $_.Sha256 } })
        directories = @($State.Directories | Sort-Object Path | ForEach-Object { [ordered]@{ path = $_.Path.ToLowerInvariant(); key = $_.Key } })
    }
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes(($taskCanonical | ConvertTo-Json -Depth 8 -Compress)))).ToLowerInvariant()
}

function Test-EngineNativeEnvironmentState {
    param([object]$State, [string]$WorkingDirectory)
    try {
        $taskSelection = Get-EngineNativeSelection $State.Vswhere $WorkingDirectory
        if ($taskSelection.Path -cne $State.Selection.Path -or $taskSelection.Version -cne $State.Selection.Version) { return $false }
        if (-not $State.ToolsDirectory.StartsWith((Join-Path $taskSelection.Path 'VC/Tools/MSVC') + '\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
        $taskAuxiliary = Join-Path $taskSelection.Path 'VC/Auxiliary/Build'
        $taskRequiredFiles = @($State.Discovery, $State.Targets, $State.Vswhere,
            (Join-Path $State.ToolsDirectory 'link.exe'), (Join-Path $State.ToolsDirectory 'lib.exe'))
        $taskRequiredFiles += @(Get-ChildItem -LiteralPath $taskAuxiliary -File |
            Where-Object { $_.Extension -in @('.bat', '.txt') } | ForEach-Object { $_.FullName })
        if ((@($State.Files.Path | Sort-Object -Unique) -join "`n") -cne
            (@($taskRequiredFiles | Sort-Object -Unique) -join "`n")) { return $false }
        $taskLibraries = @($State.LibraryPath.Split(';', [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { [IO.Path]::GetFullPath($_) })
        if ($taskLibraries.Count -eq 0) { return $false }
        $taskRequiredDirectories = @($State.ToolsDirectory, $taskAuxiliary, (Join-Path $taskSelection.Path 'VC/Tools/MSVC')) + $taskLibraries + @($State.PackageLibraryDirectories)
        foreach ($taskLibrary in $taskLibraries) {
            if ($taskLibrary -match '^(.*[\\/]Lib)[\\/]\d+\.\d+\.\d+\.\d+[\\/](ucrt|um)[\\/]x64[\\/]?$') { $taskRequiredDirectories += $Matches[1] }
        }
        if ((@($State.Directories.Path | Sort-Object -Unique) -join "`n") -cne
            (@($taskRequiredDirectories | Sort-Object -Unique) -join "`n")) { return $false }
        foreach ($taskFile in $State.Files) {
            if ($taskFile.Sha256 -cnotmatch '^[0-9a-f]{64}$' -or -not (Test-Path -LiteralPath $taskFile.Path -PathType Leaf) -or
                (Get-FileHash -LiteralPath $taskFile.Path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskFile.Sha256) { return $false }
        }
        foreach ($taskDirectory in $State.Directories) {
            if ($taskDirectory.Key -cnotmatch '^[0-9a-f]{64}$' -or (Get-EngineNativeDirectoryKey $taskDirectory.Path) -cne $taskDirectory.Key) { return $false }
        }
        return $true
    } catch { return $false }
}

function Get-EngineNativeBuildEnvironment {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string]$PackagesRoot,
        [switch]$RequireExistingState)
    if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
        throw 'Shared NativeAOT tool discovery currently supports a Windows x64 build process only.'
    }
    $taskRoot = [IO.Path]::GetFullPath($Root)
    $taskPackages = [IO.Path]::GetFullPath($PackagesRoot)
    $taskVersion = [string](Get-Content -LiteralPath (Join-Path $taskRoot 'eng/dependencies.json') -Raw | ConvertFrom-Json).sdk.runtimeVersion
    if ($taskVersion -cnotmatch '^\d+\.\d+\.\d+$') { throw 'NativeAOT tool package version must be explicit.' }
    $taskBuild = Join-Path $taskPackages ('microsoft.dotnet.ilcompiler/' + $taskVersion + '/build')
    $taskDiscovery = Join-Path $taskBuild 'findvcvarsall.bat'
    $taskTargets = Join-Path $taskBuild 'Microsoft.NETCore.Native.Windows.targets'
    $taskProps = [xml](Get-Content -LiteralPath (Join-Path $taskRoot 'Directory.Build.props') -Raw)
    $taskSdkVersions = @($taskProps.SelectNodes('/Project/PropertyGroup/WindowsSdkPackageVersion'))
    if ($taskSdkVersions.Count -gt 1) { throw 'NativeAOT Windows SDK package version must be explicit.' }
    $taskSdkVersion = if ($taskSdkVersions.Count -eq 1) { [string]$taskSdkVersions[0].InnerText } else { '' }
    $taskPackageLibraries = @()
    if ($taskSdkVersion) {
        if ($taskSdkVersion -cnotmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'NativeAOT Windows SDK package version must be explicit.' }
        $taskSdkRoot = Join-Path $taskPackages ('microsoft.windows.sdk.cpp.x64/' + $taskSdkVersion + '/c')
        $taskPackageLibraries = @((Join-Path $taskSdkRoot 'um/x64'), (Join-Path $taskSdkRoot 'ucrt/x64'))
    }
    $taskVswhere = Get-NativeAotVswhere
    foreach ($taskFile in @($taskDiscovery, $taskTargets)) {
        if (-not (Test-Path -LiteralPath $taskFile -PathType Leaf)) { throw ('NativeAOT tool prerequisite missing: ' + $taskFile) }
    }
    $taskKey = $taskDiscovery.ToLowerInvariant() + '|' + $taskSdkVersion
    $taskClock = [Diagnostics.Stopwatch]::StartNew()
    $taskState = $script:taskNativeBuildEnvironments[$taskKey]
    $taskOrigin = 'process-cache'
    if ($taskState -and -not (Test-EngineNativeEnvironmentState $taskState $taskRoot)) {
        $script:taskNativeBuildEnvironments.Remove($taskKey)
        $taskState = $null
    }
    if (-not $taskState -and $env:ENGINE_NATIVE_BUILD_ENVIRONMENT_V1) {
        try {
            $taskImported = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($env:ENGINE_NATIVE_BUILD_ENVIRONMENT_V1)) | ConvertFrom-Json
            if ($taskImported.Schema -eq 1 -and $taskImported.Discovery -ceq $taskDiscovery -and
                $taskImported.Targets -ceq $taskTargets -and $taskImported.Vswhere -ceq $taskVswhere -and
                $taskImported.Version -ceq $taskVersion -and $env:LIB -ceq $taskImported.LibraryPath -and
                $taskImported.WindowsSdkVersion -ceq $taskSdkVersion -and
                (@($taskImported.PackageLibraryDirectories) -join ';') -ceq ($taskPackageLibraries -join ';') -and
                (Test-EngineNativeToolPath $taskImported.ToolsDirectory) -and
                $env:IlcUseEnvironmentalTools -ceq 'true' -and
                (Test-EngineNativeEnvironmentState $taskImported $taskRoot)) {
                $taskState = $taskImported
                $taskOrigin = 'inherited-checked'
            }
        } catch { $taskState = $null }
    }
    if (-not $taskState) {
        if ($RequireExistingState) { throw 'NativeAOT checked environment unavailable; rediscover.' }
        $taskOrigin = 'discovery'
        # Match the pinned ILCompiler's two-line tools-directory# / LIB protocol.
        if ($taskDiscovery -match '["%\^&|<>!\r\n]') { throw 'Invalid NativeAOT discovery path.' }
        # cmd.exe uses its own quoting grammar; ArgumentList would backslash-escape
        # these quotes as if the batch interpreter were a normal argv consumer.
        $taskResult = Invoke-EngineNativeProcess -Executable $env:ComSpec -WorkingDirectory $taskRoot -Variables @{PATH = Add-NativeAotInstallerPath $taskVswhere $env:PATH} -RawArguments ('/d /v:off /s /c "chcp 65001 >nul & call "' + $taskDiscovery + '" x64"')
        $taskLines = @($taskResult.StandardOutput -split '\r?\n' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        if ($taskResult.ExitCode -ne 0 -or $taskLines.Count -ne 2 -or -not $taskLines[0].EndsWith('#')) {
            throw ('NativeAOT tool discovery failed or returned an unsupported format. ' + $taskResult.StandardError.Trim())
        }
        $taskTools = [IO.Path]::GetFullPath($taskLines[0].Substring(0, $taskLines[0].Length - 1)).TrimEnd('\', '/')
        $taskLibraries = @($taskLines[1].Split(';', [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { [IO.Path]::GetFullPath($_) })
        if ($taskLibraries.Count -eq 0) { throw 'NativeAOT discovery returned no library directories.' }
        $taskSelection = Get-EngineNativeSelection $taskVswhere $taskRoot
        if (-not $taskTools.StartsWith((Join-Path $taskSelection.Path 'VC/Tools/MSVC') + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'NativeAOT discovery selected tools outside the current Visual Studio installation.'
        }
        $taskAuxiliary = Join-Path $taskSelection.Path 'VC/Auxiliary/Build'
        $taskFiles = @($taskDiscovery, $taskTargets, $taskVswhere, (Join-Path $taskTools 'link.exe'), (Join-Path $taskTools 'lib.exe'))
        $taskFiles += @(Get-ChildItem -LiteralPath $taskAuxiliary -File | Where-Object { $_.Extension -in @('.bat', '.txt') } | ForEach-Object { $_.FullName })
        $taskDirectories = @($taskTools, $taskAuxiliary, (Join-Path $taskSelection.Path 'VC/Tools/MSVC')) + $taskLibraries + $taskPackageLibraries
        foreach ($taskLibrary in $taskLibraries) {
            if ($taskLibrary -match '^(.*[\\/]Lib)[\\/]\d+\.\d+\.\d+\.\d+[\\/](ucrt|um)[\\/]x64[\\/]?$') { $taskDirectories += $Matches[1] }
        }
        $taskState = [pscustomobject]@{
            Schema = 1; Version = $taskVersion; Discovery = $taskDiscovery; Targets = $taskTargets
            Vswhere = $taskVswhere; Selection = $taskSelection; ToolsDirectory = $taskTools
            LibraryPath = $taskLines[1]
            WindowsSdkVersion = $taskSdkVersion; PackageLibraryDirectories = $taskPackageLibraries
            Files = @($taskFiles | Sort-Object -Unique | ForEach-Object {
                [pscustomobject]@{ Path = $_; Sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() }
            })
            Directories = @($taskDirectories | Sort-Object -Unique | ForEach-Object {
                [pscustomobject]@{ Path = $_; Key = Get-EngineNativeDirectoryKey $_ }
            })
        }
    }
    $script:taskNativeBuildEnvironments[$taskKey] = $taskState
    $taskFingerprint = Get-EngineNativeEnvironmentFingerprint $taskState
    $taskClock.Stop()
    [pscustomobject]@{
        Key = $taskKey; Origin = $taskOrigin; PreparationMilliseconds = $taskClock.Elapsed.TotalMilliseconds
        Fingerprint = $taskFingerprint
        ToolsDirectory = $taskState.ToolsDirectory; LibraryPath = $taskState.LibraryPath
    }
}

function Invoke-EngineNativeBuildCommand {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Environment,
        [Parameter(Mandatory)][string]$Executable,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Arguments,
        [Parameter(Mandatory)][string]$WorkingDirectory,
        [hashtable]$Variables = @{}
    )
    $taskCommandClock = [Diagnostics.Stopwatch]::StartNew()
    $taskState = $script:taskNativeBuildEnvironments[$Environment.Key]
    if (-not $taskState) { throw 'NativeAOT environment is not owned by this process; obtain a checked environment first.' }
    $taskLocks = [Collections.Generic.List[IO.FileStream]]::new()
    try {
        # Lock the selected executables and discovery inputs for the entire child lifetime.
        # Library contents are not authenticated here; directory metadata detects ordinary
        # SDK/library changes before/after the child, without hashing the whole Windows SDK.
        foreach ($taskFile in $taskState.Files) {
            $taskLocks.Add([IO.File]::Open($taskFile.Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read))
        }
        if (-not (Test-EngineNativeEnvironmentState $taskState $WorkingDirectory)) { throw 'NativeAOT tools changed before the build; rediscover and retry.' }
        $taskReceipt = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($taskState | ConvertTo-Json -Depth 8 -Compress)))
        $taskVariables = @{
            PATH = $taskState.ToolsDirectory + ';' + (Add-NativeAotInstallerPath $taskState.Vswhere $env:PATH)
            LIB = $taskState.LibraryPath
            IlcUseEnvironmentalTools = 'true'
            ENGINE_NATIVE_BUILD_ENVIRONMENT_V1 = $taskReceipt
        }
        foreach ($taskName in $Variables.Keys) {
            if ($taskVariables.ContainsKey($taskName)) { throw ('Cannot override checked NativeAOT variable: ' + $taskName) }
            $taskVariables[$taskName] = $Variables[$taskName]
        }
        $taskResult = Invoke-EngineNativeProcess $Executable $Arguments $WorkingDirectory $taskVariables
        if (-not (Test-EngineNativeEnvironmentState $taskState $WorkingDirectory)) { throw 'NativeAOT tool or library directories changed during the build; candidate rejected.' }
        $taskResult | Add-Member -NotePropertyName ChildWallClockMilliseconds -NotePropertyValue $taskResult.WallClockMilliseconds
        $taskResult.WallClockMilliseconds = $taskCommandClock.Elapsed.TotalMilliseconds
        return $taskResult
    } catch {
        $script:taskNativeBuildEnvironments.Remove($Environment.Key)
        throw
    } finally {
        foreach ($taskLock in $taskLocks) { $taskLock.Dispose() }
    }
}
