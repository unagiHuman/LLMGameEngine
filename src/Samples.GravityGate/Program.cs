using Engine.Gameplay;
using Engine.Gameplay.Windows;
using System.Text.Json;
namespace Samples.GravityGate;
public static class Program
{
    // The open fixture clears at 103 with the default 50 Hz contract, or at 112 with a restored 64 Hz save.
    private static long OpenFixtureGoalTick(GameSession session) => session.FixedTicksPerSecond == 64 ? 112 : 103;

    private static string? Option(string[] args,string name){int i=Array.IndexOf(args,name);return i>=0&&i+1<args.Length?args[i+1]:null;}
    public static int Main(string[] args)
    {
#if ENABLE_GAME_DEVELOPMENT
        if (args.Contains("--serve-development") || args.Contains("--development-suite") || args.Contains("--development-advance-suite") || args.Contains("--development-preview-suite") || args.Contains("--development-compact-suite") || args.Contains("--development-game-session-suite") || args.Contains("--development-preview-state-suite") || args.Contains("--development-buffer-suite") || args.Contains("--development-texture-suite")) return DevelopmentProgram.Run(args);
#endif
        try {var module=(GravityGateModule)GameRegistry.GravityGate.Factory();if(args.Contains("--headless")){Headless(module,args);return 0;} string shaders=Option(args,"--shaders")??Path.Combine(AppContext.BaseDirectory,"shaders");string output=Option(args,"--output")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LLMGameEngine","GravityGate");if(args.Contains("--ui-probe")){GameFormat.NewDirectory(output);UiProbe(module,shaders,output);return 0;} Directory.CreateDirectory(output);using var presentation=new GravityGatePresentation(module,shaders,"interactive-"+Environment.ProcessId);using var view=new WindowsGameView(module,s=>{var f=presentation.Capture(s);return new(f.Width,f.Height,f.ColorRgba);},Path.Combine(output,"live-save.json"),true,(id,jump)=>{var frame=presentation.LastCapture??throw new GameException("INSPECTOR_NO_FRAME");return GameInspector.Describe(GameInspector.Select(frame,id,jump),frame);});view.Run();return 0; }
        catch(Exception e){Console.Error.WriteLine(e is GameException g?g.Code:e.ToString());return 1;}
    }
    private static void Headless(GravityGateModule module,string[] args)
    {
        string input=Option(args,"--input")??throw new GameException("CLI_INPUT"),output=Option(args,"--output")??throw new GameException("CLI_OUTPUT");GameFormat.NewDirectory(output);int target=int.Parse(Option(args,"--ticks")??"112",System.Globalization.CultureInfo.InvariantCulture);int saveAt=int.Parse(Option(args,"--saveAt")??"-1",System.Globalization.CultureInfo.InvariantCulture);if(target is <0 or >4096)throw new GameException("CLI_TICKS");var tape=InputRouter.Read(input);var checks=new List<GameCheck>();GameSession session;string? ready=null;string? resume=Option(args,"--resume");
        if(resume is not null){var save=GameSaveStore.Read(resume);session=new(module,save.LiveInput?save.InputTape:tape,save.LiveInput);var result=session.Restore(save);checks.Add(new("save-restore",result.Applied,result.Code??""));if(!result.Applied)throw new GameException(result.Code!);ready=GameFormat.Canonical(session.State);GameSaveStore.Write(Path.Combine(output,"restore-ready-save.json"),session.Snapshot());}
        else{session=new(module,tape);checks.Add(new("start-common-ui",session.Handle(new(session.NextUiSequence,"start")).Applied,""));}
        if(resume is not null&&session.Snapshot().LiveInput&&session.State.Phase=="paused")checks.Add(new("live-resume-common-ui",session.Handle(new(session.NextUiSequence,"resume")).Applied,""));
        var rows=new List<GameStateRow>();rows.Add(new("headless",session.State.Tick,session.State.Tick,GameFormat.Canonical(session.State),GameFormat.Hash(GameFormat.Canonical(session.State))));
        while(session.State.Tick<target&&session.State.Phase=="playing")
        {
            long tick=session.State.Tick+1;if(tick>tape.Frames.Length)throw new GameException("CLI_INPUT_END");if(session.Snapshot().LiveInput){var prefix=tape with{Frames=tape.Frames.Take((int)tick).ToArray(),RawPackets=tape.RawPackets.Where(x=>x.Tick<=tick).ToArray()};var bound=session.BindRecording(prefix);if(!bound.Applied)throw new GameException(bound.Code!);}else if(session.Pending.Length==0)session.Queue(tape.Frames[(int)tick-1]);var step=session.Advance();checks.Add(new("step-"+tick,step.Applied,step.Code??""));if(!step.Applied)throw new GameException(step.Code!);
            rows.Add(new("headless",tick,session.State.Tick,step.CanonicalState,step.StateSha256));if(tick==saveAt){if(tick<tape.Frames.Length)session.Queue(tape.Frames[(int)tick]);GameSaveStore.Write(Path.Combine(output,"save-tick"+tick+".json"),session.Snapshot());}
        }
        if(target>=112){long goalTick=OpenFixtureGoalTick(session);checks.Add(new("clear-at-expected-tick",session.State.Tick==goalTick&&session.State.Phase=="goal",$"GameSession must stop at tick {goalTick} ({session.FixedTicksPerSecond} Hz)"));}
        GameSaveStore.Write(Path.Combine(output,"final-save.json"),session.Snapshot());GameEvidence.Write(Path.Combine(output,"states.json"),rows.ToArray(),EvidenceJson.Default.GameStateRowArray);
        var report=new GameReport(checks.All(x=>x.Passed)?"passed":"failed","actual separate process; fixed integer gameplay; UI/GPU/audio not invoked",Environment.ProcessId,GameEvidence.Identity(),checks.ToArray(),GameFormat.Canonical(session.State),ready,"","",["general physics/all-platform G7 not certified"]);GameEvidence.Write(Path.Combine(output,"report.json"),report,EvidenceJson.Default.GameReport);if(report.Status!="passed")throw new GameException("HEADLESS_FAILED");
    }
    private static void UiProbe(GravityGateModule module,string shaders,string output)
    {
        using var presentation=new GravityGatePresentation(module,shaders,"ui-probe-"+Environment.ProcessId);int selection=0;using var view=new WindowsGameView(module,s=>{var f=presentation.Capture(s);return new(f.Width,f.Height,f.ColorRgba);},Path.Combine(output,"live-save.json"),false,(id,jump)=>{var frame=presentation.LastCapture??throw new GameException("INSPECTOR_NO_FRAME");var packet=GameInspector.Select(frame,id,jump);GameEvidence.Write(Path.Combine(output,"inspector-"+(++selection)+".json"),packet,SampleJson.Default.GameInspectorPacket);return GameInspector.Describe(packet,frame);});
        var title=view.Capture(Path.Combine(output,"title.bmp"));GameEvidence.Write(Path.Combine(output,"title-window.json"),title,WindowsJson.Default.WindowObservation);
        GameInspector.Capture(output,"title",presentation.LastCapture!);view.Click(201);view.Click(204);view.Click(102);view.Click(111);view.Click(115);view.Click(114);view.Click(112);view.Click(112);view.Click(105);view.Click(101);view.PollController();view.SyntheticKeyboard(68,true);
        for(int tick=1;tick<=112;tick++){if(tick==48)view.SyntheticKeyboard(71,true);view.Tick();if(tick==64){view.Click(103);view.Click(102);view.Click(110);view.Click(105);view.Click(107);view.Click(108);view.Click(104);}}
        var clear=view.Capture(Path.Combine(output,"clear.bmp"));GameInspector.Capture(output,"clear",presentation.LastCapture!);GameEvidence.Write(Path.Combine(output,"window.json"),clear,WindowsJson.Default.WindowObservation);GameSaveStore.Write(Path.Combine(output,"live-final-save.json"),view.Session.Snapshot());GameEvidence.Write(Path.Combine(output,"live-input.json"),view.Session.InputTape,GameJson.Default.InputTape);GameEvidence.Write(Path.Combine(output,"sounds.json"),clear.Sounds,WindowsJson.Default.SoundObservationArray);
        long goalTick=OpenFixtureGoalTick(view.Session);
        var checks=new[]{new GameCheck("actual-WM_COMMAND-ui",clear.Ui.Length>=14&&clear.Ui.All(x=>x.Applied),"hidden automatic native button routing; human gameplay unverified"),new GameCheck("actual-live-clear-at-expected-tick",view.Session.State.Tick==goalTick&&view.Session.State.Phase=="goal",$"GameSession must stop at tick {goalTick} ({view.Session.FixedTicksPerSecond} Hz)"),new GameCheck("actual-window-screenshot",File.Exists(clear.ScreenshotPath),clear.ScreenshotSha256),new GameCheck("sound-cue-routing",clear.Sounds.Select(x=>x.Cue).Distinct().Count()==3,"device unavailable is explicitly unverified in sounds.json")};
        GameEvidence.Write(Path.Combine(output,"report.json"),new GameReport(checks.All(x=>x.Passed)?"passed":"failed","actual hidden Win32 UI/gameplay/Vulkan/waveOut path; automatic messages and synthetic touch distinguished",Environment.ProcessId,GameEvidence.Identity(),checks,GameFormat.Canonical(view.Session.State),null,"","",clear.Unverified),EvidenceJson.Default.GameReport);if(checks.Any(x=>!x.Passed))throw new GameException("UI_PROBE_FAILED");
    }
}
