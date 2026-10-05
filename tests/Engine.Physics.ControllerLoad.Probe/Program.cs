using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;
using Samples.PhysicsMutableController;

namespace Engine.Physics.ControllerLoad.Probe;

internal sealed record Measurement(string Operation,int Iteration,double Milliseconds,long AllocatedBytes,int Gen0,int Gen1,int Gen2,string ResultSha256);
internal sealed record ProbeCheck(string Name,bool Passed);
internal sealed record ProbeReport(string Status,string? Failure,int ProcessId,string Runtime,int InputBytes,string InputSha256,
    string ClockScope,Measurement[] Measurements,ProbeCheck[] Checks);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(ProbeReport))]
internal partial class ProbeJson:JsonSerializerContext;
internal static class Program
{
    private static readonly List<Measurement> measurements=[];
    private static readonly List<ProbeCheck> checks=[];
    private static void Check(string name,bool passed){checks.Add(new(name,passed));if(!passed)throw new InvalidOperationException(name);}
    private static byte[] Measure(string operation,int index,Func<byte[]> run)
    {
        long allocated=GC.GetTotalAllocatedBytes(true);int g0=GC.CollectionCount(0),g1=GC.CollectionCount(1),g2=GC.CollectionCount(2);
        var clock=Stopwatch.StartNew();byte[] bytes=run();clock.Stop();
        measurements.Add(new(operation,index,clock.Elapsed.TotalMilliseconds,GC.GetTotalAllocatedBytes(true)-allocated,
            GC.CollectionCount(0)-g0,GC.CollectionCount(1)-g1,GC.CollectionCount(2)-g2,DevelopmentFormat.Hash(bytes)));
        Console.WriteLine($"{operation} {index}: {clock.Elapsed.TotalMilliseconds:F3}ms");return bytes;
    }
    public static int Main(string[] args)
    {
        string? save=null,output=null;int iterations=3;bool verify=false;string? failure=null;byte[] input=[];
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i]){case "--save":save=args[++i];break;case "--output":output=args[++i];break;
                case "--iterations":iterations=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;case "--verify":verify=true;break;default:throw new ArgumentException(args[i]);}
            if(save is null||output is null||Path.Exists(output)||iterations is <1 or >10)throw new ArgumentException("Use --save <stage.devhost> --output <new> [--iterations 3] [--verify].");
            Directory.CreateDirectory(output);input=File.ReadAllBytes(save);var metadata=DevelopmentOwner.ControlOf(input);
            Check("fixed-controller-original-logic",metadata.Profile=="physics-mutable-controller-v1"&&metadata.Branches.Length==1&&metadata.Branches[0].Commands.Length==457&&metadata.Branches[0].Source.Contains("checked(stateRaw + deltaRaw);",StringComparison.Ordinal));
            var gameBytes=input.AsSpan(24+BinaryPrimitives.ReadInt32LittleEndian(input.AsSpan(12)),BinaryPrimitives.ReadInt32LittleEndian(input.AsSpan(16))).ToArray();
            static long Logic(long before,long delta)=>checked(before+delta);
            // Fixed initial fixture warmup is separate from every reported interval. The measured
            // long history is not replayed as an unreported warmup.
            var warm=new PhysicsMutableControllerGame();_=warm.Fork().Save();_=warm.Session.Save();
            PhysicsMutableControllerGame? accepted=null;
            for(int i=0;i<iterations;i++)
            {
                var restored=Measure("strict-game-load",i,()=>{accepted=PhysicsMutableControllerGame.FromSave(gameBytes);return accepted.Save();});
                Check("game-full-bytes-"+i,restored.AsSpan().SequenceEqual(gameBytes));
                restored=Measure("strict-host-load",i,()=>DevelopmentOwner.Load(input,new PhysicsMutableControllerGame(),Logic).Save());
                Check("host-full-bytes-"+i,restored.AsSpan().SequenceEqual(input));
            }
            var game=accepted!;var session=game.Session;byte[] sessionBytes=session.Save();
            Check("fixed-stage-tick228",game.Tick==228&&session.State.StepProgress is not null&&session.StepTarget is not null);
            for(int i=0;i<10;i++)
            {
                Check("fork-full-bytes-"+i,Measure("owned-game-fork",i,()=>game.Fork().Save()).AsSpan().SequenceEqual(gameBytes));
                Check("session-fork-full-bytes-"+i,Measure("owned-session-fork",i,()=>session.Fork().Save()).AsSpan().SequenceEqual(sessionBytes));
                Check("session-save-full-bytes-"+i,Measure("accepted-session-save",i,session.Save).AsSpan().SequenceEqual(sessionBytes));
            }
            File.WriteAllBytes(Path.Combine(output,"game.bin"),game.Save());File.WriteAllBytes(Path.Combine(output,"session.bin"),session.Save());
            if(verify)ControllerOwnershipChecks.Run(input,Check);
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        if(output is not null&&Directory.Exists(output))File.WriteAllBytes(Path.Combine(output,"report.json"),JsonSerializer.SerializeToUtf8Bytes(new ProbeReport(failure is null?"passed":"failed",failure,Environment.ProcessId,
            RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",input.Length,DevelopmentFormat.Hash(input),"In-process warm initial fixture, strict complete replay/canonical checks included; elapsed and whole-process managed allocations; no GUI/wire/GPU or Build time",measurements.ToArray(),checks.ToArray()),ProbeJson.Default.ProbeReport));
        return failure is null?0:1;
    }
}
