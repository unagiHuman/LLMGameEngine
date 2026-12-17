# Local delivery stages a complete replacement before touching the last successful output.
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
. (Join-Path $PSScriptRoot 'game-product.ps1')
. (Join-Path $PSScriptRoot 'distribution-product.ps1')
. (Join-Path $PSScriptRoot 'standard-release-common.ps1')
. (Join-Path $PSScriptRoot 'dotnet-host.ps1')
. (Join-Path $PSScriptRoot 'command-output.ps1')

function Get-DeliveryShots {
    $ids=[Collections.Generic.List[string]]::new()
    foreach($item in (($Views -join ',') -split ',')){
        if(!$Views){break}
        if($item -cmatch '\A([0-9]+)\.\.([0-9]+)\z'){
            $first=[int]$Matches[1];$last=[int]$Matches[2]
            if($last -lt $first -or $last -gt 999999 -or $last-$first -ge 256){throw "Invalid -Views range $item"}
            foreach($n in $first..$last){$ids.Add([string]$n)}
        }elseif($item -cmatch '\A[A-Za-z0-9_-]{1,64}\z'){$ids.Add($item)}
        else{throw "Invalid -Views entry '$item'"}
        if($ids.Count -gt 256){throw 'At most 256 images per delivery'}
    }
    if($Stats -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z'){throw '-Stats requires one view ID or 0 to skip measurement'}
    if($Frames -lt 0 -or $Frames -gt 38400){throw '-Frames must be in 0..38400'}
    $times=($CaptureSeconds -join ',') -split ','
    if($CheckView -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z'){throw 'Use one view ID for -CheckView'}
    if(!$ids.Count){$ids.Add($CheckView);$times=@($times[0])}
    if($times.Count -ne 1 -and $times.Count -ne $ids.Count){throw 'Pass one -CaptureSeconds value or one per expanded view'}
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    for($i=0;$i -lt $ids.Count;$i++){
        if(!$seen.Add($ids[$i])){throw "Duplicate view $($ids[$i])"}
        $time=if($times.Count -eq 1){$times[0]}else{$times[$i]}
        if($time -cnotmatch '\A(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)\z' -or [double]$time -gt 600){throw 'Use capture times in 0..600 seconds'}
        [pscustomobject][ordered]@{view=$ids[$i];seconds=$time;frames=$Frames;size=$Size}
    }
}

function Assert-DeliveryPath([string]$Path) {
    for($p=$Path;$p;$p=[IO.Path]::GetDirectoryName($p)){
        if([IO.File]::Exists($p) -or ([IO.Path]::Exists($p) -and ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint))){
            throw "Choose a directory without links or file collisions ($p)"
        }
    }
}

function Get-DeliveryHash([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-DeliveryInventory($Product,$Identity) {
    $proof=Get-Content -LiteralPath (Join-Path $Product 'game-product.json') -Raw | ConvertFrom-Json
    if($proof.receiptKind -cne 'build-product' -or $proof.runtime -cne 'NativeAOT' -or
        $proof.gameName -cne $manifest.gameName -or $proof.sdkManifestSha256 -cne $binding.manifestSha256 -or
        $proof.sourceFingerprint -cne $source){throw 'NativeAOT build receipt differs'}
    $files=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($file in $Identity.files){if($file.path -cne 'game-product.json'){$files.Add($file.path,$file.sha256)}}
    foreach($file in $proof.files){
        if($files[$file.path] -cne $file.sha256 -or !$files.Remove($file.path)){throw "Build file missing or changed: $($file.path)"}
    }
    if($files.Count){throw "Unexpected file in product: $($files.Keys | Select-Object -First 1)"}
}

function Assert-DeliveryImage($File) {
    Assert-StandardImage $File 'png'
    $image=[Drawing.Image]::FromFile($File)
    try{if($image.Width -ne [int]$width -or $image.Height -ne [int]$height){throw "Expected $Size, got $($image.Width)x$($image.Height) in $File"}}
    finally{$image.Dispose()}
}

function Get-ProductViewArguments([string]$View) {
    # The plain skeleton has a single camera and rejects every named --view.
    $rules=Join-Path $game 'GameRules.cs'
    if($View -cne '1' -or $manifest.templateId -cne 'game-skeleton-v1' -or
       ![IO.File]::Exists($rules) -or [IO.File]::ReadAllText($rules).Contains('ISkeletonProductOptions')){
        '--view',$View
    }
}

function Get-ProductPresentCount($Run) {
    if($Run.stdout -notmatch '(?m)^GPU frames=\d+; Present=(\d+);' -or [long]$Matches[1] -lt 1){throw 'Missing product Present count'}
    [long]$Matches[1]
}

function Invoke-ProductShot($Shot,$File) {
    $prefix=Join-Path $work "product-$($Shot.view)-$($Shot.seconds)"
    $ppm=$prefix+'.ppm'
    $options=@(Get-ProductViewArguments $Shot.view)+@('--capture',$Shot.seconds,'--frames',[string]$Frames,'--out',$ppm,'--width',$width,'--height',$height)
    try{$run=Invoke-StandardRun $exe $product $options $prefix (Join-Path $product 'shaders') $decl.allowedWarnings}
    catch{throw "Product view $($Shot.view) at $($Shot.seconds)s +$Frames frames. $($_.Exception.Message)"}
    Assert-StandardImage $ppm 'ppm'
    $null=& (Join-Path $PSScriptRoot 'capture-image.ps1') convert -InputPath $ppm -Output $File
    Assert-DeliveryImage $File
    # The fixed product presents tick 0 and one frame per subsequent tick.
    # Use the observed clock even when the game implements its own capture rate.
    $Shot | Add-Member -NotePropertyMembers @{tick=((Get-ProductPresentCount $run)-1);sha256=Get-DeliveryHash $File;action='ran';origin='product';resources=$run.resources}
}

function Read-DeliveryStats($Run) {
    $present=Get-ProductPresentCount $Run
    $pattern='(?m)^GAME_STATS frames=(?<frames>\S+) .*?\bseconds=(?<seconds>\S+) .*?\bmeanMs=(?<mean>\S+) p95Ms=(?<p95>\S+)'
    $record=Read-StandardStats $Run @{seconds=30;pattern=$pattern}
    $record.present=$present
    $record.fps=$record.frames/$record.seconds
    # Submission intervals and GPU completion intervals are not GPU frame times.
    $line=[regex]::Match($Run.stdout,'(?m)^GAME_STATS frames=.*').Value
    foreach($field in 'gpuMeanMs','gpuP95Ms'){
        $record[$field]=$null
        if($line -notmatch "\b$field=(\S+)" -or $Matches[1] -ceq 'n/a'){continue}
        $value=0.0
        if(![double]::TryParse($Matches[1],[Globalization.NumberStyles]::Float,[Globalization.CultureInfo]::InvariantCulture,[ref]$value) -or
           ![double]::IsFinite($value) -or $value -lt 0){throw "Invalid GAME_STATS $field"}
        $record[$field]=$value
    }
    return $record
}

function Set-DeliveryTicks {
    $rates=if($CaptureTicksPerSecond){@($CaptureTicksPerSecond)}else{1..64}
    $possible=@($rates | Where-Object { !$check -or [math]::Round([double]$check.seconds * $_)+$Frames -eq $check.tick })
    if($possible.Count -gt 1 -and @($shots | Where-Object {[double]$_.seconds -gt 0}).Count){
        # Without a product shot use the skeleton default or a literal override.
        $rules=Join-Path $game 'GameRules.cs'
        if([IO.File]::Exists($rules)){
            $tree=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($rules),$null,'',$null,[Threading.CancellationToken]::None)
            $clocks=@($tree.GetRoot().DescendantNodes() | Where-Object {
                $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax] -and $_.Identifier.ValueText -ceq 'CaptureTicksPerSecond'
            })
            if(!$clocks.Count){$possible=@($possible | Where-Object {$_ -eq 64})}
            elseif($clocks.Count -eq 1 -and $clocks[0].ExpressionBody.Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax]){
                $possible=@($possible | Where-Object {$_ -eq $clocks[0].ExpressionBody.Expression.Token.Value})
            }
        }
    }
    if(!$possible.Count){throw "Product capture at $($check.seconds)s reached tick $($check.tick). Check the game's CaptureTicksPerSecond and -Frames."}
    foreach($shot in $shots){
        $ticks=@($possible | ForEach-Object {[long][math]::Round([double]$shot.seconds * $_)+$Frames} | Sort-Object -Unique)
        if($ticks.Count -ne 1){throw 'Ambiguous game clock. Supply -CaptureTicksPerSecond (default skeleton 64) or use -LaunchCheck.'}
        if($ticks[0] -gt 38400){throw "View $($shot.view) exceeds 38400 ticks"}
        $shot | Add-Member -NotePropertyName tick -NotePropertyValue $ticks[0]
    }
}

function Copy-DevReference($Shot,$File) {
    $record=Join-Path $index "$Size-$($Shot.tick)-$($Shot.view).json"
    if([IO.File]::Exists($record)){
        $ref=Get-Content -LiteralPath $record -Raw | ConvertFrom-Json
        if($ref.source -ceq $source -and $ref.view -ceq $Shot.view -and $ref.tick -eq $Shot.tick -and
            $ref.size -ceq $Size -and [IO.File]::Exists($ref.path)){
            if((Get-DeliveryHash $ref.path) -ine $ref.sha256){
                throw "Development image changed after capture: view $($Shot.view), tick $($Shot.tick), $($ref.path). Capture it again."
            }
            if($ref.path.EndsWith('.png',[StringComparison]::OrdinalIgnoreCase)){
                [IO.File]::Copy($ref.path,$File)
                if((Get-DeliveryHash $File) -ine $ref.sha256){throw 'Development image changed during copy'}
            }else{
                $null=& (Join-Path $PSScriptRoot 'capture-image.ps1') convert -InputPath $ref.path -Output $File
            }
            Assert-DeliveryImage $File
            return $true
        }
    }
    # Images taken by a temporary session survive in the last successful delivery.
    if($build -eq 'reused'){
        $old=$previous.images | Where-Object {$_.origin -ceq 'development' -and $_.view -ceq $Shot.view -and
            $_.tick -eq $Shot.tick -and $_.size -ceq $Size}
        $path=Join-Path $destination "images/view-$($Shot.view).png"
        if($old -and [IO.File]::Exists($path)){
            [IO.File]::Copy($path,$File)
            if((Get-DeliveryHash $File) -cne $old.sha256){throw "Previous development image changed: $path"}
            return $true
        }
    }
    return $false
}

function Get-DeliverySession([long]$FirstTick) {
    $registry=Join-Path $game '.cache/dev-sessions'
    if($Size -cne '1920x1080' -or ![IO.Directory]::Exists($registry)){return}
    foreach($file in Get-ChildItem -LiteralPath $registry -Filter '*.json' -File | Sort-Object LastWriteTimeUtc -Descending){
        try{
            $entry=[IO.File]::ReadAllText($file.FullName) | ConvertFrom-Json
            if($entry.game -ine $game -or ![IO.File]::Exists($entry.state)){continue}
            $state=[IO.File]::ReadAllText($entry.state) | ConvertFrom-Json
            if($state.state -ceq 'ready' -and $state.project -ieq $game -and $null -ne $state.fixedTick -and
               $state.fixedTick -le $FirstTick -and $entry.state -ieq ($state.session+'.commands\state.json') -and
               (Get-Process -Id $state.pid -ErrorAction Stop).StartTime.ToUniversalTime().Ticks -eq $state.startTicks){return $state}
        }catch{continue} # The registry can include sessions removed after use.
    }
}

function Invoke-DevShots($Missing) {
    # A batch advances from its current tick. Group equal times, then walk forward
    # once. A session past the first requested tick cannot be rewound safely.
    $groups=@($Missing | Group-Object tick | Sort-Object {[long]$_.Name})
    $state=Get-DeliverySession ([long]$groups[0].Name)
    $own=!$state
    $session=if($own){"$game.delivery-$id"}else{$state.session}
    $tool=Join-Path $sdk 'dev-game.ps1'
    $logPath=Join-Path $work 'dev.log'
    $current=if($own){0L}else{[long]$state.fixedTick}
    $started=$false
    try{
        if($own){
            $oldSession=$env:ENGINE_DELIVERY_SESSION;$oldSize=$env:ENGINE_DELIVERY_SIZE
            try{
                $env:ENGINE_DELIVERY_SESSION=$session
                if($Size -cne '1920x1080'){$env:ENGINE_DELIVERY_SIZE=$Size}
                & pwsh -NoProfile -File $tool start -Project $game -SessionDirectory $session -FixedTick 0 -FixedView $groups[0].Group[0].view -Dotnet $cli *>> $logPath
                if($LASTEXITCODE){throw "Could not start development session. See $logPath"}
                $started=$true
            }finally{$env:ENGINE_DELIVERY_SESSION=$oldSession;$env:ENGINE_DELIVERY_SIZE=$oldSize}
        }
        foreach($group in $groups){
            $tick=[long]$group.Name
            $batch=Join-Path $work "batch-$tick"
            $viewsList=$group.Group.view -join ','
            $reply=& pwsh -NoProfile -File $tool update -SessionDirectory $session -Views $viewsList -CaptureTicks ($tick-$current) -CaptureFormat Png -NoReview -Capture $batch -Json 2>> $logPath
            $reply | Add-Content -LiteralPath $logPath
            if($LASTEXITCODE){throw "Development capture failed. See $logPath"}
            $result=$reply | ConvertFrom-Json
            if($result.capture -ine $batch -or $result.mode -ceq 'rejected'){throw "Development capture failed at tick $tick. $($result.reason) $($result.captureError) See $logPath"}
            foreach($shot in $group.Group){
                $name='tick-{0:D5}-view-{1}.png' -f ($tick-$current),$shot.view
                $file=Join-Path $stage "images/view-$($shot.view).png"
                $actual=$result.captureTiming.views | Where-Object view -CEQ $shot.view
                if($actual -and $actual.tick -ne $tick){throw "Development session advanced to tick $($actual.tick), expected $tick"}
                [IO.File]::Copy((Join-Path $batch $name),$file)
                Assert-DeliveryImage $file
                $shot.action=if($own){'temporary-session'}else{'live-session'}
            }
            $current=$tick
        }
    }finally{
        if($started){
            & pwsh -NoProfile -File $tool stop -SessionDirectory $session *>> $logPath
            if($LASTEXITCODE){throw "Could not stop temporary session $session. See $logPath"}
            [IO.Directory]::Delete($session,$true)
            [IO.Directory]::Delete($session+'.commands',$true)
        }
    }
}

function Invoke-DeliveryMedia {
    if($check){
        $smoke=Join-Path $work 'launch.png'
        Invoke-ProductShot $check $smoke
        $reference=Join-Path $work 'reference.png'
        $hasReference=Copy-DevReference $check $reference
    }
    if($shots.Count){$null=[IO.Directory]::CreateDirectory((Join-Path $stage 'images'))}
    $missing=@()
    if(!$ProductCaptures){Set-DeliveryTicks}
    foreach($shot in $shots){
        $file=Join-Path $stage "images/view-$($shot.view).png"
        $same=$check -and $shot.view -ceq $check.view -and [double]$shot.seconds -eq [double]$check.seconds
        if($ProductCaptures){
            if($same){
                [IO.File]::Copy($smoke,$file)
                $shot | Add-Member -NotePropertyMembers @{tick=$check.tick;origin='product';action='launch';sha256=$check.sha256}
            }else{Invoke-ProductShot $shot $file}
        }else{
            $shot | Add-Member -NotePropertyMembers @{origin='development';action='reused'}
            if($same -and $hasReference){[IO.File]::Copy($reference,$file)}
            elseif(!(Copy-DevReference $shot $file)){$missing+=$shot}
            if($check -and $shot.view -ceq $check.view -and $shot.tick -eq $check.tick){$reference=$file;$hasReference=$true}
        }
    }
    if($missing.Count){Invoke-DevShots $missing}
    foreach($shot in $shots){
        if($shot.origin -ceq 'development'){
            $shot | Add-Member -NotePropertyName sha256 -NotePropertyValue (Get-DeliveryHash (Join-Path $stage "images/view-$($shot.view).png"))
        }
    }
    if(!$check){return}
    $comparison='no matching development image'
    if($hasReference){
        $hash=Get-DeliveryHash $reference
        if($hash -cne $check.sha256){
            throw "Image mismatch for view $CheckView, tick $($check.tick), $Size. Product $($check.sha256), development $hash. Compare $smoke and $reference"
        }
        $comparison='development PNG matched'
        $check | Add-Member -NotePropertyName developmentSha256 -NotePropertyValue $hash
    }
    $check | Add-Member -NotePropertyName comparison -NotePropertyValue $comparison
}

function New-DeliveryZip($Path,$Identity) {
    # A local copy of the staged product, without issuing a distribution receipt.
    [IO.Compression.ZipFile]::CreateFromDirectory($product,$Path,[IO.Compression.CompressionLevel]::Fastest,$false)
    $archive=[IO.Compression.ZipFile]::OpenRead($Path)
    try{
        $files=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        foreach($file in $Identity.files){$files.Add($file.path,$file.sha256)}
        foreach($entry in $archive.Entries){
            if(!$entry.Name){continue}
            $stream=$entry.Open()
            try{$hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream))}
            finally{$stream.Dispose()}
            if($hash -cne $files[$entry.FullName] -or !$files.Remove($entry.FullName)){throw "ZIP mismatch: $($entry.FullName)"}
        }
        if($files.Count){throw 'ZIP missing product files'}
    }finally{$archive.Dispose()}
    @{archive=[IO.Path]::GetFileName($Path);archiveSha256=Get-DeliveryHash $Path;productSha256=$Identity.sha256;status='passed';scope='file inventory'}
}

function Invoke-StandardDelivery {
    $total=[Diagnostics.Stopwatch]::StartNew()
    $step='options'
    $hint='Check -Project and -Deliver. Use a new directory or the previous SDK delivery for this game.'
    $work=$stage=$lease=$null
    $sdk=$PSScriptRoot
    try{
        if(!$Deliver -or $ProductDirectory -or $OutputDirectory){throw 'Use -Deliver by itself instead of -ProductDirectory or -OutputDirectory'}
        $game=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Project))
        if([IO.File]::Exists($game)){$game=[IO.Path]::GetDirectoryName($game)}
        $destination=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Deliver))
        $inside=$destination -ieq (Join-Path $game 'deliverables')
        foreach($root in $game,$sdk){
            if($root -ieq $game -and $inside){continue}
            if($destination -ieq $root -or $root.StartsWith($destination+'\',[StringComparison]::OrdinalIgnoreCase) -or
                $destination.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){
                throw 'Output overlaps SDK or project. The only supported child of the project is deliverables.'
            }
        }
        Assert-DeliveryPath $destination
        $runs=Join-Path $game '.runs'
        Assert-DeliveryPath $runs
        $manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
        $binding=$manifest.binarySdk
        if($manifest.gameName -cnotmatch '\A[A-Za-z][A-Za-z0-9_]{0,63}\z' -or !$binding -or
            [IO.Path]::GetFullPath((Join-Path $game $binding.sdkRoot)) -ine $sdk){throw 'Invalid game or SDK binding'}
        if($Size -cnotmatch '\A([1-9][0-9]{0,4})x([1-9][0-9]{0,4})\z'){throw 'Use -Size WIDTHxHEIGHT'}
        $width=$Matches[1];$height=$Matches[2]
        if([int]$width -lt 960 -or [int]$height -lt 540){throw 'Minimum size is 960x540'}
        if(!$FullCheck -and ($Declaration -or $Hook)){throw 'Use -FullCheck for a validation declaration or hook.'}
        if($ProductCaptures -and !$Views){throw 'Specify -Views with -ProductCaptures'}
        $shots=@(Get-DeliveryShots)
        $check=if($checkLaunch){[pscustomobject]@{view=$CheckView;seconds=$shots[0].seconds;frames=$Frames;size=$Size}}
        if(!$Views){$shots=@()}
        $index=Join-Path $runs 'dev-captures'
        if($check -or $shots.Count){Assert-DeliveryPath $index}
        $null=[IO.Directory]::CreateDirectory($runs)
        $lease=[IO.File]::Open((Join-Path $runs 'delivery.lock'),'OpenOrCreate','ReadWrite','None')
        $previous=$null
        $oldTree=$null
        if([IO.Directory]::Exists($destination)){
            $marker=Join-Path $destination 'delivery.json'
            if(![IO.File]::Exists($marker)){throw "DISTRIBUTION_OUTPUT_EXISTS $destination has no SDK delivery receipt"}
            $previous=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
            if($previous.receiptKind -cne 'sdk-delivery-v1' -or $previous.game -cne $manifest.gameName -or $previous.status -cne 'passed'){
                throw "DISTRIBUTION_OUTPUT_EXISTS $destination is not a passed delivery for this game"
            }
            $oldTree=(Get-DistributionProductIdentity $destination).sha256
        }
        $id=[guid]::NewGuid().ToString('N').Substring(0,12)
        $work=Join-Path $runs "d-$id"
        $release=Join-Path $work 'release'
        $cache=Join-Path $runs 'delivery-cache.json'
        $stage=if($inside){Join-Path $work 'stage'}else{$destination+".new-$id"}
        if([IO.Path]::Exists($stage) -or [IO.Path]::Exists($work)){throw 'Staging path exists'}
        $null=[IO.Directory]::CreateDirectory($work)
        $null=[IO.Directory]::CreateDirectory($stage)
        $step='build'
        $hint='Check the project, pinned .NET SDK and NativeAOT C++ tools, then retry.'
        $hostArgs=@{SdkRoot=$sdk}
        if($Dotnet){$hostArgs.ExplicitPath=$Dotnet}
        $cli=Resolve-BinarySdkDotnet @hostArgs
        $source=Get-GameSourceFingerprint $game -Skeleton:($manifest.templateId -ceq 'game-skeleton-v1')
        $build='ran'
        $product=Join-Path $release 'product'
        $trusted=$false
        $reason='no previous delivery'
        if($previous){
            try{
                $record=Get-Content -LiteralPath $cache -Raw|ConvertFrom-Json
                if($record.target -ine $destination -or $record.receipt -cne (Get-DeliveryHash $marker)){throw 'prior receipt changed or cache belongs to another target'}
                # Launching the EXE may create runs/ next to product/. Retain such
                # files, but still compare the product itself to the saved digest.
                $trusted=$record.tree -ceq $oldTree
                if($NoReuse){throw '-NoReuse specified'}
                if($previous.sdk -cne $binding.manifestSha256 -or $previous.dotnet -ine $cli){throw 'SDK or toolchain changed'}
                if($previous.source -cne $source){throw 'project source or assets changed'}
                $priorProduct=Join-Path $destination 'product'
                $null=Assert-DistributionProductIdentity $priorProduct $previous.productSha256
                $proof=Get-Content -LiteralPath (Join-Path $priorProduct 'game-product.json') -Raw|ConvertFrom-Json
                if($proof.receiptKind -cne 'build-product' -or $proof.runtime -cne 'NativeAOT' -or $proof.gameName -cne $manifest.gameName -or
                    $proof.sdkManifestSha256 -cne $binding.manifestSha256 -or $proof.sourceFingerprint -cne $source){throw 'build receipt differs'}
                if((Get-DeliveryHash (Join-Path $sdk 'binary-sdk.json')) -cne $binding.manifestSha256){throw 'SDK manifest changed'}
                if($FullCheck){
                    & $cli (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $binding.profileId --manifest-sha256 $binding.manifestSha256 *> (Join-Path $work 'sdk.log')
                    if($LASTEXITCODE){throw 'SDK payload verification failed'}
                    $copy=Join-Path $work 'candidate'
                    Copy-Item -LiteralPath $priorProduct -Destination $copy -Recurse -Force
                    $null=Assert-DistributionProductIdentity $copy $previous.productSha256
                    $product=$copy
                }else{$product=$priorProduct}
                $build='reused'
            }catch{$reason=$_.Exception.Message}
        }
        $log=Join-Path $work 'release.log'
        $buildClock=[Diagnostics.Stopwatch]::StartNew()
        $package=$validation=$full=$context=$checks=$null
        $validationAction='skipped'
        $scope=if($Stats -ceq '0'){'NativeAOT inventory and fixed-view launch.'}else{'NativeAOT inventory and product stats launch.'}
        $timings=@{}
        $oldTiming=$env:ENGINE_BUILD_TIMING
        try{
            $env:ENGINE_BUILD_TIMING='1'
            if($FullCheck){
                $candidate=if($build -eq 'reused'){$product}
                $useDotnet=$true;$Dotnet=$cli
                Invoke-StandardRelease $release $candidate $Zip.IsPresent *> $log
                $result=Get-Content -LiteralPath (Join-Path $release 'result.json') -Raw|ConvertFrom-Json
                $validation=Get-Content -LiteralPath $result.receipt -Raw|ConvertFrom-Json
                if(!$validation.distributionValidated -or $validation.status -cne 'passed'){throw 'Full validation failed'}
                $full=Get-Content -LiteralPath (Join-Path $release 'full-validation-receipt.json') -Raw|ConvertFrom-Json
                $context=Get-Content -LiteralPath (Join-Path $release 'context.json') -Raw|ConvertFrom-Json
                $decl=Read-StandardDeclaration $context.declarationPath $manifest.templateId
                $validationAction=$result.stages.validation.action
                $timings=$result.timings | ConvertTo-Json | ConvertFrom-Json -AsHashtable
                $checks=$validation.validation
                $scope=$checks.scope
                foreach($cap in $checks.captures){$cap.PSObject.Properties.Remove('image')}
                $checks.PSObject.Properties.Remove('productDirectory')
                if($Zip){
                    $packageDir=@(Get-ChildItem -LiteralPath (Join-Path $release 'evidence') -Filter 'package-*' -Directory)
                    if($packageDir.Count -ne 1){throw 'Missing package evidence'}
                    $package=Get-Content -LiteralPath (Join-Path $packageDir[0].FullName 'result.json') -Raw|ConvertFrom-Json
                    if($package.status -cne 'passed' -or $package.productSha256 -cne $validation.productSha256){throw 'Validation and package receipts disagree'}
                }
            }else{
                if($build -eq 'ran'){
                    & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime NativeAOT -OutputDirectory $product -Dotnet $cli -DeliveryBuild *> $log
                    if($LASTEXITCODE){throw 'NativeAOT build failed'}
                }else{[IO.File]::WriteAllText($log,'')}
                $timings.build=$buildClock.Elapsed.TotalSeconds
            }
        }catch{
            $hint="Check the diagnostic in $log"
            $cause=Get-Content -LiteralPath $log -ErrorAction Ignore | Where-Object {$_ -match 'error (CS|MSB|NU|IL|LNK)|^(Post|Material)Module: [A-Z_]+:|^(DISTRIBUTION_|GAME_)\w*(FAILED|ERROR|REJECTED|REQUIRED|MISMATCH|TIMEOUT|INVALID|FAILURE)\b'} | Select-Object -First 1
            if($cause){throw $cause}
            throw
        }finally{$env:ENGINE_BUILD_TIMING=$oldTiming}
        $cook=@(Get-Content -LiteralPath $log|Where-Object {$_ -match '^GAME_AUTHOR_SHADER_CACHE '})
        $step='inventory'
        $stagedProduct=Join-Path $stage 'product'
        Copy-Item -LiteralPath $product -Destination $stagedProduct -Recurse -Force
        $product=$stagedProduct
        $exe=Join-Path $product ($manifest.gameName+'.exe')
        if(![IO.File]::Exists($exe)){throw 'NativeAOT executable missing'}
        if($FullCheck){$identity=Assert-DistributionProductIdentity $product $validation.productSha256}
        elseif($build -eq 'reused'){$identity=Assert-DistributionProductIdentity $product $previous.productSha256}
        else{
            $identity=Get-DistributionProductIdentity $product
            Assert-DeliveryInventory $product $identity
        }
        $mediaClock=[Diagnostics.Stopwatch]::StartNew()
        if($check -or $shots.Count){
            $step='capture'
            $hint="Check the game's declared views, capture clock and dimensions. See $work"
            Invoke-DeliveryMedia
            $timings.capture=$mediaClock.Elapsed.TotalSeconds
            $mediaClock.Restart()
        }
        $statsRecord=$null
        if($Stats -cne '0'){
            $step='stats'
            $hint="Check the stats view and GAME_STATS output in $work"
            $options=@(Get-ProductViewArguments $Stats)+@('--width',$width,'--height',$height,'--stats')
            $run=Invoke-StandardRun $exe $product $options (Join-Path $work 'stats') (Join-Path $product 'shaders') $decl.allowedWarnings -Stats
            $statsRecord=Read-DeliveryStats $run
            $statsRecord.view=$Stats
            $statsRecord.size=$Size
            $statsFile=Join-Path $stage 'stats.txt'
            [IO.File]::WriteAllText($statsFile,$run.stdout)
            $statsRecord.sha256=Get-DeliveryHash $statsFile
            $timings.stats=$mediaClock.Elapsed.TotalSeconds
        }
        $step='delivery'
        $hint='Close any running product, keep the project and destination stable and retry.'
        $stagedRuns=Join-Path $stage 'runs'
        if([IO.Directory]::Exists($stagedRuns)){[IO.Directory]::Delete($stagedRuns,$true)}
        $archiveAction='skipped'
        if($Zip){
            $step='package'
            $archiveName=$manifest.gameName+'.zip'
            $stagedZip=Join-Path $stage $archiveName
            if($FullCheck){
                [IO.File]::Copy($result.archive,$stagedZip)
                if((Get-DeliveryHash $stagedZip) -cne $package.archiveSha256){throw 'ZIP bytes differ from verified archive'}
                $package.archive=$archiveName
                $archiveAction='extracted and checked'
            }else{
                $mediaClock.Restart()
                $package=New-DeliveryZip $stagedZip $identity
                $timings.package=$mediaClock.Elapsed.TotalSeconds
                $archiveAction='file list checked'
            }
        }
        $step='delivery'
        $warnings=@(
            Get-SdkCommandWarnings $log
            foreach($file in Get-ChildItem -LiteralPath $work -Filter '*.log' -File -Recurse){
                if($file.Name -like '*.stderr.log'){Get-Content -LiteralPath $file.FullName|Where-Object {$_ -match '\S'}}
                else{Get-Content -LiteralPath $file.FullName|Where-Object {$_ -match '\bwarning\b|_SKIPPED:|_WARNING[: ]' -and $_ -notmatch '0 warnings'}}
            }
            if($build -eq 'reused'){$previous.warnings}
        )|Where-Object {$_}|Sort-Object -Unique
        $warnings=@($warnings|Where-Object {$_})
        $seconds=[math]::Round($total.Elapsed.TotalSeconds,2)
        $media=if(!$shots.Count){'no images'}elseif($ProductCaptures){"$($shots.Count) product images"}else{"$($shots.Count) development images"}
        $buildLabel=if($build -eq 'ran'){'built'}else{$build}
        $launch=if($check){"launch view $CheckView at tick $($check.tick), $($check.comparison)"}
        $primary=if($statsRecord){
            $gpu=if($null -ne $statsRecord.gpuMeanMs -and $null -ne $statsRecord.gpuP95Ms){
                '{0:F1} ms (p95 {1:F1})' -f $statsRecord.gpuMeanMs,$statsRecord.gpuP95Ms
            }else{'n/a'}
            'stats 30 s view {0}: GPU {1}, {2:F0} FPS' -f $Stats,$gpu,$statsRecord.fps
        }else{"$launch | stats skipped"}
        if($statsRecord -and $check){$media="$launch | $media"}
        $summary=@(
            "PASS NativeAOT $buildLabel | $($identity.files.Count) files | $primary"
            "$media | full validation $validationAction | ZIP $archiveAction | warnings $($warnings.Count) | $seconds s"
            "Launch $destination\product\$($manifest.gameName).exe"
        )
        $summary|Set-Content -LiteralPath (Join-Path $stage 'summary.txt') -Encoding utf8
        [ordered]@{
            receiptKind='sdk-delivery-v1';status='passed';createdUtc=[datetime]::UtcNow.ToString('o')
            game=$manifest.gameName;source=$source;sdk=$binding.manifestSha256;dotnet=$cli
            productSha256=$identity.sha256;productFiles=$identity.files;package=$package
            validationKey=$full.key;validation=$checks;scope=$scope;launch=$check;images=$shots;stats=$statsRecord
            build=$build;buildReason=$(if($build -eq 'ran'){$reason});cook=$cook;fullCheck=$validationAction;warnings=$warnings;seconds=$seconds;timings=$timings
        }|ConvertTo-Json -Depth 32|Set-Content -LiteralPath (Join-Path $stage 'delivery.json') -Encoding utf8
        $null=Assert-DistributionProductIdentity $product $identity.sha256
        $tree=(Get-DistributionProductIdentity $stage).sha256
        $receiptHash=Get-DeliveryHash (Join-Path $stage 'delivery.json')
        if($context){Assert-StandardInputs $context}
        if($source -cne (Get-GameSourceFingerprint $game -Skeleton:($manifest.templateId -ceq 'game-skeleton-v1'))){throw 'Project changed during delivery'}
        Assert-DeliveryPath $destination
        $backup=$null
        if($previous){
            if((Get-DistributionProductIdentity $destination).sha256 -cne $oldTree){throw 'Destination changed during delivery'}
            $backup=$destination+".old-$id"
            if($inside){$backup=if($trusted){Join-Path $work 'previous'}else{Join-Path $runs "previous-$id"}}
            [IO.Directory]::Move($destination,$backup)
        }
        try{[IO.Directory]::Move($stage,$destination)}
        catch{
            if($backup){[IO.Directory]::Move($backup,$destination)}
            throw
        }
        $summary|Write-Output
        try{
            $next=Join-Path $work 'cache.json'
            @{target=$destination;tree=$tree;receipt=$receiptHash}|ConvertTo-Json|Set-Content -LiteralPath $next
            [IO.File]::Move($next,$cache,$true)
            if($backup -and $trusted -and !$inside){[IO.Directory]::Delete($backup,$true)}
            if($backup -and !$trusted){Write-Host "Previous unverified files preserved in $backup"}
            [IO.Directory]::Delete($work,$true)
        }catch{Write-Warning "Delivery passed. Check cache or temporary files in $work and $backup ($($_.Exception.Message))"}
    }catch{
        $message=($_.Exception.Message -replace '[\r\n]+',' ').TrimEnd('.')
        if($step -in 'capture','stats' -and $work){
            $stderr=Get-ChildItem -LiteralPath $work -File -Filter '*.stderr.log' -ErrorAction Ignore |
                Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
            if($stderr -and $stderr.Length){
                $detail=Get-Content -LiteralPath $stderr.FullName -First 1 -ErrorAction Ignore
                if($detail){$message+=' '+$detail.Substring(0,[Math]::Min(300,$detail.Length))}
            }
        }
        throw "Delivery failed [$step] $message. $hint"
    }finally{
        if($lease){$lease.Dispose()}
    }
}
