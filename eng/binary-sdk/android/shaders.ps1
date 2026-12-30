# Android always needs the standard page, including when the author lists only alternate scenes.
function Get-AndroidShaderRuns([string]$GameRoot) {
    $file = Join-Path $GameRoot 'shader-package.json'
    [ordered]@{query=''; frames=120}
    if (![IO.File]::Exists($file)) { return }
    try {
        $settings = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file)) -AsHashtable -DateKind String -NoEnumerate -ErrorAction Stop
        if ($settings -isnot [Collections.IDictionary] -or $settings['runs'] -isnot [array] -or !$settings.runs.Count) {
            throw 'expected {"runs":[{"query":"?scene=night","frames":120}]}'
        }
        foreach ($run in $settings.runs) {
            if ($run -isnot [Collections.IDictionary]) { throw 'each run must be an object' }
            $frames = 120
            $query = ''
            if ($run.Contains('frames')) { $frames = $run.frames }
            if ($run.Contains('query')) { $query = $run.query }
            if (($frames -isnot [long] -and $frames -isnot [int]) -or $frames -lt 1 -or $frames -gt [int]::MaxValue) {
                throw 'frames must be a positive 32-bit integer'
            }
            if ($query -isnot [string] -or $query.Contains([char]0)) { throw 'query must be a string without NUL' }
            [ordered]@{query=$query; frames=[int]$frames}
        }
    } catch { throw "JS_SHADER_PACKAGE_FAILED: shader-package.json $($_.Exception.Message)" }
}

# Same envelope as SpirvPackage.Write. Strict replay below checks the rules hash with the actual
# engine reader. Check all keys here too, including hidden objects which ordinary playback skips.
function Get-AndroidShaderPackage([string]$Package) {
    if (![IO.File]::Exists($Package)) { throw "WEBGL2_SHADER_PACKAGE_MISSING: $Package" }
    $bad = "WEBGL2_SHADER_PACKAGE_REFUSED: $Package"
    $data = [IO.File]::ReadAllBytes($Package)
    if ($data.Length -lt 76 -or [Text.Encoding]::ASCII.GetString($data,0,8) -cne 'WGL2PKG2') { throw "$bad (header)" }
    $end = $data.Length - 32
    $hash = [Security.Cryptography.SHA256]::Create()
    try { $sum = [Convert]::ToHexString($hash.ComputeHash($data,0,$end)) }
    finally { $hash.Dispose() }
    if ($sum -cne [Convert]::ToHexString($data,$end,32)) { throw "$bad (checksum)" }
    $count = [BitConverter]::ToInt32($data,40)
    $keys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $at = 44
    $last = ''
    for ($i=0; $i -lt $count; $i++) {
        if ($end - $at -lt 36) { throw "$bad (entry $i)" }
        $key = [Convert]::ToHexString($data,$at,32)
        if ([string]::CompareOrdinal($last,$key) -ge 0) { throw "$bad (duplicate or unordered key $key)" }
        [void]$keys.Add($key)
        $last = $key
        $words = [BitConverter]::ToInt32($data,$at+32)
        $at += 36
        if ($words -lt 5 -or 4L*$words -gt $end-$at -or [BitConverter]::ToInt32($data,$at) -ne 0x07230203) {
            throw "$bad (SPIR-V $key)"
        }
        $at += 4*$words
    }
    if ($at -ne $end -or $keys.Count -ne $count) { throw "$bad (length or count)" }
    return @{keys=$keys; bytes=$data.Length; sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)).ToLowerInvariant()}
}

function Invoke-AndroidShaderRun($Product,$Name,$Run,$Log,$Package,[switch]$Collect) {
    $argsList = @('--self-test','--size','720x1160','--frames',[string]$Run.frames)
    if ($Run.query) { $argsList += @('--query',$Run.query) }
    if ($Collect) { $argsList += @('--shader-package-out',$Package,'--collect-scenes') }
    else { $argsList += @('--shader-package',$Package) }
    $phase = if ($Collect) { 'collection' } else { 'replay' }
    $label = "$phase query='$($Run.query)' frames=$($Run.frames)"
    if (!$Name -or [IO.Path]::GetFileName($Name) -cne $Name) { throw "JS_SHADER_PACKAGE_FAILED: invalid product name $Name" }
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $Product "$Name.exe"))
    $start.WorkingDirectory = $Product
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    foreach ($value in $argsList) { $start.ArgumentList.Add($value) }
    try {
        $process = [Diagnostics.Process]::Start($start)
        try {
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            $process.WaitForExit()
            $exit = $process.ExitCode
            $output = $stdout.GetAwaiter().GetResult()
            $errors = $stderr.GetAwaiter().GetResult()
        } finally { $process.Dispose() }
    } catch { throw "ANDROID_COOK_GPU: $label $($_.Exception.Message)" }
    $text = $output + [Environment]::NewLine + $errors
    [IO.File]::WriteAllText($Log,$text)
    # A failed program can be reported in linkNotes even if other objects drew successfully.
    if ($text -match 'WEBGL2_SHADER_NOT_PACKAGED [^\r\n]*? [0-9a-f]{16}(?= is not in )') {
        throw "$($Matches[0]) $label. Add the missing scene to shader-package.json and build again."
    }
    if ($text -match 'WEBGL2_SHADER_PACKAGE_(MISSING|REFUSED|SPIRV): [^\r\n]+') { throw "$($Matches[0]) $label" }
    if ($exit -ne 0 -or $output -cnotmatch '(?ms)^JS_GAME_SELF_TEST PASS frames=\d+ draws=\d+ errors=0\r?\n(\{.*?^\})') {
        $reason = ($errors.Trim() -split '\r?\n' | Select-Object -First 5) -join ' '
        if (!$reason -and $output -match '(?m)^JS_GAME_SELF_TEST FAIL [^\r\n]+') { $reason = $Matches[0] }
        if (!$reason) { $reason = 'Check the Vulkan driver and the Windows shaderc installation.' }
        throw "ANDROID_COOK_GPU: Windows Vulkan self-test failed (exit $exit) $label $reason"
    }
    $s = ConvertFrom-Json -InputObject $Matches[1] -AsHashtable -DateKind String -ErrorAction Stop
    $failed = $s.linkNotes -match '^link failed:'
    if ($failed) { throw "JS_SHADER_PACKAGE_FAILED: $label $($failed[0])" }
    if ($s.mode -cne 'self-test' -or $s.frames -ne $Run.frames -or $s.draws -le 0 -or $s.page.errors -ne 0 -or
        $s.unfusedArithmetic -ne $true) {
        throw "JS_SHADER_PACKAGE_FAILED: self-test or UnfusedArithmetic mismatch $label"
    }
    if ($Collect) {
        if ($output -cnotmatch '(?m)^JS_GAME_COLLECT_SCENES (\{.*\})\r?\nJS_GAME_SHADER_PACKAGE (\d+) shaders ') {
            throw "JS_SHADER_PACKAGE_FAILED: no collection result $label"
        }
        $Run.collected = [int]$Matches[2]
        $Run.scenes = ConvertFrom-Json -InputObject $Matches[1] -AsHashtable -DateKind String -ErrorAction Stop
    } else {
        $p = $s.shaderPackage
        if (!$p -or $p.read -le 0 -or $p.notInPackage -ne 0 -or $s.shadersCompiled -ne 0 -or $s.pipelineList) {
            throw "WEBGL2_SHADER_PACKAGE_REFUSED: required package was not used exclusively $label"
        }
        $Run.replayed = $s.frames
        $Run.draws = $s.draws
        $Run.read = $p.read
        $Run.misses = $p.notInPackage
        $Run.compiled = $s.shadersCompiled
        $Run.shaders = $p.shaders
    }
}

function Test-AndroidShaderRuns([string]$GameRoot,[string]$Product,[string]$Name,[string]$Work,[string]$Package) {
    $runs = @(Get-AndroidShaderRuns $GameRoot)
    $info = Get-AndroidShaderPackage $Package
    # JsGame preloads pipelines.txt next to a package. Isolate playback so it tests the same
    # shaders (and only the shaders) that will be available in the APK.
    $dir = [IO.Directory]::CreateDirectory((Join-Path $Work ('replay-'+[guid]::NewGuid().ToString('N')))).FullName
    $copy = Join-Path $dir 'shaders.pkg'
    [IO.File]::Copy($Package,$copy)
    try {
        for ($i=0; $i -lt $runs.Count; $i++) {
            Invoke-AndroidShaderRun $Product $Name $runs[$i] "$dir/run-$i.log" $copy
            if ($runs[$i].shaders -ne $info.keys.Count) { throw "WEBGL2_SHADER_PACKAGE_REFUSED: count changed in run $i" }
        }
    } finally { [IO.File]::Delete($copy) }
    return [ordered]@{shaders=$info.keys.Count; bytes=$info.bytes; sha256=$info.sha256; unfusedArithmetic=$true; runs=$runs}
}

function Invoke-AndroidShaderCook([string]$GameRoot,[string]$Product,[string]$Name,[string]$Work,[string]$Package) {
    $runs = @(Get-AndroidShaderRuns $GameRoot)
    # The Windows writer merges with an existing file. Use a new one for each build and
    # verify that no key from a previous run was lost before replaying the complete union.
    $dir = [IO.Directory]::CreateDirectory((Join-Path $Work ('collect-'+[guid]::NewGuid().ToString('N')))).FullName
    $candidate = Join-Path $dir 'shaders.pkg'
    $previous = $null
    for ($i=0; $i -lt $runs.Count; $i++) {
        Invoke-AndroidShaderRun $Product $Name $runs[$i] "$dir/run-$i.log" $candidate -Collect
        $current = Get-AndroidShaderPackage $candidate
        if ($current.keys.Count -ne $runs[$i].collected -or ($i -gt 0 -and !$previous.IsSubsetOf($current.keys))) {
            throw "JS_SHADER_PACKAGE_FAILED: incomplete shader union in run $i"
        }
        $previous = $current.keys
    }
    $result = Test-AndroidShaderRuns $GameRoot $Product $Name $Work $candidate
    if ($runs.Count -ne $result.runs.Count) { throw 'JS_SHADER_PACKAGE_FAILED: shader-package.json changed during collection' }
    for ($i=0; $i -lt $runs.Count; $i++) {
        $replay = $result.runs[$i]
        if ($replay.query -cne $runs[$i].query -or $replay.frames -ne $runs[$i].frames) {
            throw 'JS_SHADER_PACKAGE_FAILED: shader-package.json changed during collection'
        }
        $replay.collected = $runs[$i].collected
        $replay.scenes = $runs[$i].scenes
    }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Package))
    [IO.File]::Move($candidate,$Package,$true)
    return $result
}
