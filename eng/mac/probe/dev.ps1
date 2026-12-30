function Wait-Control($Path, $Reloads, $Failures) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 90) {
        if ($dev.job.process.HasExited) { throw 'Development process exited, see logs/dev.stderr.log' }
        if ([IO.File]::Exists($Path)) {
            $data = [IO.File]::ReadAllText($Path) | ConvertFrom-Json -AsHashtable
            if ($null -eq $Reloads -or ($data.reloads -eq $Reloads -and $data.failedReloads -eq $Failures)) { return $data }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Timed out waiting for $Path ($Reloads reloads, $Failures failures)"
}

# JsHtmlUi.Png.Encode emits RGBA8, one IDAT and unfiltered rows. The box
# rotates, so test its center colour, not equality of whole screenshots.
function Get-Center($Path) {
    $png = [IO.File]::ReadAllBytes($Path)
    if ([Convert]::ToHexString($png,0,8) -ne '89504E470D0A1A0A' -or
        [Text.Encoding]::ASCII.GetString($png,37,4) -ne 'IDAT' -or $png[25] -ne 6) { throw "Unexpected PNG: $Path" }
    $w = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,16))
    $h = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,20))
    $data = [IO.MemoryStream]::new($png,41,$png.Length-41,$false)
    $z = [IO.Compression.ZLibStream]::new($data,[IO.Compression.CompressionMode]::Decompress)
    try {
        $row = [byte[]]::new(1 + 4 * $w)
        for ($y=0; $y -le ($h -shr 1); $y++) { $z.ReadExactly($row,0,$row.Length) }
        if ($row[0] -ne 0) { throw 'Unexpected PNG filter' }
        $x = 1 + 4 * ($w -shr 1)
        return @([int]$row[$x],[int]$row[$x+1],[int]$row[$x+2])
    } finally { $z.Dispose(); $data.Dispose() }
}

function Save-Page($Text) {
    [IO.File]::WriteAllText("$test/edit.tmp",$Text)
    [IO.File]::Move("$test/edit.tmp","$test/src/index.js",$true)
}

function Invoke-Development {
    $dev = @{}
    $control = "$test/.cache/js-dev"
    Invoke-Stage devStart @('coreBuild','molten','node','shaderc') {
        $dev.original = [IO.File]::ReadAllText("$test/src/index.js")
        $dev.blue = $dev.original.Replace('0xe2703a','0x167cff')
        if ($dev.original -eq $dev.blue) { throw 'Template box colour missing' }
        $dev.job = Start-Logged $dotnet @("$out/core/Lake.dll",'--dev',$test,'--storage',"$out/dev-storage") dev
    }
    try {
        $previous = 'devStart'
        foreach ($step in 'initial','edit','invalid','repair') {
            $check = "dev-$step"
            Invoke-Stage $check @($previous) {
                switch ($step) {
                    initial { $good=0; $bad=0 }
                    edit    { $good=1; $bad=0; Save-Page $dev.blue }
                    invalid { $good=1; $bad=1; Save-Page ($dev.blue + [Environment]::NewLine + 'const probeBroken = ;') }
                    repair  { $good=2; $bad=1; Save-Page $dev.original }
                }
                $state = $stage.page = Wait-Control "$control/status.json" $good $bad
                if ($state.processId -ne $dev.job.process.Id -or $state.generation -ne ($good+1) -or
                    $state.ok -ne ($step -ne 'invalid')) { throw 'Unexpected process, generation or page status' }
                if ($step -eq 'invalid' -and $state.error -notmatch 'syntax|unexpected token') { throw 'Expected syntax error' }
            }
            Invoke-Stage "image-$step" @($check) {
                $png = "$out/logs/$step.png"
                $req = "$control/capture-$step"
                [IO.File]::WriteAllText("$req.tmp",$png)
                [IO.File]::Move("$req.tmp","$req.request")
                $capture = $stage.capture = Wait-Control "$req.done" $null $null
                $page = $result.stages[$check].page
                if (!$capture.ok -or $capture.generation -ne $page.generation -or $capture.pageOk -ne $page.ok -or
                    $capture.frame -le $page.frame) { throw 'No new frame from the expected generation' }
                $rgb = $stage.centerRgb = Get-Center $png
                $blue = $step -in 'edit','invalid'
                if (($blue -and $rgb[2] -le $rgb[0]) -or (!$blue -and $rgb[0] -le $rgb[2])) { throw 'Unexpected box colour' }
            }
            $previous = $check
        }
    } finally {
        Invoke-Stage devStop @('devStart') {
            try {
                if (!$dev.job.process.HasExited -and [IO.Directory]::Exists($control)) {
                    [IO.File]::WriteAllText("$control/stop.request",'stop')
                }
            } finally {
                Complete-Logged $dev.job 30
            }
            Read-Images dev "$out/core"
            if (Select-String -LiteralPath "$out/logs/dev.stderr.log" -Pattern 'JS_GAME_FRAME_FAILED' -Quiet) { throw 'Frame failure during dev' }
        }
        Invoke-Stage devSource @('devStart') {
            Save-Page $dev.original
            if ((Get-Digest "$test/src/index.js") -ne $result.stages.candidate.source) { throw 'Development source changed' }
        }
    }
}
