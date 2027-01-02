#Requires -Version 7.0
# engine model view/items.js [-Name robot] [-Out sheet.png -Times 0,.5 -Yaw 0,90]
[CmdletBinding()]
param([string]$Game='.',[Parameter(Mandatory)][string]$File,[string]$Name='default',
      [string]$State,[string]$Compare,[string]$Shot,[string]$Out,[string]$Size,
      [ValidateSet('orbit','game')][string]$View='orbit',[string[]]$Yaw='0',[double]$Pitch=15,
      [string[]]$Times='0',[ValidateSet('aces','agx','neutral','none')][string]$Tone='aces',
      [switch]$NoGpu,[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=$PSScriptRoot
$tools=Join-Path $PSScriptRoot 'tools/model-viewer'
$paths=$ExecutionContext.SessionState.Path
$Game=[IO.Path]::TrimEndingDirectorySeparator($paths.GetUnresolvedProviderPathFromPSPath($Game))
$manifest=Get-Content -LiteralPath "$Game/game-sdk-manifest.json" -Raw | ConvertFrom-Json
$full=[IO.Path]::GetFullPath($File,$Game)
$fileName=[IO.Path]::GetRelativePath($Game,$full).Replace('\','/')
if($fileName -cnotmatch '^(?:src/.*\.(?:glb|m?js|ts)|view/.*\.m?js)$' -or ![IO.File]::Exists($full)){
    throw "MODEL_FILE: expected a file in src or view, got $File"
}
function Read-Numbers($Values,[double]$Min,[double]$Max){
    foreach($v in ($Values -split ',')){
        $n=0.0
        if(![double]::TryParse($v,'Float',[cultureinfo]::InvariantCulture,[ref]$n) -or ![double]::IsFinite($n) -or $n -lt $Min -or $n -gt $Max){
            throw "MODEL_NUMBER: expected numbers in $Min..$Max, got '$v'"
        }
        $n
    }
}
if($View -eq 'game' -and ($PSBoundParameters.ContainsKey('Pitch') -or $PSBoundParameters.ContainsKey('Yaw'))){throw 'MODEL_VIEW: game sets the camera; omit -Pitch and -Yaw'}
if(![double]::IsFinite($Pitch) -or [math]::Abs($Pitch) -gt 89){throw 'MODEL_PITCH: use -89..89'}
$settings=[ordered]@{file=$fileName;name=$Name;state=$State;compare=$Compare;view=$View.ToLowerInvariant()
    yaw=@(Read-Numbers $Yaw -360 360);pitch=$Pitch;times=@(Read-Numbers $Times 0 120);tone=$Tone.ToLowerInvariant();capture=[bool]$Out}
if($Shot){
    $saved=Get-Content -LiteralPath $Shot -Raw | ConvertFrom-Json -AsHashtable
    if($saved.shot){$saved=$saved.shot}
    if($saved.file -cne $fileName -or !$saved.matrices -or !$saved.width -or !$saved.height){throw "MODEL_SHOT: expected a saved shot of $fileName"}
    $settings.shot=$saved
    $Compare=$saved.compare
    $Size="$([int]$saved.width * (1+[int][bool]$Compare))x$([int]$saved.height)"
}
if(!$Size){$Size=if($Out){'1536x1024'}else{'1280x800'}}
if($Size -notmatch '^[1-9]\d{0,4}x[1-9]\d{0,4}$'){throw 'MODEL_SIZE: give width x height, e.g. 1280x800'}
$cache="$Game/.cache/models"
$null=[IO.Directory]::CreateDirectory($cache)
$mode=if($Out){'shot'}else{'live'}
$kind="js-model-$mode"
$lock=[IO.FileStream]::new("$cache/$mode.lock",'OpenOrCreate','Write','None',1,'DeleteOnClose')
try {
    if(!$Dotnet){. "$sdk/dotnet-host.ps1";$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
    . "$sdk/js-tool-product.ps1"
    $product=Update-JsToolProduct -Sdk $sdk -Game $Game -Name $manifest.gameName -Kind $kind -Dotnet $Dotnet
    $dll=Join-Path $product ($manifest.gameName+'.dll')
    $inputDir=if($Out){$product}else{"$product/input"}
    $null=[IO.Directory]::CreateDirectory("$inputDir/src")
    $null=[IO.Directory]::CreateDirectory("$product/model")
    Copy-Item "$tools/*.js" "$product/model" -Force
    $page='<!doctype html><html><head><meta charset="utf-8"><style>body{margin:0;overflow:hidden;background:#091624}</style></head><body><script type="module" src="../model/viewer.js"></script></body></html>'
    # Keep the watcher and saves of the normal game completely separate. Its page is never loaded.
    $known=@{}
    # A cached product can outlive a source rename/deletion between two invocations.
    # Reconcile the two mirrors on the first scan as well. Keep generated compute modules.
    foreach($folder in 'src','view'){
        $dest=if($folder -eq 'src'){$inputDir}else{$product}
        if(![IO.Directory]::Exists("$dest/$folder")){continue}
        foreach($f in [IO.Directory]::EnumerateFiles("$dest/$folder",'*','AllDirectories')){
            $rel=[IO.Path]::GetRelativePath($dest,$f).Replace('\','/')
            if($rel -eq 'src/index.html' -or $rel.EndsWith('.compute.js')){continue}
            $known[$rel]=@{path=$f}
        }
    }
    function Sync-Page {
        $now=@{}
        $changed=$false
        foreach($folder in 'src','view'){
            $dest=if($folder -eq 'src'){$inputDir}else{$product}
            if(![IO.Directory]::Exists("$Game/$folder")){continue}
            foreach($f in [IO.Directory]::EnumerateFiles("$Game/$folder",'*','AllDirectories')){
                $rel=[IO.Path]::GetRelativePath($Game,$f).Replace('\','/')
                if($rel -eq 'src/index.html'){continue}
                $target="$dest/$rel"
                $stamp=[IO.File]::GetLastWriteTimeUtc($f).Ticks
                if($known[$rel].stamp -ne $stamp){
                    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
                    [IO.File]::Copy($f,$target,$true)
                    $known[$rel]=@{stamp=$stamp;hash=(Get-FileHash -LiteralPath $target).Hash;path=$target}
                    $changed=$true
                }
                $now[$rel]=$true
            }
        }
        foreach($rel in @($known.Keys)){
            if(!$now[$rel]){[IO.File]::Delete($known[$rel].path);$known.Remove($rel);$changed=$true}
        }
        if($changed -or !$settings.version){
            $list=foreach($rel in ($known.Keys|Sort-Object)){"$rel $($known[$rel].hash)"}
            $settings.version=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($list -join '|'))))
            [IO.File]::WriteAllText("$product/model/settings.js",'export default '+($settings|ConvertTo-Json -Depth 15 -Compress))
            [IO.File]::WriteAllText("$inputDir/src/index.html",$page+"<!--$($settings.version)-->")
        }
    }
    if(!$Out){
        foreach($f in 'engine.modules.json','engine.modules.lock.json','package.json','package-lock.json'){
            if(Test-Path -LiteralPath "$Game/$f"){Copy-Item -LiteralPath "$Game/$f" -Destination "$inputDir/$f" -Force}
        }
    }
    Sync-Page
    if(!$Out){
        $info=[Diagnostics.ProcessStartInfo]::new($Dotnet)
        $info.UseShellExecute=$false
        $info.RedirectStandardOutput=$true
        $info.CreateNoWindow=$true
        foreach($arg in $dll,'--dev',$inputDir,'--storage',"$cache/storage",'--size',$Size,'--seed','1','--compute-tools',"$sdk/tools/compute",'--packages-tools',"$sdk/tools/packages",'--typescript-tools',"$sdk/tools/typescript"){
            $info.ArgumentList.Add($arg)
        }
        $process=[Diagnostics.Process]::Start($info)
        try {
            $clock=[Diagnostics.Stopwatch]::StartNew()
            $line=$process.StandardOutput.ReadLineAsync()
            while($true){
                if($line.Wait(100)){
                    if($null -eq $line.Result){break}
                    if($line.Result -match 'MODEL_SAVE (\{.*\})'){
                        $json=$Matches[1]
                        $null=$json|ConvertFrom-Json
                        [IO.File]::WriteAllText("$cache/shot.json",$json)
                        Write-Output "MODEL_SHOT $cache/shot.json"
                    }else{Write-Output $line.Result}
                    $line=$process.StandardOutput.ReadLineAsync()
                }
                if($clock.ElapsedMilliseconds -ge 100){
                    $clock.Restart()
                    try {Sync-Page} catch [IO.IOException] {Write-Warning $_}
                }
            }
            $process.WaitForExit()
            if($process.ExitCode){throw 'MODEL_WINDOW: the window stopped; see above'}
        }finally{
            if(!$process.HasExited){[IO.File]::WriteAllText("$inputDir/.cache/js-dev/stop.request",'1')}
            $process.Dispose()
        }
        return
    }
    function Invoke-Model([string[]]$More){
        $lines=@(& $Dotnet $dll --seed 1 @More 2>&1 | ForEach-Object {"$_"})
        if($LASTEXITCODE){$lines|Select-Object -First 20|Write-Host;throw 'MODEL_FAILED: see above'}
        $lines
    }
    $png=$paths.GetUnresolvedProviderPathFromPSPath($Out)
    if($png -notmatch '\.png$'){throw 'MODEL_OUT: use a .png file'}
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($png))
    # Use exactly the window's pixel coordinates before taking the two panels off.
    # Even a translated viewport can change coverage at fine triangle edges.
    $viewport=$settings.shot.viewport
    $renderSize=$Size
    if($viewport){
        $width=[int]$saved.width * (1+[int][bool]$Compare)
        $height=[int]$saved.height
        $renderSize="$([int]$viewport.width)x$([int]$viewport.height)"
        if([int]$viewport.top -lt 0 -or [int]$viewport.top+$height -gt [int]$viewport.height -or $width -gt [int]$viewport.width){
            throw "MODEL_SHOT: invalid viewport in $Shot"
        }
    }
    $raw="$product/capture.png"
    try{
        $lines=Invoke-Model @('--capture',$raw,'--frames','3','--size',$renderSize)
        if($viewport){
            Add-Type -AssemblyName System.Drawing
            $image=[Drawing.Bitmap]::new($raw)
            try{
                $rect=[Drawing.Rectangle]::new(0,[int]$viewport.top,$width,$height)
                $crop=$image.Clone($rect,$image.PixelFormat)
                try{$crop.Save($png,[Drawing.Imaging.ImageFormat]::Png)}finally{$crop.Dispose()}
            }finally{$image.Dispose()}
        }else{[IO.File]::Copy($raw,$png,$true)}
    }finally{[IO.File]::Delete($raw);[IO.File]::Delete("$raw.json")}
    $cells=@(foreach($l in $lines){
        if($l -match 'MODEL_AT (\{.*\})'){$Matches[1]|ConvertFrom-Json}
        elseif($l -match 'MODEL_|WEBGL2_|JS_.*ERROR'){Write-Host $l}
    })
    if(!$cells.Count){throw 'MODEL_EMPTY: no frames reported'}
    foreach($cell in $cells){Write-Output ('MODEL_AT '+($cell|ConvertTo-Json -Depth 12 -Compress))}
    $gpu=@(foreach($cell in ($cells|Select-Object -First (1+[int][bool]$Compare))){
        $row=[ordered]@{variant=$cell.variant;ms=$null;reason='-NoGpu'}
        if(!$NoGpu){
            $timesMs=foreach($which in 'with','without'){
                $stats="$product/$which.json"
                try{
                    $query='?measure='+$which+'&variant='+[Uri]::EscapeDataString($cell.variant)
                    $null=Invoke-Model @('--stats',$stats,'--seconds','2','--size','1920x1080','--query',$query)
                    (Get-Content -LiteralPath $stats -Raw|ConvertFrom-Json).gpuPageMs.median
                }finally{[IO.File]::Delete($stats)}
            }
            $row.reason='GPU timer unavailable'
            if($timesMs.Count -eq 2 -and $null -ne $timesMs[0] -and $null -ne $timesMs[1]){
                $row.with=$timesMs[0];$row.without=$timesMs[1];$row.ms=$row.with-$row.without;$row.reason=$null
            }
        }
        $row
    })
    $report=[ordered]@{sdk=(Split-Path (Split-Path $sdk) -Leaf);size=$Size;shot=$settings.shot;cells=$cells;gpu=$gpu}
    [IO.File]::WriteAllText([IO.Path]::ChangeExtension($png,'json'),($report|ConvertTo-Json -Depth 15))
    Write-Output ('MODEL_GPU '+(ConvertTo-Json -InputObject $gpu -Compress))
    Write-Output "MODEL_PICTURE $png"
}finally{$lock.Dispose()}
