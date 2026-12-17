#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('start','update','iterate','status','stop','serve','stats','pause','resume','gui','inspect')][string]$Action,
      [ValidateSet('list','set','export')][string]$GuiOperation,[string]$GuiAssignment,
      [Parameter(Mandatory)][string]$SessionDirectory,[string]$Project='.',[string]$Capture,[string]$View,[string]$Views,[string]$CaptureTicks,[switch]$Watch,
      [string]$AuthoringDirectory,[string]$Dotnet,[Nullable[long]]$FixedTick,[ValidateRange(1,60)][int]$Seconds=5,
      [string]$SdkRoot,[string]$DevToolsDirectory,[string]$DevTemplateDirectory,[switch]$ProductPacing,[string]$ProductStatsLog,
      [ValidateSet('Ppm','Png')][string]$CaptureFormat,[switch]$RebuildScene,[switch]$WaitVerification,[string]$FixedView,[switch]$Review,[switch]$NoReview,[string]$ReviewReference,
      [ValidateSet('Fifo','Mailbox','Immediate')][string]$PresentMode,
      [switch]$Summary,[switch]$Json,[switch]$NoWait,[long]$RestartTicks,
      [switch]$Sheet,[ValidateRange(1,16)][int]$SheetColumns=3,[ValidateRange(64,1920)][int]$SheetTileWidth=480,[string]$Crop,
      [string]$Pixel)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($AuthoringDirectory){$AuthoringDirectory=Resolve-SdkPath $AuthoringDirectory}
if($SdkRoot){$SdkRoot=Resolve-SdkPath $SdkRoot}
if($DevToolsDirectory){$DevToolsDirectory=Resolve-SdkPath $DevToolsDirectory}
if($DevTemplateDirectory){$DevTemplateDirectory=Resolve-SdkPath $DevTemplateDirectory}
if($ProductStatsLog){$ProductStatsLog=Resolve-SdkPath $ProductStatsLog}
if($Capture){$Capture=Resolve-SdkPath $Capture}
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
$session=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $SessionDirectory))
$control=$session+'.commands'
$Project=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Project))
$sdk=[IO.Path]::TrimEndingDirectorySeparator(($SdkRoot ? $SdkRoot : $PSScriptRoot))
$temporary=$env:ENGINE_DELIVERY_SESSION -ieq $session
$statePath=Join-Path $control 'state.json'
$launchOptions='AuthoringDirectory','Dotnet','SdkRoot','DevToolsDirectory','DevTemplateDirectory','FixedView','PresentMode'
if($Action -in 'start','serve'){
    . (Join-Path $PSScriptRoot 'dev-session-notice.ps1')
    $key=Get-DevSessionKey $Project $sdk
    $registry=Join-Path $Project '.cache/dev-sessions'
    $marker=Join-Path $registry "$key.json"
}
function Get-RetryCommand {
    $path=Join-Path $PSScriptRoot 'dev-game.ps1'
    $fresh=$session+'-'+[guid]::NewGuid().ToString('N').Substring(0,8)
    "& '$($path.Replace("'","''"))' start -Project '$($Project.Replace("'","''"))' -SessionDirectory '$($fresh.Replace("'","''"))'"
}
function Write-Atomic([string]$path,[string]$value) {
    $tmp=$path+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    [IO.File]::WriteAllText($tmp,$value,[Text.UTF8Encoding]::new($false))
    [IO.File]::Move($tmp,$path,$true)
}
function Read-State {
    $path=[IO.Path]::Combine($control,'state.json')
    if(-not [IO.File]::Exists($path)){throw 'GAME_DEV_SESSION_NOT_FOUND'}
    $stream=[IO.File]::Open($path,'Open','Read',[IO.FileShare]'ReadWrite, Delete')
    $reader=[IO.StreamReader]::new($stream)
    try{ConvertFrom-Json -InputObject ($reader.ReadToEnd())}
    finally{$reader.Dispose()}
}
function Is-Alive($state) {
    $process=$null
    try {
        $process=[Diagnostics.Process]::GetProcessById([int]$state.pid)
        return $process.StartTime.ToUniversalTime().Ticks -eq [long]$state.startTicks
    } catch {return $false}
    finally {if($process){$process.Dispose()}}
}
# Only fixed sessions have a reproducible simulation time. Keep references to the
# actual files, so a changed comparison image cannot silently become a cache miss.
function Save-FixedCapture($result,$command,$state,$source) {
    if(!$result.capture -or !$source){return}
    $batch=[bool]$command.views
    if($batch){
        $rows=@(Import-Csv -LiteralPath (Join-Path $result.capture 'captures.tsv') -Delimiter "`t")
    }else{
        $rows=@([pscustomobject]@{view=$command.view;tick=0})
    }
    $start=$state.fixedTick
    for($i=0;$i -lt $rows.Count;$i++){
        $row=$rows[$i]
        # captures.tsv holds offsets from the request, while host timings use absolute ticks.
        $tick=if($batch -and $result.captureTiming.views.Count -eq $rows.Count){
            [long]$result.captureTiming.views[$i].tick
        }else{$start+[long]$row.tick}
        $state.fixedTick=$tick
        if($row.view -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z'){continue}
        if($batch -and $row.file -cnotmatch '\Atick-[0-9]+-view-[A-Za-z0-9_-]{1,64}\.(ppm|png)\z'){throw 'Unexpected capture file'}
        $path=if($batch){Join-Path $result.capture $row.file}else{$result.capture}
        if($path.EndsWith('.png',[StringComparison]::OrdinalIgnoreCase)){
            $image=[Drawing.Image]::FromFile($path)
            try{$size="$($image.Width)x$($image.Height)"}finally{$image.Dispose()}
        }else{
            $reader=[IO.File]::OpenText($path)
            try{
                if($reader.ReadLine() -cne 'P6' -or $reader.ReadLine() -cnotmatch '^(\d+) (\d+)$'){throw 'Unexpected PPM header'}
                $size="$($Matches[1])x$($Matches[2])"
            }finally{$reader.Dispose()}
        }
        $entry=@{source=$source;view=$row.view;tick=$tick;size=$size;path=$path;sha256=(Get-FileHash -LiteralPath $path).Hash}
        Write-Atomic (Join-Path $index "$size-$tick-$($row.view).json") ($entry|ConvertTo-Json -Compress)
    }
}
function One-Line([string]$value) {
    ($value -replace '\s+',' ').Trim()
}
function Short-Reason([string]$value) {
    $line=One-Line $value
    if($line.Length -gt 300){$line.Substring(0,300)+'…'}else{$line}
}
function Result-Code($result) {
    if($result.code){return $result.code}
    if($result.diagnostic.code){return $result.diagnostic.code}
    if($result.reason -cmatch '\b((?:GAME|SHADER|SDK|PIPELINE)_[A-Z0-9_]+)\b'){return $Matches[1]}
    return '-'
}
function Format-Diagnostic($diagnostic) {
    if(!$diagnostic){return}
    $location=if($diagnostic.file){"$($diagnostic.file):$($diagnostic.line):$($diagnostic.column) "}
    $hint=if($diagnostic.hint){" HINT: $(One-Line $diagnostic.hint)"}
    $message=One-Line $diagnostic.message
    $codePrefix=$diagnostic.code+': '
    if($message.StartsWith($codePrefix)){$message=$message.Substring($codePrefix.Length)}
    if($diagnostic.hint -and $message.EndsWith(" ($($diagnostic.hint))")){$message=$message.Substring(0,$message.Length-$diagnostic.hint.Length-3)}
    "Diagnostic: $($diagnostic.code) $location$message$hint"
}
function Get-CSharpDiagnostic([string]$reason,[string]$compilerLine) {
    # Older hosts carry Roslyn diagnostics as DevelopmentDeltaDiagnostic records in reason.
    if($reason -cmatch '(?s)DevelopmentDeltaDiagnostic \{ Code = (?<code>CS\d+), Severity = Error, Message = (?<message>.*?), File = (?<file>.*?), Line = (?<line>\d+), Column = (?<column>\d+) \}'){
        $diagnostic=@{code=$Matches.code;severity='Error';message=$Matches.message;file=$Matches.file;line=[int]$Matches.line;column=[int]$Matches.column}
    }elseif($compilerLine -cmatch '^\s*(?<file>.+?)\((?<line>\d+),(?<column>\d+)\):\s*error\s+(?<code>CS\d+):\s*(?<message>.*?)(?:\s+\[[^\r\n]+\])?\s*$'){
        $diagnostic=@{code=$Matches.code;severity='Error';message=$Matches.message;file=$Matches.file;line=[int]$Matches.line;column=[int]$Matches.column}
    }else{return}
    if($diagnostic.message -match '\((?<hint>are you [^()]+\?)\)$'){$diagnostic.hint=$Matches.hint}
    return $diagnostic
}
function Get-CaptureTimingSummary($result) {
    $saved=[long]$result.inputTiming.savedUtcTicks
    $route='{0} verification={1}' -f $result.updatePath,$result.verification
    if($result.previousVerification -and $result.mode -ne 'unchanged'){
        $route+=' previousVerification='+$result.previousVerification
    }
    if($saved -le 0 -or !$result.capture -or $result.captureError -or ![IO.File]::Exists($result.capture)){
        if($result.updatePath){"Update $route"}
        return
    }
    $written=[IO.File]::GetLastWriteTimeUtc($result.capture).Ticks
    if($written -lt $saved){return}
    # Rank individual operations, excluding enclosing timers and compiler CPU sums.
    $times=@{detection=$result.saveDetectionMs}
    $timing=$result.hostTiming
    foreach($step in 'shaderSwapPreparation','shaderSwapInstallation'){
        if($timing.$step){$times[$step]=$timing.$step.durationMs}
    }
    foreach($part in 'post','material'){
        $module=$timing."${part}Module"
        if($module){
            $times["$part.CSharp"]=$module.cSharpMilliseconds+$module.moduleLoadMilliseconds
            $times["$part.declare"]=$module.authoringMilliseconds
            $times["$part.cook"]=$module.cookMilliseconds
        }
    }
    foreach($key in 'csharpBuild','compositionCheck','rendererCreation','candidateCheckpointRestore',
                     'candidateSceneBuild','candidateShaderBinding','firstFrame','validation','adoption','rendererRetirement'){
        $times[$key]=$timing.$key.durationMs
    }
    foreach($key in 'historyReset','captureScene','renderPresent','readback','imageWrite'){
        $times[$key]=$result.captureTiming."${key}Ms"
    }
    $top=@($times.GetEnumerator() | Where-Object Value -gt 0 | Sort-Object @{Expression='Value';Descending=$true},Name |
        Select-Object -First 3 | ForEach-Object {'{0} {1:F1} ms' -f $_.Key,$_.Value})
    $detail=if($top.Count){' | '+($top -join ', ')}
    'Save to capture {0:F1} ms | {1}{2}' -f (($written-$saved)/10000.0),$route,$detail
}
function Format-Update($result) {
    Get-CaptureTimingSummary $result
    foreach($look in $result.look){
        $reason=if($look.reason -eq 'changed'){'changed'}
            elseif(!$look.iterationsAgo){'first look'}
            elseif($look.iterationsAgo -eq 1){'shown last iteration'}
            else{"last shown $($look.iterationsAgo) iterations ago"}
        "Look: view $($look.view) ($reason) $($look.path)"
    }
    $change=$result.nativeChange
    if($change.status -eq 'changed'){
        $pair=$change.pair
        "View $($change.view) tick $($change.tick) ($($change.changedPixels) pixels changed, RGB absolute sum $($change.absoluteDifference)): $($change.path)"
        "Before | after (1:1, x,y,w,h=$($pair.x),$($pair.y),$($pair.width),$($pair.height)): $($pair.path)"
    }elseif($change.status -eq 'unchanged'){
        "No native pixels changed. Sheet: $($result.sheet)"
    }elseif($change.status -eq 'no-previous'){
        "No matching previous capture. Sheet: $($result.sheet)"
    }
    $applied=if($null -ne $result.applied){([string]$result.applied).ToLowerInvariant()}elseif($result.mode -ceq 'restart'){'true'}else{'false'}
    $code=Result-Code $result
    "Update: applied=$applied tier=$($result.tier ?? '-') mode=$($result.mode) code=$code"
    $diagnostic=Format-Diagnostic $result.diagnostic
    if($diagnostic){$diagnostic}
    if($result.failedFile -and !$result.diagnostic.file){"File: $($result.failedFile)"}
    $reason=One-Line $result.reason
    if($result.diagnostic -and $reason.StartsWith('GAME_DEV_COMPILE_FAILED: DevelopmentDeltaDiagnostic ')){
        $reason='GAME_DEV_COMPILE_FAILED'
    }
    $diagnosticPrefix="$($result.diagnostic.code) $($result.diagnostic.file):$($result.diagnostic.line):$($result.diagnostic.column):"
    if($reason -and $reason -cne $code -and $reason -cne (One-Line $result.diagnostic.message) -and !$reason.StartsWith($diagnosticPrefix)){
        "Reason: $(Short-Reason $reason)"
    }
    foreach($field in @('captureError','reviewError','sheetError')){
        if($result[$field]){'{0}: {1}' -f $field,(Short-Reason $result[$field])}
    }
    foreach($warning in $result.warnings | Select-Object -First 8){Short-Reason $warning}
    if($result.capture){"Capture: $($result.capture)"}
    if($result.review){"Review: $($result.review.summary ?? $result.review.folder)"}
    if($result.sheet){"Sheet: $($result.sheet)"}
    if($result.sheetDiff.path){"Sheet diff: $($result.sheetDiff.path) (changed pixels $($result.sheetDiff.pixelsAboveThreshold))"}
    if($result.sheetDiff.error){"Sheet diff: $(Short-Reason $result.sheetDiff.error)"}
    if($result.iteration){
        if($result.sheet -and $result.sheetDiff.status -eq 'no-previous'){"Sheet diff: no previous capture for this layout."}
        "Iterate: $([Math]::Round($result.iteration.elapsedMs)) ms (session started=$($result.iteration.started))."
    }
    if($result.crop){"Crop: $($result.crop)"}
    "Result: $($result.resultPath)"
}
function Read-AuthorAllocations {
    try {
        $workspace=$state.workspace ?? $session
        $active=[IO.File]::ReadAllText((Join-Path $workspace 'active-control.txt'))
        if($active -cmatch '^control-[0-9]+$'){
            [IO.File]::ReadAllText((Join-Path $workspace "$active/shader-work/author-allocations.json")) | ConvertFrom-Json -AsHashtable
        }
    } catch {}
}
function Format-Stats($result) {
    $samples=if($result.samples){$result.samples}else{@(@{stats=$result.stats})}
    $summary=foreach($sample in $samples){
        $viewName=$sample.stats.view ?? $state.fixedView ?? 'default'
        $line='view={0} mean={1:F2} ms p95={2:F2} ms fps={3:F2}' -f $viewName,$sample.stats.meanMs,$sample.stats.p95Ms,$sample.stats.fps
        if($sample.stats.measurement -eq 'product-submission'){
            $line+=' submission'
            foreach($key in 'gpuIntervalMeanMs','gpuIntervalP95Ms','gpuMeanMs','gpuP95Ms'){
                $value=$sample.stats.$key
                $line+=' '+$key+'='+$(if($null -eq $value){'n/a'}else{'{0:F2}' -f $value})
            }
        }
        $line
    }
    $comparison=if($result.comparison){
        ' | product delta mean={0:+0.0;-0.0;0.0}% p95={1:+0.0;-0.0;0.0}%' -f $result.comparison.meanDeltaPercent,$result.comparison.p95DeltaPercent
    }
    "Stats: $($summary -join ' | ')$comparison. Result: $($result.resultPath)"
    if($alloc=$result.authorAllocations){
        "setAnimationLoop: $($alloc.bytesPerFrame) B/frame ($($alloc.frames) frames)"
        foreach($site in $alloc.top){"  $($site.file):$($site.line) $($site.method) $($site.type) samples=$($site.samples)"}
        if($alloc.diagnostic){"$($alloc.diagnostic.code) $($alloc.diagnostic.hint)"}
    }
    if($result.memory){
        $memory=$result.memory
        $top=@($memory.NativeBreakdown | Select-Object -First 3 | ForEach-Object { "$($_.Category)=$($_.Bytes)" })
        "Memory native=$($memory.NativeAllocationBytes) byte | host=$($memory.HostStagingBytes) byte | $($top -join ', ')"
    }
}
function Complete-PngCapture([hashtable]$result,[string]$pngOutput,[string]$rawCapture,[bool]$batch) {
    if($pngOutput -and $result.capture){
        $conversion=[Diagnostics.Stopwatch]::StartNew()
        try{
            $operation=if($batch){'convert-batch'}else{'convert'}
            $null=& (Join-Path $PSScriptRoot 'capture-image.ps1') $operation -InputPath $rawCapture -Output $pngOutput
            $result.capture=$pngOutput;$result.captureFormat='png'
        }catch{
            $result.capture=$null;$result.captureError=$_.Exception.Message;$result.ppmCapture=$rawCapture
        }finally{$result.encodeMs=$conversion.Elapsed.TotalMilliseconds}
        if($result.captureFormat -ceq 'png'){
            try{
                if($batch){
                    foreach($raw in [IO.Directory]::EnumerateFiles($rawCapture)){
                        if([IO.Path]::GetFileName($raw) -cmatch '\A(?:captures\.tsv|tick-[0-9]+-view-[A-Za-z0-9_-]{1,64}\.ppm)\z'){[IO.File]::Delete($raw)}
                    }
                    [IO.Directory]::Delete($rawCapture)
                }else{[IO.File]::Delete($rawCapture)}
            }catch{$result.ppmCapture=$rawCapture}
        }
    }
}
function Get-NativeChange([string]$current,[string]$previous,$rows) {
    if(!$previous -or ![IO.File]::Exists((Join-Path $previous 'captures.tsv'))){return @{status='no-previous'}}
    $prior=@(Get-CaptureReviewRows $previous -SkipMissing)
    if($rows.Count -ne $prior.Count){return @{status='no-previous'}}
    $best=0L
    for($i=0;$i -lt $rows.Count;$i++){
        $row=$rows[$i]
        if($row.view -cne $prior[$i].view -or $row.tick -ne $prior[$i].tick){return @{status='no-previous'}}
        $after=[CaptureImage]::Open($row.path)
        $before=[CaptureImage]::Open($prior[$i].path)
        if($after.Width -ne $before.Width -or $after.Height -ne $before.Height){return @{status='no-previous'}}
        $pixels=0
        $score=$after.AbsoluteDifference($before,[ref]$pixels)
        if($score -le $best){continue}
        $best=$score
        $winner=$after
        $original=$before
        $change=@{status='changed';view=$row.view;tick=$row.tick;previous=$prior[$i].path;path=$row.path;
            changedPixels=$pixels;absoluteDifference=$score}
    }
    if(!$best){return @{status='unchanged';changedPixels=0;absoluteDifference=0}}
    if([IO.Path]::GetExtension($change.path) -ine '.png'){
        $change.path=Join-Path $current 'detail.png'
        $winner.Save($change.path)
    }
    $change.pair=$winner.SaveChangePair($original,(Join-Path $current 'before-after.png'))
    return $change
}
function Get-IterationLooks($rows,$change) {
    # The client lock covers this session-wide history, including changes of layout or view subset.
    $path=Join-Path $control 'last-shown.json'
    $history=if([IO.File]::Exists($path)){[IO.File]::ReadAllText($path) | ConvertFrom-Json -AsHashtable}
        else{@{iteration=0;shown=@{}}}
    $history.iteration++
    $looks=@()
    if($change.status -eq 'changed'){
        $looks+=@{view=$change.view;tick=$change.tick;path=$change.path;reason='changed'}
    }
    # An unseen view ranks before any shown view. Keep capture order for ties and repeated ticks.
    while($looks.Count -lt 2){
        $next=$null
        foreach($row in $rows){
            if($row.view -in $looks.view){continue}
            if(!$next -or [long]$history.shown[$row.view] -lt [long]$history.shown[$next.view]){$next=$row}
        }
        if(!$next){break}
        $png=$next.path
        if([IO.Path]::GetExtension($png) -ine '.png'){
            $png=[IO.Path]::ChangeExtension($png,'.png')
            [CaptureImage]::Open($next.path).Save($png)
        }
        $last=$history.shown[$next.view]
        $looks+=@{view=$next.view;tick=$next.tick;path=$png;reason='rotation'
            iterationsAgo=if($last){$history.iteration-$last}}
    }
    foreach($look in $looks){$history.shown[$look.view]=$history.iteration}
    Write-Atomic $path ($history | ConvertTo-Json -Compress)
    return $looks
}
function Complete-SheetAndCrop([hashtable]$result,[bool]$batch) {
    # Client-side views of the capture: a downscaled grid of every captured view, its difference from the
    # previous matching sheet of this session, and a native-resolution crop.
    if(-not $Sheet -and -not $Crop){return}
    if(-not $result.capture){$result.sheetError='GAME_DEV_SHEET: the update did not produce a capture.';return}
    $tool=Join-Path $PSScriptRoot 'capture-image.ps1'
    $base=[IO.Path]::Combine([IO.Path]::GetDirectoryName($result.capture),[IO.Path]::GetFileNameWithoutExtension($result.capture))
    $clock=[Diagnostics.Stopwatch]::StartNew()
    try {
        if($Sheet){
            $layout=& $tool sheet -InputPath $result.capture -Output ($base+'-sheet.png') -Columns $SheetColumns -TileWidth $SheetTileWidth | ConvertFrom-Json -AsHashtable
            $result.sheet=$layout.output;$result.sheetLayout=$layout
            $layoutIdentity=ConvertTo-Json -InputObject @($layout.width,$layout.height,$layout.columns,$layout.tileWidth,$layout.tileHeight,$layout.tiles) -Depth 5 -Compress
            $layoutHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($layoutIdentity)))
            $last=Join-Path $control "last-sheet-$layoutHash.txt"
            $previous=if([IO.File]::Exists($last)){[IO.File]::ReadAllText($last).Trim()}
            if($previous -and [IO.File]::Exists($previous)){
                try{
                    $stats=& $tool diff -InputPath $previous -Second $layout.output -Output ($base+'-sheet-diff.png') | ConvertFrom-Json -AsHashtable
                    $result.sheetDiff=@{path=$base+'-sheet-diff.png';previous=$previous;pixelsAboveThreshold=$stats.PixelsAboveThreshold;gain=$stats.Gain}
                }catch{$result.sheetDiff=@{previous=$previous;error=$_.Exception.Message}}
            }else{$result.sheetDiff=@{status='no-previous'}}
            Write-Atomic $last $layout.output
            if($iterate -and $result.applied -ne $false){
                $lastCapture=Join-Path $control "last-capture-$layoutHash.txt"
                if($nativeDetail){
                    $prior=if([IO.File]::Exists($lastCapture)){[IO.File]::ReadAllText($lastCapture)}
                    . (Join-Path $PSScriptRoot 'capture-review.ps1')
                    $rows=@(Get-CaptureReviewRows $result.capture)
                    $result.nativeChange=Get-NativeChange $result.capture $prior $rows
                    $result.look=@(Get-IterationLooks $rows $result.nativeChange)
                }
                Write-Atomic $lastCapture $result.capture
            }
        }
        if($Crop){
            $view=$null;$rect=$Crop
            if($batch){$view,$rect=$Crop -split ':',2}
            $x,$y,$w,$h=[int[]]($rect -split ',')
            $source=$result.capture
            if($batch){
                $row=@(Import-Csv -Delimiter "`t" -LiteralPath (Join-Path $result.capture 'captures.tsv') | Where-Object view -ceq $view) | Select-Object -First 1
                if(-not $row){throw "GAME_DEV_CROP: view '$view' is not in this capture."}
                $source=Join-Path $result.capture $row.file
            }
            $output=$base+'-crop'+$(if($view){'-'+$view})+'.png'
            $null=& $tool crop -InputPath $source -Output $output -X $x -Y $y -Width $w -Height $h
            $result.crop=$output
        }
    } catch {$result.sheetError=$_.Exception.Message}
    finally {$result.sheetMs=$clock.Elapsed.TotalMilliseconds}
}
function Complete-CaptureReview([hashtable]$result,[string]$view,[bool]$batch,[string]$reference,$history,[bool]$detailed) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    try {
        if(-not $result.capture){throw 'GAME_DEV_CAPTURE_REVIEW: the update did not produce a capture.'}
        . (Join-Path $PSScriptRoot 'capture-review.ps1')
        $rows=if($batch){@(Get-CaptureReviewRows $result.capture)}
              else{@([pscustomobject]@{view=$view;tick=$null;path=$result.capture})}
        $previous=@{}
        $wanted=@{}
        foreach($row in $rows){$wanted[$row.view]=$true}
        for($i=$history.Count-1;$i -ge 0 -and $wanted.Count -gt 0;$i--){
            $shot=$history[$i]
            if($shot.batch -and [IO.File]::Exists((Join-Path $shot.path 'captures.tsv'))){
                try{$earlier=@(Get-CaptureReviewRows $shot.path -SkipMissing)}catch{continue}
            }elseif(-not $shot.batch -and [IO.File]::Exists($shot.path)){
                $earlier=@([pscustomobject]@{view=$shot.view;tick=$null;path=$shot.path})
            }else{continue}
            foreach($group in ($earlier | Group-Object view)){
                if($wanted.ContainsKey($group.Name)){
                    $previous[$group.Name]=$group.Group
                    $wanted.Remove($group.Name)
                }
            }
        }
        $review=Invoke-CaptureReviewExport -InputFile $result.capture -Output ($result.capture+'.review') `
            -Reference $reference -CurrentRows $rows -PreviousByView $previous -Quick:(!$detailed)
        $result.review=[ordered]@{images=@($review.review.images);inspection=[Engine.Gameplay.Scene.CaptureReview]::InspectionTip;
            folder=$review.output;summary=$review.summary}
    }catch{
        $result.reviewError=$_.Exception.Message
    }finally{$result.reviewMs=$timer.Elapsed.TotalMilliseconds}
}
if($Action -ceq 'start') {
    $manifest=Get-Content -LiteralPath (Join-Path $Project 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if(!$manifest.binarySdk -or [IO.Path]::GetFullPath((Join-Path $Project $manifest.binarySdk.sdkRoot)) -ine $sdk){throw 'GAME_DEV_SESSION_BINDING'}
    if($PresentMode -and $manifest.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_PRESENT_MODE: use a Windows game-skeleton session.'}
    foreach($boundary in $Project,$sdk){
        if($session -ieq $boundary -or $session.StartsWith($boundary+'\',[StringComparison]::OrdinalIgnoreCase) -or
            $boundary.StartsWith($session+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_DEV_SESSION_OVERLAP'}
    }
    $process=$startLock=$restartLock=$null
    try {
        # Serialize replacement through publication of the new supervisor's identity.
        if(!$temporary){
            foreach($dir in (Join-Path $Project '.cache'),$registry){
                if([IO.Directory]::CreateDirectory($dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_PRODUCT_SOURCE_LINK'}
            }
            $startLock=[IO.File]::Open("$marker.lock",'OpenOrCreate','Write','None')
        }
        if($RestartTicks){
            $restartLock=[IO.File]::Open((Join-Path $control 'client.lock'),'OpenOrCreate','ReadWrite','None')
            $old=Read-State
            if($old.startTicks -ne $RestartTicks -or $old.session -ine $session -or $old.project -ine $Project -or
                $old.sdk -ine $sdk -or $old.temporary -or (Is-Alive $old)){throw 'GAME_DEV_SESSION_RESTART_CONFLICT'}
            # Preserve previous images, logs and workspace. Never dispatch an old request.
            $request=Join-Path $control 'request.json'
            if([IO.File]::Exists($request)){[IO.File]::Move($request,"$request.$RestartTicks")}
        }elseif([IO.Path]::Exists($control) -or [IO.Path]::Exists($session)){throw 'GAME_DEV_SESSION_EXISTS'}
        if(!$temporary){Stop-PreviousDevSession $marker $key $Project}
        if(!$RestartTicks){
            $null=[IO.Directory]::CreateDirectory($control)
            [IO.File]::Open((Join-Path $control 'reservation'),'CreateNew','Write','None').Dispose()
        }
        $args=@('-NoProfile','-File',$PSCommandPath,'-Action','serve','-SessionDirectory',$session,'-Project',$Project)
        foreach($name in $launchOptions){if($PSBoundParameters.ContainsKey($name) -and (Get-Variable -Name $name -ValueOnly)){$args+=@(('-'+$name),(Get-Variable -Name $name -ValueOnly))}}
        if($RestartTicks){$args+=@('-RestartTicks',$RestartTicks.ToString())}
        if($null -ne $FixedTick){$args+=@('-FixedTick',$FixedTick.ToString())}
        if($Watch){$args+='-Watch'}
        if($ProductPacing){$args+='-ProductPacing'}
        if($env:ENGINE_BUILD_TIMING -eq '1'){
            Write-Host ('GAME_DEV_STARTUP_ENTRY supervisor-dispatch timestamp={0} frequency={1}' -f
                [Diagnostics.Stopwatch]::GetTimestamp(),[Diagnostics.Stopwatch]::Frequency)
        }
        $process=Start-Process -FilePath (Get-Command pwsh -CommandType Application).Source -ArgumentList @($args | ForEach-Object { '"'+($_ -replace '"','\"')+'"' }) -WorkingDirectory (Get-Location).ProviderPath -WindowStyle Hidden -PassThru
        $clock=[Diagnostics.Stopwatch]::StartNew()
        $ticks=$process.StartTime.ToUniversalTime().Ticks
        do {
            if([IO.File]::Exists($statePath)){
                $state=Read-State
                if($state.pid -eq $process.Id -and $state.startTicks -eq $ticks){break}
            }
            $state=$null
            Start-Sleep -Milliseconds 50
        }while(!$process.HasExited -and $clock.Elapsed.TotalSeconds -lt 15)
        if(!$state){$state=[pscustomobject]@{state='failed';error=$null}}
        if($restartLock){$restartLock.Dispose()}
        if($startLock){$startLock.Dispose()}
        while(!$NoWait -and $state.state -ceq 'starting' -and !$state.error -and !$process.HasExited -and $clock.Elapsed.TotalSeconds -lt 300){
            Start-Sleep -Milliseconds 50
            $state=Read-State
        }
        if($state.state -ceq 'failed' -or (!$NoWait -and $state.state -cne 'ready')){
            $failedState=$state.state
            $state.state='failed'
            if(!$state.error){
                $failure=if($process.HasExited -or $failedState -ceq 'stopped'){'GAME_DEV_START_FAILED: the session exited before it was ready.'}else{'GAME_DEV_START_TIMEOUT: the session did not become ready.'}
                $state | Add-Member -NotePropertyName error -NotePropertyValue $failure -Force
                if(!$process.HasExited){$process.Kill($true);$process.WaitForExit()}
            }
        }
        if($Json -or ($NoWait -and !$Summary)){
            $state|ConvertTo-Json -Depth 12 -Compress
        }else{
            $detail=if($state.error){
                $diagnostic=Format-Diagnostic $state.diagnostic
                if($diagnostic){' '+$diagnostic}else{' '+(Short-Reason $state.error)}
            }
            "Start: $($state.state) after $($clock.ElapsedMilliseconds) ms.$detail Log: $(Join-Path $control 'session.log')"
        }
        if($state.state -ceq 'failed'){exit 1}
    }finally{
        if($process){$process.Dispose()}
        if($restartLock){$restartLock.Dispose()}
        if($startLock){$startLock.Dispose()}
    }
    exit 0
}
if($Action -ceq 'serve') {
    $serveStarted=[Diagnostics.Stopwatch]::GetTimestamp()
    $self=Get-Process -Id $PID
    $policy=if([IO.File]::Exists((Join-Path $sdk 'dev-session-policy.json'))){'cold-restart'}else{'in-place'}
    $gamePath=$Project
    $workspace=if($RestartTicks){Join-Path $session ('run-'+[guid]::NewGuid().ToString('N').Substring(0,8))}else{$session}
    $state=[ordered]@{pid=$PID;startTicks=$self.StartTime.ToUniversalTime().Ticks;state='starting';project=$gamePath;session=$session;reloadPolicy=$policy
        sdk=$sdk;temporary=$temporary;workspace=$workspace;launch=@{FixedTick=$FixedTick;FixedView=$FixedView;PresentMode=$PresentMode
            Watch=[bool]$Watch;ProductPacing=[bool]$ProductPacing;AuthoringDirectory=$AuthoringDirectory}}
    if($FixedView){$state.fixedView=$FixedView}
    $log=Join-Path $control 'session.log'
    $owner=Join-Path $control "owner-$PID-$($state.startTicks)"
    $retire=$null
    $child=$null;$pending=$null;$pendingPng=$null;$pendingRaw=$null;$pendingBatch=$false;$watcher=$null;$watchSubscriptions=@();$watchPrefix='dev-session-'+[guid]::NewGuid().ToString('N');$lastChange=$null
    $captureHistory=[Collections.Generic.List[object]]::new()
    $pendingReview=$false;$pendingReviewDetailed=$false;$pendingReference=$null;$pendingView='default'
    $program=Join-Path $state.project 'Program.cs'
    $watchAssets=[IO.File]::Exists($program) -and [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_ASSETS_V1')
    try {
        [IO.File]::Open($owner,'CreateNew','Write','None').Dispose()
        if(!$temporary){
            $retire=[Threading.EventWaitHandle]::new($false,'ManualReset',(Get-DevStopEventName $key $state))
            Write-Atomic $marker (@{key=$key;game=$Project;state=$statePath;pid=$PID;startTicks=$state.startTicks}|ConvertTo-Json -Compress)
        }
        $manifest=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $gamePath 'game-sdk-manifest.json')))
        $state.templateId=$manifest.templateId
        if($manifest.templateId -ceq 'game-skeleton-v1' -and $null -ne $FixedTick -and !$ProductPacing){
            $state.fixedTick=$FixedTick
            if($env:ENGINE_DELIVERY_SESSION -ine $session){
                $index=Join-Path $gamePath '.runs/dev-captures'
                foreach($dir in (Join-Path $gamePath '.runs'),$index){
                    if([IO.Directory]::CreateDirectory($dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_PRODUCT_SOURCE_LINK'}
                }
            }
        }
        Write-Atomic $statePath ($state|ConvertTo-Json -Compress)
        $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=(Get-Command pwsh -CommandType Application).Source;$start.UseShellExecute=$false;$start.CreateNoWindow=$true
        $start.WorkingDirectory=(Get-Location).ProviderPath
        $start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
        $start.StandardOutputEncoding=[Text.Encoding]::UTF8;$start.StandardErrorEncoding=[Text.Encoding]::UTF8
        $start.Environment['NO_COLOR']='1'
        foreach($arg in @('-NoProfile','-File',(Join-Path $PSScriptRoot 'dev-game.ps1'),'-Project',$state.project,'-SessionDirectory',$workspace)){$null=$start.ArgumentList.Add($arg)}
        foreach($name in $launchOptions){if($PSBoundParameters.ContainsKey($name) -and (Get-Variable -Name $name -ValueOnly)){$null=$start.ArgumentList.Add('-'+$name);$null=$start.ArgumentList.Add((Get-Variable -Name $name -ValueOnly))}}
        if($null -ne $FixedTick){$null=$start.ArgumentList.Add('-FixedTick');$null=$start.ArgumentList.Add($FixedTick.ToString())}
        if($ProductPacing){$null=$start.ArgumentList.Add('-ProductPacing')}
        $child=[Diagnostics.Process]::Start($start);$stdout=$child.StandardOutput.ReadLineAsync();$stderr=$child.StandardError.ReadLineAsync()
        $requestPath=Join-Path $control 'request.json'
        $startupError=$null
        if($env:ENGINE_BUILD_TIMING -eq '1'){
            $serveLaunched=[Diagnostics.Stopwatch]::GetTimestamp()
            [IO.File]::AppendAllText($log,('GAME_DEV_TIMING supervisor-before-wrapper start={0} end={1} frequency={2} utcTicks={3}' -f
                $serveStarted,$serveLaunched,[Diagnostics.Stopwatch]::Frequency,[DateTime]::UtcNow.Ticks)+[Environment]::NewLine)
        }
        if($Watch){
            $watcher=[IO.FileSystemWatcher]::new($state.project);$watcher.IncludeSubdirectories=$true
            $watcher.NotifyFilter=[IO.NotifyFilters]'FileName,LastWrite,Size,CreationTime'
            foreach($eventName in @('Changed','Created','Deleted','Renamed')){
                $watchSubscriptions+=Register-ObjectEvent -InputObject $watcher -EventName $eventName -SourceIdentifier ($watchPrefix+'-'+$eventName)
            }
            $watcher.EnableRaisingEvents=$true
        }
        $health=[Diagnostics.Stopwatch]::StartNew()
        $missingSince=$null;$nextCheck=0;$workspaceSeen=$false
        $activeControl=Join-Path $workspace 'active-control.txt'
        $activeSeen=$false
        while(-not $child.HasExited -or $stdout.IsCompleted -or $stderr.IsCompleted){
            if($health.ElapsedMilliseconds -ge $nextCheck){
                $nextCheck=$health.ElapsedMilliseconds+250
                $visible=[IO.Directory]::Exists($workspace)
                $workspaceSeen=$workspaceSeen -or $visible -or $state.state -ceq 'ready'
                # On Windows a loaded product can prevent removal of the last
                # directory even after its active control file has gone.
                if([IO.File]::Exists($activeControl)){$activeSeen=$true}
                elseif($activeSeen){$visible=$false}
                if([IO.File]::Exists($owner) -and (!$workspaceSeen -or $visible)){$missingSince=$null}
                else{$missingSince ??= $health.ElapsedMilliseconds}
                if(($retire -and $retire.WaitOne(0)) -or
                    ($null -ne $missingSince -and $health.ElapsedMilliseconds-$missingSince -ge 15000)){
                    $state.state='stopped'
                    if(!$child.HasExited){
                        $child.StandardInput.WriteLine('{"command":"stop"}')
                        $child.StandardInput.Flush()
                        [void]$child.WaitForExit(5000)
                    }
                    return
                }
            }
            # A transient rename must not recreate the control directory or lose output.
            if($null -ne $missingSince){[Threading.Thread]::Sleep(100);continue}
            if($stdout.IsCompleted){
                $line=$stdout.GetAwaiter().GetResult()
                if($null -ne $line){
                    [IO.File]::AppendAllText($log,$line+[Environment]::NewLine)
                    if($line.StartsWith('GAME_DEV_READY:')){$state.state='ready';Write-Atomic $statePath ($state|ConvertTo-Json -Compress)}
                    if($pending -and $line -cmatch '^GAME_DEV_CAPTURE_SOURCE ([a-f0-9]{64})$'){$pendingSource=$Matches[1]}
                    if($state.state -ceq 'starting' -and $line.StartsWith('GAME_DEV_RESULT ')){
                        $startup=$line.Substring(16)|ConvertFrom-Json -AsHashtable
                        if($startup.mode -ceq 'rejected'){
                            $state.error=$startup.reason ?? 'GAME_DEV_START_FAILED'
                            if($startup.diagnostic){$state.diagnostic=$startup.diagnostic}
                            Write-Atomic $statePath ($state|ConvertTo-Json -Depth 12 -Compress)
                        }
                    }
                    if(!$startupError -and $state.state -ceq 'starting' -and $line -match '\berror\s+[A-Z]+\d+:'){$startupError=$line.Trim()}
                    if($pending -and ($line.StartsWith('GAME_DEV_RESULT ') -or $line.StartsWith('GAME_DEV_REJECTED:'))){
                        $result=if($line.StartsWith('GAME_DEV_RESULT ')){$line.Substring(16)|ConvertFrom-Json -AsHashtable}else{@{mode='rejected';applied=$false;reason=$line}}
                        $result.reloadPolicy=$policy
                        foreach($field in @('buildMs','startMs','captureCommandMs')){if(-not $result.ContainsKey($field)){$result[$field]=$null}}
                        $result.sessionTiming=@{requestReceivedUtcTicks=$pendingReceived;childDispatchedUtcTicks=$pendingDispatched;resultReceivedUtcTicks=[DateTime]::UtcNow.Ticks}
                        Complete-PngCapture $result $pendingPng $pendingRaw $pendingBatch
                        if($index -and $result.capture -and $pendingSource){
                            try{
                                Save-FixedCapture $result $request.command $state $pendingSource
                                Write-Atomic $statePath ($state|ConvertTo-Json -Compress)
                            }catch{$result.deliveryIndexError=$_.Exception.Message}
                        }
                        $pendingSource=$null
                        if($pendingReview -and $result.capture){Complete-CaptureReview $result $pendingView $pendingBatch $pendingReference $captureHistory $pendingReviewDetailed}
                        if($result.capture){$captureHistory.Add(@{path=$result.capture;view=$pendingView;batch=$pendingBatch})}
                        $pendingPng=$null;$pendingReview=$false;$pendingReviewDetailed=$false;$pendingReference=$null;$pendingView='default';$pendingBatch=$false
                        $result.sessionTiming.responsePublishedUtcTicks=[DateTime]::UtcNow.Ticks
                        Write-Atomic (Join-Path $control ('response-'+$pending+'.json')) ($result|ConvertTo-Json -Depth 32 -Compress)
                        $pending=$null
                    }
                    $stdout=$child.StandardOutput.ReadLineAsync()
                }else{$stdout=[Threading.Tasks.Task]::Delay([int]::MaxValue)}
            }
            if($stderr.IsCompleted){
                $line=$stderr.GetAwaiter().GetResult()
                if($null -ne $line){
                    [IO.File]::AppendAllText($log,'ERROR: '+$line+[Environment]::NewLine)
                    if(!$startupError -and $state.state -ceq 'starting' -and $line -cmatch '\b(?:GAME|SHADER|SDK|PIPELINE)_[A-Z0-9_]+:'){$startupError=$line.Trim(' ','|')}
                    $stderr=$child.StandardError.ReadLineAsync()
                }else{$stderr=[Threading.Tasks.Task]::Delay([int]::MaxValue)}
            }
            if($watcher){
                foreach($event in @(Get-Event | Where-Object SourceIdentifier -Like ($watchPrefix+'-*'))){
                    $paths=@($event.SourceEventArgs.FullPath)
                    if($watchAssets -and $event.SourceEventArgs -is [IO.RenamedEventArgs]){$paths+=@($event.SourceEventArgs.OldFullPath)}
                    foreach($path in $paths){
                        $relative=[IO.Path]::GetRelativePath($state.project,$path).Replace('\','/')
                        if($relative -notmatch '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)' -and
                            ([IO.Path]::GetExtension($relative) -in @('.cs','.csproj','.props','.targets','.json','.slang','.hlsl','.glsl') -or
                             $relative -in @('AuthorShaders/MaterialModule.cs.txt','AuthorShaders/PostModule.cs.txt') -or
                             ($watchAssets -and ($relative -like 'assets/*' -or $relative -ieq 'skeleton-render-profile.txt')))){$lastChange=[DateTime]::UtcNow}
                    }
                    Remove-Event -EventIdentifier $event.EventIdentifier
                }
                if($lastChange -and -not $pending -and $state.state -ceq 'ready' -and -not [IO.File]::Exists($requestPath) -and ([DateTime]::UtcNow-$lastChange).TotalMilliseconds -ge 750){
                    $watchOutput=Join-Path $control 'watch-captures';$null=[IO.Directory]::CreateDirectory($watchOutput)
                    $manifest=Get-Content -LiteralPath (Join-Path $state.project 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
                    $extension=if($manifest.templateId -ceq 'game-skeleton-v1'){'.ppm'}else{'.png'}
                    $watchId='watch-'+[guid]::NewGuid().ToString('N');$capture=Join-Path $watchOutput ($watchId+$extension)
                    $pending=$watchId;$pendingReceived=[DateTime]::UtcNow.Ticks;$child.StandardInput.WriteLine((@{command='update';capture=$capture}|ConvertTo-Json -Compress));$child.StandardInput.Flush();$pendingDispatched=[DateTime]::UtcNow.Ticks;$lastChange=$null
                }
            }
            if(-not $pending -and $state.state -ceq 'ready' -and [IO.File]::Exists($requestPath)){
                $pendingReceived=[DateTime]::UtcNow.Ticks;$request=Get-Content -LiteralPath $requestPath -Raw | ConvertFrom-Json
                [IO.File]::Delete($requestPath);$pending=[string]$request.id
                $pendingPng=[string]$request.pngOutput;$pendingRaw=[string]$request.command.capture;$pendingBatch=[bool]$request.command.views
                $pendingReview=[bool]$request.review;$pendingReviewDetailed=[bool]$request.reviewDetailed;$pendingReference=[string]$request.reviewReference
                $pendingView=if($request.command.view){[string]$request.command.view}else{'default'}
                if($index -and ($pendingBatch -or $request.command.view)){
                    $request.command | Add-Member -NotePropertyName recordCaptureSource -NotePropertyValue $true
                }
                $child.StandardInput.WriteLine(($request.command|ConvertTo-Json -Depth 20 -Compress));$child.StandardInput.Flush();$pendingDispatched=[DateTime]::UtcNow.Ticks
                if($request.command.command -ceq 'stop'){$state.state='stopping';Write-Atomic $statePath ($state|ConvertTo-Json -Compress)}
            }
            if($pending){[Threading.Tasks.Task]::WaitAny([Threading.Tasks.Task[]]@($stdout,$stderr),25)|Out-Null}
            else{[Threading.Thread]::Sleep(10)}
        }
        if($pending -and $state.state -ceq 'stopping' -and $child.ExitCode -eq 0){Write-Atomic (Join-Path $control ('response-'+$pending+'.json')) (@{mode='stopped'}|ConvertTo-Json -Compress);$pending=$null}
        if($state.state -ceq 'starting' -and !$state.error){
            $state.error=$startupError ?? "GAME_DEV_START_FAILED: host exited $($child.ExitCode) before it was ready."
            $diagnostic=Get-CSharpDiagnostic '' $startupError
            if($diagnostic){$state.diagnostic=$diagnostic}
        }
        $state.state=if($child.ExitCode -eq 0 -and !$state.error){'stopped'}else{'failed'};$state.exitCode=$child.ExitCode
    } catch {
        $state.state='failed';$state.error=$_.Exception.Message
        if([IO.File]::Exists($owner)){[IO.File]::AppendAllText($log,'ERROR: '+$state.error+[Environment]::NewLine)}
    } finally {
        if($watcher){$watcher.Dispose()}
        foreach($subscription in $watchSubscriptions){Unregister-Event -SubscriptionId $subscription.Id -ErrorAction SilentlyContinue}
        if($child -and -not $child.HasExited){$child.Kill($true);$child.WaitForExit()}
        if($retire){$retire.Dispose()}
        if([IO.File]::Exists($owner)){
            Write-Atomic $statePath ($state|ConvertTo-Json -Depth 12 -Compress)
            [IO.File]::Delete($owner)
        }
    }
    exit
}
$iterate=$Action -ceq 'iterate'
if($iterate){
    $iterationClock=[Diagnostics.Stopwatch]::StartNew()
    $started=$false
    if(!$Capture){$Capture=Join-Path $control ('capture-'+[guid]::NewGuid().ToString('N'))}
    $Capture=[IO.Path]::TrimEndingDirectorySeparator($Capture)
    $sheetBase=Join-Path ([IO.Path]::GetDirectoryName($Capture)) ([IO.Path]::GetFileNameWithoutExtension($Capture))
    if([IO.Path]::Exists($Capture) -or [IO.Path]::Exists($sheetBase+'-sheet.png') -or [IO.Path]::Exists($sheetBase+'-sheet-diff.png')){
        throw 'GAME_DEV_CAPTURE_EXISTS: choose a new capture directory and sheet prefix.'
    }
    if(!$Views){$Views='1..9'}
    $Sheet=$true
    $nativeDetail=!$NoReview -and !$PSBoundParameters.ContainsKey('Review') -and !$ReviewReference
    if($nativeDetail){$NoReview=$true} # Skip the host's per-view review. Compare the batch on the client.
    $Action='update'
}
if($Action -ceq 'update' -and !$Capture){throw 'GAME_DEV_CAPTURE_REQUIRED'}
$fresh=$iterate -and ![IO.Path]::Exists($control) -and ![IO.Path]::Exists($session)
if(!$fresh){
    try{$state=Read-State}
    catch{
        if($Action -ceq 'update'){throw "$($_.Exception.Message) Next: $(Get-RetryCommand)"}
        throw
    }
}
if($Action -ceq 'update'){
    if(!$iterate){$iterationClock=[Diagnostics.Stopwatch]::StartNew()}
    if(!$fresh){
        if($PSBoundParameters.ContainsKey('Project') -and $Project -ine $state.project){
            throw "GAME_DEV_ITERATE_PROJECT: the session belongs to a different project. Next: $(Get-RetryCommand)"
        }
        $Project=$state.project
        # stop and compile rejection can publish a response just before the
        # supervisor exits. Never reuse the directory underneath that process.
        if($state.state -in 'stopping','stopped','failed' -or $state.error){
            $closing=[Diagnostics.Stopwatch]::StartNew()
            while((Is-Alive $state) -and $closing.Elapsed.TotalSeconds -lt 10){Start-Sleep -Milliseconds 50}
            $state=Read-State
            if(Is-Alive $state){throw "GAME_DEV_SESSION_CLOSING. Next: $(Get-RetryCommand)"}
        }
    }
    if($fresh -or !(Is-Alive $state)){
        try {
            if($iterate){
                $manifest=Get-Content -LiteralPath (Join-Path $Project 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
                if($manifest.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_ITERATE_PROFILE: use a Windows game-skeleton session.'}
            }
            $launch=@{Action='start';SessionDirectory=$session;Project=$Project;Json=$true}
            if(!$fresh){
                if(!$state.startTicks -or $state.sdk -ine $sdk -or $state.session -ine $session -or $state.temporary){
                    throw 'GAME_DEV_SESSION_RESTART_CONFLICT'
                }
                $launch.RestartTicks=$state.startTicks
                # Keep the initial clock (not the last capture tick). Executable
                # and SDK overrides must come from the caller, never state.json.
                foreach($name in 'FixedTick','FixedView','PresentMode','Watch','ProductPacing','AuthoringDirectory'){
                    $value=$state.launch.$name
                    if($value -or ($name -eq 'FixedTick' -and $null -ne $value)){$launch[$name]=$value}
                }
            }
            foreach($name in $launchOptions+@('FixedTick','Watch','ProductPacing')){
                if($PSBoundParameters.ContainsKey($name)){$launch[$name]=Get-Variable -Name $name -ValueOnly}
            }
            $startResult=& $PSCommandPath @launch | ConvertFrom-Json -AsHashtable
        }catch{throw "$($_.Exception.Message) Next: $(Get-RetryCommand)"}
        if($LASTEXITCODE -ne 0){
            $startResult.elapsedMs=$iterationClock.Elapsed.TotalMilliseconds
            $startResult.sessionLog=Join-Path $control 'session.log'
            $startResult.nextCommand=Get-RetryCommand
            if($Json){$startResult | ConvertTo-Json -Depth 12 -Compress}
            else{
                "Start: $($startResult.state) after $($iterationClock.ElapsedMilliseconds) ms. $(Short-Reason $startResult.error)"
                Format-Diagnostic $startResult.diagnostic
                "Log: $($startResult.sessionLog)"
                "Next: $($startResult.nextCommand)"
            }
            exit 1
        }
        $started=$true
        $state=Read-State
    }
}
if($Action -ceq 'status') {
    if(-not (Is-Alive $state) -and $state.state -in @('starting','ready','stopping')){$state.state='failed'}
    if($alloc=Read-AuthorAllocations){$state | Add-Member -NotePropertyName authorAllocations -NotePropertyValue $alloc}
    $state|ConvertTo-Json -Depth 12 -Compress
    exit
}
if(-not (Is-Alive $state)){throw 'GAME_DEV_SESSION_STOPPED: the recorded development host has exited; start dev-game again before sending updates.'}
if((($Review -or $NoReview -or $ReviewReference) -and $Action -cne 'update') -or ($NoReview -and ($Review -or $ReviewReference))){
    throw 'GAME_DEV_CAPTURE_REVIEW: use update -Capture <new-path> with optional -NoReview or -Review [-ReviewReference <folder>].'
}
$reviewEnabled=$Action -ceq 'update' -and -not $NoReview -and ($ReviewReference -or -not $PSBoundParameters.ContainsKey('Review') -or $Review)
if($ReviewReference){
    $ReviewReference=Resolve-SdkPath $ReviewReference
    if(-not [IO.Directory]::Exists($ReviewReference)){throw 'GAME_DEV_CAPTURE_REVIEW_REFERENCE: supply an existing reference folder.'}
}
$productStats=$null
if($Action -ceq 'stats'){
    if($ProductPacing -and $state.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_PRODUCT_PACING: use a Windows game-skeleton session.'}
    if($ProductPacing -and $View){throw 'GAME_DEV_STATS_VIEWS: pass named views with -Views.'}
    if($Views -and (-not $ProductPacing -or $ProductStatsLog -or $View -or $CaptureTicks)){
        throw 'GAME_DEV_STATS_VIEWS: use stats -ProductPacing -Views <list>; compare a product log with a single current view.'
    }
}
if($ProductStatsLog){
    $lines=@(Get-Content -LiteralPath $ProductStatsLog | Where-Object {$_ -cmatch '^(?:GAME_STATS|DISTRIBUTION_STATS) '})
    if($lines.Count -ne 1 -or $lines[0] -cnotmatch 'meanMs=([0-9.]+) p95Ms=([0-9.]+) presentMode=([A-Z]+)(?: |$)'){throw 'GAME_DEV_PRODUCT_STATS_LOG: expected one GAME_STATS or DISTRIBUTION_STATS line.'}
    $culture=[Globalization.CultureInfo]::InvariantCulture
    $productStats=@{meanMs=[double]::Parse($Matches[1],$culture);p95Ms=[double]::Parse($Matches[2],$culture);presentMode=$Matches[3]}
    if($productStats.meanMs -le 0 -or $productStats.p95Ms -le 0){throw 'GAME_DEV_PRODUCT_STATS_LOG: expected positive frame times.'}
}
$clientLock=[IO.File]::Open((Join-Path $control 'client.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    # Start may Cook for minutes; time out after 300 s without session log output.
    $startLog=Join-Path $control 'session.log';$startLogLength=-1;$startIdle=[Diagnostics.Stopwatch]::StartNew()
    while($state.state -ceq 'starting'){
        if(-not (Is-Alive $state)){throw 'GAME_DEV_START_FAILED: inspect session.log'}
        $length=if([IO.File]::Exists($startLog)){(Get-Item -LiteralPath $startLog).Length}else{0}
        if($length -ne $startLogLength){$startLogLength=$length;$startIdle.Restart()}
        if($startIdle.Elapsed.TotalSeconds -gt 300){throw 'GAME_DEV_START_TIMEOUT'};Start-Sleep -Milliseconds 100;$state=Read-State
    }
    if($state.state -cne 'ready'){throw ('GAME_DEV_SESSION_NOT_READY: '+$state.state)}
    $id=[guid]::NewGuid().ToString('N');$command=@{command=$Action}
    if($Action -ceq 'inspect'){
        if($state.templateId -cne 'game-skeleton-v1'){throw 'THREE_INSPECT_PROFILE: use a Windows game-three session.'}
        if($View){if($View -cnotmatch '\A[a-zA-Z0-9_-]{1,64}\z'){throw 'GAME_DEV_VIEW_INVALID'};$command.view=$View}
        $command.pixel=$Pixel
    }
    $pngOutput=$null
    if($Action -ceq 'gui'){
        if($state.templateId -cne 'game-skeleton-v1'){throw 'THREE_GUI_PROFILE: use a Windows game-three session.'}
        $command.operation=$GuiOperation
        if($GuiOperation -ceq 'set'){$command.assignment=$GuiAssignment}
        if($Capture){
            if($GuiOperation -cne 'set' -or [IO.Path]::GetExtension($Capture) -ine '.ppm' -or [IO.Path]::Exists($Capture)){
                throw 'THREE_GUI_CAPTURE: use gui set with a new .ppm path.'
            }
            $command.capture=$Capture
        }
    }
    if($Action -ceq 'stats'){
        $command.seconds=$Seconds
        if($ProductPacing){$command.productPacing=$true}
        if($Views){$command.views=$Views}
    }
    if($Action -ceq 'update'){
        $command.capture=$Capture
        if($WaitVerification){$command.waitVerification=$true}
        $templateId=$state.templateId
        if(-not $templateId -and ($CaptureFormat -or $Views -or $RebuildScene)){
            $templateId=(ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $state.project 'game-sdk-manifest.json')))).templateId
        }
        if($RebuildScene){
            if($templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_SCENE_REBUILD_UNSUPPORTED: use a Windows game-skeleton session.'}
            $command.forceProcess=$true
        }
        if($CaptureFormat -and $templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_CAPTURE_FORMAT: browser-surface already captures PNG.'}
        if($CaptureFormat -ieq 'Png'){
            $pngOutput=$command.capture
            if([IO.Path]::Exists($pngOutput)){throw 'GAME_DEV_CAPTURE_EXISTS: choose a new capture path.'}
            if(-not $Views -and [IO.Path]::GetExtension($pngOutput) -ine '.png'){throw 'GAME_DEV_CAPTURE_FORMAT: use a .png file path.'}
            $command.capture=Join-Path $control ('png-'+$id+$(if(-not $Views){'.ppm'}))
        }
        if($View){if($View -cnotmatch '^[a-zA-Z0-9_-]{1,64}$'){throw 'GAME_DEV_VIEW_INVALID'};$command.view=$View}
        if($Views){
            if($templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_CAPTURE_BATCH_UNSUPPORTED: use a generated game-skeleton host.'}
            $command.views=$Views
            if($CaptureTicks){$command.captureTicks=$CaptureTicks}
        }
    }
    $sessionLog=Join-Path $control 'session.log'
    $logOffset=if($Action -ceq 'update' -and [IO.File]::Exists($sessionLog)){
        (Get-Item -LiteralPath $sessionLog).Length
    }else{0}
    $request=@{id=$id;command=$command;pngOutput=$pngOutput}
    if($reviewEnabled){
        $request.review=$true
        if($Review -or $ReviewReference){$request.reviewDetailed=$true}
        if($ReviewReference){$request.reviewReference=$ReviewReference}
    }
    $clientRequest=[DateTime]::UtcNow.Ticks;Write-Atomic (Join-Path $control 'request.json') ($request|ConvertTo-Json -Compress)
    $response=Join-Path $control ('response-'+$id+'.json');$clock.Restart()
    $nextAliveCheck=0
    # Time out only after 300 s without session output; a working host reports progress.
    $idleSince=0;$logLength=if([IO.File]::Exists($sessionLog)){(Get-Item -LiteralPath $sessionLog).Length}else{0}
    while(-not [IO.File]::Exists($response)){
        $elapsed=$clock.ElapsedMilliseconds
        if($elapsed -ge $nextAliveCheck){
            if(-not (Is-Alive $state)){throw 'GAME_DEV_SESSION_EXITED: inspect session.log'}
            $length=if([IO.File]::Exists($sessionLog)){(Get-Item -LiteralPath $sessionLog).Length}else{0}
            if($length -ne $logLength){$logLength=$length;$idleSince=$elapsed}
            if($elapsed-$idleSince -gt 300000){throw 'GAME_DEV_COMMAND_TIMEOUT'}
            $nextAliveCheck=$elapsed+250
        }
        [Threading.Thread]::Sleep(10)
    }
    $clientReceived=[DateTime]::UtcNow.Ticks;$result=Get-Content -LiteralPath $response -Raw|ConvertFrom-Json -AsHashtable
    if($Action -ceq 'gui' -and $result.mode -ceq 'gui'){$result.payload;exit 0}
    if($Action -ceq 'inspect' -and $result.mode -ceq 'inspect'){
        if(!$Json){
            $info=($result.payload|ConvertFrom-Json).inspection
            foreach($point in $info.pixels){Write-Host $point.summary}
            Write-Host ("Later fullscreen passes: {0}. {1}" -f $info.laterFullscreenPasses.Count,$info.scope)
        }
        if(!$Summary -or $Json){$result.payload}
        exit 0
    }
    if($result.sessionTiming){$result.sessionTiming.clientEntryUtcTicks=[long]$env:ENGINE_DEV_CLIENT_ENTRY_UTC_TICKS;$result.sessionTiming.clientRequestUtcTicks=$clientRequest;$result.sessionTiming.clientReceivedUtcTicks=$clientReceived}
    if($Action -ceq 'update'){
        if(!$result.updatePath){$result.updatePath='full'}
        if(!$result.verification){$result.verification='none'}
        $clientTiming=$result.sessionTiming
        $clientTiming.clientSetupMs=if($clientTiming.clientEntryUtcTicks -gt 0){($clientRequest-$clientTiming.clientEntryUtcTicks)/10000.0}
        $clientTiming.saveToClientEntryMs=if($result.inputTiming.savedUtcTicks -gt 0 -and $clientTiming.clientEntryUtcTicks -ge $result.inputTiming.savedUtcTicks){($clientTiming.clientEntryUtcTicks-$result.inputTiming.savedUtcTicks)/10000.0}
        $clientTiming.requestQueueMs=if($clientTiming.childDispatchedUtcTicks -gt 0){($clientTiming.childDispatchedUtcTicks-$clientRequest)/10000.0}
        $clientTiming.dispatchToDetectionMs=if($result.inputTiming.detectedUtcTicks -gt 0){($result.inputTiming.detectedUtcTicks-$clientTiming.childDispatchedUtcTicks)/10000.0}
        $clientTiming.responseWaitMs=if($clientTiming.resultReceivedUtcTicks -gt 0){($clientReceived-($clientTiming.responsePublishedUtcTicks ?? $clientTiming.resultReceivedUtcTicks))/10000.0}
        Complete-SheetAndCrop $result ([bool]$Views)
        . (Join-Path $PSScriptRoot 'command-output.ps1')
        $result.warnings=@(Get-SdkCommandWarnings $sessionLog $logOffset)
        $result.sessionLog=$sessionLog
        if(!$result.diagnostic -and $result.reason -match 'GAME_DEV_(?:BASELINE_)?COMPILE'){
            $diagnostic=Get-CSharpDiagnostic $result.reason ''
            if(!$diagnostic){
                $compilerLine=Get-SdkCommandLogLines $sessionLog $logOffset | Where-Object {$_ -cmatch '\):\s*error CS\d+:'} | Select-Object -First 1
                $diagnostic=Get-CSharpDiagnostic $result.reason $compilerLine
            }
            if($diagnostic){$result.diagnostic=$diagnostic}
        }
        if($iterate){$result.iteration=@{started=$started;elapsedMs=$iterationClock.Elapsed.TotalMilliseconds}}
    }
    if($productStats -and $result.mode -ceq 'stats'){
        $sample=$result.stats
        $meanDelta=100*($sample.meanMs/$productStats.meanMs-1);$p95Delta=100*($sample.p95Ms/$productStats.p95Ms-1)
        $sameMode=$productStats.presentMode -ieq $sample.presentMode
        $reasons=@($sample.differenceFactors | Where-Object {$_})
        if(-not $sameMode){$reasons+='different-present-mode'}
        $result.comparison=@{product=$productStats;meanDeltaPercent=$meanDelta;p95DeltaPercent=$p95Delta;
            withinTenPercent=($sameMode -and [Math]::Abs($meanDelta) -le 10 -and [Math]::Abs($p95Delta) -le 10);
            possibleDifferenceFactors=$reasons}
        if($ProductPacing){
            $result.comparison.withinThreePercent=$sameMode -and [Math]::Abs($meanDelta) -le 3 -and [Math]::Abs($p95Delta) -le 3
        }
    }
    if($Action -in @('update','stats','pause','resume')){
        if($Action -ceq 'stats' -and ($alloc=Read-AuthorAllocations)){$result.authorAllocations=$alloc}
        $result.resultPath=Join-Path $control ('client-response-'+$id+'.json')
        Write-Atomic $result.resultPath ($result|ConvertTo-Json -Depth 32 -Compress)
        if($Json){
            if($result.hostTiming){$null=$result.hostTiming.Remove('rendererInitialization')}
            $result|ConvertTo-Json -Depth 32 -Compress
        }elseif($Action -ceq 'update'){
            Format-Update $result
        }elseif($result.mode -cne $Action){
            "$($Action): $(Short-Reason $result.reason). Result: $($result.resultPath)"
        }elseif($Action -ceq 'stats'){
            Format-Stats $result
        }else{
            "$($Action): pid=$($result.pid) paused=$($result.pausedForMeasurement). Result: $($result.resultPath)"
        }
    }else{
        $result|ConvertTo-Json -Depth 32 -Compress
    }
    if($Action -ceq 'stats' -and $result.mode -cne 'stats'){exit 1}
    if($Action -in @('pause','resume','gui','inspect') -and $result.mode -cne $Action){exit 1}
    if($iterate){
        if($result.applied -eq $false -or !$result.sheet -or $result.sheetError -or $result.sheetDiff.error -or $result.reviewError){exit 1}
        exit 0
    }
} finally {$clientLock.Dispose()}
