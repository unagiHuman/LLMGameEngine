using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Engine.Physics.Grains;
const string raw="/workspace/LLMGameEngine/artifacts/physics-rice-targets-cloud-20261015";
const string repo="/workspace/LLMGameEngine";
var type=typeof(RiceGrainWorld);const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
T Get<T>(RiceGrainWorld w,string name)=>(T)type.GetField(name,flags)!.GetValue(w)!;
void Set(RiceGrainWorld w,string name,object value)=>type.GetField(name,flags)!.SetValue(w,value);
var rows=new List<object>();
foreach(string window in new[]{"first","second"})
{
 byte[] input=File.ReadAllBytes($"{repo}/artifacts/physics-rice-scan-cloud-20261011/baseline-before-{window}/final.rice.bin");
 var world=RiceGrainWorld.Load(input);var off=RiceGrainWorld.Load(input);var on=RiceGrainWorld.Load(input);Set(off,"sphereGridSimdEnabled",false);Set(on,"sphereGridSimdEnabled",true);
 var buildOff=type.GetMethod("BuildPairs",flags)!.CreateDelegate<Action<GrainVector[]>>(off);var buildOn=type.GetMethod("BuildPairs",flags)!.CreateDelegate<Action<GrainVector[]>>(on);
 // Prepare Tiered JIT with the identical input. Warm is excluded.
 var initial=Get<GrainVector[]>(world,"position");for(int i=0;i<64;i++){buildOff(initial);buildOn(initial);}
 using var trace=new BinaryReader(new System.IO.Compression.GZipStream(File.OpenRead($"{raw}/final-grid-none-a-{window}/measured-saves.bin.gz"),System.IO.Compression.CompressionMode.Decompress));
 for(int tick=0;tick<32;tick++)
 {
  world.Step(tick==0);byte[] expected=trace.ReadBytes(trace.ReadInt32());if(!expected.AsSpan().SequenceEqual(world.Save()))throw new Exception("source trajectory");
  var points=(GrainVector[])Get<GrainVector[]>(world,"pairOrigin").Clone();
  var timesOff=new List<double>();var timesOn=new List<double>();
  for(int round=0;round<8;round++)
  foreach(bool enabled in new[]{false,true,true,false})
  {
   long stamp=Stopwatch.GetTimestamp();if(enabled)buildOn(points);else buildOff(points);double ms=Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
   (enabled?timesOn:timesOff).Add(ms);
  }
  int a=Get<int>(off,"pairCount"),b=Get<int>(on,"pairCount");if(a!=b||!Get<(int,int)[]>(off,"pairs").AsSpan(0,a).SequenceEqual(Get<(int,int)[]>(on,"pairs").AsSpan(0,b)))throw new Exception("ordered roster");
  rows.Add(new{Window=window,Tick=tick,Off=timesOff,On=timesOn,Pairs=a});
 }
}
File.WriteAllText($"{raw}/final-grid-cost.json",JsonSerializer.Serialize(new{Scope="Same-process paired static BuildPairs includes grid.Build/origin copy/collector; original 64 positions verified against full Save trajectories. Eight ABBA rounds each; warm64 per window; no full Step timing, no forced GC. Exact runtime Physics DLL referenced; ordered rosters verified each sample.",Rows=rows},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine("passed "+rows.Count);
