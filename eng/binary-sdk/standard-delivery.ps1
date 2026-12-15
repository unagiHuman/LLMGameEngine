# Standard delivery wraps the same release, full check and archive adapter as -OutputDirectory.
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
    if($Stats -and $Stats -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z'){throw '-Stats requires one view ID'}
    if($Frames -lt 0 -or $Frames -gt 38400){throw '-Frames must be in 0..38400'}
    $times=($CaptureSeconds -join ',') -split ','
    if($ids.Count -eq 0 -and ($Frames -or $times.Count -ne 1 -or $times[0] -ne '0')){throw 'Specify -Views for capture options'}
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

function Invoke-DeliveryMedia($Shots,$Product,$Stage,$Work,$Previous,$AllowedWarnings) {
    $exe=Join-Path $Product ($manifest.gameName+'.exe')
    $shader=Join-Path $Product 'shaders'
    $dimensions=@('--width',$width,'--height',$height)
    $images=Join-Path $Stage 'images'
    if($Shots.Count){$null=[IO.Directory]::CreateDirectory($images)}
    foreach($shot in $Shots){
        $id=$shot.view
        $name="view-$id.png"
        $file=Join-Path $images $name
        $old=@($Previous.images | Where-Object {$_.view -ceq $id -and $_.seconds -ceq $shot.seconds -and
            $_.frames -eq $shot.frames -and $_.size -ceq $shot.size})
        if($old.Count -eq 1 -and [IO.File]::Exists((Join-Path $destination "images/$name")) -and
            $old[0].sha256 -ceq (Get-DeliveryHash (Join-Path $destination "images/$name"))){
            [IO.File]::Copy((Join-Path $destination "images/$name"),$file)
            if((Get-DeliveryHash $file) -cne $old[0].sha256){throw "Image changed during copy ($id)"}
            $old[0].action='reused'
            $old[0]
            continue
        }
        $prefix=Join-Path $Work "view-$id"
        $ppm=$prefix+'.ppm'
        $options=@('--view',$id,'--capture',$shot.seconds,'--frames',[string]$shot.frames,'--out',$ppm)+$dimensions
        try{$run=Invoke-StandardRun $exe $Product $options $prefix $shader $AllowedWarnings}
        catch{throw "View $id at $($shot.seconds)s, +$Frames frames. $($_.Exception.Message)"}
        Assert-StandardImage $ppm 'ppm'
        # Use exactly the development session's PNG encoder. Each product starts at tick zero.
        $null=& (Join-Path $PSScriptRoot 'capture-image.ps1') convert -InputPath $ppm -Output $file
        Assert-StandardImage $file 'png'
        $image=[Drawing.Image]::FromFile($file)
        try{if($image.Width -ne [int]$width -or $image.Height -ne [int]$height){throw "View $id did not render at $Size"}}
        finally{$image.Dispose()}
        $shot | Add-Member -NotePropertyMembers @{sha256=Get-DeliveryHash $file;action='ran';resources=$run.resources}
        $shot
    }
}

function Invoke-StandardDelivery {
    $total=[Diagnostics.Stopwatch]::StartNew()
    $step='options'
    $hint='Check -Project and -Deliver. Use a new directory or the previous SDK delivery for this game.'
    $work=$stage=$lease=$null
    $sdk=$PSScriptRoot
    try{
        if(!$Deliver -or $ProductDirectory -or $OutputDirectory){throw 'Use -Deliver by itself instead of -ProductDirectory or -OutputDirectory'}
        $game=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Project))
        if([IO.File]::Exists($game)){$game=[IO.Path]::GetDirectoryName($game)}
        $destination=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Deliver))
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
        $shots=@(Get-DeliveryShots)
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
                & $cli (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $binding.profileId --manifest-sha256 $binding.manifestSha256 *> (Join-Path $work 'sdk.log')
                if($LASTEXITCODE){throw 'SDK payload verification failed'}
                $copy=Join-Path $work 'candidate'
                Copy-Item -LiteralPath $priorProduct -Destination $copy -Recurse -Force
                $null=Assert-DistributionProductIdentity $copy $previous.productSha256
                $product=$copy
                $build='reused'
            }catch{$reason=$_.Exception.Message}
        }
        if($build -eq 'ran'){Write-Host ('DISTRIBUTION_BUILD_NOT_REUSED '+($reason -replace '[\r\n]+',' '))}

        $options=@('-Project',$game,'-OutputDirectory',$release,'-Dotnet',$cli)
        if($build -eq 'reused'){$options+=@('-ProductDirectory',$product)}
        if($Declaration){$options+=@('-Declaration',[IO.Path]::GetFullPath($Declaration))}
        if($Hook){$options+=@('-Hook',[IO.Path]::GetFullPath($Hook))}
        if($NoReuse){$options+='-NoReuse'}
        $log=Join-Path $work 'release.log'
        $oldTiming=$env:ENGINE_BUILD_TIMING
        try{
            $env:ENGINE_BUILD_TIMING='1'
            & pwsh -NoProfile -File (Join-Path $sdk 'release-game.ps1') @options *> $log
            $code=$LASTEXITCODE
        }finally{$env:ENGINE_BUILD_TIMING=$oldTiming}
        $resultPath=Join-Path $release 'result.json'
        $result=if([IO.File]::Exists($resultPath)){Get-Content -LiteralPath $resultPath -Raw|ConvertFrom-Json}
        if($code -or $result.status -cne 'passed'){
            if($result.stage){$step=$result.stage}
            $hint='Correct the diagnostic and retry. See '+$log
            $lines=Get-Content -LiteralPath $log
            $cause=$lines|Where-Object {$_ -match 'error (CS|MSB|NU|IL|LNK)|^(Post|Material)Module: [A-Z_]+:|^(DISTRIBUTION_|GAME_)\w*(FAILED|ERROR|REJECTED|REQUIRED|MISMATCH|TIMEOUT|INVALID|FAILURE)\b'}|Select-Object -First 1
            if(!$cause){$cause=if($result.diagnostic){$result.diagnostic}else{$lines[-1]}}
            throw $cause
        }
        $cook=@(Get-Content -LiteralPath $log|Where-Object {$_ -match '^GAME_AUTHOR_SHADER_CACHE '})
        if($result.stages.validation.action -ne 'reused' -and !$NoReuse){
            $miss=Get-Content -LiteralPath $log|Where-Object {$_ -match '^DISTRIBUTION_FULL_CHECK_NOT_REUSED'}|Select-Object -Last 1
            if(!$miss){$miss='DISTRIBUTION_FULL_CHECK_NOT_REUSED: no matching receipt for this product'}
            Write-Host $miss
        }
        $validation=Get-Content -LiteralPath $result.receipt -Raw|ConvertFrom-Json
        $packageDir=@(Get-ChildItem -LiteralPath (Join-Path $release 'evidence') -Filter 'package-*' -Directory)
        if($packageDir.Count -ne 1){throw 'Missing package evidence'}
        $package=Get-Content -LiteralPath (Join-Path $packageDir[0].FullName 'result.json') -Raw|ConvertFrom-Json
        if(!$validation.distributionValidated -or $validation.status -cne 'passed' -or $package.status -cne 'passed' -or
            $package.productSha256 -cne $validation.productSha256){throw 'Validation and package receipts disagree'}
        $full=Get-Content -LiteralPath (Join-Path $release 'full-validation-receipt.json') -Raw|ConvertFrom-Json
        $context=Get-Content -LiteralPath (Join-Path $release 'context.json') -Raw|ConvertFrom-Json
        $decl=Read-StandardDeclaration $context.declarationPath $manifest.templateId
        $mediaPrevious=if($build -eq 'reused' -and $result.stages.validation.action -eq 'reused' -and $full.key -and
            ($previous.validationKey | ConvertTo-Json -Depth 10 -Compress) -ceq ($full.key | ConvertTo-Json -Depth 10 -Compress)){$previous}
        $step='capture'
        $hint="Check the game's declared views, capture clock and dimensions. See $work"
        $mediaClock=[Diagnostics.Stopwatch]::StartNew()
        $images=@(Invoke-DeliveryMedia $shots $product $stage $work $mediaPrevious $decl.allowedWarnings)
        $captureSecondsElapsed=$mediaClock.Elapsed.TotalSeconds
        $mediaClock.Restart()
        $statsRecord=$null
        if($Stats){
            $step='stats'
            $hint="Check the stats view and GAME_STATS output in $work"
            $exe=Join-Path $product ($manifest.gameName+'.exe')
            $run=Invoke-StandardRun $exe $product @('--view',$Stats,'--width',$width,'--height',$height,'--stats') (Join-Path $work 'stats') (Join-Path $product 'shaders') $decl.allowedWarnings -Stats
            $pattern='(?m)^GAME_STATS frames=(?<frames>\S+) .*?\bseconds=(?<seconds>\S+) .*?\bmeanMs=(?<mean>\S+) p95Ms=(?<p95>\S+)'
            $statsRecord=Read-StandardStats $run @{seconds=30;pattern=$pattern}
            $statsRecord.view=$Stats
            $statsRecord.size=$Size
            $statsFile=Join-Path $stage 'stats.txt'
            [IO.File]::WriteAllText($statsFile,$run.stdout)
            $statsRecord.sha256=Get-DeliveryHash $statsFile
        }
        $step='delivery'
        $hint='Close any running product, keep the project and destination stable and retry.'
        $result.timings|Add-Member -NotePropertyMembers @{capture=$captureSecondsElapsed;stats=$mediaClock.Elapsed.TotalSeconds}
        $zip=$manifest.gameName+'.zip'
        $stagedZip=Join-Path $stage $zip
        $stagedProduct=Join-Path $stage 'product'
        Copy-Item -LiteralPath $product -Destination $stagedProduct -Recurse -Force
        [IO.File]::Copy($result.archive,$stagedZip)
        $identity=Assert-DistributionProductIdentity $stagedProduct $validation.productSha256
        if((Get-DeliveryHash $stagedZip) -cne $package.archiveSha256){throw 'ZIP bytes differ from verified archive'}
        $warnings=@(
            Get-SdkCommandWarnings $log
            foreach($file in Get-ChildItem -LiteralPath $work -Filter '*.log' -File -Recurse){
                if($file.Name -like '*.stderr.log'){Get-Content -LiteralPath $file.FullName|Where-Object {$_ -match '\S'}}
                else{Get-Content -LiteralPath $file.FullName|Where-Object {$_ -match '\bwarning\b|_SKIPPED:|_WARNING[: ]' -and $_ -notmatch '0 warnings'}}
            }
            if($build -eq 'reused'){$previous.warnings}
        )|Where-Object {$_}|Sort-Object -Unique
        $warnings=@($warnings|Where-Object {$_})
        $reusedImages=@($images|Where-Object action -eq 'reused').Count
        $seconds=[math]::Round($total.Elapsed.TotalSeconds,2)
        $summary=@(
            "PASS NativeAOT $build | full validation $($result.stages.validation.action) | ZIP extracted and checked | $seconds s"
            if($build -eq 'reused'){'Cook reused with verified product'}
            "Launch $destination\product\$($manifest.gameName).exe"
            "Share $destination\$zip"
            "SDK verified all $($identity.files.Count) product files and ZIP by SHA-256. No manual hash check needed."
            if($images.Count){"Images $destination\images ($($images.Count) views, $reusedImages reused)"}
            if($Stats){"Stats $destination\stats.txt (view $Stats, mean $($statsRecord.meanMs) ms, p95 $($statsRecord.p95Ms) ms)"}
            "Warnings $($warnings.Count) | Verification $destination\delivery.json"
            $warnings | Select-Object -First 3
        )
        $summary|Set-Content -LiteralPath (Join-Path $stage 'summary.txt') -Encoding utf8
        # Keep evidence portable. Adapter scratch paths disappear after the swap.
        $checks=$validation.validation
        foreach($cap in $checks.captures){$cap.PSObject.Properties.Remove('image')}
        $checks.PSObject.Properties.Remove('productDirectory')
        $package.archive=$zip
        [ordered]@{
            receiptKind='sdk-delivery-v1';status='passed';createdUtc=[datetime]::UtcNow.ToString('o')
            game=$manifest.gameName;source=$source;sdk=$binding.manifestSha256;dotnet=$cli
            productSha256=$identity.sha256;productFiles=$identity.files;package=$package
            validationKey=$full.key;validation=$checks;scope=$result.scope;images=$images;stats=$statsRecord
            build=$build;cook=$cook;fullCheck=$result.stages.validation.action;warnings=$warnings;seconds=$seconds;timings=$result.timings
        }|ConvertTo-Json -Depth 32|Set-Content -LiteralPath (Join-Path $stage 'delivery.json') -Encoding utf8
        $tree=(Get-DistributionProductIdentity $stage).sha256
        $receiptHash=Get-DeliveryHash (Join-Path $stage 'delivery.json')
        Assert-StandardInputs $context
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
