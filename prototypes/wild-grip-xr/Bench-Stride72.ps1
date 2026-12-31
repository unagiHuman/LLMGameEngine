#Requires -Version 7.5
param([Parameter(Mandatory)][string[]]$Runs,[switch]$PackedTrace)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$d="$PSScriptRoot/Wild-72"
foreach($id in $Runs){
    if($id -notmatch '^(base|pass|final|trial|stress)(direct|reverse|reach|drop|grill)([0-9]+)$'){throw 'Bad scenario'}
    $base=$Matches[1] -eq 'base'
    $mode=$Matches[2]
    $count=if($id.StartsWith('stressreverse')){3060}elseif($id.StartsWith('stressgrill')){7200}elseif($mode -eq 'grill'){1600}else{462}
    $tag="stride72-$id"
    if(Test-Path "$d/$id-session.json"){throw 'Trial already exists'}
    $previous=[Environment]::GetEnvironmentVariable("DOTNET_TieredCompilation")
    try{
        $env:DOTNET_TieredCompilation='0'
        & ./Replay-Stride72.ps1 -Baseline:$base -PackedTrace:$PackedTrace -Scenario $mode -Tag $tag -Frames $count -Scale 100 *> "$tag-run.log"
    }finally{[Environment]::SetEnvironmentVariable("DOTNET_TieredCompilation",$previous)}
    if($LASTEXITCODE){Get-Content "$tag-run.log" -Tail 10;exit 1}
    $p=Get-Content "$tag.log" -First 1
    foreach($f in 'timing.csv','session.json','stereo.png'){Copy-Item -LiteralPath "$p/$f" -Destination "$d/$id-$f"}
    $t=Select-String -Path "$p/session.log" -Pattern '^time=(\d+) period=(\d+) '
    if($t.Count -ne $count){throw "clock $id"}
    $i=0
    $rows=foreach($v in $t){$g=$v.Matches[0].Groups;"$i,$($g[1].Value),$($g[2].Value)";$i++}
    @('frame,predictedNs,periodNs';$rows) | Set-Content "$d/$id-clock.csv" -Encoding utf8NoBOM
    $j=Get-Content "$p/session.json" -Raw|ConvertFrom-Json
    $s=$j.xr[0].workshop
    if($j.exit -or $j.submitted -ne $count -or $s.eyes -ne $count*2 -or !$j.multiview[0] -or $s.profile.Count -ne $count){throw $tag}
    Write-Output "$tag eyes $($s.eyes) grip $($s.gripFrames) cuts $($s.xrGrip[2]) finish $($s.xrGrip[3]) timeouts $($s.skinTimeouts)"
}
