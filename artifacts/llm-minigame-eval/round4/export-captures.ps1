#Requires -Version 7.0
# Lossless format conversion of existing Finish captures. No game execution.
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
public static class Round4Png {
 static byte[] BE(int n)=>new byte[]{(byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n};
 static int Int(byte[] a,int p)=>checked((int)(((uint)a[p]<<24)|((uint)a[p+1]<<16)|((uint)a[p+2]<<8)|a[p+3]));
 static void Chunk(Stream s,string name,byte[] data){
  var type=Encoding.ASCII.GetBytes(name);s.Write(BE(data.Length));s.Write(type);s.Write(data);
  uint crc=0xffffffff;foreach(var a in new[]{type,data})foreach(byte b in a){crc^=b;for(int j=0;j<8;j++)crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0);}
  s.Write(BE(unchecked((int)~crc)));
 }
 public static int[] Export(string ppmPath,string pngPath){
  var ppm=File.ReadAllBytes(ppmPath);var m=Regex.Match(Encoding.ASCII.GetString(ppm,0,Math.Min(64,ppm.Length)),@"\AP6\n(\d+) (\d+)\n255\n");
  if(!m.Success)throw new Exception("PPM header");int w=int.Parse(m.Groups[1].Value),h=int.Parse(m.Groups[2].Value),stride=checked(w*3);
  if(ppm.Length!=m.Length+stride*h)throw new Exception("PPM length");
  using var packed=new MemoryStream();using(var z=new ZLibStream(packed,CompressionLevel.Optimal,true)){for(int y=0;y<h;y++){z.WriteByte(0);z.Write(ppm,m.Length+y*stride,stride);}}
  using(var png=File.Create(pngPath)){png.Write(new byte[]{137,80,78,71,13,10,26,10});var head=new byte[13];BE(w).CopyTo(head,0);BE(h).CopyTo(head,4);head[8]=8;head[9]=2;Chunk(png,"IHDR",head);Chunk(png,"IDAT",packed.ToArray());Chunk(png,"IEND",Array.Empty<byte>());}
  return new[]{w,h,Compare(ppmPath,pngPath)};
 }
 public static int Compare(string ppmPath,string pngPath){
  var ppm=File.ReadAllBytes(ppmPath);var png=File.ReadAllBytes(pngPath);var m=Regex.Match(Encoding.ASCII.GetString(ppm,0,64),@"\AP6\n(\d+) (\d+)\n255\n");
  int w=int.Parse(m.Groups[1].Value),h=int.Parse(m.Groups[2].Value),stride=w*3;
  using var packed=new MemoryStream();for(int p=8;p<png.Length;){int n=Int(png,p);string type=Encoding.ASCII.GetString(png,p+4,4);if(type=="IHDR"&&(Int(png,p+8)!=w||Int(png,p+12)!=h||png[p+16]!=8||png[p+17]!=2))throw new Exception("PNG header");if(type=="IDAT")packed.Write(png,p+8,n);p+=n+12;}
  packed.Position=0;using var z=new ZLibStream(packed,CompressionMode.Decompress);using var raw=new MemoryStream();z.CopyTo(raw);var scan=raw.ToArray();
  if(scan.Length!=(stride+1)*h)throw new Exception("Scanline length");for(int y=0;y<h;y++)if(scan[y*(stride+1)]!=0||!scan.AsSpan(y*(stride+1)+1,stride).SequenceEqual(ppm.AsSpan(m.Length+y*stride,stride)))throw new Exception("RGB mismatch");return w*h;
 }
}
'@
$captures=@(foreach($s in (Get-Content (Join-Path $PSScriptRoot 'analysis.json') -Raw|ConvertFrom-Json)|Where-Object round -Like 'r5*'){
 $ppm=@(Get-ChildItem (Join-Path $s.run 'attempt-3') -File -Filter '*.ppm')
 if($ppm.Count -ne 1){throw 'Expected one preserved Finish capture per game'}
 $png=Join-Path $PSScriptRoot "$($s.taskId)-$($s.round).png"
 $size=[Round4Png]::Export($ppm[0].FullName,$png)
 @{round=$s.round;taskId=$s.taskId;formalStatus=$s.status;ppm=$ppm[0].FullName;png=$png;ppmSha256=(Get-FileHash $ppm[0].FullName).Hash.ToLowerInvariant();pngSha256=(Get-FileHash $png).Hash.ToLowerInvariant();width=$size[0];height=$size[1];pixelsCompared=$size[2];equal=$true}
})
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'captures.json'),($captures|ConvertTo-Json -Depth 5).Replace("`r`n","`n")+"`n")
Write-Output "Exported $($captures.Count) existing Finish captures; every decoded RGB pixel is equal."
