#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'artifacts/llm-minigame-eval/round2'
# Verify existing evidence only. No evaluation, build, game, or protected write.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
public static class Round2PixelCheck {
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
$old=@(Get-Content (Join-Path $root 'artifacts/llm-minigame-eval/round1/r2-analysis.json') -Raw|ConvertFrom-Json)
foreach($s in $analysis){
    if((Get-FileHash (Join-Path $s.run 'transcript.jsonl')).Hash.ToLowerInvariant() -cne $s.transcriptSha256){throw "Transcript changed: $($s.taskId)"}
    if($s.round -eq 'r2'){
        $prior=$old|Where-Object taskId -eq $s.taskId
        foreach($field in @('agentSeconds','totalSeconds','tokens','buildOnlyCalls','changedFiles','linesAdded','linesRemoved')){if($s.$field -ne $prior.$field){throw "r2 mismatch: $($s.taskId) $field"}}
        if($s.wrapperCompileFailures -ne $prior.wrapperBuildFailures -or $s.selfcheckCpu -ne $prior.selfcheckCalls -or $s.firstWrapperBuildAfterSeconds -ne $prior.firstBuildAfterSeconds){throw 'r2 wrapper mismatch'}
    }elseif($s.status -ne 'passed' -or $s.formalBuilds -ne 3 -or $s.formalBuildFailures -ne 0 -or @($s.checks.headless.cases|Where-Object passed -ne $true).Count){throw 'r3 formal result mismatch'}
}
$frozen=@(Get-Content (Join-Path $out 'frozen-inputs.json') -Raw|ConvertFrom-Json)
if($frozen.Count -ne 10 -or @($frozen|Where-Object equal -ne $true).Count){throw 'Frozen task/replay mismatch'}
foreach($f in $frozen){foreach($round in @('r2','r3')){
    $s=$analysis|Where-Object {$_.round -eq $round -and $_.taskId -eq $f.taskId}
    if((Get-FileHash (Join-Path $s.run $f.path)).Hash.ToLowerInvariant() -cne $f.($round+'Sha256')){throw 'Frozen input changed'}
}}
$pixels=@(foreach($c in (Get-Content (Join-Path $out 'captures.json') -Raw|ConvertFrom-Json)){
    foreach($kind in @('ppm','png')){if((Get-FileHash $c.$kind).Hash.ToLowerInvariant() -cne $c.($kind+'Sha256')){throw 'Capture hash mismatch'}}
    @{taskId=$c.taskId;pixelsCompared=[Round2PixelCheck]::Compare($c.ppm,$c.png);equal=$true}
})
if($pixels.Count -ne 5){throw 'Expected five captures'}
$receipt=@{scope='Offline evidence verification; no build, evaluation, or game execution';r2MetricMatches=5;frozenInputPairs=10;transcriptsUnchanged=10;captures=$pixels;passed=$true}
[IO.File]::WriteAllText((Join-Path $out 'verification.json'),($receipt|ConvertTo-Json -Depth 6).Replace("`r`n","`n")+"`n")
Write-Output 'Passed: r2 metrics, frozen input pairs, 10 transcript hashes, and every RGB pixel of 5 formal Finish captures.'
