# Convert unchanged GPU P6 pixels into PNG; no image synthesis or resizing.
param([string]$RunId='final-v3')
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$encoder=Get-Content (Join-Path $root 'assets/templates/scene-host/Png.cs.template') -Raw
$encoder=$encoder.Replace('namespace Samples.Scene;','namespace Calibration;').Replace('internal static class Png','public static class Png').Replace('internal static void Write','public static void Write')
$helper=@'
using System;
using System.IO;
using System.Linq;
'@
Add-Type -TypeDefinition ($helper+$encoder)
$convert=@'
using System;
using System.IO;
using System.Text;
public static class CapturePixels {
    public static byte[] Rgba(string path) {
        byte[] rgb=File.ReadAllBytes(path);int p=0;
        for(int n=0;n<3;n++){while(rgb[p++]!=10){}}
        if(Encoding.ASCII.GetString(rgb,0,p)!="P6\n1920 1080\n255\n"||rgb.Length-p!=1920*1080*3)throw new Exception("CAPTURE_SHAPE");
        byte[] rgba=new byte[1920*1080*4];
        for(int i=0;i<1920*1080;i++){rgba[i*4]=rgb[p+i*3];rgba[i*4+1]=rgb[p+i*3+1];rgba[i*4+2]=rgb[p+i*3+2];rgba[i*4+3]=255;}
        return rgba;
    }
}
'@
Add-Type -TypeDefinition $convert
$items=@()
foreach($id in @('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')){
    $result=Get-Content (Join-Path $root ('artifacts/llm-minigame-workspaces/'+$RunId+'/'+$id+'/result.json')) -Raw|ConvertFrom-Json
    if($result.status -ne 'passed' -or -not $result.completed){throw ('Unfinished calibration: '+$id)}
    $ppm=Get-ChildItem (Split-Path $result.checks.replay.output -Parent) -Filter '*.ppm'|Select-Object -First 1
    $png=Join-Path $PSScriptRoot ($id+'.png')
    [Calibration.Png]::Write($png,[CapturePixels]::Rgba($ppm.FullName),1920,1080)
    Copy-Item (Join-Path (Split-Path $result.checks.replay.output -Parent) 'checker.json') (Join-Path $PSScriptRoot ($id+'-checker.json'))
    Copy-Item (Join-Path (Split-Path $result.checks.replay.output -Parent) '../result.json') (Join-Path $PSScriptRoot ($id+'-result.json'))
    $items+=@{taskId=$id;result=$result;ppm=$ppm.FullName;png=$png;pngSha256=(Get-FileHash $png).Hash.ToLowerInvariant()}
}
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'calibration-results.json'),($items|ConvertTo-Json -Depth 50))
