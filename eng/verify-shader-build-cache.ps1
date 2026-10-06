#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory = ('artifacts/build-speed/shader-cache-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')))
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Shader cache evidence must remain in the workspace.' }
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) { throw 'Use an empty evidence directory.' }
$null = New-Item -ItemType Directory -Path $taskOutput -Force
. (Join-Path $PSScriptRoot 'private/shader-build-cache.ps1')
$taskCache = Join-Path $taskRoot ('.cache/p6-shaders/verify-' + [Guid]::NewGuid().ToString('N'))
$taskChecks = [Collections.Generic.List[object]]::new()
$taskStages = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'; $taskFailure = $null
function Confirm-ShaderCache([string]$Name, [bool]$Passed, [object]$Observed = $null) {
    $taskChecks.Add([ordered]@{ name = $Name; passed = $Passed; observed = $Observed })
    if (-not $Passed) { throw ('Shader cache verification failed: ' + $Name) }
}
function Invoke-ShaderCacheStage([string]$Name, [string]$Cache = $taskCache) {
    $taskValue = Get-EngineP6ShaderProduct -Root $taskRoot -CacheDirectory $Cache
    $taskStages.Add([ordered]@{ name = $Name; result = $taskValue })
    $taskValue
}
function Get-ShaderCacheSourceSnapshot {
    @((Get-EngineShaderCacheFiles (Join-Path $taskRoot 'assets/shaders')) + @((Join-Path $taskRoot 'eng/build-p6-shaders.ps1'), (Join-Path $taskRoot 'eng/shader-toolchain.json'), (Join-Path $taskRoot 'eng/private/shader-build-cache.ps1')) |
        Sort-Object | ForEach-Object { [ordered]@{ path = [IO.Path]::GetRelativePath($taskRoot, $_).Replace('\', '/'); sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() } })
}
function Get-ShaderCacheBinarySnapshot([string]$Products) {
    @((Get-EngineShaderCacheFiles $Products) | Where-Object { $_ -match '\.(spv|reflection\.json)$' } | Sort-Object | ForEach-Object {
        [ordered]@{ path = [IO.Path]::GetRelativePath($Products, $_).Replace('\', '/'); sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
}
$taskBefore = Get-ShaderCacheSourceSnapshot
$taskBefore | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskOutput 'source-before.json') -Encoding utf8
try {
    $taskCold = Invoke-ShaderCacheStage 'cold'
    Confirm-ShaderCache 'cold-runs-original-independent-a-b-build' (-not $taskCold.CacheHit -and $taskCold.BuildMs -gt 0 -and (Test-Path -LiteralPath (Join-Path $taskCold.Products 'a/forward.vert.spv')) -and (Test-Path -LiteralPath (Join-Path $taskCold.Products 'b/ui.frag.spv')))
    $taskOriginal = Get-ShaderCacheBinarySnapshot $taskCold.Products
    $taskOriginal | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskOutput 'original-products.json') -Encoding utf8
    Copy-Item -LiteralPath (Join-Path $taskCold.Products 'report.json') -Destination (Join-Path $taskOutput 'cold-build-report.json')
    $taskWarm = Invoke-ShaderCacheStage 'warm'
    Confirm-ShaderCache 'warm-validates-and-reuses-all-products-without-slang' ($taskWarm.CacheHit -and $taskWarm.BuildMs -eq 0 -and $taskWarm.Products -ceq $taskCold.Products -and $taskWarm.InputKey -ceq $taskCold.InputKey)
    $taskCorruptPath = Join-Path $taskCold.Products 'a/forward.frag.spv'
    $taskCorruptTime = (Get-Item -LiteralPath $taskCorruptPath).LastWriteTimeUtc
    $taskCorruptBytes = [IO.File]::ReadAllBytes($taskCorruptPath)
    $taskCorruptBytes[$taskCorruptBytes.Length - 1] = $taskCorruptBytes[$taskCorruptBytes.Length - 1] -bxor 1
    [IO.File]::WriteAllBytes($taskCorruptPath, $taskCorruptBytes)
    [IO.File]::SetLastWriteTimeUtc($taskCorruptPath, $taskCorruptTime)
    $taskRepair = Invoke-ShaderCacheStage 'corrupt-product-repair'
    Confirm-ShaderCache 'timestamp-preserving-corruption-builds-new-generation' (-not $taskRepair.CacheHit -and $taskRepair.Products -cne $taskCold.Products -and (Test-Path -LiteralPath $taskCold.Products) -and (Get-Item -LiteralPath $taskCorruptPath).LastWriteTimeUtc -eq $taskCorruptTime)
    Confirm-ShaderCache 'repaired-spv-and-reflection-equal-original-all-bytes' ((Get-ShaderCacheBinarySnapshot $taskRepair.Products | ConvertTo-Json -Depth 4 -Compress) -ceq ($taskOriginal | ConvertTo-Json -Depth 4 -Compress))
    $taskReceiptPath = Join-Path $taskCache 'receipt.json'
    Copy-Item -LiteralPath $taskReceiptPath -Destination (Join-Path $taskOutput 'accepted-before-bad-receipt.json')
    [IO.File]::WriteAllText($taskReceiptPath, '{"Schema":1,"Products":[null],"Generation":"../outside"')
    $taskReceiptRepair = Invoke-ShaderCacheStage 'bad-receipt-repair'
    Confirm-ShaderCache 'malformed-receipt-repaired-in-fresh-generation' (-not $taskReceiptRepair.CacheHit -and $taskReceiptRepair.Products -cne $taskRepair.Products -and (Test-Path -LiteralPath $taskRepair.Products))
    $taskStableReceipt = [IO.File]::ReadAllBytes($taskReceiptPath)
    $taskStableProducts = Get-ShaderCacheBinarySnapshot $taskReceiptRepair.Products
    $taskSavedBuild = (Get-Command Invoke-EngineP6ShaderBuild).ScriptBlock
    function Invoke-EngineP6ShaderBuild([string]$Root, [string]$PowerShell, [string]$Products) {
        $null = New-Item -ItemType Directory -Path $Products
        [IO.File]::WriteAllText((Join-Path $Products 'synthetic-failed-candidate.txt'), 'Synthetic failure control; installed tools and source are unchanged.')
        throw 'Synthetic P6 shader child failure control.'
    }
    $taskFailureRejected = $false
    try { $null = Get-EngineP6ShaderProduct -Root $taskRoot -CacheDirectory $taskCache -ForceRebuild }
    catch { $taskFailureRejected = $_.Exception.Message.Contains('Synthetic P6 shader child failure') }
    finally { Set-Item -Path Function:Invoke-EngineP6ShaderBuild -Value $taskSavedBuild }
    Confirm-ShaderCache 'failed-new-candidate-preserves-receipt-and-old-products' ($taskFailureRejected -and [Convert]::ToHexString([IO.File]::ReadAllBytes($taskReceiptPath)) -ceq [Convert]::ToHexString($taskStableReceipt) -and (Get-ShaderCacheBinarySnapshot $taskReceiptRepair.Products | ConvertTo-Json -Depth 4 -Compress) -ceq ($taskStableProducts | ConvertTo-Json -Depth 4 -Compress))
    $taskRecovery = Invoke-ShaderCacheStage 'after-failed-candidate'
    Confirm-ShaderCache 'old-accepted-generation-reusable-after-failure' ($taskRecovery.CacheHit -and $taskRecovery.Products -ceq $taskReceiptRepair.Products)
    Copy-Item -LiteralPath $taskReceiptPath -Destination (Join-Path $taskOutput 'accepted-after-failed-candidate.json')
    $taskConcurrency = Join-Path $taskCache 'concurrent'
    $taskChildPath = Join-Path $taskOutput 'concurrent-child.ps1'
    [IO.File]::WriteAllText($taskChildPath, 'param([string]$Root,[string]$Cache); $ErrorActionPreference="Stop"; . (Join-Path $Root "eng/private/shader-build-cache.ps1"); Get-EngineP6ShaderProduct -Root $Root -CacheDirectory $Cache | ConvertTo-Json -Compress')
    $taskChildren = [Collections.Generic.List[Diagnostics.Process]]::new()
    try {
        foreach ($taskIndex in 0..1) {
            $taskInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command pwsh).Source)
            $taskInfo.WorkingDirectory = $taskRoot; $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
            $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
            foreach ($taskArgument in @('-NoProfile', '-File', $taskChildPath, '-Root', $taskRoot, '-Cache', $taskConcurrency)) { $taskInfo.ArgumentList.Add($taskArgument) }
            $taskChildren.Add([Diagnostics.Process]::Start($taskInfo))
        }
        $taskConcurrentResults = @()
        foreach ($taskIndex in 0..1) {
            $taskProcess = $taskChildren[$taskIndex]
            $taskOut = $taskProcess.StandardOutput.ReadToEndAsync(); $taskErr = $taskProcess.StandardError.ReadToEndAsync()
            $taskProcess.WaitForExit()
            $taskText = $taskOut.GetAwaiter().GetResult()
            [IO.File]::WriteAllText((Join-Path $taskOutput ('concurrent-' + $taskIndex + '.stdout.log')), $taskText)
            [IO.File]::WriteAllText((Join-Path $taskOutput ('concurrent-' + $taskIndex + '.stderr.log')), $taskErr.GetAwaiter().GetResult())
            if ($taskProcess.ExitCode -ne 0) { throw 'Concurrent shader cache child failed.' }
            $taskConcurrentResults += @($taskText | ConvertFrom-Json)
        }
        Confirm-ShaderCache 'exclusive-cache-lock-compiles-once-for-two-processes' (@($taskConcurrentResults | Where-Object CacheHit -EQ $false).Count -eq 1 -and @($taskConcurrentResults | Where-Object CacheHit -EQ $true).Count -eq 1 -and $taskConcurrentResults[0].Products -ceq $taskConcurrentResults[1].Products) $taskConcurrentResults
    } finally { foreach ($taskProcess in $taskChildren) { $taskProcess.Dispose() } }
    $taskJunctionTarget = Join-Path $taskOutput 'junction-target'
    $null = New-Item -ItemType Directory -Path $taskJunctionTarget
    $taskAncestorLink = Join-Path $taskCache 'redirected-cache'
    $null = New-Item -ItemType Junction -Path $taskAncestorLink -Target $taskJunctionTarget
    $taskAncestorRejected = $false
    try { $null = Get-EngineP6ShaderProduct -Root $taskRoot -CacheDirectory (Join-Path $taskAncestorLink 'nested') }
    catch { $taskAncestorRejected = $_.Exception.Message.Contains('refuses redirected') }
    Confirm-ShaderCache 'ancestor-junction-rejected-before-output-write' ($taskAncestorRejected -and -not (Test-Path -LiteralPath (Join-Path $taskJunctionTarget 'nested')))
    $taskNestedLink = Join-Path $taskRecovery.Products 'a/redirected-products'
    $null = New-Item -ItemType Junction -Path $taskNestedLink -Target $taskJunctionTarget
    $taskNestedRejected = $false
    try { $null = Get-EngineP6ShaderProduct -Root $taskRoot -CacheDirectory $taskCache }
    catch { $taskNestedRejected = $_.Exception.Message.Contains('refuses redirected') }
    Confirm-ShaderCache 'nested-product-junction-rejected-with-old-receipt-retained' ($taskNestedRejected -and [Convert]::ToHexString([IO.File]::ReadAllBytes($taskReceiptPath)) -ceq [Convert]::ToHexString($taskStableReceipt) -and @(Get-ChildItem -LiteralPath $taskJunctionTarget -Force).Count -eq 0)
    $taskAfter = Get-ShaderCacheSourceSnapshot
    $taskAfter | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskOutput 'source-after.json') -Encoding utf8
    Confirm-ShaderCache 'all-keyed-engine-source-bytes-unchanged' (($taskBefore | ConvertTo-Json -Depth 4 -Compress) -ceq ($taskAfter | ConvertTo-Json -Depth 4 -Compress))
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    [ordered]@{
        schemaVersion = 1; status = $taskStatus; failure = $taskFailure; cacheDirectory = $taskCache
        checks = @($taskChecks.ToArray()); stages = @($taskStages.ToArray())
        scope = 'Fixed P6 shader products only. Cache miss executes original independent a/b builds. Every hit validates fixed archive and installed executable/DLL bytes plus exact accepted product/report/log bytes. Source/tool files are read-locked within each call. Synthetic failure and test-only product/receipt corruption and junction controls do not edit engine source or installed tools. Test-only old/failed generations and junction controls remain for inspection. No C# build, GPU, all shader families, or complete verify-suite certification.'
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output (Join-Path $taskOutput 'report.json')
