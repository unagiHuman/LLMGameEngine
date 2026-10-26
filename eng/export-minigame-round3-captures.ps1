#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'artifacts/llm-minigame-eval/round3'
# Lossless format conversion only. No game, camera, replay, or pixels are changed.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
public static class Round3Png {
    static void U32(Stream s, uint v) { s.WriteByte((byte)(v>>24));s.WriteByte((byte)(v>>16));s.WriteByte((byte)(v>>8));s.WriteByte((byte)v); }
    static void Chunk(Stream s,string name,byte[] data) {
        byte[] type=Encoding.ASCII.GetBytes(name); U32(s,(uint)data.Length);s.Write(type);s.Write(data);
        uint crc=0xffffffff;foreach(byte b in type)crc=Next(crc,b);foreach(byte b in data)crc=Next(crc,b);U32(s,crc^0xffffffff);
    }
    static uint Next(uint crc,byte b) {crc^=b;for(int i=0;i<8;i++)crc=(crc&1)!=0?(crc>>1)^0xedb88320:crc>>1;return crc;}
    public static int[] Convert(string source,string destination) {
        if(File.Exists(destination))throw new IOException("PNG already exists.");
        byte[] ppm=File.ReadAllBytes(source);
        var header=Regex.Match(Encoding.ASCII.GetString(ppm,0,Math.Min(ppm.Length,64)),@"\AP6\n(\d+) (\d+)\n255\n");
        if(!header.Success)throw new IOException("Unsupported P6 header.");
        int w=int.Parse(header.Groups[1].Value),h=int.Parse(header.Groups[2].Value),stride=checked(w*3);
        if(ppm.Length-header.Length!=checked(stride*h))throw new IOException("Invalid P6 payload.");
        byte[] scanlines=new byte[checked((stride+1)*h)];
        for(int y=0;y<h;y++)Buffer.BlockCopy(ppm,header.Length+y*stride,scanlines,y*(stride+1)+1,stride);
        byte[] compressed;using(var buffer=new MemoryStream()) {using(var z=new ZLibStream(buffer,CompressionLevel.Optimal,true))z.Write(scanlines);compressed=buffer.ToArray();}
        using(var buffer=new MemoryStream(compressed))using(var z=new ZLibStream(buffer,CompressionMode.Decompress))using(var decoded=new MemoryStream()) {
            z.CopyTo(decoded);if(!decoded.ToArray().AsSpan().SequenceEqual(scanlines))throw new IOException("PNG payload roundtrip failed.");
        }
        using(var s=new FileStream(destination,FileMode.CreateNew)) {
            s.Write(new byte[]{137,80,78,71,13,10,26,10});
            using(var ihdr=new MemoryStream()) {U32(ihdr,(uint)w);U32(ihdr,(uint)h);ihdr.Write(new byte[]{8,2,0,0,0});Chunk(s,"IHDR",ihdr.ToArray());}
            Chunk(s,"IDAT",compressed);Chunk(s,"IEND",Array.Empty<byte>());
        }
        return new[]{w,h};
    }
}
'@
$captures=@()
foreach($result in (Get-Content (Join-Path $out 'analysis.json') -Raw|ConvertFrom-Json|Where-Object round -in @('r4a','r4b'))){
    $check=Get-Content (Join-Path $result.run 'result.json') -Raw|ConvertFrom-Json
    $attempt=Split-Path $check.checks.replay.output -Parent
    $ppms=@(Get-ChildItem $attempt -Filter '*.ppm')
    if($check.status -ne 'passed' -or (Split-Path $attempt -Leaf) -ne 'attempt-3' -or $ppms.Count -ne 1){throw "Expected one successful formal Finish capture for $($result.taskId)."}
    $ppm=$ppms[0]
    $png=Join-Path $out ($result.taskId+'-'+$result.round+'.png')
    $size=[Round3Png]::Convert($ppm.FullName,$png)
    $captures+=@{round=$result.round;taskId=$result.taskId;png=$png;ppm=$ppm.FullName;width=$size[0];height=$size[1];pixelPayloadRoundtrip=$true;ppmSha256=(Get-FileHash $ppm.FullName).Hash.ToLowerInvariant();pngSha256=(Get-FileHash $png).Hash.ToLowerInvariant()}
}
[IO.File]::WriteAllText((Join-Path $out 'captures.json'),($captures|ConvertTo-Json -Depth 8).Replace("`r`n","`n")+"`n")
$captures|Select-Object taskId,width,height,reason|Format-Table
