#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$SdkRoot)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path $output){throw 'OUTPUT_EXISTS'}
New-Item -ItemType Directory "$output/fixture" -Force|Out-Null
. "$PSScriptRoot/eval-run-process.ps1"
. "$PSScriptRoot/binary-sdk/window-script.ps1"
$references=(@('Engine.Core','Engine.Gameplay','Engine.Platform.Windows')|ForEach-Object {'<Reference Include="'+$_+'"><HintPath>'+[IO.Path]::GetFullPath($SdkRoot)+'/lib/scene-window/coreclr/'+$_+'.dll</HintPath></Reference>'}) -join ''
$xml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup>'+$references+'</ItemGroup></Project>'
[IO.File]::WriteAllText("$output/fixture/Probe.csproj",$xml)
@'
using Engine.Gameplay; using Engine.Platform.Windows;
var map=new InputActionMap(new InputActionBinding[]{new("confirm",InputSource.Keyboard,"space"),new("pointer",InputSource.Mouse,"left")});
int tick=0,presses=0,pointers=0;
using(var window=new GameWindow(map,new("Generic input adapter probe",640,360))) {
 if(Environment.GetEnvironmentVariable("SKIP_INSPECT") is null) window.InspectState=()=>"{\"tick\":"+tick+",\"keyPresses\":"+presses+",\"pointerDowns\":"+pointers+"}";
 while(window.IsOpen) {var input=window.PumpEvents();if(!window.IsOpen)break;if(input["confirm"].Pressed)presses++;pointers+=window.TakePointerEvents().Count(p=>p.Kind==PointerEventKind.Down);tick++;Thread.Sleep(10);}
}
Console.WriteLine("disposed");
'@|Set-Content "$output/fixture/Program.cs"
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe'
$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages'
$build=Invoke-ManagedProcess $dotnet @('build',"$output/fixture/Probe.csproj",'-c','Release','--artifacts-path',"$output/build",'-o',"$output/product",'-p:NuGetAudit=false') $root "$output/build.log" 180
if($build.exitCode){throw 'Window fixture compile failed'}
@{schemaVersion=1;events=@(@{atMs=0;kind='key';key='space';down=$true},@{atMs=100;kind='pointerDown';button='left';x=40;y=40},@{atMs=120;kind='pointerUp';button='left';x=40;y=40},@{atMs=150;kind='key';key='space';down=$false})}|ConvertTo-Json -Depth 8|Set-Content "$output/input.json"
$script=Read-WindowInputScript "$output/input.json"
$results=@()
foreach($mode in @('valid','missing-inspector')){
 $info=[Diagnostics.ProcessStartInfo]::new($dotnet);$info.UseShellExecute=$false;$info.CreateNoWindow=$true
 $info.ArgumentList.Add("$output/product/Probe.dll");$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
 $info.Environment['LLM_GAME_SCRIPT_READY']="$output/$mode.gate.ready";$info.Environment['LLM_GAME_SCRIPT_FRAMES']='5';$info.Environment['LLM_GAME_SCRIPT_GATE']="$output/$mode.gate";$info.Environment['LLM_GAME_SCRIPT_RECEIPT']="$output/$mode.inspect.json"
 if($mode -eq 'missing-inspector'){$info.Environment['SKIP_INSPECT']='1'}
 $process=[Diagnostics.Process]::Start($info)
 try{
  $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
  $sent=Invoke-WindowInputScript $process $script "$output/$mode.gate"
  if(-not $process.WaitForExit(10000)){$process.Kill($true);throw 'Fixture did not close'}
  [IO.File]::WriteAllText("$output/$mode.stdout.log",$stdout.GetAwaiter().GetResult());[IO.File]::WriteAllText("$output/$mode.stderr.log",$stderr.GetAwaiter().GetResult())
  if($mode -eq 'valid'){
   $inspection=Get-Content "$output/$mode.inspect.json" -Raw|ConvertFrom-Json
   if($process.ExitCode -ne 0 -or $inspection.frames -ne 5 -or $inspection.inspect.keyPresses -ne 1 -or $inspection.inspect.pointerDowns -ne 1 -or $stdout.Result -notmatch 'disposed'){throw 'Actual window input/state/disposal mismatch'}
  }elseif($process.ExitCode -eq 0 -or $stderr.Result -notmatch 'GAME_SCRIPT_INSPECT_REQUIRED'){throw 'Missing Inspector accepted'}
  $results+=@{mode=$mode;exitCode=$process.ExitCode;sent=$sent}
 }finally{if(-not $process.HasExited){$process.Kill($true);$process.WaitForExit()};$process.Dispose()}
}
Write-ManagedJson "$output/summary.json" @{passed=$true;results=$results}
'PASS: actual window keyboard/pointer input, timestamps, five-frame Inspect, normal disposal and missing Inspector refusal.'
