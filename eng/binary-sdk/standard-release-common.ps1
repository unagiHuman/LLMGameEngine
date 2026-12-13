# Common helpers for the opt-in standard distribution adapters.
function Assert-StandardInputs([object]$Context) {
    foreach($item in @(@($Context.declarationPath,$Context.declarationSha256),@($Context.hook,$Context.hookSha256),@($Context.inputPath,$Context.inputSha256))){
        $path=$item[0];$expected=$item[1]
        if($path -and (-not(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expected)){throw 'DISTRIBUTION_DECLARATION: verification input changed'}
    }
}
function Assert-StandardKeys([object]$Value,[string[]]$Allowed) {
    foreach($key in $Value.PSObject.Properties.Name){if($key -cnotin $Allowed){throw "DISTRIBUTION_DECLARATION: unknown field $key"}}
}
function Add-SkeletonRuntimeShaders([string]$Sdk,[string]$Product,[string]$ManifestHash,[bool]$Copy) {
    Add-StandardSdkFiles $Sdk $Product $ManifestHash @('shaders') $Copy -AllowIdentical -ExcludeDevelopmentShader
}

function Add-StandardSdkFiles([string]$Sdk,[string]$Product,[string]$ManifestHash,[string[]]$Paths,[bool]$Copy,
    [switch]$AllowIdentical,[switch]$ExcludeDevelopmentShader) {
    if(-not $Paths -or $Paths.Count -eq 0){return}
    $Sdk=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Sdk));$Product=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Product))
    if(-not [IO.Directory]::Exists($Product) -or (([IO.File]::GetAttributes($Product) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'DISTRIBUTION_PRODUCT_LINK'}
    $manifestPath=Join-Path $Sdk 'binary-sdk.json'
    if((Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $ManifestHash){throw 'DISTRIBUTION_DECLARATION: SDK manifest changed'}
    $manifest=Get-Content -LiteralPath $manifestPath -Raw|ConvertFrom-Json
    $selected=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($prefix in $Paths){
        $entries=@($manifest.files|Where-Object {$_.path -ceq $prefix -or $_.path.StartsWith($prefix+'/',[StringComparison]::Ordinal)})
        if($entries.Count -eq 0){throw "DISTRIBUTION_DECLARATION: SDK path is not a payload: $prefix"}
        foreach($entry in $entries){
            # Windows skeleton products take the Vulkan fixed shaders only: no development shader, no WebGPU surface package.
            if($ExcludeDevelopmentShader -and ($entry.path -ceq 'shaders/development-nonfinite.comp.spv' -or $entry.path.StartsWith('shaders/browser-surface/',[StringComparison]::Ordinal))){continue}
            if(-not $selected.Add($entry.path)){continue}
            $source=[IO.Path]::GetFullPath((Join-Path $Sdk $entry.path));$target=[IO.Path]::GetFullPath((Join-Path $Product $entry.path))
            if(-not $source.StartsWith($Sdk+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or -not $target.StartsWith($Product+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'DISTRIBUTION_PRODUCT_PATH'}
            if(-not [IO.File]::Exists($source)){throw "DISTRIBUTION_DECLARATION: SDK payload missing: $($entry.path)"}
            for($p=$source;$p.Length -gt $Sdk.Length;$p=[IO.Path]::GetDirectoryName($p)){if(([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'DISTRIBUTION_PRODUCT_LINK'}}
            for($p=$target;$p.Length -gt $Product.Length;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p) -and (([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'DISTRIBUTION_PRODUCT_LINK'}}
            if((Get-Item -LiteralPath $source).Length -ne $entry.bytes -or (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() -cne $entry.sha256){throw 'DISTRIBUTION_DECLARATION: SDK payload changed'}
            if($Copy){
                if(-not (Test-Path -LiteralPath $target)){
                    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null
                    [IO.File]::Copy($source,$target)
                }elseif(-not $AllowIdentical){throw "DISTRIBUTION_OUTPUT_EXISTS: SDK payload overlaps product: $($entry.path)"}
            }
            if(-not(Test-Path -LiteralPath $target -PathType Leaf) -or (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -cne $entry.sha256){throw "DISTRIBUTION_DECLARATION: product SDK payload missing or changed: $($entry.path)"}
        }
    }
}
function Read-StandardDeclaration([string]$Path,[string]$TemplateId) {
    if($Path){
        try{$d=Get-Content -LiteralPath ([IO.Path]::GetFullPath($Path)) -Raw | ConvertFrom-Json -ErrorAction Stop}catch{throw 'DISTRIBUTION_DECLARATION: JSON cannot be read'}
    }elseif($TemplateId -ceq 'game-skeleton-v1'){
        $d=[pscustomobject]@{schemaVersion=1;views=@([pscustomobject]@{id='default';args=@('--capture','{capture}');extension='ppm';package=$true});stats=[pscustomobject]@{seconds=3;args=@('--release-stats','{seconds}','{shaders}','{runOutput}');pattern='DISTRIBUTION_STATS frames=(?<frames>\S+) seconds=(?<seconds>\S+) meanMs=(?<mean>\S+) p95Ms=(?<p95>\S+)'};allowedWarnings=@()}
    }else{throw 'DISTRIBUTION_DECLARATION: this host requires an explicit declaration'}
    if($null -eq $d -or ($d.schemaVersion -isnot [int] -and $d.schemaVersion -isnot [long]) -or $d.schemaVersion -ne 1 -or $d.views -isnot [array] -or $d.views.Count -lt 1 -or $d.views.Count -gt 32 -or $null -eq $d.stats){throw 'DISTRIBUTION_DECLARATION: schemaVersion, views and stats are required'}
    Assert-StandardKeys $d @('schemaVersion','views','stats','allowedWarnings','input','sdkFiles')
    Assert-StandardKeys $d.stats @('seconds','args','pattern')
    $names=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);$packageCount=0
    foreach($view in $d.views){
        Assert-StandardKeys $view @('id','args','extension','package')
        if($view.id -isnot [string] -or $view.id -cnotmatch '^[A-Za-z][A-Za-z0-9_-]{0,47}$' -or -not $names.Add($view.id) -or $view.args -isnot [array] -or $view.args.Count -lt 1 -or $view.extension -cnotin @('png','ppm') -or $view.package -isnot [bool]){throw 'DISTRIBUTION_DECLARATION: invalid view'}
        if(@($view.args|Where-Object {$_ -isnot [string]}).Count -or @($view.args|Where-Object {$_ -ceq '{capture}'}).Count -ne 1){throw 'DISTRIBUTION_DECLARATION: view args require one {capture}'}
        if($view.package){$packageCount++}
    }
    if($packageCount -lt 1 -or $packageCount -gt 2){throw 'DISTRIBUTION_DECLARATION: select one or two archive views'}
    if(($d.stats.seconds -isnot [int] -and $d.stats.seconds -isnot [long] -and $d.stats.seconds -isnot [double] -and $d.stats.seconds -isnot [decimal]) -or -not [double]::IsFinite([double]$d.stats.seconds) -or [double]$d.stats.seconds -lt 1 -or [double]$d.stats.seconds -gt 120 -or $d.stats.args -isnot [array] -or $d.stats.pattern -isnot [string] -or $d.stats.pattern.Length -gt 2048){throw 'DISTRIBUTION_DECLARATION: invalid stats'}
    if(@($d.stats.args|Where-Object {$_ -isnot [string]}).Count){throw 'DISTRIBUTION_DECLARATION: stats args must be strings'}
    foreach($group in @('frames','seconds','mean','p95')){if($d.stats.pattern -notlike "*?<${group}>*"){throw 'DISTRIBUTION_DECLARATION: stats pattern requires named groups'}}
    if($null -eq $d.allowedWarnings){$d|Add-Member -NotePropertyName allowedWarnings -NotePropertyValue @() -Force}
    if($d.allowedWarnings -isnot [array] -or @($d.allowedWarnings|Where-Object {$_ -isnot [string] -or $_.Length -gt 512}).Count){throw 'DISTRIBUTION_DECLARATION: invalid warning list'}
    if($null -ne $d.input){
        Assert-StandardKeys $d.input @('script','frames')
        if(-not $Path -or $d.input.script -isnot [string] -or ($d.input.frames -isnot [int] -and $d.input.frames -isnot [long]) -or $d.input.frames -lt 1 -or $d.input.frames -gt 4096){throw 'DISTRIBUTION_DECLARATION: invalid input script'}
        $inputPath=[IO.Path]::GetFullPath($d.input.script,[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Path)))
        if(-not(Test-Path -LiteralPath $inputPath -PathType Leaf)){throw 'DISTRIBUTION_DECLARATION: input script missing'}
        $d.input.script=$inputPath
    }
    if($null -ne $d.sdkFiles){
        if($d.sdkFiles -isnot [array] -or $d.sdkFiles.Count -gt 16){throw 'DISTRIBUTION_DECLARATION: invalid SDK file list'}
        foreach($item in $d.sdkFiles){if($item -isnot [string] -or $item -cnotmatch '^[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)*$' -or @($item.Split('/')|Where-Object {$_ -in @('.','..')}).Count){throw 'DISTRIBUTION_DECLARATION: invalid SDK file path'}}
    }
    return $d
}
function Expand-StandardArgs([object[]]$Arguments,[hashtable]$Values){
    @($Arguments | ForEach-Object { $a=[string]$_;foreach($key in $Values.Keys){$a=$a.Replace('{'+$key+'}',[string]$Values[$key])};if($a -match '\{[A-Za-z][A-Za-z0-9]*\}'){throw 'DISTRIBUTION_DECLARATION: unknown argument placeholder'};$a })
}
function Invoke-StandardRun([string]$Exe,[string]$Product,[string[]]$Arguments,[string]$Prefix,[string]$ShaderRoot,[string[]]$AllowedWarnings,[object]$InputConfig=$null,[switch]$Stats){
    $receipt=$Prefix+'.resources.json';$psi=[Diagnostics.ProcessStartInfo]::new($Exe);$psi.WorkingDirectory=$Product;$psi.UseShellExecute=$false;$psi.CreateNoWindow=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true
    foreach($arg in $Arguments){[void]$psi.ArgumentList.Add($arg)}
    foreach($name in @('LLM_GAME_SMOKE_FRAMES','LLM_GAME_SMOKE_KEYS','LLM_GAME_SMOKE_RECEIPT','LLM_GAME_SCRIPT_FRAMES','LLM_GAME_SCRIPT_GATE','LLM_GAME_SCRIPT_RECEIPT','LLM_GAME_SCRIPT_READY')){[void]$psi.Environment.Remove($name)}
    $psi.Environment['ENGINE_DISTRIBUTION_RESOURCE_RECEIPT']=$receipt;$psi.Environment['MINIGAME_SHADERS']=$ShaderRoot;$psi.Environment['ENGINE_GAME_CACHE_DIRECTORY']=$Prefix+'.cache'
    if($InputConfig){
        . (Join-Path $PSScriptRoot 'window-script.ps1');$inputScript=Read-WindowInputScript $InputConfig.script
        $psi.Environment['LLM_GAME_SCRIPT_FRAMES']=[string]$InputConfig.frames;$psi.Environment['LLM_GAME_SCRIPT_GATE']=$Prefix+'.gate'
        $psi.Environment['LLM_GAME_SCRIPT_RECEIPT']=$Prefix+'.inspect.json';$psi.Environment['LLM_GAME_SCRIPT_READY']=$Prefix+'.gate.ready'
    }
    $marker=$Prefix+'.first-present'
    [void]$psi.Environment.Remove('ENGINE_DISTRIBUTION_FIRST_PRESENT')
    if($Stats){$psi.Environment['ENGINE_DISTRIBUTION_FIRST_PRESENT']=$marker}
    $start=[Diagnostics.Stopwatch]::GetTimestamp()
    $first=$start
    $startup=0.0
    $process=[Diagnostics.Process]::Start($psi)
    try{
        $out=$process.StandardOutput.ReadToEndAsync();$err=$process.StandardError.ReadToEndAsync()
        if($InputConfig){try{Invoke-WindowInputScript $process $inputScript ($Prefix+'.gate')|Out-Null}catch{throw 'DISTRIBUTION_INPUT_FAILED'}}
        if($Stats){
            while(-not [IO.File]::Exists($marker) -and -not $process.HasExited){
                $wait=[Diagnostics.Stopwatch]::GetElapsedTime($start).TotalSeconds
                if($wait -gt 60 -and -not [IO.File]::Exists($marker)){throw "DISTRIBUTION_STARTUP_TIMEOUT: startupSeconds required<=60 actual>$wait (no first Present)"}
                [void]$process.WaitForExit(25)
            }
            if([IO.File]::Exists($marker)){
                $observed=[Diagnostics.Stopwatch]::GetTimestamp()
                $raw=[IO.File]::ReadAllText($marker)
                if(-not [long]::TryParse($raw,[ref]$first) -or $first -lt $start -or $first -gt $observed){
                    throw "DISTRIBUTION_STATS_FAILED: first Present required=[$start,$observed] actual=$raw"
                }
                $startup=[Diagnostics.Stopwatch]::GetElapsedTime($start,$first).TotalSeconds
                if($startup -gt 60){throw "DISTRIBUTION_STARTUP_TIMEOUT: startupSeconds required<=60 actual=$startup"}
            }
        }
        if(-not $process.WaitForExit(600000)){throw 'DISTRIBUTION_RUN_TIMEOUT'}
        $end=[Diagnostics.Stopwatch]::GetTimestamp()
        $code=$process.ExitCode;$stdout=$out.GetAwaiter().GetResult();$stderr=$err.GetAwaiter().GetResult()
    }finally{
        if(-not $process.HasExited){$process.Kill($true);$process.WaitForExit()}
        $process.Dispose()
    }
    [IO.File]::WriteAllText($Prefix+'.stdout.log',$stdout);[IO.File]::WriteAllText($Prefix+'.stderr.log',$stderr)
    if($code -ne 0){
        if($Stats -and $stderr -match '(?m)^DISTRIBUTION_STATS_INCOMPLETE [^\r\n]+'){throw "DISTRIBUTION_STATS_FAILED: $($Matches[0])"}
        throw "DISTRIBUTION_RUN_FAILED: exit=$code"
    }
    if($Stats -and -not [IO.File]::Exists($marker)){throw 'DISTRIBUTION_STATS_FAILED: first Present required, actual=missing. Rebuild with the current presenter.'}
    $inspect=$null
    if($InputConfig){if(-not(Test-Path -LiteralPath ($Prefix+'.inspect.json'))){throw 'DISTRIBUTION_INPUT_FAILED: missing inspect receipt'};$inspect=Get-Content -LiteralPath ($Prefix+'.inspect.json') -Raw|ConvertFrom-Json;if($inspect.frames -ne $InputConfig.frames){throw 'DISTRIBUTION_INPUT_FAILED: incomplete frames'}}
    if(($stdout+"`n"+$stderr) -match '(?i)\bFATAL\b|unhandled exception|\bException:|VK_ERROR|device.?lost|validation error|vulkan[^\r\n]*(error|failed)|vk[A-Za-z0-9_]+[^\r\n]*(error|failed)|shader[^\r\n]*(error|failed)|(?:error|failed)[^\r\n]*shader'){throw 'DISTRIBUTION_LOG_FAILURE'}
    foreach($line in ($stderr -split "`r?`n")){
        if(-not $line.Trim()){continue};$allowed=$false
        foreach($pattern in $AllowedWarnings){try{if([regex]::IsMatch($line,'\A(?:'+$pattern+')\z',[Text.RegularExpressions.RegexOptions]::CultureInvariant,[TimeSpan]::FromSeconds(1))){$allowed=$true;break}}catch{throw 'DISTRIBUTION_DECLARATION: invalid warning pattern'}}
        if(-not $allowed){throw 'DISTRIBUTION_LOG_FAILURE: unexpected stderr'}
    }
    if(-not(Test-Path -LiteralPath $receipt -PathType Leaf)){throw 'DISTRIBUTION_RESOURCE_CHECK: missing owner receipt'}
    try{$resources=Get-Content -LiteralPath $receipt -Raw|ConvertFrom-Json}catch{throw 'DISTRIBUTION_RESOURCE_CHECK: invalid owner receipt'}
    if($resources.schemaVersion -ne 1 -or $resources.rendererCreated -lt 1 -or $resources.rendererLive -ne 0 -or $resources.presenterLive -ne 0 -or $resources.failures -ne 0){throw 'DISTRIBUTION_RESOURCE_CHECK: owner resources retained'}
    return [pscustomobject]@{stdout=$stdout;stderr=$stderr;resources=$resources;input=$inspect;startupSeconds=$startup;wallSeconds=[Diagnostics.Stopwatch]::GetElapsedTime($first,$end).TotalSeconds}
}
function Read-StandardStats($Run,$Stats){
    try{$m=[regex]::Match($Run.stdout,$Stats.pattern,[Text.RegularExpressions.RegexOptions]::CultureInvariant,[TimeSpan]::FromSeconds(2))}catch{throw 'DISTRIBUTION_DECLARATION: invalid stats pattern'}
    if(-not $m.Success){throw 'DISTRIBUTION_STATS_FAILED: required=frames,seconds,mean,p95 actual=no matching statistics'}
    $culture=[Globalization.CultureInfo]::InvariantCulture
    $values=@{}
    $failures=foreach($name in 'frames','seconds','wallSeconds','mean','p95'){
        $raw=if($name -eq 'wallSeconds'){$Run.wallSeconds.ToString('R',$culture)}else{$m.Groups[$name].Value}
        $minimum=if($name -eq 'frames'){2}elseif($name -in 'seconds','wallSeconds'){[double]$Stats.seconds}else{0}
        $expected=if($minimum){">=$minimum"}else{'>0'}
        $value=0.0
        if($name -eq 'frames'){
            $count=0L
            $valid=[long]::TryParse($raw,[Globalization.NumberStyles]::Integer,$culture,[ref]$count)
            $value=$count
        }else{
            $valid=[double]::TryParse($raw,[Globalization.NumberStyles]::Float,$culture,[ref]$value) -and [double]::IsFinite($value)
        }
        if(-not $valid -or $value -lt $minimum -or $value -le 0){"$name required=finite $expected actual='$raw'"}
        $values[$name]=$value
    }
    if($failures){throw "DISTRIBUTION_STATS_FAILED: $($failures -join ', ')"}
    return @{frames=$values.frames;seconds=$values.seconds;wallSeconds=$values.wallSeconds;startupSeconds=$Run.startupSeconds;meanMs=$values.mean;p95Ms=$values.p95;resources=$Run.resources;input=$Run.input}
}
function Assert-StandardImage([string]$Path,[string]$Extension){
    if(-not(Test-Path -LiteralPath $Path -PathType Leaf)){throw 'DISTRIBUTION_CAPTURE_FAILED: missing image'}
    $file=[IO.File]::ReadAllBytes($Path);if($file.Length -lt 10 -or ($Extension -ceq 'png' -and $file.Length -lt 24)){throw 'DISTRIBUTION_CAPTURE_FAILED: short image'}
    if($Extension -ceq 'png'){
        $sig=[byte[]](137,80,78,71,13,10,26,10);for($i=0;$i -lt 8;$i++){if($file[$i] -ne $sig[$i]){throw 'DISTRIBUTION_CAPTURE_FAILED: invalid PNG'}}
        Add-Type -AssemblyName System.Drawing;try{$img=[Drawing.Image]::FromFile($Path);try{if($img.Width -lt 1 -or $img.Height -lt 1){throw 'invalid extent'}}finally{$img.Dispose()}}catch{throw 'DISTRIBUTION_CAPTURE_FAILED: PNG decode failed'}
    }else{
        $head=[Text.Encoding]::ASCII.GetString($file,0,[Math]::Min($file.Length,128));$m=[regex]::Match($head,'\AP6\s+(\d+)\s+(\d+)\s+255\s');if(-not $m.Success){throw 'DISTRIBUTION_CAPTURE_FAILED: invalid PPM'}
        $width=[int]$m.Groups[1].Value;$height=[int]$m.Groups[2].Value;if($width -lt 1 -or $height -lt 1 -or [long]$m.Length+3L*$width*$height -ne $file.Length){throw 'DISTRIBUTION_CAPTURE_FAILED: PPM length'}
    }
}
