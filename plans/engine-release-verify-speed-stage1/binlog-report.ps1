#Requires -Version 7
param([Parameter(Mandatory)][string]$BinaryLog,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop';$sdkDir='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine-iteration/.tools/dotnet/sdk/10.0.401'
$framework=Join-Path $sdkDir 'Microsoft.Build.Framework.dll';$build=Join-Path $sdkDir 'Microsoft.Build.dll'
[Reflection.Assembly]::LoadFrom($framework)|Out-Null;[Reflection.Assembly]::LoadFrom($build)|Out-Null
$source=@'
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Logging;
public sealed record RvBuildSpan(string Kind,string Name,DateTime Start,DateTime End,double Seconds,bool Succeeded);
public static class RvBinlog {
 public static List<RvBuildSpan> Read(string path) {
  var source=new BinaryLogReplayEventSource();var active=new Dictionary<string,(string name,DateTime time)>();var result=new List<RvBuildSpan>();
  string Key(string kind,BuildEventContext c)=>kind+":"+c.NodeId+":"+c.ProjectContextId+":"+c.TargetId+":"+c.TaskId;
  bool Keep(string s)=>Regex.IsMatch(s,"ilc|aot|native|link|compile",RegexOptions.IgnoreCase);
  source.TargetStarted+=(o,e)=>{if(Keep(e.TargetName))active[Key("target",e.BuildEventContext)]=(e.TargetName,e.Timestamp);};
  source.TargetFinished+=(o,e)=>{var k=Key("target",e.BuildEventContext);if(active.Remove(k,out var v))result.Add(new("target",v.name,v.time,e.Timestamp,(e.Timestamp-v.time).TotalSeconds,e.Succeeded));};
  source.TaskStarted+=(o,e)=>{if(Keep(e.TaskName))active[Key("task",e.BuildEventContext)]=(e.TaskName,e.Timestamp);};
  source.TaskFinished+=(o,e)=>{var k=Key("task",e.BuildEventContext);if(active.Remove(k,out var v))result.Add(new("task",v.name,v.time,e.Timestamp,(e.Timestamp-v.time).TotalSeconds,e.Succeeded));};
  source.Replay(path);return result;
 }
}
'@
$references=[IO.Path]::GetFullPath((Join-Path $sdkDir '../../packs/Microsoft.NETCore.App.Ref/10.0.12/ref/net10.0'));$refs=@($framework,$build)+@(Get-ChildItem -LiteralPath $references -Filter '*.dll' -File|ForEach-Object FullName)
Add-Type -TypeDefinition $source -ReferencedAssemblies $refs
$spans=@([RvBinlog]::Read([IO.Path]::GetFullPath($BinaryLog)))
$spans|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $Output -Encoding utf8
