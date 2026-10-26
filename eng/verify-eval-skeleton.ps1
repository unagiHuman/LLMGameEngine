param([Parameter(Mandatory)][string]$Workspace,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath($Workspace);$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path $out){throw 'New output required'};$null=[IO.Directory]::CreateDirectory($out)
$run=Get-Content (Join-Path $workspace 'run.json') -Raw|ConvertFrom-Json
$state=Get-Content (Join-Path $run.trustedRun 'state.json') -Raw|ConvertFrom-Json
$product=Join-Path $state.attempts[-1].directory 'game/MiniGame.dll'
foreach($name in @('Directory.Build.props','Directory.Build.targets')){[IO.File]::WriteAllText((Join-Path $out $name),'<Project />')}
[IO.File]::WriteAllText((Join-Path $out 'Probe.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>')
[IO.File]::WriteAllText((Join-Path $out 'Program.cs'),@'
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
string product=Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving+=(_,name)=>{string p=Path.Combine(Path.GetDirectoryName(product)!,name.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
var assembly=AssemblyLoadContext.Default.LoadFromAssemblyPath(product);
object game=assembly.GetType("MiniGameEntry",true)!.GetMethod("Create")!.Invoke(null,null)!;
object? Call(string name,params object[] values)=>game.GetType().GetMethod(name)!.Invoke(game,values);
try
{
    Call("Step",1,0,true,false);
    using(var doc=JsonDocument.Parse((string)Call("Inspect")!)){if(doc.RootElement.GetProperty("tick").GetInt64()!=1)throw new Exception("ADAPTER_TICK");}
    byte[] saved=(byte[])Call("Save")!;string before=(string)Call("Inspect")!;
    Call("Step",0,1,false,false);Call("Load",saved);
    if(before!=(string)Call("Inspect")!||!saved.SequenceEqual((byte[])Call("Save")!))throw new Exception("ADAPTER_RESTORE");
    byte[] bad=saved.ToArray();bad[^1]^=1;
    try{Call("Load",bad);throw new Exception("ADAPTER_BAD_SAVE_ACCEPTED");}catch(TargetInvocationException e)when(e.InnerException?.Message=="SKELETON_SAVE_HASH"){}
    if(!saved.SequenceEqual((byte[])Call("Save")!))throw new Exception("ADAPTER_FAILED_LOAD_MUTATED");
    Call("CapturePpm",args[2]);
    // Reuse the EXACT frozen official capture validator, without changing its rules.
    var runner=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
    var validate=runner.GetType("Program",true)!.GetMethods(BindingFlags.NonPublic|BindingFlags.Static).Single(m=>m.Name.Contains("ValidatePpm",StringComparison.Ordinal));
    validate.Invoke(null,[args[2]]);
}
finally{((IDisposable)game).Dispose();}
Console.WriteLine("Adapter Step / Inspect / exact Save-Load / failed Load retention / real offscreen Capture / frozen PPM validator / Dispose PASS");
'@)
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
$build=Invoke-ManagedProcess $state.dotnet @('build',(Join-Path $out 'Probe.csproj'),'-c','Release','--configfile',(Join-Path $state.sdk 'NuGet.Config'),'-o',(Join-Path $out 'bin'),'-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false') $out (Join-Path $out 'build.log') 180
if($build.exitCode){throw ('Adapter probe Build failed: '+$build.log)}
$env:MINIGAME_SHADERS=Join-Path $state.sdk 'shaders'
$check=Invoke-ManagedProcess $state.dotnet @((Join-Path $out 'bin/Probe.dll'),$product,(Join-Path $run.trustedRun 'runner/Runner.dll'),(Join-Path $out 'capture.ppm')) $out (Join-Path $out 'check.log') 30
Write-ManagedJson (Join-Path $out 'result.json') @{build=$build;check=$check;runnerSha256=(Get-FileHash (Join-Path $run.trustedRun 'frozen/eval/minigames/shared/Program.cs')).Hash;manifestSha256=$state.manifestSha256}
if($check.exitCode){throw ('Adapter probe failed: '+$check.log)}
Get-Content (Join-Path $out 'check.log')
