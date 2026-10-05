# Stable local CoreCLR products. A receipt is accepted only with matching input and output bytes.
function Get-EngineCliInputKey([string]$Root, [string]$Project, [string]$Dotnet) {
    $taskFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskProjects = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskQueue = [Collections.Generic.Queue[string]]::new(); $taskQueue.Enqueue($Project)
    while ($taskQueue.Count -gt 0) {
        $taskProjectPath = [IO.Path]::GetFullPath($taskQueue.Dequeue())
        if (-not $taskProjects.Add($taskProjectPath)) { continue }
        $taskDirectory = [IO.Path]::GetDirectoryName($taskProjectPath)
        foreach ($taskFile in Get-ChildItem -LiteralPath $taskDirectory -File -Recurse) {
            $taskRelative = [IO.Path]::GetRelativePath($taskDirectory, $taskFile.FullName)
            if ($taskRelative -match '(^|[\\/])(bin|obj)([\\/]|$)') { continue }
            if ($taskFile.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'CLI cache does not accept redirected source files.' }
            $null = $taskFiles.Add($taskFile.FullName)
        }
        [xml]$taskXml = Get-Content -LiteralPath $taskProjectPath -Raw
        foreach ($taskItem in $taskXml.SelectNodes('//ProjectReference | //Compile[@Include] | //Import[@Project]')) {
            $taskInclude = if ($taskItem.LocalName -eq 'Import') { [string]$taskItem.Project } else { [string]$taskItem.Include }
            if ($taskInclude -match '\$\(|[?*;]') { throw 'CLI cache requires explicit source and project paths.' }
            $taskIncludedPath = [IO.Path]::GetFullPath((Join-Path $taskDirectory $taskInclude))
            if (-not (Test-Path -LiteralPath $taskIncludedPath -PathType Leaf)) { throw 'CLI input is missing.' }
            if ($taskItem.LocalName -eq 'ProjectReference') { $taskQueue.Enqueue($taskIncludedPath) }
            else { $null = $taskFiles.Add($taskIncludedPath) }
        }
        $taskParent = $taskDirectory
        while ($taskParent) {
            foreach ($taskBuildFile in @('Directory.Build.props','Directory.Build.targets','Directory.Packages.props','NuGet.Config','nuget.config','global.json')) {
                $taskCandidate = Join-Path $taskParent $taskBuildFile
                if (Test-Path -LiteralPath $taskCandidate -PathType Leaf) { $null = $taskFiles.Add($taskCandidate) }
            }
            $taskParent = [IO.Path]::GetDirectoryName($taskParent)
        }
    }
    $null = $taskFiles.Add($Dotnet)
    $null = $taskFiles.Add((Join-Path $Root 'eng/private/cli-build-cache.ps1'))
    $taskSdkVersion = (Get-Content -LiteralPath (Join-Path $Root 'global.json') -Raw | ConvertFrom-Json).sdk.version
    $taskSdkPath = Join-Path ([IO.Path]::GetDirectoryName($Dotnet)) ('sdk/' + $taskSdkVersion)
    foreach ($taskSdkFile in Get-ChildItem -LiteralPath $taskSdkPath -File -Recurse) {
        if ($taskSdkFile.Extension -cin @('.props','.targets') -or $taskSdkFile.Name -cin @('MSBuild.dll','Microsoft.Build.dll','csc.dll','Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll')) {
            $null = $taskFiles.Add($taskSdkFile.FullName)
        }
    }
    $taskLines = [Collections.Generic.List[string]]::new()
    $taskLines.Add('engine-cli-build-v1|Release|win-x64|restore-aot-lock|build-coreclr-full-on-miss|audit-off|shared-artifacts')
    foreach ($taskFile in ($taskFiles | Sort-Object -CaseSensitive)) {
        $taskLines.Add($taskFile + ':' + (Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash)
    }
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskLines -join "`n"))).ToLowerInvariant()
}

function Invoke-EngineCliBuildStage([string]$Root, [string]$Dotnet, [string[]]$Arguments) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new($Dotnet)
    $taskInfo.WorkingDirectory = $Root; $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
    $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskOut = $taskProcess.StandardOutput.ReadToEndAsync(); $taskError = $taskProcess.StandardError.ReadToEndAsync()
        $taskProcess.WaitForExit()
        [Console]::Error.Write($taskOut.GetAwaiter().GetResult()); [Console]::Error.Write($taskError.GetAwaiter().GetResult())
        if ($taskProcess.ExitCode -ne 0) { throw 'CLI build failed.' }
    } finally { $taskProcess.Dispose() }
}

function Get-EngineCliProduct([string]$Root, [string]$Project, [string]$Identity, [string]$Assembly) {
    if ($Identity -cnotmatch '^[a-z][a-z0-9-]{0,63}$' -or $Assembly -cnotmatch '^[A-Za-z][A-Za-z0-9.]{0,127}$') { throw 'Invalid CLI cache identity.' }
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    $taskDotnet = Join-Path $Root '.tools/dotnet/dotnet.exe'
    $taskProject = [IO.Path]::GetFullPath((Join-Path $Root $Project))
    $taskCacheRoot = Join-Path $Root '.cache/cli-build'
    $taskProducts = Join-Path $taskCacheRoot ('products/' + $Identity)
    $taskReceipt = Join-Path $taskCacheRoot ($Identity + '.json')
    $taskArtifacts = Join-Path $taskCacheRoot 'artifacts'
    $null = New-Item -ItemType Directory -Path $taskCacheRoot -Force
    # All CLI builds share reference-project obj. Serialize both receipt checks and mutations.
    $taskLock = $null; $taskLockWatch = [Diagnostics.Stopwatch]::StartNew()
    while (-not $taskLock) {
        try { $taskLock = [IO.File]::Open((Join-Path $taskCacheRoot 'build.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None) }
        catch [IO.IOException] { if ($taskLockWatch.Elapsed.TotalSeconds -ge 60) { throw 'CLI build cache is busy.' }; Start-Sleep -Milliseconds 100 }
    }
    try {
        $taskKey = Get-EngineCliInputKey $Root $taskProject $taskDotnet
        $taskHit = $false
        if ((Test-Path -LiteralPath $taskReceipt -PathType Leaf) -and (Get-Item -LiteralPath $taskReceipt).Length -le 262144) {
            try {
                $taskSaved = Get-Content -LiteralPath $taskReceipt -Raw | ConvertFrom-Json
                $taskHit = $taskSaved.schema -eq 1 -and $taskSaved.inputKey -ceq $taskKey -and $taskSaved.assembly -ceq $Assembly -and @($taskSaved.files).Count -in 1..128
                $taskNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
                if ($taskHit) {
                    foreach ($taskFile in $taskSaved.files) {
                        if ([IO.Path]::GetFileName([string]$taskFile.name) -cne $taskFile.name -or -not $taskNames.Add($taskFile.name) -or $taskFile.sha256 -cnotmatch '^[a-f0-9]{64}$') { $taskHit = $false; break }
                        $taskPath = Join-Path $taskProducts $taskFile.name
                        if (-not (Test-Path -LiteralPath $taskPath -PathType Leaf) -or (Get-Item -LiteralPath $taskPath).Length -ne $taskFile.bytes -or (Get-FileHash -LiteralPath $taskPath).Hash.ToLowerInvariant() -cne $taskFile.sha256) { $taskHit = $false; break }
                    }
                    foreach ($taskRequired in @(($Assembly + '.dll'), ($Assembly + '.deps.json'), ($Assembly + '.runtimeconfig.json'))) {
                        if (-not $taskNames.Contains($taskRequired)) { $taskHit = $false }
                    }
                    if (@(Get-ChildItem -LiteralPath $taskProducts -File).Count -ne $taskNames.Count -or @(Get-ChildItem -LiteralPath $taskProducts -Directory).Count -ne 0) { $taskHit = $false }
                }
            } catch { $taskHit = $false }
        }
        $taskRestoreMs = 0.0; $taskBuildMs = 0.0
        if (-not $taskHit) {
            [Console]::Error.WriteLine('[startup] CoreCLR products changed: restore/build')
            $taskStage = [Diagnostics.Stopwatch]::StartNew()
            Invoke-EngineCliBuildStage $Root $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','-p:NuGetAudit=false','--locked-mode','--artifacts-path',$taskArtifacts)
            $taskRestoreMs = $taskStage.Elapsed.TotalMilliseconds; $taskStage.Restart()
            # A hash mismatch can include changed bytes with preserved timestamps or a corrupt output.
            # Do not let timestamp-only MSBuild incrementality bless that output with a new receipt.
            Invoke-EngineCliBuildStage $Root $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','-p:PublishAot=false','-p:NuGetAudit=false','--no-restore','--no-incremental','--artifacts-path',$taskArtifacts,'-o',$taskProducts)
            $taskBuildMs = $taskStage.Elapsed.TotalMilliseconds
            if ((Get-EngineCliInputKey $Root $taskProject $taskDotnet) -cne $taskKey) { throw 'CLI source changed during build; retry with stable inputs.' }
            $taskFiles = @(Get-ChildItem -LiteralPath $taskProducts -File | Sort-Object Name | ForEach-Object {
                [pscustomobject]@{ name=$_.Name; bytes=$_.Length; sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant() }
            })
            # These hosts currently produce flat outputs. Future satellite/native directories must
            # receive a recursive receipt before reuse; a normal build still remains available.
            if (@(Get-ChildItem -LiteralPath $taskProducts -Directory).Count -eq 0) {
                $taskNewReceipt = [pscustomobject]@{ schema=1; inputKey=$taskKey; assembly=$Assembly; files=$taskFiles }
                $taskTemporary = $taskReceipt + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
                try {
                    [IO.File]::WriteAllText($taskTemporary, ($taskNewReceipt | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
                    [IO.File]::Move($taskTemporary,$taskReceipt,$true)
                } finally { if (Test-Path -LiteralPath $taskTemporary) { Remove-Item -LiteralPath $taskTemporary } }
            } else { [Console]::Error.WriteLine('[startup] Product subdirectories present; build reuse disabled') }
        } else { [Console]::Error.WriteLine('[startup] CoreCLR products reused; restore/build skipped') }
        [pscustomobject]@{ Products=$taskProducts; CacheHit=$taskHit; InputKey=$taskKey; TotalMs=$taskWatch.Elapsed.TotalMilliseconds; RestoreMs=$taskRestoreMs; BuildMs=$taskBuildMs }
    } finally { $taskLock.Dispose() }
}
