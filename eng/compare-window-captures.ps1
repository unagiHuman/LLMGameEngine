[CmdletBinding()]
param([Parameter(Mandatory)][string]$First,[Parameter(Mandatory)][string]$Second,[Parameter(Mandatory)][string]$Output,
    [string[]]$Names=@('near','mouse-look','keyboard-moved','far'))
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Output){throw "OUTPUT_EXISTS: $Output"}
# Decoder is deliberately restricted to the unfiltered RGBA8 PNGs written by this example's Png.cs.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Buffers.Binary;
public static class WindowCaptureComparison {
  static byte[] Read(string path) {
    var data=File.ReadAllBytes(path);using var idat=new MemoryStream();int width=0,height=0;
    if(data.Length<33||data[0]!=137||data[1]!=80||data[2]!=78||data[3]!=71)throw new Exception("PNG_SIGNATURE");
    for(int cursor=8;cursor<data.Length;) {
      int length=BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(cursor,4));string type=System.Text.Encoding.ASCII.GetString(data,cursor+4,4);
      if(length<0||cursor+(long)length+12>data.Length)throw new Exception("PNG_CHUNK");
      if(type=="IHDR"){width=BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(cursor+8,4));height=BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(cursor+12,4));if(data[cursor+16]!=8||data[cursor+17]!=6)throw new Exception("PNG_FORMAT");}
      if(type=="IDAT")idat.Write(data,cursor+8,length);cursor+=length+12;
    }
    if(width!=1920||height!=1080)throw new Exception("PNG_EXTENT");
    idat.Position=0;using var zip=new ZLibStream(idat,CompressionMode.Decompress);var raw=new byte[height*(width*4+1)];zip.ReadExactly(raw);if(zip.ReadByte()!=-1)throw new Exception("PNG_SIZE");
    var rgba=new byte[width*height*4];for(int y=0;y<height;y++){int offset=y*(width*4+1);if(raw[offset]!=0)throw new Exception("PNG_FILTER");Buffer.BlockCopy(raw,offset+1,rgba,y*width*4,width*4);}return rgba;
  }
  public static double[] Compare(string first,string second) {
    var a=Read(first);var b=Read(second);long different=0,boundary=0,total=0;int max=0,interiorMax=0;
    for(int pixel=0;pixel<a.Length;pixel+=4){bool changed=false,ba=true,bb=true;int pixelMax=0;
      for(int c=0;c<4;c++){int d=Math.Abs(a[pixel+c]-b[pixel+c]);total+=d;max=Math.Max(max,d);pixelMax=Math.Max(pixelMax,d);changed|=d!=0;ba&=a[pixel+c]==a[c];bb&=b[pixel+c]==b[c];}
      if(changed){different++;if(ba!=bb)boundary++;else if(!ba&&!bb)interiorMax=Math.Max(interiorMax,pixelMax);}
    }
    return new double[]{different,max,(double)total/a.Length,boundary,interiorMax};
  }
}
'@
$taskRows=foreach($taskName in $Names){
    $taskValues=[WindowCaptureComparison]::Compare((Join-Path $First "$taskName.png"),(Join-Path $Second "$taskName.png"))
    [ordered]@{name=$taskName;width=1920;height=1080;differentPixels=[long]$taskValues[0];maxChannelDifference=[int]$taskValues[1];meanAbsoluteChannelDifference=$taskValues[2];backgroundBoundaryPixels=[long]$taskValues[3];maxInteriorDifference=[int]$taskValues[4]}
}
[ordered]@{scope='pixel-comparison-only';first=[IO.Path]::GetFullPath($First);second=[IO.Path]::GetFullPath($Second);images=@($taskRows)}|
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Output -Encoding utf8
$taskRows|ConvertTo-Json -Depth 4
