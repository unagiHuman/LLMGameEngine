param([string]$A,[string]$B,[string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$src=@"
using System;
using System.Drawing;
public static class ImageDifference {
 public static long[] Compare(string a,string b) {
  using var x=new Bitmap(a); using var y=new Bitmap(b);
  if(x.Width!=y.Width||x.Height!=y.Height) throw new Exception("SIZE");
  long changed=0,sum=0,max=0; int minX=x.Width,minY=x.Height,maxX=-1,maxY=-1;
  for(int j=0;j<x.Height;j++)for(int i=0;i<x.Width;i++){
   var p=x.GetPixel(i,j);var q=y.GetPixel(i,j);int dr=Math.Abs(p.R-q.R),dg=Math.Abs(p.G-q.G),db=Math.Abs(p.B-q.B),da=Math.Abs(p.A-q.A),m=Math.Max(Math.Max(dr,dg),Math.Max(db,da));
   sum+=dr+dg+db+da;if(m>max)max=m;if(m>0){changed++;minX=Math.Min(minX,i);minY=Math.Min(minY,j);maxX=Math.Max(maxX,i);maxY=Math.Max(maxY,j);}
  } return new long[]{x.Width,x.Height,changed,sum,max,minX,minY,maxX,maxY};
 }
}
"@
$drawingRoot=Split-Path ([System.Drawing.Bitmap].Assembly.Location)
Add-Type -TypeDefinition $src -ReferencedAssemblies @([System.Drawing.Bitmap].Assembly.Location,[System.Drawing.Color].Assembly.Location,(Join-Path $drawingRoot 'System.Private.Windows.Core.dll'),(Join-Path $drawingRoot 'System.Private.Windows.GdiPlus.dll'))
$r=[ImageDifference]::Compare($A,$B);[ordered]@{width=$r[0];height=$r[1];changedPixels=$r[2];channelAbsoluteSum=$r[3];maxChannelDifference=$r[4];bounds=@($r[5],$r[6],$r[7],$r[8])}|ConvertTo-Json|Set-Content -Encoding utf8 $Output
