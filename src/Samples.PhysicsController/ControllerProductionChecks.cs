using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;
using Engine.Physics;

namespace Samples.PhysicsController;

internal sealed record ControllerProductionCheck(string Name,bool Passed);
internal sealed record ControllerProductionCase(string Profile,bool Stabilized,int Checks,long StartTick,long EndTick,string PendingSha256,string FinalSha256);
internal sealed record ControllerProductionReport(string Status,string? Failure,int ProcessId,string Runtime,int Checks,string Operation,
    ControllerProductionCase[] Cases,ControllerProductionCheck[] Results,string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(ControllerProductionReport))]
internal partial class ControllerProductionJson:JsonSerializerContext;

/// <summary>Short owner/production-boundary checks. The existing numeric fixtures and acceptance thresholds are unchanged.</summary>
internal static class ControllerProductionChecks
{
    private static readonly List<ControllerProductionCheck> checks=[];
    private static readonly List<ControllerProductionCase> cases=[];
    private static readonly string Source="public static class ReloadGameplay { public static long Step(long stateRaw,long deltaRaw)=>checked(stateRaw + deltaRaw); }";
    private static long Add(long state,long delta)=>checked(state+delta);
    private static DevelopmentCommand Command(string action)=>new(action,[]);
    private static void Exec(PhysicsControllerGame game,DevelopmentCommand command)=>game.Execute(command,Add);
    private static void Check(string name,bool passed)
    { checks.Add(new(name,passed)); if(!passed) throw new InvalidOperationException("Check failed: "+name); }
    private static void Equal(string name,byte[] expected,byte[] actual)=>Check(name,expected.AsSpan().SequenceEqual(actual));
    private static void RejectHeld(string name,PhysicsControllerGame game,Action action,string? expectedCode=null)
    {
        byte[] before=game.Save(); string? code=null;
        try { action(); }
        catch(DevelopmentException e) { code=e.Message; }
        catch(RigidBodyException e) { code=e.Code; }
        catch(InvalidOperationException e) { code=e.Message; }
        Check(name+"-rejected",code is not null && (expectedCode is null || code==expectedCode)); Equal(name+"-whole-game-held",before,game.Save());
    }
    internal static int Run(string[] args)
    {
        string? output=null,resume=null; bool verify=false,stabilized=false,modeSpecified=false; PhysicsControllerProfile? selected=null;
        try
        {
            for(int i=0;i<args.Length;i++) switch(args[i])
            {
                case "--verify":verify=true;break; case "--resume":resume=Path.GetFullPath(args[++i]);break;
                case "--output":output=Path.GetFullPath(args[++i]);break; case "--game-profile":selected=DevelopmentProgram.ParseProfile(args[++i]);break;
                case "--stabilized":stabilized=DevelopmentProgram.ParseMode(args[++i]);modeSpecified=true;break;
                default:throw new ArgumentException("Unknown verification option "+args[i]);
            }
            if(output is null || verify==(resume is not null) || Path.Exists(output) || !verify && (selected is not null || modeSpecified) || selected is null && modeSpecified)
                throw new ArgumentException("Use --verify --output <new> [--game-profile dynamic16|joint18|yaw17 --stabilized true|false], or --resume <pending.game> --output <new>.");
            Directory.CreateDirectory(output);
        }
        catch(Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        checks.Clear(); cases.Clear(); string? failure=null;
        try
        {
            if(resume is not null) Resume(resume,output!);
            else if(selected is {} profile) Verify(profile,stabilized,output!);
            else foreach(var item in new[]{(PhysicsControllerProfile.Dynamic16,false),(PhysicsControllerProfile.Dynamic16,true),(PhysicsControllerProfile.Joint18,false),(PhysicsControllerProfile.Joint18,true),(PhysicsControllerProfile.Yaw17,false)})
            {
                string child=Path.Combine(output!,item.Item1.ToString()+"-"+(item.Item2?"stabilized":"legacy")); Directory.CreateDirectory(child); Verify(item.Item1,item.Item2,child);
            }
        }
        catch(Exception e) { failure=e.ToString(); Console.Error.WriteLine(failure); }
        var report=new ControllerProductionReport(failure is null?"passed":"failed",failure,Environment.ProcessId,RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",checks.Count,resume is null?"verify":"resume",
            cases.ToArray(),checks.ToArray(),"Short production owner/explicit profile and mode/full numeric and primary tape/DEVHOST boundary checks; eight numeric Steps per case. No numeric oracle changes, long matrix, general quality, ARM64 or real-time64 certification.");
        File.WriteAllBytes(Path.Combine(output!,"report.json"),JsonSerializer.SerializeToUtf8Bytes(report,ControllerProductionJson.Default.ControllerProductionReport));
        Console.WriteLine(failure??("Controller production checks="+checks.Count.ToString(CultureInfo.InvariantCulture))); return failure is null?0:1;
    }
    private static void Pending(PhysicsControllerGame game)
    { Exec(game,Command(game.ControllerProfile==PhysicsControllerProfile.Yaw17?"yaw-right":"right")); }
    private static void Advance(PhysicsControllerGame game)
    { for(int i=0;i<8;i++) Exec(game,Command("step")); }
    private static void Verify(PhysicsControllerProfile profile,bool stabilized,string output)
    {
        int firstCheck=checks.Count; var game=new PhysicsControllerGame(profile,stabilized); byte[] initialNumeric=game.NumericBytes;
        Check("explicit-profile-mode",game.ControllerProfile==profile && game.Stabilized==stabilized && game.Tick==0 && game.Profile.Contains(profile.ToString().ToLowerInvariant(),StringComparison.Ordinal));
        Pending(game); byte[] pending=game.Save(); File.WriteAllBytes(Path.Combine(output,"pending.game"),pending);
        Check("owned-pending",game.PendingCount==1); Equal("pending-fullsave-roundtrip",pending,PhysicsControllerGame.FromSave(pending).Save());
        Check("readonly-inspect",game.Inspect().SelectMany(e=>e.Fields).All(f=>!f.Writable));
        using(var json=JsonDocument.Parse(game.StateInspectJson()))
            Check("inspect-profile-mode-and-pending",json.RootElement.GetProperty("profile").GetString()==profile.ToString() && json.RootElement.GetProperty("stabilized").GetBoolean()==stabilized
                && json.RootElement.GetProperty("identityKind").GetString()=="fixed-presentation-mirror" && json.RootElement.GetProperty(profile==PhysicsControllerProfile.Yaw17?"pendingTarget":"pendingInput").ValueKind==JsonValueKind.Object);
        var fork=(PhysicsControllerGame)game.Fork(); Equal("fork-complete-identity",pending,fork.Save());
        Exec(fork,Command(profile==PhysicsControllerProfile.Yaw17?"clear-target":"clear-input")); Check("fork-independent-pending",fork.PendingCount==0 && game.PendingCount==1); Equal("fork-mutation-held-original",pending,game.Save());
        var savedCopy=game.Save(); savedCopy[0]^=1; Equal("returned-save-array-isolated",pending,game.Save());
        var numericCopy=game.NumericBytes; numericCopy[0]^=1; Equal("returned-numeric-array-isolated",pending,game.Save());
        var observation=game.Observe(); var mirrors=observation.Entities; mirrors[0]=mirrors[0] with{Index=999};
        Check("observation-mirror-array-isolated",observation.Entities[0].Index!=999 && !ReferenceEquals(observation.Physics,observation.Physics)); Equal("observation-held-original",pending,game.Save());
        Advance(game); Check("single-owner-eight-steps",game.Tick==8 && game.Score==8 && game.PendingCount==0 && game.Observe().Physics.Tick==(profile==PhysicsControllerProfile.Yaw17?0:8));
        byte[] expected=game.Save(); File.WriteAllBytes(Path.Combine(output,"expected.game"),expected);
        Equal("external-load-full-primary-replay",expected,PhysicsControllerGame.FromSave(expected).Save()); Check("full-replay",game.Replay()); Equal("full-replay-bytes",expected,game.Save());
        byte[] corrupt=expected.ToArray(); corrupt[^1]^=1;
        RejectHeld("corrupt-save",game,()=>_=game.Load(corrupt),"CONTROLLER_GAME_SAVE_HASH");
        byte[] badMode=expected.ToArray(); badMode[16]=stabilized?(byte)0:(byte)1; SHA256.HashData(badMode.AsSpan(0,badMode.Length-32),badMode.AsSpan(badMode.Length-32));
        RejectHeld("rehashed-mode-mismatch",game,()=>_=PhysicsControllerGame.FromSave(badMode),"CONTROLLER_GAME_SAVE_MODE");
        var otherProfile=profile==PhysicsControllerProfile.Dynamic16?PhysicsControllerProfile.Joint18:PhysicsControllerProfile.Dynamic16;
        RejectHeld("wrong-profile-instance-load",game,()=>_=game.Load(new PhysicsControllerGame(otherProfile,false).Save()),"CONTROLLER_GAME_SAVE_PROFILE");
        if(profile!=PhysicsControllerProfile.Yaw17) RejectHeld("wrong-mode-instance-load",game,()=>_=game.Load(new PhysicsControllerGame(profile,!stabilized).Save()),"CONTROLLER_GAME_SAVE_PROFILE");
        else RejectHeld("yaw-stabilized-constructor",game,()=>_=new PhysicsControllerGame(profile,true),"CONTROLLER_GAME_YAW_STABILIZATION_UNSUPPORTED");
        RejectHeld("incompatible-profile-command",game,()=>Exec(game,Command(profile==PhysicsControllerProfile.Yaw17?"right":"yaw-right")),profile==PhysicsControllerProfile.Yaw17?"CONTROLLER_GAME_YAW_WALK_UNSUPPORTED":"CONTROLLER_GAME_YAW_PROFILE_REQUIRED");
        RejectHeld("logic-failure",game,()=>game.Execute(Command("step"),(_,_)=>throw new InvalidOperationException("fixture-logic-failure")),"fixture-logic-failure");
        if(profile!=PhysicsControllerProfile.Yaw17) RejectHeld("invalid-input",game,()=>Exec(game,PhysicsControllerGame.InputCommand(new(new(0,1,0)))));
        DevHost(game,profile,stabilized);
        Exec(game,Command("reset")); Check("reset-retains-authored-profile-mode",game.ControllerProfile==profile && game.Stabilized==stabilized && game.Tick==0 && game.Score==0 && game.PendingCount==0);
        Equal("reset-authored-numeric-initial",initialNumeric,game.NumericBytes); Equal("reset-complete-tape-roundtrip",game.Save(),PhysicsControllerGame.FromSave(game.Save()).Save());
        cases.Add(new(profile.ToString(),stabilized,checks.Count-firstCheck,0,8,DevelopmentFormat.Hash(pending),DevelopmentFormat.Hash(expected)));
    }
    private static void DevHost(PhysicsControllerGame game,PhysicsControllerProfile profile,bool stabilized)
    {
        var owner=new DevelopmentOwner(game,Source); owner=owner.Prepare(Command("play"),Add).Prepare(Command("pause"),Add);
        byte[] saved=owner.Save(); var restored=DevelopmentOwner.Load(saved,game,Add);
        Equal("devhost-complete-save-load",saved,restored.Save());
        var loaded=(PhysicsControllerGame)restored.Game; Check("devhost-paused-selected-profile-mode",restored.Control.RunMode=="paused" && loaded.ControllerProfile==profile && loaded.Stabilized==stabilized);
        restored=restored.Prepare(Command("replay"),Add); Equal("devhost-replay-complete-owner",saved,restored.Save());
        byte[] before=owner.Save(); bool refused=false;
        try { _=DevelopmentOwner.Load(saved,new PhysicsControllerGame(profile==PhysicsControllerProfile.Dynamic16?PhysicsControllerProfile.Joint18:PhysicsControllerProfile.Dynamic16,false),Add); }
        catch(DevelopmentException) { refused=true; }
        Check("devhost-wrong-profile-refused",refused); Equal("devhost-refusal-held-owner",before,owner.Save());
    }
    private static void Resume(string path,string output)
    {
        int firstCheck=checks.Count; byte[] pending=File.ReadAllBytes(path); var game=PhysicsControllerGame.FromSave(pending); long tick=game.Tick;
        Equal("resume-complete-pending",pending,game.Save()); Check("resume-real-pending",game.PendingCount==1);
        Advance(game); byte[] resumed=game.Save(); File.WriteAllBytes(Path.Combine(output,"resumed.game"),resumed);
        Check("resume-eight-owner-ticks",game.Tick==tick+8); Equal("resume-canonical-full-tape",resumed,PhysicsControllerGame.FromSave(resumed).Save());
        string expected=Path.Combine(Path.GetDirectoryName(path)!,"expected.game"); if(File.Exists(expected)) Equal("resume-full-bytes-match-producer",File.ReadAllBytes(expected),resumed);
        cases.Add(new(game.ControllerProfile.ToString(),game.Stabilized,checks.Count-firstCheck,tick,game.Tick,DevelopmentFormat.Hash(pending),DevelopmentFormat.Hash(resumed)));
    }
}
