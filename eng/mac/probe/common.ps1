# All paths in the report except the native observations are relative to --out.
function Write-Result {
    $result.elapsedSeconds = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - $result.start
    [IO.File]::WriteAllText("$out/result.tmp", ($result | ConvertTo-Json -Depth 24))
    [IO.File]::Move("$out/result.tmp","$out/result.json",$true)
}

function Invoke-Stage($Name, [string[]]$Needs, [scriptblock]$Action) {
    $stage = $result.stages[$Name] = [ordered]@{status='running'}
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        $missing = @($Needs | Where-Object { $result.stages[$_].status -ne 'passed' })
        if ($missing.Count) {
            $stage.status = 'skipped'
            $stage.reason = 'Requires ' + ($missing -join ', ')
            return
        }
        Write-Host "[$Name]"
        Write-Result
        & $Action
        $stage.status = 'passed'
    } catch {
        $stage.status = 'failed'
        $stage.reason = $_.Exception.Message
        $stage.errorFile = "logs/$Name.error.txt"
        "$($_ | Out-String)$($_.ScriptStackTrace)" | Set-Content -LiteralPath "$out/$($stage.errorFile)"
        Write-Host "  failed: $($stage.reason)"
    } finally {
        $stage.seconds = [math]::Round($timer.Elapsed.TotalSeconds,3)
        Write-Result
    }
}

function New-Folder($Path) { [void][IO.Directory]::CreateDirectory($Path) }

function Get-Digest($File) { (Get-FileHash -LiteralPath $File).Hash.ToLowerInvariant() }

function Get-Bytes($Dir) {
    [long]$total = 0
    foreach ($f in Get-ChildItem -LiteralPath $Dir -File -Recurse -Force) { $total += $f.Length }
    return $total
}

function Start-Logged($Exe, [string[]]$Arguments, $Label, $Working = $out) {
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.WorkingDirectory = $Working
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $info.RedirectStandardError = $info.RedirectStandardInput = $true
    foreach ($a in $Arguments) { $info.ArgumentList.Add($a) }
    $record = [ordered]@{exe=$Exe; arguments=$Arguments; stdout="logs/$Label.log"; stderr="logs/$Label.stderr.log"}
    if (!$stage.commands) { $stage.commands = @() }
    $stage.commands += @($record)
    $proc = [Diagnostics.Process]::Start($info)
    $proc.StandardInput.Close()
    $record.pid = $proc.Id
    return @{process=$proc; record=$record; stdout=$proc.StandardOutput.ReadToEndAsync(); stderr=$proc.StandardError.ReadToEndAsync()}
}

function Complete-Logged($Job, $Timeout) {
    $proc = $Job.process
    $record = $Job.record
    try {
        if (!$proc.WaitForExit(1000 * $Timeout)) {
            $record.timedOut = $true
            $proc.Kill($true)
            if (!$proc.WaitForExit(5000)) { throw "Cannot stop $($proc.Id)" }
        }
        $record.exit = $proc.ExitCode
        foreach ($key in 'stdout','stderr') {
            if (!$Job[$key].Wait(5000)) { throw "$key pipe did not close" }
            [IO.File]::WriteAllText("$out/$($record[$key])",$Job[$key].Result)
        }
        if ($record.timedOut -or $record.exit -ne 0) { throw "Exit $($record.exit), see $($record.stdout) and $($record.stderr)" }
    } finally { $proc.Dispose() }
}

function Invoke-Logged($Exe, [string[]]$Arguments, $Label, $Timeout = 180, $Working = $out) {
    Complete-Logged (Start-Logged $Exe $Arguments $Label $Working) $Timeout
}

function Test-Downloads($List = "$PSScriptRoot/downloads.txt") {
    $result.downloads = [ordered]@{}
    foreach ($line in Get-Content -LiteralPath $List) {
        $bits,$hash,$bytes,$url = $line.Split(' ')
        $file = $url.Split('/')[-1]
        $path = "$out/downloads/$file"
        $entry = $result.downloads[$file] = [ordered]@{url=$url; algorithm="SHA$bits"; expected=$hash; expectedBytes=[long]$bytes}
        try {
            $entry.bytes = (Get-Item -LiteralPath $path).Length
            $entry.digest = (Get-FileHash -LiteralPath $path -Algorithm "SHA$bits").Hash.ToLowerInvariant()
            if ($entry.bytes -ne [long]$bytes -or $entry.digest -cne $hash) { throw "Digest or size mismatch" }
            if ($file.EndsWith('.nupkg')) { Copy-Item -LiteralPath $path -Destination "$out/feed" }
            $entry.status = 'passed'
        } catch { $entry.status = 'failed'; $entry.reason = $_.Exception.Message }
    }
    $failed = @($result.downloads.Keys | Where-Object { $result.downloads[$_].status -eq 'failed' })
    if ($failed.Count) { throw "Missing or invalid: $($failed -join ', ')" }
}

function Get-Verified($File) {
    if ($result.downloads[$File].status -ne 'passed') { throw "Missing or unverified: $File" }
    return "$out/downloads/$File"
}

function Expand-Library($Library, $Package) {
    $target = "$out/native/$Library"
    if ($Library -eq 'libMoltenVK.dylib') {
        Invoke-Logged tar @('-xf',(Get-Verified $Package),'-C',"$out/native",'MoltenVK/LICENSE',"MoltenVK/MoltenVK/dynamic/dylib/macOS/$Library") 'molten'
        Copy-Item -LiteralPath "$out/native/MoltenVK/MoltenVK/dynamic/dylib/macOS/$Library" -Destination $target
    } else {
        $zip = [IO.Compression.ZipFile]::OpenRead((Get-Verified $Package))
        try {
            $member = $zip.GetEntry("runtimes/osx-arm64/native/$Library")
            [IO.Compression.ZipFileExtensions]::ExtractToFile($member,$target)
        } finally { $zip.Dispose() }
    }
    $stage.bytes = (Get-Item -LiteralPath $target).Length
    $stage.sha256 = Get-Digest $target
}
