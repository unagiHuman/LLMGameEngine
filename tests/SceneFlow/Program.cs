using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Gameplay;
using Engine.Gameplay.Scene;

if (args.Length != 1) throw new ArgumentException("new-output"); string output = Path.GetFullPath(args[0]); GameFormat.NewDirectory(output); int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void Bad(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
GameplaySceneDefinition<Probe> D(string key = "a", int version = 1) => new(key, version, () => new(), bytes => new() { Value = bytes.Span[0] });
Bad("SCENE_FLOW_KEY", () => D("Bad")); Bad("SCENE_FLOW_VERSION", () => D(version:0));
Bad("SCENE_FLOW_REGISTRY", () => new GameplaySceneFlow<Probe>([], "a")); Bad("SCENE_FLOW_REGISTRY", () => new GameplaySceneFlow<Probe>([D(),D()], "a"));
Bad("SCENE_FLOW_REGISTRY", () => new GameplaySceneFlow<Probe>(Enumerable.Range(0,65).Select(i => D("s"+i)), "s0"));
Bad("SCENE_FLOW_UNKNOWN", () => new GameplaySceneFlow<Probe>([D()], "missing"));
using var flow = new GameplaySceneFlow<Probe>([D(),D("b")], "a"); var first = flow.Current;
Check(flow.Phase == GameplayPhase.Title && flow.Revision == 0 && flow.Activation == 1, "title starts with a real owned scene");
Check(!flow.Step(s => s.Value++), "title suppresses gameplay updates");
Bad("SCENE_FLOW_TRANSITION", flow.Pause); Bad("SCENE_FLOW_TRANSITION", flow.Retry); Bad("SCENE_FLOW_TRANSITION", flow.EndGame);
flow.Start(); Check(flow.Step(s => s.Value++) && flow.Current.Value == 1 && flow.Revision == 1, "play executes updates without changing flow revision");
Bad("SCENE_FLOW_TRANSITION", flow.Start); flow.Pause(); byte[] paused = flow.Save();
for (int i=0;i<4;i++) flow.Step(s => s.Value++);
Check(flow.Save().SequenceEqual(paused) && ReferenceEquals(first,flow.Current), "pause freezes game and scene ownership");
Bad("SCENE_FLOW_TRANSITION", flow.EndGame); flow.Resume(); flow.EndGame();
Check(!flow.Step(s => s.Value++) && flow.Phase == GameplayPhase.GameOver, "game over suppresses updates");
flow.Retry(); Check(first.Disposals == 1 && flow.Current.Value == 0 && flow.Phase == GameplayPhase.Play && flow.Activation == 2, "retry creates a fresh scene and retires old owner once");
var retry = flow.Current; flow.Switch("b"); Check(retry.Disposals == 1 && flow.SceneKey == "b" && flow.Activation == 3, "switch changes registered scene and lifetime");
byte[] before = flow.Save(); Bad("SCENE_FLOW_UNKNOWN", () => flow.Switch("missing")); Bad("SCENE_FLOW_PHASE", () => flow.Switch("a",GameplayPhase.Pause));
Check(flow.Save().SequenceEqual(before) && flow.Current.Disposals == 0, "failed switch retains state and resources");
var retired = flow.Current; long token = flow.Activation; flow.Restore(paused);
Check(retired.Disposals == 1 && flow.SceneKey == "a" && flow.Phase == GameplayPhase.Pause && flow.Current.Value == 1 && flow.Revision == 2 && flow.Activation == token+1, "restore reinstates saved state with fresh local lifetime");
Check(flow.Save().SequenceEqual(paused), "save after restore retains canonical metadata and payload");
byte[] corrupt = paused.ToArray(); corrupt[^1] ^= 1; Bad("SCENE_FLOW_PAYLOAD_HASH", () => flow.Restore(corrupt));
corrupt = paused.ToArray(); corrupt[0] ^= 1; Bad("SCENE_FLOW_PAYLOAD_VERSION", () => flow.Restore(corrupt));
Bad("SCENE_FLOW_PAYLOAD_BOUNDS", () => flow.Restore(new byte[47]));
corrupt = paused.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(corrupt.AsSpan(8),int.MaxValue); SHA256.HashData(corrupt.AsSpan(0,corrupt.Length-32)).CopyTo(corrupt.AsSpan(corrupt.Length-32));
Bad("SCENE_FLOW_PAYLOAD_FORMAT", () => flow.Restore(corrupt)); Check(flow.Save().SequenceEqual(paused), "parse failures preserve accepted scene bytes");
using (var incompatible = new GameplaySceneFlow<Probe>([D(version:2),D("b")], "a")) { Bad("SCENE_FLOW_CONTRACT", () => incompatible.Restore(paused)); Check(incompatible.Revision==0, "registry contract mismatch does not publish"); }
Bad("SCENE_FLOW_REENTRANT", () => { flow.Resume(); flow.Step(_ => flow.Pause()); }); Check(flow.Phase==GameplayPhase.Play, "failed reentrant update leaves flow transition untouched");
Bad("SCENE_FLOW_REENTRANT", () => flow.Step(_ => flow.Save()));
Exception? threadError=null; var worker = new Thread(() => { try { flow.Pause(); } catch(Exception e) { threadError=e; } }); worker.Start(); worker.Join();
Check(threadError is GameException { Code:"SCENE_FLOW_THREAD" }, "cross thread mutation rejected");
flow.ReturnToTitle(); Check(flow.Phase==GameplayPhase.Title && flow.SceneKey=="a" && flow.Current.Value==0, "return title constructs fresh initial scene");
Probe? candidate = null; bool fail = false, restoreFail = false;
using var guarded = new GameplaySceneFlow<Probe>([D(), new("bad",1,() => candidate=new(), bytes => restoreFail ? throw new Exception("restore-fault") : candidate=new(), p => { if(fail) throw new Exception("validate-fault"); })], "a");
guarded.Switch("bad"); byte[] badSave = guarded.Save(); guarded.Switch("a"); byte[] accepted = guarded.Save(); var acceptedOwner = guarded.Current; fail=true;
try { guarded.Switch("bad"); throw new Exception("accepted candidate"); } catch(Exception e) when(e.Message=="validate-fault") { Check(candidate!.Disposals==1, "failed validation disposes candidate"); }
Check(ReferenceEquals(guarded.Current,acceptedOwner) && guarded.Save().SequenceEqual(accepted) && acceptedOwner.Disposals==0, "candidate failure retains current owner and metadata");
try { guarded.Restore(badSave); throw new Exception("accepted restore"); } catch(Exception e) when(e.Message=="validate-fault") { Check(candidate!.Disposals==1 && guarded.Save().SequenceEqual(accepted), "restore validation failure retires only candidate"); }
restoreFail=true;
try { guarded.Restore(badSave); throw new Exception("accepted factory"); } catch(Exception e) when(e.Message=="restore-fault") { Check(guarded.Save().SequenceEqual(accepted), "restore factory fault retains accepted bytes"); }
using var nullFlow = new GameplaySceneFlow<Probe>([D(),new("null",1,()=>null!,_=>null!)],"a"); Bad("SCENE_FLOW_FACTORY_NULL",()=>nullFlow.Switch("null"));
Probe? alias=null; using var aliasFlow = new GameplaySceneFlow<Probe>([new("a",1,()=>alias ?? new(),_=>alias!)],"a"); alias=aliasFlow.Current;
Bad("SCENE_FLOW_FACTORY_ALIAS",()=>aliasFlow.Switch("a")); Check(alias.Disposals==0, "factory alias rejection cannot dispose active scene");
var cleanup = new GameplaySceneFlow<Probe>([D(),D("b")],"a"); var throws = cleanup.Current; throws.ThrowDispose=true; cleanup.Switch("b");
Check(cleanup.SceneKey=="b" && cleanup.LastCleanupError?.Message=="dispose-fault" && throws.Disposals==1, "retirement fault reports committed switch");
var last=cleanup.Current; cleanup.Dispose(); cleanup.Dispose(); Check(last.Disposals==1, "host dispose is idempotent");
try { _=cleanup.Current; throw new Exception("disposed access"); } catch(ObjectDisposedException) { Check(true,"disposed host rejects use"); }
var large = new GameplaySceneFlow<Probe>([new("a",1,()=>new(){ Large=true },_=>new())],"a"); Bad("SCENE_FLOW_PAYLOAD_BOUNDS",()=>large.Save()); large.Dispose();
using (var game = new GameplaySceneFlow<FlowLevel>(FlowLevel.Definitions(),"blue"))
{
    byte[] title=game.Save(); for(int i=0;i<3;i++)game.Step(s=>s.Tick()); Check(game.Save().SequenceEqual(title),"actual title freezes physics and kit timer");
    game.Start(); for(int i=0;i<7;i++)game.Step(s=>s.Tick()); game.Pause(); byte[] saved=game.Save();
    for(int i=0;i<5;i++)game.Step(s=>s.Tick()); Check(game.Current.Physics.Tick==28 && game.Current.Score==7 && game.Current.TimeLeft==13 && game.Save().SequenceEqual(saved),"actual pause freezes both existing owners");
    game.Resume(); for(int i=0;i<6;i++)game.Step(s=>s.Tick()); byte[] expected=game.Save();
    var old=game.Current; game.Restore(saved); Check(old.IsDisposed && game.Current.Physics.Tick==28 && game.Current.Score==7,"game checkpoint stages physics and Logic before scene publication");
    game.Resume(); for(int i=0;i<6;i++)game.Step(s=>s.Tick()); Check(game.Save().SequenceEqual(expected),"continued real physics and kit timer match resumed bytes");
    game.Switch("red"); Check(game.Current.Variant==2 && game.Current.Score==0 && game.Current.Physics.Tick==0,"different geometry/physics scene loads cleanly");
    for(int i=0;i<20;i++)game.Step(s=>s.Tick()); game.EndGame(); game.Retry(); Check(game.Current.TimeLeft==20 && game.Current.Score==0 && game.Current.Variant==2,"retry resets actual game owners in current scene");
    game.Restore(saved); File.WriteAllBytes(Path.Combine(output,"checkpoint.bin"),game.Save()); File.WriteAllBytes(Path.Combine(output,"physics.bin"),game.Current.Physics.Save()); File.WriteAllBytes(Path.Combine(output,"logic.bin"),game.Current.World.Save());
}
Check(FlowLevel.Created==FlowLevel.Disposed,"all real scene owners retired");
Console.WriteLine($"Scene flow: {checks} checks passed; real owners {FlowLevel.Created}/{FlowLevel.Disposed}.");
internal sealed class Probe : IGameplayScene
{
    public byte Value; public bool ThrowDispose, Large; public int Disposals;
    public byte[] Save()=>Large ? new byte[GameplaySceneFlow<Probe>.MaximumSceneBytes+1] : [Value];
    public void Dispose() { Disposals++; if(ThrowDispose)throw new Exception("dispose-fault"); }
}
