#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $root 'artifacts/bs1-b';$app=Join-Path $game 'App.cs';$s=[IO.File]::ReadAllText($app)
$a='package.CreateGpuPresentationRenderer(false, Environment.GetEnvironmentVariable("I2_PIPELINE_CACHE"))';$b='package.CreateGpuPresentationRenderer(true, Environment.GetEnvironmentVariable("I2_PIPELINE_CACHE"))';if(-not $s.Contains($a)){throw 'profile fixture missing'};$s=$s.Replace($a,$b)
$a='if (renderer is not null) Console.WriteLine("I2 pipeline cache: " + renderer.DriverPipelineCacheObservation());';$b=$a+' if (renderer is not null) foreach (var timing in renderer.InitializationTimings()) Console.WriteLine($"INIT {timing.Stage} {timing.Milliseconds:F3} {timing.ShaderSha256}");';if(-not $s.Contains($a)){throw 'profile observation fixture missing'};[IO.File]::WriteAllText($app,$s.Replace($a,$b))
$env:I2_PIPELINE_CACHE=Join-Path $stage 'b-run/pipeline-cache';$out=Join-Path $stage 'b-run/profile'
Measure-Process 'b-profile-build' $dotnet @('build',(Join-Path $game 'CoastalShallows.csproj'),'-c','Release','-r','win-x64','--no-restore','-o',$out,'-p:NuGetAudit=false')
With-Gpu 'b-profile-startup' {Measure-Process 'b-profile-startup' $dotnet @((Join-Path $out 'CoastalShallows.dll'),'--package',(Join-Path $stage 'b-run/changed/coast.dpv'),'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $stage 'b-run/profile.png'),'--verbose')}
