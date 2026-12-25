# P6 fixed shaders retain the original independent a/b compilation on cache misses.
function Assert-EngineShaderCachePath {
    param([string]$Path)
    $taskCurrent = [IO.Path]::GetFullPath($Path)
    while ($taskCurrent) {
        if (Test-Path -LiteralPath $taskCurrent) {
            if ((Get-Item -LiteralPath $taskCurrent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw [Security.SecurityException]::new('P6 shader cache refuses redirected paths: ' + $taskCurrent)
            }
        }
        $taskParent = [IO.Path]::GetDirectoryName($taskCurrent.TrimEnd('\', '/'))
        if ($taskParent -eq $taskCurrent) { break }
        $taskCurrent = $taskParent
    }
}

function Get-EngineShaderCacheFiles {
    param([string]$Directory)
    Assert-EngineShaderCachePath $Directory
    foreach ($taskItem in Get-ChildItem -LiteralPath $Directory -Force | Sort-Object Name) {
        if ($taskItem.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw [Security.SecurityException]::new('P6 shader cache refuses redirected entries: ' + $taskItem.FullName) }
        if ($taskItem.PSIsContainer) { Get-EngineShaderCacheFiles $taskItem.FullName }
        else { $taskItem.FullName }
    }
}

function Assert-EngineShaderToolPath {
    param([string]$Path, [string]$ToolsRoot)
    $taskCurrent = [IO.Path]::GetFullPath($Path)
    while ($taskCurrent -ine $ToolsRoot) {
        if ((Get-Item -LiteralPath $taskCurrent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw [Security.SecurityException]::new('P6 shader tools refuse nested redirected paths: ' + $taskCurrent) }
        $taskCurrent = [IO.Path]::GetDirectoryName($taskCurrent)
        if (-not $taskCurrent) { throw 'P6 shader tool path escaped the read-only .tools root.' }
    }
}

function Open-EngineShaderCacheRead {
    param([string]$Path, [Collections.Generic.List[IO.FileStream]]$Locks)
    $taskStream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    $Locks.Add($taskStream)
    $taskHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskStream)).ToLowerInvariant()
    $taskStream.Position = 0
    [pscustomobject]@{ Path = $Path; Length = $taskStream.Length; Sha256 = $taskHash; Stream = $taskStream }
}

function Get-EngineP6ShaderInputs {
    param([string]$Root, [string]$PowerShell, [Collections.Generic.List[IO.FileStream]]$Locks)
    $taskSources = @(Get-EngineShaderCacheFiles (Join-Path $Root 'assets/shaders'))
    $taskSources += @((Join-Path $Root 'eng/build-p6-shaders.ps1'), (Join-Path $Root 'eng/shader-toolchain.json'), (Join-Path $Root 'eng/private/shader-build-cache.ps1'))
    $taskFiles = [Collections.Generic.List[object]]::new()
    $taskSourceRecords = @($taskSources | Sort-Object -Unique | ForEach-Object {
        Assert-EngineShaderCachePath $_
        $taskRecord = Open-EngineShaderCacheRead $_ $Locks
        $taskFiles.Add($taskRecord)
        [pscustomobject]@{ Path = [IO.Path]::GetRelativePath($Root, $_).Replace('\', '/'); Length = $taskRecord.Length; Sha256 = $taskRecord.Sha256 }
    })
    $taskLockRecord = @($taskFiles | Where-Object Path -CEQ (Join-Path $Root 'eng/shader-toolchain.json'))[0]
    $taskReader = [IO.StreamReader]::new($taskLockRecord.Stream, [Text.Encoding]::UTF8, $true, 1024, $true)
    try { $taskLock = $taskReader.ReadToEnd() | ConvertFrom-Json } finally { $taskReader.Dispose(); $taskLockRecord.Stream.Position = 0 }
    if ($taskLock.schemaVersion -ne 1 -or $taskLock.version -cnotmatch '^\d{4}\.\d+$' -or
        $taskLock.archive -cnotmatch '^slang-[A-Za-z0-9._-]+\.zip$' -or $taskLock.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
        $taskLock.host -cne 'windows-x86_64' -or $taskLock.target -cne 'spirv' -or $taskLock.profile -cne 'spirv_1_3') { throw 'Unsupported fixed P6 shader toolchain declaration.' }
    # A managed checkout may share its read-only .tools installation by junction.
    # It is not a write destination; full archive/installed-bin bytes are checked.
    $taskArchivePath = Join-Path $Root ('.tools/downloads/' + $taskLock.archive)
    $taskInstall = Join-Path $Root ('.tools/slang-' + $taskLock.version)
    Assert-EngineShaderToolPath $taskArchivePath (Join-Path $Root '.tools')
    Assert-EngineShaderToolPath (Join-Path $taskInstall 'bin') (Join-Path $Root '.tools')
    $taskArchive = Open-EngineShaderCacheRead $taskArchivePath $Locks
    if ($taskArchive.Sha256 -cne $taskLock.sha256) { throw 'P6 shader compiler archive differs from its fixed toolchain.' }
    $taskFiles.Add($taskArchive)
    $taskCompilerFiles = [Collections.Generic.List[object]]::new()
    $taskZip = [IO.Compression.ZipArchive]::new($taskArchive.Stream, [IO.Compression.ZipArchiveMode]::Read, $true)
    try {
        foreach ($taskEntry in $taskZip.Entries | Where-Object { $_.FullName -cmatch '^bin/[^/\\]+\.(exe|dll)$' } | Sort-Object FullName) {
            $taskStream = $taskEntry.Open()
            try { $taskExpected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskStream)).ToLowerInvariant() }
            finally { $taskStream.Dispose() }
            $taskActualPath = Join-Path $taskInstall $taskEntry.FullName
            Assert-EngineShaderToolPath $taskActualPath (Join-Path $Root '.tools')
            $taskActual = Open-EngineShaderCacheRead $taskActualPath $Locks
            if ($taskActual.Sha256 -cne $taskExpected) { throw ('P6 installed compiler bytes differ: ' + $taskEntry.FullName) }
            $taskFiles.Add($taskActual)
            $taskCompilerFiles.Add([pscustomobject]@{ Path = $taskEntry.FullName; Length = $taskActual.Length; Sha256 = $taskActual.Sha256 })
        }
    } finally { $taskZip.Dispose(); $taskArchive.Stream.Position = 0 }
    if ($taskCompilerFiles.Count -eq 0 -or @($taskCompilerFiles | Where-Object Path -CEQ 'bin/slangc.exe').Count -ne 1) { throw 'P6 shader toolchain has no verified compiler.' }
    $taskInstalledNames = @(Get-ChildItem -LiteralPath (Join-Path $taskInstall 'bin') -File -Force | Where-Object { $_.Extension -in @('.exe', '.dll') } | ForEach-Object { 'bin/' + $_.Name } | Sort-Object)
    if (($taskInstalledNames -join "`n") -cne (@($taskCompilerFiles.Path | Sort-Object) -join "`n")) { throw 'P6 installed compiler has unexpected or missing executable/DLL files.' }
    $taskPowerShellRecord = Open-EngineShaderCacheRead $PowerShell $Locks
    $taskFiles.Add($taskPowerShellRecord)
    $taskCanonical = [ordered]@{
        contract = 'p6-fixed-shader-cache-v1'; root = $Root.ToLowerInvariant()
        powerShell = [ordered]@{ path = $PowerShell.ToLowerInvariant(); sha256 = $taskPowerShellRecord.Sha256; version = $PSVersionTable.PSVersion.ToString() }
        sources = $taskSourceRecords; archive = [ordered]@{ name = $taskLock.archive; sha256 = $taskArchive.Sha256 }
        compilerFiles = @($taskCompilerFiles.ToArray())
    }
    $taskKey = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskCanonical | ConvertTo-Json -Depth 8 -Compress)))).ToLowerInvariant()
    [pscustomobject]@{
        Key = $taskKey; SourcePaths = @($taskSources | Sort-Object -Unique); Sources = $taskSourceRecords
        Files = @($taskFiles.ToArray()); CompilerFiles = @($taskCompilerFiles.ToArray()); InstalledBin = (Join-Path $taskInstall 'bin')
        Lock = $taskLock; LockSha256 = $taskLockRecord.Sha256; PowerShell = $PowerShell
    }
}

function Assert-EngineP6ShaderInputsUnchanged {
    param([string]$Root, [object]$Inputs)
    $taskSources = @(Get-EngineShaderCacheFiles (Join-Path $Root 'assets/shaders')) + @((Join-Path $Root 'eng/build-p6-shaders.ps1'), (Join-Path $Root 'eng/shader-toolchain.json'), (Join-Path $Root 'eng/private/shader-build-cache.ps1'))
    if ((@($taskSources | Sort-Object -Unique) -join "`n") -cne ($Inputs.SourcePaths -join "`n")) { throw 'P6 shader source inventory changed while preparing products.' }
    $taskNames = @(Get-ChildItem -LiteralPath $Inputs.InstalledBin -File -Force | Where-Object { $_.Extension -in @('.exe', '.dll') } | ForEach-Object { 'bin/' + $_.Name } | Sort-Object)
    if (($taskNames -join "`n") -cne (@($Inputs.CompilerFiles.Path | Sort-Object) -join "`n")) { throw 'P6 installed compiler inventory changed while preparing products.' }
}

function Get-EngineP6ShaderProductInventory {
    param([string]$Products, [Collections.Generic.List[IO.FileStream]]$Locks)
    @((Get-EngineShaderCacheFiles $Products) | Sort-Object | ForEach-Object {
        $taskRecord = Open-EngineShaderCacheRead $_ $Locks
        [pscustomobject]@{ Path = [IO.Path]::GetRelativePath($Products, $_).Replace('\', '/'); Length = $taskRecord.Length; Sha256 = $taskRecord.Sha256 }
    })
}

function Confirm-EngineP6ShaderReport {
    param([string]$Products, [object]$Inputs, [object[]]$Inventory)
    $taskReport = Get-Content -LiteralPath (Join-Path $Products 'report.json') -Raw | ConvertFrom-Json
    if ($taskReport.schemaVersion -ne 1 -or $taskReport.suiteVersion -cne 'p6-slang-fixed-shaders-v1' -or $taskReport.status -cne 'passed' -or
        $taskReport.repeatedBuildBytesEqual -ne $true -or $taskReport.toolchainLockSha256 -cne $Inputs.LockSha256 -or
        $taskReport.archiveSha256 -cne $Inputs.Lock.sha256 -or $taskReport.target -cne $Inputs.Lock.target -or $taskReport.profile -cne $Inputs.Lock.profile -or
        @($taskReport.products).Count -ne 18 -or @($taskReport.commands).Count -ne 19 -or @($taskReport.commands | Where-Object { $_.passed -ne $true -or $_.exitCode -ne 0 }).Count -ne 0) { throw 'P6 shader report is not the accepted independent a/b build.' }
    $taskExpectedPaths = @('report.json', 'compiler-version.log')
    foreach ($taskPass in @('a', 'b')) {
        foreach ($taskName in @('forward.vert.spv', 'forward.frag.spv', 'shadow.vert.spv', 'ui.vert.spv', 'ui.frag.spv', 'ui-overlay.vert.spv', 'ui-overlay.frag.spv', 'ui-overlay.blur.frag.spv', 'ui-overlay.backdrop.frag.spv')) {
            $taskPath = $taskPass + '/' + $taskName
            $taskExpectedPaths += @($taskPath, ($taskPath + '.reflection.json'))
            # The existing build script creates no log file for an empty compiler
            # output pipeline. If emitted, the log remains part of the exact receipt.
            $taskLogPath = $taskPass + '-' + $taskName + '.log'
            if ($Inventory.Path -ccontains $taskLogPath) { $taskExpectedPaths += $taskLogPath }
            $taskEntries = @($taskReport.products | Where-Object { $_.path -ceq $taskPath -and $_.pass -ceq $taskPass })
            if ($taskEntries.Count -ne 1) { throw 'P6 shader report has missing or duplicate products.' }
            $taskProduct = $taskEntries[0]
            $taskSpv = @($Inventory | Where-Object Path -CEQ $taskPath)
            $taskReflection = @($Inventory | Where-Object Path -CEQ ($taskPath + '.reflection.json'))
            $taskSource = @($Inputs.Sources | Where-Object Path -CEQ $taskProduct.source)
            if ($taskSpv.Count -ne 1 -or $taskReflection.Count -ne 1 -or $taskSource.Count -ne 1 -or
                $taskProduct.sha256 -cne $taskSpv[0].Sha256 -or $taskProduct.length -ne $taskSpv[0].Length -or
                $taskProduct.reflection -cne ($taskPath + '.reflection.json') -or $taskProduct.reflectionSha256 -cne $taskReflection[0].Sha256 -or
                $taskProduct.sourceSha256 -cne $taskSource[0].Sha256) { throw 'P6 shader product report bytes do not match accepted inputs/products.' }
            if ($taskPass -ceq 'a') {
                $taskOther = @($taskReport.products | Where-Object path -CEQ ('b/' + $taskName))
                if ($taskOther.Count -ne 1 -or $taskOther[0].sha256 -cne $taskProduct.sha256 -or $taskOther[0].reflectionSha256 -cne $taskProduct.reflectionSha256) { throw 'P6 independent shader/reflection products differ.' }
            }
        }
    }
    if ((@($Inventory.Path | Sort-Object) -join "`n") -cne (@($taskExpectedPaths | Sort-Object) -join "`n")) { throw 'P6 shader generation has missing or unexpected files.' }
    if (@($taskReport.compilerFiles).Count -ne $Inputs.CompilerFiles.Count) { throw 'P6 shader compiler proof count differs.' }
    foreach ($taskCompiler in $Inputs.CompilerFiles) {
        $taskMatching = @($taskReport.compilerFiles | Where-Object { $_.path -ceq $taskCompiler.Path -and $_.sha256 -ceq $taskCompiler.Sha256 })
        if ($taskMatching.Count -ne 1) { throw 'P6 shader compiler proof differs from the checked compiler.' }
    }
}

function Invoke-EngineP6ShaderBuild {
    param([string]$Root, [string]$PowerShell, [string]$Products)
    $taskInfo = [Diagnostics.ProcessStartInfo]::new($PowerShell)
    $taskInfo.WorkingDirectory = $Root; $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in @('-NoProfile', '-File', (Join-Path $Root 'eng/build-p6-shaders.ps1'), '-OutputDirectory', $Products)) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskOut = $taskProcess.StandardOutput.ReadToEndAsync(); $taskErr = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit()
        if ($taskProcess.ExitCode -ne 0) { throw ('P6 fixed shader build failed. ' + $taskOut.GetAwaiter().GetResult().Trim() + ' ' + $taskErr.GetAwaiter().GetResult().Trim()) }
        $null = $taskOut.GetAwaiter().GetResult(); $null = $taskErr.GetAwaiter().GetResult()
    } finally { $taskProcess.Dispose() }
}

function Get-EngineP6ShaderProduct {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root, [string]$CacheDirectory, [switch]$ForceRebuild)
    $taskClock = [Diagnostics.Stopwatch]::StartNew()
    $taskRoot = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    Assert-EngineShaderCachePath $taskRoot
    $taskBase = Join-Path $taskRoot '.cache/p6-shaders'
    $taskCache = $(if ($CacheDirectory) { [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($CacheDirectory)) { $CacheDirectory } else { Join-Path $taskRoot $CacheDirectory })) } else { $taskBase })
    if ($taskCache -ine $taskBase -and -not $taskCache.StartsWith($taskBase + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'P6 shader cache must remain in the workspace .cache/p6-shaders directory.' }
    Assert-EngineShaderCachePath $taskCache
    $null = New-Item -ItemType Directory -Path $taskCache -Force
    $taskReceiptPath = Join-Path $taskCache 'receipt.json'
    $taskLockPath = Join-Path $taskCache 'build.lock'
    Assert-EngineShaderCachePath $taskLockPath
    $taskCacheLock = $null
    $taskWait = [Diagnostics.Stopwatch]::StartNew()
    while ($null -eq $taskCacheLock) {
        try { $taskCacheLock = [IO.File]::Open($taskLockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
        catch [IO.IOException] { if ($taskWait.Elapsed.TotalSeconds -ge 60) { throw 'P6 shader cache is busy.' }; Start-Sleep -Milliseconds 100 }
    }
    $taskInputLocks = [Collections.Generic.List[IO.FileStream]]::new()
    $taskProductLocks = [Collections.Generic.List[IO.FileStream]]::new()
    try {
        $taskInputs = Get-EngineP6ShaderInputs $taskRoot (Get-Command pwsh -ErrorAction Stop).Source $taskInputLocks
        $taskHit = $false; $taskProducts = $null; $taskBuildMs = 0.0
        Assert-EngineShaderCachePath $taskReceiptPath
        if (-not $ForceRebuild -and (Test-Path -LiteralPath $taskReceiptPath -PathType Leaf)) {
            try {
                $taskReceipt = Get-Content -LiteralPath $taskReceiptPath -Raw | ConvertFrom-Json
                if ($taskReceipt.Schema -ne 1 -or $taskReceipt.Contract -cne 'p6-fixed-shader-cache-v1' -or $taskReceipt.InputKey -cne $taskInputs.Key -or
                    $taskReceipt.Generation -cnotmatch '^generation-[a-f0-9]{32}$' -or @($taskReceipt.Products).Count -lt 30 -or @($taskReceipt.Products).Count -gt 44) { throw 'Shader receipt is not current.' }
                $taskProducts = Join-Path $taskCache $taskReceipt.Generation
                $taskInventory = @(Get-EngineP6ShaderProductInventory $taskProducts $taskProductLocks)
                if (($taskInventory | ConvertTo-Json -Depth 4 -Compress) -cne ($taskReceipt.Products | ConvertTo-Json -Depth 4 -Compress)) { throw 'Shader generation bytes changed.' }
                Confirm-EngineP6ShaderReport $taskProducts $taskInputs $taskInventory
                $taskHit = $true
            } catch [Security.SecurityException] { throw }
            catch {
                foreach ($taskProductLock in $taskProductLocks) { $taskProductLock.Dispose() }
                $taskProductLocks.Clear()
                $taskProducts = $null
            }
        }
        if (-not $taskHit) {
            $taskGeneration = 'generation-' + [Guid]::NewGuid().ToString('N')
            $taskProducts = Join-Path $taskCache $taskGeneration
            Assert-EngineShaderCachePath $taskProducts
            $taskBuildClock = [Diagnostics.Stopwatch]::StartNew()
            Invoke-EngineP6ShaderBuild $taskRoot $taskInputs.PowerShell $taskProducts
            $taskBuildClock.Stop(); $taskBuildMs = $taskBuildClock.Elapsed.TotalMilliseconds
            Assert-EngineP6ShaderInputsUnchanged $taskRoot $taskInputs
            $taskInventory = @(Get-EngineP6ShaderProductInventory $taskProducts $taskProductLocks)
            Confirm-EngineP6ShaderReport $taskProducts $taskInputs $taskInventory
            Assert-EngineP6ShaderInputsUnchanged $taskRoot $taskInputs
            $taskReceipt = [ordered]@{ Schema = 1; Contract = 'p6-fixed-shader-cache-v1'; InputKey = $taskInputs.Key; Generation = $taskGeneration; Products = $taskInventory }
            Assert-EngineShaderCachePath $taskReceiptPath
            $taskTemporary = Join-Path $taskCache ('receipt-' + [Guid]::NewGuid().ToString('N') + '.tmp')
            $taskReceiptStream = [IO.File]::Open($taskTemporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try {
                $taskReceiptBytes = [Text.UTF8Encoding]::new($false).GetBytes(($taskReceipt | ConvertTo-Json -Depth 8))
                $taskReceiptStream.Write($taskReceiptBytes)
                $taskReceiptStream.Flush($true)
            } finally { $taskReceiptStream.Dispose() }
            [IO.File]::Move($taskTemporary, $taskReceiptPath, $true)
        }
        # No fallible validation follows a successful receipt exchange. Failed
        # candidates leave the previous receipt and generation untouched.
        if ($taskHit) { Assert-EngineP6ShaderInputsUnchanged $taskRoot $taskInputs }
        [pscustomobject]@{ Products = $taskProducts; CacheHit = $taskHit; TotalMs = $taskClock.Elapsed.TotalMilliseconds; BuildMs = $taskBuildMs; InputKey = $taskInputs.Key }
    } finally {
        foreach ($taskProductLock in $taskProductLocks) { $taskProductLock.Dispose() }
        foreach ($taskInputLock in $taskInputLocks) { $taskInputLock.Dispose() }
        $taskCacheLock.Dispose()
    }
}
