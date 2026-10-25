using System.Text.Json;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
string input=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);if(Directory.Exists(output))throw new Exception("New output");Directory.CreateDirectory(output);
string etlx=TraceLog.CreateFromEventPipeDataFile(input,Path.Combine(output,"capture.etlx"));
using var log=new TraceLog(etlx);
var windows=new List<Window>();var active=new Dictionary<(int,string,int),double>();var jitActive=new Dictionary<(int,string),(double,string)>();var jit=new List<Span>();var gcActive=new Dictionary<string,double>();var gc=new List<Span>();
var kinds=new Dictionary<string,long>();var metadata=new Dictionary<string,string[]>();int starts=0,ends=0,unmatchedEnds=0;
string Payload(TraceEvent d,string name)=>d.PayloadNames.Contains(name,StringComparer.Ordinal)?d.PayloadByName(name)?.ToString()??"":"";
foreach(var d in log.Events)
{
 string kind=d.ProviderName+":"+d.EventName;kinds[kind]=kinds.GetValueOrDefault(kind)+1;
 if(d.ProviderName=="EnginePhysicsRiceHotspots")
 {
  metadata.TryAdd(kind,d.PayloadNames);string phase=Payload(d,"phase");int tick=int.Parse(Payload(d,"tick"));var key=(d.ThreadID,phase,tick);
  if((int)d.ID==1){active.Add(key,d.TimeStampRelativeMSec);starts++;}
  if((int)d.ID==2){ends++;if(active.Remove(key,out var start))windows.Add(new Window(d.ThreadID,phase,tick,start,d.TimeStampRelativeMSec));else unmatchedEnds++;}
 }
 if(d.ProviderName=="Microsoft-Windows-DotNETRuntime")
 {
  if(d.EventName.EndsWith("JittingStarted",StringComparison.Ordinal))
  {metadata.TryAdd(kind,d.PayloadNames);jitActive[(d.ThreadID,Payload(d,"MethodID"))]=(d.TimeStampRelativeMSec,Payload(d,"MethodNamespace")+"."+Payload(d,"MethodName"));}
  if(d.EventName.EndsWith("LoadVerbose",StringComparison.Ordinal)&&jitActive.Remove((d.ThreadID,Payload(d,"MethodID")),out var start))jit.Add(new Span(d.ThreadID,start.Item1,d.TimeStampRelativeMSec,start.Item2,Payload(d,"MethodFlags"),d.GetType().GetProperty("OptimizationTier")?.GetValue(d)?.ToString()??""));
  if(d.EventName=="GC/Start"){metadata.TryAdd(kind,d.PayloadNames);gcActive[Payload(d,"Count")]=d.TimeStampRelativeMSec;}
  if(d.EventName=="GC/Stop"&&gcActive.Remove(Payload(d,"Count"),out var gcStart))gc.Add(new Span(d.ThreadID,gcStart,d.TimeStampRelativeMSec,"GC"));
 }
}
var measured=windows.Where(w=>w.Phase=="measured").OrderBy(w=>w.Tick).ToArray();var inclusive=new Dictionary<string,long>();var leaf=new Dictionary<string,long>();var sampleByTick=new long[32];long allSamples=0,measuredSamples=0,unresolved=0;
foreach(var d in log.Events)
{
 if(d.ProviderName!="Microsoft-DotNETCore-SampleProfiler"||d.EventName!="Thread/Sample")continue;allSamples++;
 var win=measured.FirstOrDefault(w=>d.ThreadID==w.Thread&&d.TimeStampRelativeMSec>=w.Start&&d.TimeStampRelativeMSec<=w.End);if(win is null)continue;measuredSamples++;sampleByTick[win.Tick]++;
 var names=new List<string>();for(var frame=d.CallStack();frame is not null;frame=frame.Caller)names.Add(frame.CodeAddress.FullMethodName??"[unknown]");
 var first=names.FirstOrDefault(x=>x.Contains("Engine.Physics.Grains",StringComparison.Ordinal));if(first is null)unresolved++;else leaf[first]=leaf.GetValueOrDefault(first)+1;
 foreach(var n in names.Distinct(StringComparer.Ordinal))if(n.Contains("Engine.Physics.Grains",StringComparison.Ordinal))inclusive[n]=inclusive.GetValueOrDefault(n)+1;
}
double Overlap(Window w,Span s)=>Math.Max(0,Math.Min(w.End,s.End)-Math.Max(w.Start,s.Start));
var rows=measured.Select(w=>new{w.Tick,w.Thread,w.Start,w.End,MarkerMilliseconds=w.End-w.Start,Samples=sampleByTick[w.Tick],MainThreadJitOverlaps=jit.Where(j=>j.Thread==w.Thread&&Overlap(w,j)>0).Select(j=>new{j.Name,j.Flags,j.Tier,Start=Math.Max(w.Start,j.Start),End=Math.Min(w.End,j.End),Milliseconds=Overlap(w,j)}).ToArray(),AnyThreadJitOverlaps=jit.Where(j=>Overlap(w,j)>0).Select(j=>new{j.Name,j.Thread,j.Flags,j.Tier,Start=Math.Max(w.Start,j.Start),End=Math.Min(w.End,j.End),Milliseconds=Overlap(w,j)}).ToArray(),GcOverlaps=gc.Where(g=>Overlap(w,g)>0).Select(g=>Overlap(w,g)).ToArray()}).ToArray();
var result=new{Scope="Same exact Physics/Core DLL, instrumented markers/CPU consumer. Sample counts are not milliseconds; inclusive counts overlap. NearestPhysicsFrame is nearest managed Physics frame, not exclusive CPU. JIT start/load spans are correlation intervals, not exclusive compiler CPU; do not subtract them from wall. GC interval is not a pause duration.",EventsLost=log.EventsLost,Starts=starts,Ends=ends,UnmatchedStarts=active.Count,UnmatchedEnds=unmatchedEnds,JitMatched=jit.Count,JitUnmatched=jitActive.Count,GcMatched=gc.Count,GcUnmatched=gcActive.Count,AllSamples=allSamples,MeasuredSamples=measuredSamples,NoPhysicsFrameSamples=unresolved,Metadata=metadata,Rows=rows,NearestPhysicsFrames=leaf.OrderByDescending(x=>x.Value).Take(25).ToArray(),InclusivePhysicsFrames=inclusive.OrderByDescending(x=>x.Value).Take(30).ToArray(),EventKinds=kinds};
File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
if(starts!=112||ends!=112||measured.Length!=32||active.Count!=0||unmatchedEnds!=0||log.EventsLost!=0||measuredSamples==0)throw new Exception("Incomplete trace observation");Console.WriteLine("trace analyzed "+measuredSamples);
internal sealed record Window(int Thread,string Phase,int Tick,double Start,double End);
internal sealed record Span(int Thread,double Start,double End,string Name,string Flags="",string Tier="");
