#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'artifacts/llm-minigame-eval/round3'
# Verify existing evidence only. No evaluation, build, game, or protected write.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
public static class Round3PixelCheck {
    static int U32(byte[] a,int p) => checked((int)(((uint)a[p]<<24)|((uint)a[p+1]<<16)|((uint)a[p+2]<<8)|a[p+3]));
    public static int Compare(string ppmPath,string pngPath) {
        var ppm=File.ReadAllBytes(ppmPath);var png=File.ReadAllBytes(pngPath);
        var m=Regex.Match(Encoding.ASCII.GetString(ppm,0,64),@"\AP6\n(\d+) (\d+)\n255\n");
        if(!m.Success)throw new Exception("P6 header");
        int w=int.Parse(m.Groups[1].Value),h=int.Parse(m.Groups[2].Value),stride=w*3;
        if(!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new Exception("PNG signature");
        using var packed=new MemoryStream();bool ihdr=false,iend=false;
        for(int p=8;p<png.Length;) {
            int n=U32(png,p);string type=Encoding.ASCII.GetString(png,p+4,4);
            if(type=="IHDR") {if(U32(png,p+8)!=w||U32(png,p+12)!=h||!png.AsSpan(p+16,5).SequenceEqual(new byte[]{8,2,0,0,0}))throw new Exception("PNG format");ihdr=true;}
            else if(type=="IDAT")packed.Write(png,p+8,n);
            else if(type=="IEND")iend=true;
            else throw new Exception("Unexpected PNG chunk");
            p=checked(p+n+12);
        }
        if(!ihdr||!iend||ppm.Length!=m.Length+stride*h)throw new Exception("Invalid image");
        packed.Position=0;using var z=new ZLibStream(packed,CompressionMode.Decompress);using var raw=new MemoryStream();z.CopyTo(raw);var scan=raw.ToArray();
        if(scan.Length!=(stride+1)*h)throw new Exception("Scanline length");
        for(int y=0;y<h;y++)if(scan[y*(stride+1)]!=0||!scan.AsSpan(y*(stride+1)+1,stride).SequenceEqual(ppm.AsSpan(m.Length+y*stride,stride)))throw new Exception("RGB pixels differ");
        return w*h;
    }
}
'@
$analysis=@(Get-Content (Join-Path $out 'analysis.json') -Raw|ConvertFrom-Json)
$old=@(Get-Content (Join-Path $root 'artifacts/llm-minigame-eval/round2/analysis.json') -Raw|ConvertFrom-Json)
if($analysis.Count -ne 20){throw 'Expected 20 records'}
foreach($s in $analysis){
 if($s.round -in @('r2','r3')){
  $prior=@($old|Where-Object {$_.round -eq $s.round -and $_.taskId -eq $s.taskId})
  if($prior.Count -ne 1){throw 'Prior record missing'}
  foreach($field in @('status','agentSeconds','totalSeconds','tokens','buildOnlyCalls','selfcheckCpu','selfcheckGpu','wrapperCompileFailures','formalBuilds','formalBuildFailures','changedFiles','linesAdded','linesRemoved','firstWrapperBuildAfterSeconds','transcriptSha256','commandCount')){
   if($s.$field -ne $prior[0].$field){throw "Prior metric mismatch: $($s.round) $($s.taskId) $field"}
  }
 }
 if($s.tokens -ne (($s.usage|Measure-Object input_tokens -Sum).Sum+($s.usage|Measure-Object output_tokens -Sum).Sum)){throw 'Token mismatch'}
 if($s.round -like 'r4*'){
  if($s.status -ne 'passed' -or $s.formalBuilds -ne 3 -or $s.formalBuildFailures -ne 0 -or $s.checks.build.warnings -ne 0 -or @($s.checks.headless.cases).Count -ne 2 -or @($s.checks.headless.cases|Where-Object passed -ne $true).Count){throw 'r4 formal mismatch'}
  foreach($action in @('Build','Check','Finish')){if($s.formalExitCodes.$action -ne 0){throw 'Formal exit failure'}}
  if($s.checks.headless.cases[0].capture -notlike 'passed:*' -or $s.checks.headless.cases[1].capture -ne 'not requested by this replay case'){throw 'Capture case mismatch'}
 }
}
$frozen=@(Get-Content (Join-Path $out 'frozen-inputs.json') -Raw|ConvertFrom-Json)
if($frozen.Count -ne 10 -or @($frozen|Where-Object equal -ne $true).Count){throw 'Frozen mismatch'}
foreach($f in $frozen){foreach($round in @('r2','r3','r4a','r4b')){
 $s=$analysis|Where-Object {$_.round -eq $round -and $_.taskId -eq $f.taskId}
 if((Get-FileHash (Join-Path $s.run "frozen/$($f.path)")).Hash.ToLowerInvariant() -cne $f.hashes.$round){throw 'Frozen input hash mismatch'}
}}
$inputs=@(Get-Content (Join-Path $out 'input-fingerprints.json') -Raw|ConvertFrom-Json)
foreach($f in $inputs){if((Get-FileHash -LiteralPath $f.path).Hash.ToLowerInvariant() -cne $f.sha256){throw "Evidence changed: $($f.path)"}}
$nonzero=@(Get-Content (Join-Path $out 'nonzero-commands.json') -Raw|ConvertFrom-Json)
$stats=@(Get-Content (Join-Path $out 'r4-statistics.json') -Raw|ConvertFrom-Json)
if($stats.Count -ne 125){throw 'Missing r4 statistics'}
foreach($stat in $stats){
 $values=@(foreach($s in $analysis|Where-Object {$_.round -like 'r4*' -and $_.taskId -eq $stat.taskId}){
  $field=$stat.metric
  if($field -like '*_tokens'){($s.usage|Measure-Object $field -Sum).Sum}
  elseif($field -eq 'selfcheckBuilds'){$s.selfcheckCpu+$s.selfcheckGpu}
  elseif($field -eq 'nonzeroCommands'){@($s.nonzeroCommands).Count}
  elseif($field -like 'category*'){@($nonzero|Where-Object {$_.round -eq $s.round -and $_.taskId -eq $stat.taskId -and $_.category -eq $field.Substring(8)}).Count}
  else{$s.$field}
 })
 $m=$values|Measure-Object -Average -Minimum -Maximum
 if($values.Count -ne 2 -or ($values -join ',') -ne ($stat.values -join ',') -or $m.Average -ne $stat.mean -or $m.Minimum -ne $stat.minimum -or $m.Maximum -ne $stat.maximum -or ($m.Maximum-$m.Minimum) -ne $stat.range){throw "r4 statistic mismatch: $($stat.metric) $($stat.taskId)"}
}
foreach($s in $analysis){
 $classified=@($nonzero|Where-Object {$_.round -eq $s.round -and $_.taskId -eq $s.taskId})
 if($classified.Count -ne $s.nonzeroCommands.Count){throw 'Nonzero count mismatch'}
 foreach($c in $s.nonzeroCommands){if(@($classified|Where-Object {$_.line -eq $c.line -and $_.id -eq $c.id -and $_.exit -eq $c.exit -and $_.category -in @('E','B','R','W','P','D')}).Count -ne 1){throw 'Nonzero coverage mismatch'}}
}
$pixels=@(foreach($c in (Get-Content (Join-Path $out 'captures.json') -Raw|ConvertFrom-Json)){
 foreach($kind in @('ppm','png')){if((Get-FileHash $c.$kind).Hash.ToLowerInvariant() -cne $c.($kind+'Sha256')){throw 'Capture hash mismatch'}}
 $s=$analysis|Where-Object {$_.round -eq $c.round -and $_.taskId -eq $c.taskId}
 if((Split-Path $c.ppm -Parent) -ne (Split-Path $s.checks.replay.output -Parent) -or (Split-Path (Split-Path $c.ppm -Parent) -Leaf) -ne 'attempt-3'){throw 'Capture not from Finish'}
 @{round=$c.round;taskId=$c.taskId;pixelsCompared=[Round3PixelCheck]::Compare($c.ppm,$c.png);equal=$true}
})
if($pixels.Count -ne 10){throw 'Expected ten captures'}
$receipt=@{scope='Offline analysis only; no build, evaluation, regrade, or game execution';priorMetricMatches=10;frozenInputFourWayGroups=10;inputFilesUnchanged=$inputs.Count;nonzeroCommandsClassified=$nonzero.Count;r4FormalPassed=10;captures=$pixels;passed=$true}
[IO.File]::WriteAllText((Join-Path $out 'verification.json'),($receipt|ConvertTo-Json -Depth 7).Replace("`r`n","`n")+"`n")
Write-Output "Passed: 10 prior metric records, 10 four-way frozen groups, $($inputs.Count) input fingerprints, $($nonzero.Count) classified nonzero commands, 10 formal Finish captures with every RGB pixel equal."
