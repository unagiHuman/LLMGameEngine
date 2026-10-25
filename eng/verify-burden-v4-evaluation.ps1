#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$Dotnet)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path $output){throw 'Choose new output'}
New-Item -ItemType Directory "$output/runner","$output/fixture","$output/sdk","$output/workspace/Game","$output/frozen/eval/minigames/probe/check" -Force|Out-Null
. "$PSScriptRoot/eval-run-process.ps1"
$compile=Invoke-ManagedProcess $Dotnet @('build',"$root/eval/minigames/shared/Runner.csproj",'-c','Release','--artifacts-path',"$output/build",('-p:NuGetLockFilePath='+$output+'/build/runner.lock.json'),'-o',"$output/runner",'-p:NuGetAudit=false') $root "$output/runner-build.log" 180
if($compile.exitCode){throw 'Runner compilation failed'}
@'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><ImportDirectoryBuildProps>false</ImportDirectoryBuildProps><ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets></PropertyGroup></Project>
'@|Set-Content "$output/fixture/Fixture.csproj"
@'
using System; using System.Text.Json;
public static class MiniGameEntry { public static object Create()=>new Probe(); }
public sealed class Probe : IDisposable {
 public long Tick {get;private set;} public bool Won=>false; public bool Lost=>false; public int Score=>0;
 public void Step(int x,int z,bool primary,bool reset) { if(System.IO.File.Exists(Environment.GetEnvironmentVariable("BURDEN_TIMEOUT_MARKER"))) System.Threading.Thread.Sleep(31000); Tick++; }
 public string Inspect()=>"{\"tick\":"+Tick+",\"won\":false,\"lost\":false,\"score\":0}";
 public byte[] Save()=>BitConverter.GetBytes(Tick); public void Load(byte[] value)=>Tick=BitConverter.ToInt64(value);
 public void CapturePpm(string path) { using var s=System.IO.File.Create(path);s.Write(System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n")); for(int i=0;i<4096;i++)s.Write(new byte[]{(byte)i,128,64}); }
 public void Dispose() {}
}
'@|Set-Content "$output/fixture/Probe.cs"
$build=Invoke-ManagedProcess $Dotnet @('build',"$output/fixture/Fixture.csproj",'--artifacts-path',"$output/fixture-build",'-o',"$output/fixture-product",'-p:NuGetAudit=false') $output "$output/fixture-build.log" 180
if($build.exitCode){throw 'Fixture compile failed'}
$source=(Join-Path $output 'fixture-product/Fixture.dll').Replace("'","''")
@'
param($Project,$Runtime,$OutputDirectory,$Dotnet)
New-Item -ItemType Directory -Path $OutputDirectory|Out-Null
Copy-Item '__SOURCE__' (Join-Path $OutputDirectory 'MiniGame.dll')
'@.Replace('__SOURCE__',$source)|Set-Content "$output/sdk/build-game.ps1"
@{workspace="$output/workspace";game="$output/workspace/Game";sdk="$output/sdk";dotnet=$Dotnet;taskId='probe';formalGpu=$true}|ConvertTo-Json|Set-Content "$output/state.json"
@{cases=@(@{id='generic';initial=@{tick=0};segments=@(@{ticks=2;saveRestore=$true});final=@{tick=2};capture=$true})}|ConvertTo-Json -Depth 8|Set-Content "$output/frozen/eval/minigames/probe/check/replay.json"
$self=Invoke-ManagedProcess 'pwsh' @('-NoProfile','-File',"$PSScriptRoot/eval-agent-tools.ps1",'-Action','SelfCheck','-StatePath',"$output/state.json") $root "$output/self.log" 180
if($self.exitCode){throw 'Selfcheck failed'}
$evidence=Get-Content (Get-ChildItem "$output/workspace/.agent/*/selfcheck.json").FullName -Raw|ConvertFrom-Json
if($evidence.productSha256 -cne (Get-FileHash $source -Algorithm SHA256).Hash.ToLowerInvariant() -or $evidence.build.elapsedSeconds -le 0 -or $evidence.cases[0].capture -notlike 'passed:*'){throw 'Hash/build/GPU default evidence mismatch'}
foreach($stage in @('Simulation','SaveRestore','Capture','Dispose')){if($evidence.cases[0].stageSeconds.$stage -le 0){throw ('Missing stage '+$stage)}}
$env:BURDEN_TIMEOUT_MARKER="$output/timeout-marker"
[IO.File]::WriteAllText($env:BURDEN_TIMEOUT_MARKER,'timeout')
$timeout=Invoke-ManagedProcess 'pwsh' @('-NoProfile','-File',"$PSScriptRoot/eval-agent-tools.ps1",'-Action','SelfCheck','-StatePath',"$output/state.json") $root "$output/timeout.log" 180
if($timeout.exitCode -ne 124){throw 'Selfcheck did not fail with formal timeout code 124'}
$last=Get-ChildItem "$output/workspace/.agent/*/selfcheck.json"|Sort-Object LastWriteTime|Select-Object -Last 1
$timed=Get-Content $last.FullName -Raw|ConvertFrom-Json
if(-not $timed.check.timedOut -or $timed.check.elapsedSeconds -lt 30 -or $timed.cases[0].activeStage -cne 'Simulation' -or $timed.cases[0].stageSeconds.Simulation -lt 29 -or -not $timed.cases[0].timingIncomplete){throw 'Missing durable timeout evidence'}
Write-ManagedJson "$output/summary.json" @{passed=$true;normal=$evidence;timeout=$timed;noLlm=$true}
'PASS: current product hash, formal GPU default, all four stages, 30-second failure and durable timeout progress.'
