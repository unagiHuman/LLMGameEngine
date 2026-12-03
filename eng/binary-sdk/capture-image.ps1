#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position=0)][ValidateSet('convert','convert-batch','crop','diff')][string]$Command,
    [Parameter(Mandatory)][string]$InputPath,
    [Parameter(Mandatory)][string]$Output,
    [string]$Second,
    [int]$X,
    [int]$Y,
    [int]$Width,
    [int]$Height,
    [ValidateRange(1,32)][int]$Scale=1,
    [ValidateRange(0,255)][int]$Threshold=0,
    [ValidateRange(1,64)][int]$Gain=8
)
$ErrorActionPreference='Stop'
if(-not $IsWindows){throw 'CAPTURE_IMAGE_PLATFORM: the Windows capture tools require PowerShell 7 on Windows.'}
if(-not ('CaptureImage' -as [type])){
    $references=@(Get-ChildItem -LiteralPath (Join-Path $PSHOME 'ref') -Filter '*.dll' -File | ForEach-Object FullName)
    $references+=@('System.Drawing.Common','System.Private.Windows.Core','System.Private.Windows.GdiPlus' |
        ForEach-Object {Join-Path $PSHOME ($_+'.dll')} | Where-Object {Test-Path -LiteralPath $_})
    Add-Type -Path (Join-Path $PSScriptRoot 'capture-image.cs') -ReferencedAssemblies $references
}
$inputFile=[IO.Path]::GetFullPath($InputPath)
$outputFile=[IO.Path]::GetFullPath($Output)
if([IO.Path]::Exists($outputFile)){throw 'CAPTURE_IMAGE_EXISTS: choose a new output path.'}
if($Command -ieq 'convert-batch'){
    $rows=@(Import-Csv -Delimiter "`t" -LiteralPath (Join-Path $inputFile 'captures.tsv'))
    if($rows.Count -lt 1 -or $rows.Count -gt 256){throw 'CAPTURE_IMAGE_BATCH: expected 1 through 256 captures.'}
    $stage=$outputFile+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    $null=[IO.Directory]::CreateDirectory($stage)
    try {
        $receipt=@("tick`tview`tfile")
        foreach($row in $rows){
            if($row.tick -cnotmatch '\A[0-9]+\z' -or $row.view -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z' -or
               $row.file -cnotmatch '\Atick-[0-9]+-view-[A-Za-z0-9_-]{1,64}\.ppm\z'){
                throw 'CAPTURE_IMAGE_BATCH: unexpected capture receipt entry.'
            }
            $name=[IO.Path]::ChangeExtension($row.file,'.png')
            [CaptureImage]::Open((Join-Path $inputFile $row.file)).Save((Join-Path $stage $name))
            $receipt+=("$($row.tick)`t$($row.view)`t$name")
        }
        [IO.File]::WriteAllLines((Join-Path $stage 'captures.tsv'),$receipt)
        [IO.Directory]::Move($stage,$outputFile)
    }finally{
        if([IO.Directory]::Exists($stage)){
            foreach($entry in [IO.Directory]::EnumerateFiles($stage)){[IO.File]::Delete($entry)}
            [IO.Directory]::Delete($stage)
        }
    }
    return [pscustomobject]@{output=$outputFile;images=$rows.Count}
}
$image=[CaptureImage]::Open($inputFile)
if($Command -ieq 'diff'){
    if(-not $Second){throw 'CAPTURE_IMAGE_SECOND: supply -Second for diff.'}
    $other=[CaptureImage]::Open([IO.Path]::GetFullPath($Second))
    $image.Compare($other,$outputFile,$Threshold,$Gain) | ConvertTo-Json -Depth 4
}else{
    if($Command -ieq 'crop'){$image=$image.Crop($X,$Y,$Width,$Height,$Scale)}
    $image.Save($outputFile)
    [pscustomobject]@{output=$outputFile;width=$image.Width;height=$image.Height}
}
