using Engine.Gameplay;
using Engine.Gameplay.Probe;
using Engine.Core.Numerics.Prototypes;
using Samples.GravityGate;
using System.Text;
using System.Text.Json;

static class Program
{
    static string Arg(string[] args, string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : throw new GameException("CLI_ARGUMENT_" + name); }
    static int Main(string[] args)
    {
        try { Run(Arg(args, "--suite"), Arg(args, "--details"), Arg(args, "--output")); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e is GameException g ? g.Code : e.ToString()); return 1; }
    }
    static void Run(string fixture, string details, string output)
    {
        GameFormat.NewDirectory(output); using var fixtureDoc = GameFormat.ParseStrict(File.ReadAllBytes(fixture)); using var detailsDoc = GameFormat.ParseStrict(File.ReadAllBytes(details));
        var checks = new List<GameCheck>(); var failures = new List<GameFailure>(); var physical = new List<PhysicsRow>(); var gameRows = new List<GameStateRow>(); var module = new GravityGateModule();
        void Check(string name, bool value, string detail = "") => checks.Add(new(name, value, detail));
        var tapes = new Dictionary<string, InputTape>(); var scene = module.CreateScene();
        // These frozen formula/hash fixtures describe the explicit legacy 64 Hz profile.
        GameSession LegacySession(InputTape tape, bool liveInput = false) => new(module, scene, tape, liveInput, 64);
        foreach (string variant in new[] { "freefall", "closed", "open" })
        {
            var tape = GravityGateModule.Tape(variant); tapes[variant] = tape; GameEvidence.Write(Path.Combine(output, "input-" + variant + ".json"), tape, GameJson.Default.InputTape);
            SphereBody body = scene.InitialBody; bool gate = false; long held = 0; int firstFloor = 0, firstGate = 0, firstGoal = 0;
            foreach (var frame in tape.Frames)
            {
                foreach (var e in frame.Events) { if (e.Action == "drive") held = e.ValueRaw; else if (e.Edge == "down") gate = !gate; }
                var temporary = LegacySession(tape).State with { GateOpen = gate };
                var step = SpherePhysics.Advance(body, module.Colliders(scene, temporary), held); body = step.Body;
                if (firstFloor == 0 && step.Contacts.Any(x => x.ColliderId == "floor")) firstFloor = (int)frame.Tick;
                if (firstGate == 0 && step.Contacts.Any(x => x.ColliderId == GravityGateModule.GateId)) firstGate = (int)frame.Tick;
                if (firstGoal == 0 && module.IsGoal(body)) firstGoal = (int)frame.Tick;
                physical.Add(PhysicsRow.Create(variant, frame.Tick, body, gate, module.IsGoal(body), step.Contacts));
                if (variant == "freefall" && frame.Tick < 53) Check("freefall-formula-" + frame.Tick, body.Position.YRaw == 3 * Fix64.Scale - frame.Tick * (frame.Tick + 1) * Fix64.Scale / 1024);
                if (variant == "open" && frame.Tick == 32) Check("open-x32", body.Position.XRaw == GameFormat.Raw(fixtureDoc.RootElement.GetProperty("physics").GetProperty("openX32Raw").GetString()!));
                if (variant == "open" && frame.Tick == 100) Check("open-x100", body.Position.XRaw == GameFormat.Raw(fixtureDoc.RootElement.GetProperty("physics").GetProperty("openX100Raw").GetString()!));
            }
            Check(variant + "-floor53", firstFloor == 53);
            if (variant == "closed") { Check("closed-gate56", firstGate == 56); Check("closed-no-goal", firstGoal == 0 && body.Position.XRaw == -Fix64.Scale / 2); }
            if (variant == "open") Check("open-clear112", firstGoal == 112);
        }
        foreach (var c in detailsDoc.RootElement.GetProperty("physics").GetProperty("cases").EnumerateArray())
        {
            RawVector Vector(string name) { var a = c.GetProperty(name).EnumerateArray().Select(x => GameFormat.Raw(x.GetString()!)).ToArray(); return new(a[0], a[1], a[2]); }
            var body = scene.InitialBody with { Position = Vector("centerRaw"), Velocity = new(0,0,0) }; var step = SpherePhysics.ResolveContact(body, scene.Boxes[0]); string id = c.GetProperty("id").GetString()!;
            Check(id + "-contact", (step.Contacts.Length != 0) == c.GetProperty("contact").GetBoolean());
            long distance = (long)SpherePhysics.SqrtNearest(SpherePhysics.SquaredDistance(body.Position, SpherePhysics.Closest(body.Position, scene.Boxes[0])));
            Check(id + "-distance", distance == GameFormat.Raw(c.GetProperty("distanceRaw").GetString()!));
            if (c.TryGetProperty("normalRaw", out _)) { Check(id + "-normal", step.Contacts[0].Normal == Vector("normalRaw")); Check(id + "-position", step.Body.Position == Vector("correctedCenterRaw")); }
        }
        var belowFloor = scene.InitialBody with { Position = new(0, Fix64.Scale / 8, 0), Velocity = new(0, Fix64.Scale / 4, 0) }; var floorResult = SpherePhysics.Advance(belowFloor, [], 0);
        Check("floor-outward-velocity-preserved", floorResult.Body.Position.YRaw == Fix64.Scale / 4 && floorResult.Body.Velocity.YRaw == Fix64.Scale / 8 && belowFloor.Position.YRaw == Fix64.Scale / 8);
        var host = LegacySession(tapes["open"]); string initial = GameFormat.Canonical(host.State); Check("title-start", host.Handle(new(host.NextUiSequence, "start")).Applied);
        GameSave? save64 = null;
        for (int t = 1; t <= 160; t++) { if (host.State.Phase == "playing") { if(host.Pending.Length==0) host.Queue(tapes["open"].Frames[t - 1]); Check("game-step-" + t, host.Advance().Applied); } if (t == 64) { host.Queue(tapes["open"].Frames[64]); save64 = host.Snapshot(); GameSaveStore.Write(Path.Combine(output, "save-tick64.json"), save64); } if (t == 65 && host.Pending.Length != 0) throw new GameException("PROBE_PENDING_BUG"); gameRows.Add(new("open", t, host.State.Tick, GameFormat.Canonical(host.State), GameFormat.Hash(GameFormat.Canonical(host.State)))); }
        Check("game-stop112", host.State.Tick == 112 && host.State.Phase == "goal" && host.State.Body.Position.XRaw == 13019119616);
        var resume = LegacySession(tapes["open"]); Check("restore64", resume.Restore(save64!).Applied); for (int t = 65; t <= 112; t++) { if (resume.Pending.Length == 0) resume.Queue(tapes["open"].Frames[t - 1]); Check("resume-step-" + t, resume.Advance().Applied); Check("resume-exact-" + t, GameFormat.Canonical(resume.State) == gameRows[t - 1].CanonicalState); }
        string final = GameFormat.Canonical(host.State); Check("reset-initial", host.Handle(new(host.NextUiSequence, "reset")).Applied && GameFormat.Canonical(host.State) == initial); var resetSave = host.Snapshot(); var resetRestored = LegacySession(tapes["open"]); Check("reset-restore-ui-sequence", resetRestored.Restore(resetSave).Applied && resetRestored.NextUiSequence == host.NextUiSequence);
        void RejectSave(string name, GameSave bad)
        {
            bad = bad with { StateSha256 = GameFormat.Hash(GameFormat.Canonical(bad.State)), ContentSha256 = "" }; bad = bad with { ContentSha256 = GameFormat.SaveHash(bad) };
            string before = GameEvidence.SnapshotCanonical(host); var result = host.Restore(bad); string after = GameEvidence.SnapshotCanonical(host); failures.Add(new(name, result.Code ?? "accepted", before, after, before == after)); Check(name, !result.Applied && before == after);
        }
        RejectSave("save-scene", save64! with { State = save64!.State with { SceneSha256 = new('a',64) } });
        RejectSave("save-binding", save64! with { State = save64!.State with { BindingSha256 = new('b',64) } });
        RejectSave("save-numeric", save64! with { State = save64!.State with { PhysicsContract = "bad" } });
        RejectSave("save-version", save64! with { SchemaVersion = 999 });
        RejectSave("save-null-pending", save64! with { Pending = [null!] });
        RejectSave("save-null-pending-events", save64! with { Pending = [new(65,null!)] });
        RejectSave("save-null-tape-profile", save64! with { InputTape = save64!.InputTape with { Profile = null! } });
        RejectSave("save-null-tape-raw", save64! with { InputTape = save64!.InputTape with { RawPackets = [null!] } });
        RejectSave("save-input-cursor",save64! with{State=save64!.State with{InputSequence=0}});
        RejectSave("save-grounded-invalid",save64! with{State=save64!.State with{Body=save64.State.Body with{Position=new(0,3*Fix64.Scale,0),Grounded=true}}});
        RejectSave("save-contact-id-invalid",save64! with{State=save64!.State with{Body=save64.State.Body with{LastContactId="unknown"}}});
        var closed64=LegacySession(tapes["closed"]);closed64.Handle(new(1,"start"));for(int t=1;t<=64;t++)closed64.Step(tapes["closed"].Frames[t-1]);var closedSave=closed64.Snapshot();var penetrated=closedSave with{State=closedSave.State with{Body=closedSave.State.Body with{Position=new(0,Fix64.Scale,0),Grounded=false,LastContactId=null}}};penetrated=penetrated with{StateSha256=GameFormat.Hash(GameFormat.Canonical(penetrated.State)),ContentSha256=""};penetrated=penetrated with{ContentSha256=GameFormat.SaveHash(penetrated)};string closedBefore=GameEvidence.SnapshotCanonical(closed64);var penetrationResult=closed64.Restore(penetrated);string closedAfter=GameEvidence.SnapshotCanonical(closed64);failures.Add(new("save-enabled-gate-penetration",penetrationResult.Code??"accepted",closedBefore,closedAfter,closedBefore==closedAfter));Check("save-enabled-gate-penetration",!penetrationResult.Applied&&closedBefore==closedAfter);
        void Reject(string name, Action action) { try { action(); Check(name,false,"accepted"); } catch(GameException e) { Check(name,true,e.Code); } }
        Reject("input-out-of-sequence", () => new InputRouter(InputRouter.Default).Route(new(2,1,"keyboard","synthetic","right",1,"down")));
        Reject("input-out-of-range", () => new InputRouter(InputRouter.Default).Route(new(1,1,"keyboard","synthetic","right",2,"down")));
        var wrongFrames = tapes["open"].Frames.ToArray(); wrongFrames[0] = new(1,[new(1,"drive",0,"down")]); Reject("input-raw-action-tamper", () => InputRouter.ValidateTape(tapes["open"] with { Frames = wrongFrames }));
        var wrongRaw = tapes["open"].RawPackets.ToArray(); wrongRaw[0] = wrongRaw[0] with { Value = 0 }; Reject("input-raw-packet-tamper", () => InputRouter.ValidateTape(tapes["open"] with { RawPackets = wrongRaw }));
        Reject("json-duplicate-nested", () => { using var doc = GameFormat.ParseStrict(Encoding.UTF8.GetBytes("{\"a\":{\"x\":1,\"x\":2}}")); });
        Reject("physics-floor-conflicting-box",()=>SpherePhysics.Advance(scene.InitialBody with{Position=new(0,Fix64.Scale/4,0),Velocity=new(0,0,0)},[new("65000000-0000-4000-8000-000000000002",new(0,Fix64.Scale/2,0),new(Fix64.Scale,Fix64.Scale/2,Fix64.Scale),true)],0));
        var badHash = save64! with { ContentSha256 = new('0',64) }; string oldSnapshot = GameEvidence.SnapshotCanonical(host); var hashResult = host.Restore(badHash); Check("save-hash", !hashResult.Applied && oldSnapshot == GameEvidence.SnapshotCanonical(host));
        var prefab = new GamePrefab(1,scene.PrefabId,scene.InitialBody,scene.Boxes); var overrideScene = ScenePrefab.Instantiate(prefab,scene.Id,scene.AssetManifestSha256,[new("body",1,"q32.32","-8589934592")]); Check("prefab-typed-override",overrideScene.InitialBody.Position.XRaw == -2*Fix64.Scale);
        Reject("prefab-invalid-override",() => ScenePrefab.Instantiate(prefab,scene.Id,scene.AssetManifestSha256,[new("body",99,"q32.32","1")]));
        string beforeTransition = GameEvidence.SnapshotCanonical(host); Check("scene-transition-invalid-hold", !host.Transition(scene with { SceneSha256 = new('c',64) }).Applied && GameEvidence.SnapshotCanonical(host)==beforeTransition); Check("scene-transition",host.Transition(overrideScene).Applied && host.State.Body.Position.XRaw == -2*Fix64.Scale);
        string workerCode=""; var worker = new Thread(() => { try { host.Queue(new(1,[])); } catch(GameException e) { workerCode=e.Code; } }); worker.Start(); worker.Join(); Check("owner-thread-queue-reject",workerCode=="GAME_WRONG_EXECUTION_THREAD");
        var legacyState=save64!.State with{SchemaVersion=1,Settings=new(0,"MobilePreview",true)};var legacy=new SaveV1(1,legacyState,save64.InputTape,false,save64.Pending,GameFormat.Hash(GameFormat.Canonical(legacyState)),"");legacy=legacy with{ContentSha256=GameFormat.Hash(JsonSerializer.Serialize(legacy,GameJson.Default.SaveV1))};string legacyPath=Path.Combine(output,"save-v1.json");GameEvidence.Write(legacyPath,legacy,GameJson.Default.SaveV1);var migrated=GameSaveStore.Read(legacyPath);Check("save-v1-migration-default",migrated.State.SchemaVersion==2&&migrated.State.Settings==new GameSettings(500,"Desktop",false)&&migrated.State.Body==save64.State.Body&&migrated.State.InputSequence==save64.State.InputSequence);Check("save-v1-migration-restore",LegacySession(tapes["open"]).Restore(migrated).Applied);
        var liveTape = GravityGateModule.Tape("freefall",0); var live = LegacySession(liveTape,true); live.Handle(new(1,"start")); var liveFull = GravityGateModule.Tape("open",2); var livePrefix = liveFull with { RawPackets=liveFull.RawPackets.Where(x=>x.Tick<=1).ToArray(), Frames=[liveFull.Frames[0]] }; Check("live-recording-bind",live.BindRecording(livePrefix).Applied); var liveSave = live.Snapshot();string liveCandidate=GameEvidence.SnapshotCanonical(live); var liveOther=LegacySession(liveSave.InputTape,true);string liveBefore=GameEvidence.SnapshotCanonical(liveOther); Check("live-save-pending-restore",liveOther.Restore(liveSave).Applied && GameEvidence.SnapshotCanonical(liveOther)==GameEvidence.SnapshotCanonical(live));string liveReady=GameEvidence.SnapshotCanonical(liveOther); Check("live-pending-suffix",live.Advance().Applied&&liveOther.Advance().Applied&&GameFormat.Canonical(live.State)==GameFormat.Canonical(liveOther.State));GameEvidence.Write(Path.Combine(output,"live-pending-observations.json"),new LivePendingObservation(liveCandidate,liveBefore,liveReady,GameEvidence.SnapshotCanonical(live),GameEvidence.SnapshotCanonical(liveOther)),EvidenceJson.Default.LivePendingObservation);
        RecordingLimits(module,scene,output,Check,Reject);
        var publication = CachePublicationSuite.Run(output,Check);
        var manifests = CacheSuite(output,Check,Reject,publication);
        var remapped=InputRouter.Default with{Bindings=InputRouter.Default.Bindings.Select(b=>b with{Control=b.Action=="drive"?"move":"open"}).ToArray()};var routed=new InputRouter(remapped);var observed=new List<RawInputPacket>();var routedFrames=new List<InputFrame>();long rawSequence=0;
        for(int t=1;t<=3;t++){var es=new List<ActionEvent>();void Route(string source,string control,int value,string edge,int repeats=1){var p=new RawInputPacket(++rawSequence,t,source,"explicit-synthetic-remapping-fixture",control,value,edge,RepeatCount:repeats);observed.Add(p);var e=routed.Route(p);if(e is not null)es.Add(e);}if(t==1){Route("controller","move",32767,"sample");Route("controller","open",1,"down");Route("controller","open",1,"down",2);}if(t==2){Route("controller","open",0,"up");Route("touch","move",-32768,"sample");Route("touch","open",1,"down");}if(t==3){Route("keyboard","move",1,"down");Route("keyboard","open",1,"down");}routedFrames.Add(new(t,es.ToArray()));}
        var remapTape=new InputTape(1,remapped,routed.BindingSha256,observed.ToArray(),routedFrames.ToArray());InputRouter.ValidateTape(remapTape);GameEvidence.Write(Path.Combine(output,"input-controller-touch-remap.json"),remapTape,GameJson.Default.InputTape);Check("input-remapping-three-adapters",remapTape.RawPackets.Length==8&&remapTape.Frames.Sum(x=>x.Events.Length)==6&&remapTape.Frames[0].Events[0].ValueRaw==Fix64.Scale&&remapTape.Frames[1].Events[0].ValueRaw==-Fix64.Scale);Check("controller-deadzone-quantization",InputRouter.Quantize(4096,InputRouter.Default.Bindings[2])==0&&InputRouter.Quantize(-32768,InputRouter.Default.Bindings[2])==-Fix64.Scale);
        GameEvidence.Write(Path.Combine(output,"physics-states.json"),physical.ToArray(),EvidenceJson.Default.PhysicsRowArray); GameEvidence.Write(Path.Combine(output,"game-states.json"),gameRows.ToArray(),EvidenceJson.Default.GameStateRowArray); GameEvidence.Write(Path.Combine(output,"negative-observations.json"),failures.ToArray(),EvidenceJson.Default.GameFailureArray); GameEvidence.Write(Path.Combine(output,"cache-manifest.json"),manifests,EvidenceJson.Default.AssetCacheManifestArray);
        var report = new GameReport(checks.All(x=>x.Passed)?"passed":"failed","Windows CPU limited one-sphere/static-AABB gameplay; pure160 vs GameSession112 distinct",Environment.ProcessId,GameEvidence.Identity(),checks.ToArray(),final,null,GameFormat.Hash(File.ReadAllBytes(fixture)),GameFormat.Hash(File.ReadAllBytes(details)),["GPU/native UI/audio not executed by CPU suite","physical controller/touch hardware not validated","general Physics G5/Mobile Metal XR G6/all-platform G7 not validated"]); GameEvidence.Write(Path.Combine(output,"report.json"),report,EvidenceJson.Default.GameReport); if(report.Status!="passed") throw new GameException("CPU_SUITE_FAILED");
    }
    static void RecordingLimits(GravityGateModule module,GameScene scene,string output,Action<string,bool,string> check,Action<string,Action> reject)
    {
        // Every packet has the longest numbers and texts; frames share the packets evenly.
        static InputTape Full(int packets,string control,string device)
        {
            var profile=new BindingProfile(1,InputRouter.Quantizer,[new("controller",control,"drive",0,-32768,32767)]);var router=new InputRouter(profile);var frames=new List<InputFrame>();int perFrame=packets/InputRouter.MaximumFrames;
            for(int tick=1;tick<=InputRouter.MaximumFrames;tick++){var events=new List<ActionEvent>();for(int i=0;i<perFrame;i++)events.Add(router.Route(new(router.Sequence+1,tick,"controller",device,control,-32768,"sample",int.MinValue,65535,int.MinValue,int.MinValue,int.MinValue,int.MinValue,int.MinValue))!);frames.Add(new(tick,[..events]));}
            return new(1,profile,router.BindingSha256,router.CaptureRaw(),[..frames]);
        }
        static bool Same(string path,GameSave save)=>GameSaveStore.Read(path).ContentSha256==save.ContentSha256&&GameFormat.SaveHash(GameSaveStore.Read(path))==save.ContentSha256;
        string file=Path.Combine(output,"save-full-tape.json");
        var two=Full(2*InputRouter.MaximumFrames,"leftX","xinput-user-0");var source=new GameSession(module,scene,two,false,64);var save=source.Snapshot();GameSaveStore.Write(file,save);
        check("save-two-inputs-each-frame",new FileInfo(file).Length>1_048_576&&Same(file,save)&&new GameSession(module,scene,two,false,64).Restore(GameSaveStore.Read(file)).Applied,new FileInfo(file).Length+" bytes");
        save=new GameSession(module,scene,Full(InputRouter.MaximumPackets,new('"',64),new('d',200)),false,64).Snapshot();GameSaveStore.Write(file,save);check("save-largest-tape",Same(file,save),new FileInfo(file).Length+" bytes");
        string kept=GameFormat.Hash(File.ReadAllBytes(file));var tooLarge=new GameSession(module,scene,Full(InputRouter.MaximumPackets,"leftX",new('d',2000)),false,64).Snapshot();
        reject("save-too-large",()=>GameSaveStore.Write(file,tooLarge));check("save-too-large-keeps-previous",GameFormat.Hash(File.ReadAllBytes(file))==kept&&Directory.GetFiles(output,"*.pending-*").Length==0,"");
        // A live game that reaches the last recordable frame pauses, saves and restores there; it never binds one frame more.
        var idle=GravityGateModule.Tape("freefall",InputRouter.MaximumFrames);var recorded=new GameSession(module,scene,idle,false,64);recorded.Handle(new(1,"start"));bool playable=!recorded.RecordingFull;
        foreach(var frame in idle.Frames){recorded.Queue(frame);playable&=recorded.Advance().Applied&&recorded.RecordingFull==(frame.Tick==InputRouter.MaximumFrames);}
        var end=recorded.Snapshot() with{LiveInput=true,ContentSha256=""};end=end with{ContentSha256=GameFormat.SaveHash(end)};var live=new GameSession(module,scene,GravityGateModule.Tape("freefall",0),true,64);
        check("recording-full-at-last-frame",playable&&live.Restore(end).Applied&&live.State.Phase=="playing"&&live.RecordingFull,"");
        check("recording-full-refuses-next-frame",live.BindRecording(idle with{Frames=[..idle.Frames,new(InputRouter.MaximumFrames+1,[])]}).Code=="INPUT_TAPE_SCHEMA","");
        bool paused=live.Handle(new(live.NextUiSequence,"pause")).Applied;GameSaveStore.Write(file,live.Snapshot());var again=new GameSession(module,scene,GravityGateModule.Tape("freefall",0),true,64);
        check("recording-full-pause-save-restore",paused&&again.Restore(GameSaveStore.Read(file)).Applied&&GameEvidence.SnapshotCanonical(again)==GameEvidence.SnapshotCanonical(live),"");
        check("recording-full-reset",again.Handle(new(again.NextUiSequence,"reset")).Applied&&again.State.Tick==0,"");
    }
    static AssetCacheManifest[] CacheSuite(string output, Action<string,bool,string> check,Action<string,Action> reject,CachePublicationSuite publication)
    {
        string source=Path.Combine(output,"cache-source"); Directory.CreateDirectory(source); File.WriteAllText(Path.Combine(source,"source.txt"),"actual-source-v1"); File.WriteAllText(Path.Combine(source,"dep.txt"),"dep-v1");
        byte[] Cook(byte[] s,IReadOnlyDictionary<string,byte[]> d) => [..s,..d["dep.txt"]]; var recipe=new CacheRecipe("source.txt","cook-v1","{\"b\":2,\"a\":1}","render","windows-x64",["dep.txt"]); var cache=new AssetCache(source,Path.Combine(output,"cache-a")); var a=cache.GetOrImport(recipe,Cook); var hit=cache.GetOrImport(recipe,Cook); check("cache-hit",hit.Hit&&cache.ImportCalls==1&&a.CookedBytes.SequenceEqual(hit.CookedBytes),""); var other=new AssetCache(source,Path.Combine(output,"cache-b")); var b=other.GetOrImport(recipe,Cook); check("cache-repeat-cook-bytes",a.Manifest.Key==b.Manifest.Key&&a.CookedBytes.SequenceEqual(b.CookedBytes),"");
        File.WriteAllText(Path.Combine(source,"dep.txt"),"dep-v2"); var dep=cache.GetOrImport(recipe,Cook); check("cache-dependency-only-recook",dep.Manifest.Key!=a.Manifest.Key&&!dep.Hit,""); var settings=cache.GetOrImport(recipe with {Settings="{\"a\":2}"},Cook); var importer=cache.GetOrImport(recipe with {ImporterVersion="cook-v2"},Cook); var domain=cache.GetOrImport(recipe with {Domain="physics"},Cook); check("cache-key-variants",new[]{dep.Manifest.Key,settings.Manifest.Key,importer.Manifest.Key,domain.Manifest.Key}.Distinct().Count()==4,"");
        reject("cache-missing-dependency",()=>cache.GetOrImport(recipe with {Dependencies=["missing.txt"]},Cook)); reject("cache-path-escape",()=>cache.GetOrImport(recipe with {Source="../outside.txt"},Cook)); File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(dep.ManifestPath)!,"cooked.bin"),[0]); reject("cache-corrupt",()=>cache.GetOrImport(recipe,Cook));
        string streaming=Path.Combine(output,"stream.bin"); byte[] bytes=Enumerable.Range(0,513).Select(x=>(byte)x).ToArray(); File.WriteAllBytes(streaming,bytes); using(var stream=new AssetStream(streaming,GameFormat.Hash(bytes))) {int previous=0; while(!stream.Completed) {stream.Pump(37); check("stream-budget-"+stream.ReadBytes,stream.ReadBytes-previous<=37,""); previous=stream.ReadBytes;} check("stream-hash",stream.CaptureBytes().SequenceEqual(bytes),""); stream.Dispose(); reject("stream-unloaded",()=>stream.CaptureBytes());} using(var stream=new AssetStream(streaming,new('0',64))) reject("stream-corrupt",()=>{while(!stream.Completed)stream.Pump(37);});
        publication.RecordNormal(cache.PublicationAttempts,other.PublicationAttempts);
        return [a.Manifest,b.Manifest,dep.Manifest,settings.Manifest,importer.Manifest,domain.Manifest];
    }
}
