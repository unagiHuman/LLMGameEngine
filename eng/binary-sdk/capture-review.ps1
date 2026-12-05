function Initialize-CaptureImage {
    if(-not $IsWindows){throw 'CAPTURE_IMAGE_PLATFORM: the Windows capture tools require PowerShell 7 on Windows.'}
    if('CaptureImage' -as [type]){return}
    $references=@(Get-ChildItem -LiteralPath (Join-Path $PSHOME 'ref') -Filter '*.dll' -File | ForEach-Object FullName)
    $references+=@('System.Drawing.Common','System.Private.Windows.Core','System.Private.Windows.GdiPlus' |
        ForEach-Object {Join-Path $PSHOME ($_+'.dll')} | Where-Object {Test-Path -LiteralPath $_})
    Add-Type -Path @((Join-Path $PSScriptRoot 'capture-image.cs'),(Join-Path $PSScriptRoot 'capture-review.cs')) -ReferencedAssemblies $references
}

function Get-CaptureReviewRows([string]$Directory,[switch]$SkipMissing) {
    $rows=@(Import-Csv -Delimiter "`t" -LiteralPath (Join-Path $Directory 'captures.tsv'))
    if($rows.Count -lt 1 -or $rows.Count -gt 256){throw 'CAPTURE_REVIEW_BATCH: expected 1 through 256 captures.'}
    $keys=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($row in $rows){
        $tick=0
        if($row.tick -cnotmatch '\A[0-9]{1,10}\z' -or -not [int]::TryParse($row.tick,[ref]$tick) -or
            $row.view -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z' -or
            $row.file -cnotmatch ('\Atick-0*'+$tick+'-view-'+[regex]::Escape($row.view)+'\.(?:ppm|png)\z') -or
            -not $keys.Add("$tick/$($row.view)")){
            throw 'CAPTURE_REVIEW_BATCH: invalid or duplicate tick/view in captures.tsv.'
        }
        $path=Join-Path $Directory $row.file
        if(-not [IO.File]::Exists($path)){
            if($SkipMissing){continue}
            throw "CAPTURE_REVIEW_BATCH: missing image $($row.file)."
        }
        [pscustomobject]@{tick=$tick;view=$row.view;path=$path}
    }
}

function Find-CaptureReviewMatch($Rows,$Current) {
    $sameView=@($Rows | Where-Object {$_.view -ieq $Current.view -and [IO.File]::Exists($_.path)})
    $match=$sameView | Where-Object tick -EQ $Current.tick | Select-Object -First 1
    if(-not $match){$match=$sameView | Sort-Object tick -Descending | Select-Object -First 1}
    if($match){$match.path}
}

function Find-CaptureReviewReference([string]$Directory,[string]$View) {
    if(-not $Directory){return}
    foreach($extension in @('.png','.ppm')){
        $path=Join-Path $Directory ($View+$extension)
        if([IO.File]::Exists($path)){return $path}
    }
}

function Write-CaptureReviewSummary([string]$InputFile,[string]$Previous,[string]$Reference,[string]$Regions,
    [int]$Threshold,[int]$Gain,[string]$Directory) {
    $image=[CaptureImage]::Open($InputFile)
    $priorImage=if($Previous){[CaptureImage]::Open($Previous)}
    $referenceImage=if($Reference){[CaptureImage]::Open($Reference)}
    $report=$image.Review($priorImage,$referenceImage,$Directory,$Regions,$Threshold,$Gain)
    $summary=[ordered]@{schemaVersion=1;input=$InputFile;previous=($Previous ? $Previous : $null);reference=($Reference ? $Reference : $null);
        width=$report.width;height=$report.height;files=$report.files;color=$report.color;crops=$report.crops;
        difference=$report.difference;flags=@($report.flags)}
    [IO.File]::WriteAllText((Join-Path $Directory 'review.json'),($summary | ConvertTo-Json -Depth 12))
    return $summary
}

function Invoke-CaptureReviewExport([string]$InputFile,[string]$Output,[string]$Previous,[string]$Reference,
    [string]$Regions,[int]$Threshold=0,[int]$Gain=8,$CurrentRows,$PreviousByView) {
    if([IO.Path]::Exists($Output)){throw 'CAPTURE_IMAGE_EXISTS: choose a new output path.'}
    $batch=[IO.Directory]::Exists($InputFile)
    if(-not $CurrentRows -and $batch){$CurrentRows=@(Get-CaptureReviewRows $InputFile)}
    if(-not $batch -and -not $CurrentRows -and -not [IO.File]::Exists($InputFile)){
        throw 'CAPTURE_REVIEW_INPUT: supply an existing PNG, PPM or capture folder.'
    }
    if($batch -and $Previous -and -not [IO.Directory]::Exists($Previous)){
        throw 'CAPTURE_REVIEW_PREVIOUS: pass a capture folder with captures.tsv for a batch.'
    }
    if(($batch -or $CurrentRows) -and $Reference -and -not [IO.Directory]::Exists($Reference)){
        throw 'CAPTURE_REVIEW_REFERENCE: pass a folder for per-view references.'
    }
    $previousRows=if($batch -and $Previous){@(Get-CaptureReviewRows $Previous)}
    $referenceRows=if(($batch -or $CurrentRows) -and $Reference -and [IO.File]::Exists((Join-Path $Reference 'captures.tsv'))){
        @(Get-CaptureReviewRows $Reference)
    }

    Initialize-CaptureImage
    $stage=$Output+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    $null=[IO.Directory]::CreateDirectory($stage)
    try {
        if($batch -or $CurrentRows){
            $entries=@(foreach($row in $CurrentRows){
                $prior=if($PreviousByView){Find-CaptureReviewMatch $PreviousByView[$row.view] $row}
                       elseif($previousRows){Find-CaptureReviewMatch $previousRows $row}
                $comparison=if($referenceRows){Find-CaptureReviewMatch $referenceRows $row}
                            else{Find-CaptureReviewReference $Reference $row.view}
                $name=if($batch){[IO.Path]::GetFileNameWithoutExtension($row.path)}else{$row.view}
                $child=Join-Path $stage $name
                $null=[IO.Directory]::CreateDirectory($child)
                $review=Write-CaptureReviewSummary $row.path $prior $comparison $Regions $Threshold $Gain $child
                [ordered]@{tick=$row.tick;view=$row.view;folder=$name;summary="$name/review.json";flags=$review.flags}
            })
            $summary=[ordered]@{schemaVersion=1;input=$InputFile;files=@($entries.summary);images=$entries}
            [IO.File]::WriteAllText((Join-Path $stage 'review.json'),($summary | ConvertTo-Json -Depth 12))
        }else{
            $summary=Write-CaptureReviewSummary $InputFile $Previous $Reference $Regions $Threshold $Gain $stage
        }
        [IO.Directory]::Move($stage,$Output)
    }finally{
        if([IO.Directory]::Exists($stage)){[IO.Directory]::Delete($stage,$true)}
    }
    return [ordered]@{output=$Output;summary=(Join-Path $Output 'review.json');review=$summary}
}
