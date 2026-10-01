using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Course;
using Engine.Core.Numerics.Prototypes;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal static class CourseProbe
{
    internal static int Run(string[] args)
    {
        var values=new Dictionary<string,string>(StringComparer.Ordinal);bool probe=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--probe") {if(probe)return 2;probe=true;continue;}
            if(i+1>=args.Length||!new[]{"--course","--input","--patch","--vertex","--fragment","--output","--cli","--commit"}.Contains(args[i],StringComparer.Ordinal))return 2;
            string option=args[i];if(!values.TryAdd(option,args[++i]))return 2;
        }
        if(!new[]{"--course","--input","--patch","--vertex","--fragment","--output"}.All(values.ContainsKey)||probe&&!values.ContainsKey("--cli"))return 2;
        string? commit=values.TryGetValue("--commit",out string? suppliedCommit)?suppliedCommit:null;
        if(commit is not null&&(commit.Length!=40||commit.Any(c=>c is not(>='0' and <='9' or >='a' and <='f'))))return 2;
        string output=Path.GetFullPath(values["--output"]);bool ownsOutput=false;
        var report=new CourseProbeReport
        {
            Mode=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",RuntimeVersion=Environment.Version.ToString(),
            Architecture=RuntimeInformation.ProcessArchitecture.ToString(),RuntimeIdentifier=RuntimeInformation.RuntimeIdentifier,HiddenWindow=probe,SourceCommit=commit
        };
        try
        {
            if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("The W11 native course UI adapter supports Windows only.");
            if(File.Exists(output)||Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())
            {Console.Error.WriteLine("Output directory must be new or empty; existing evidence was not changed.");return 2;}
            Directory.CreateDirectory(output);ownsOutput=true;
            string scene=probe?Path.Combine(output,"scene.jsonc"):Path.GetFullPath(values["--course"]);
            string input=probe?Path.Combine(output,"input.json"):Path.GetFullPath(values["--input"]);
            string patch=probe?Path.Combine(output,"patch.json"):Path.GetFullPath(values["--patch"]);
            byte[] original=CourseCommands.ReadBytes(values["--course"],CourseSchema.MaximumSourceBytes);
            File.WriteAllBytes(Path.Combine(output,"original.jsonc"),original);
            if(probe)
            {
                File.WriteAllBytes(scene,original);
                File.Copy(values["--input"],input,overwrite:false);File.Copy(values["--patch"],patch,overwrite:false);
            }
            using var host=new CourseGameViewHost(scene,input,patch,values["--vertex"],values["--fragment"],output,commit,hidden:probe);
            if(!probe){host.MessageLoop();report.Status=host.LastError is null?"closed":"failed";report.Failure=host.LastError;}
            else RunProbe(host,scene,input,patch,values["--cli"],output,original,report);
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        if(ownsOutput)File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,ConsoleJsonContext.Default.CourseProbeReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(report,ConsoleJsonContext.Default.CourseProbeReport));return report.Status is "passed" or "closed"?0:1;
    }
    private static void RunProbe(CourseGameViewHost host,string scene,string input,string patch,string cli,string output,byte[] original,CourseProbeReport report)
    {
        byte[] initial=host.Rgba.ToArray();string initialState=host.Session.State.CanonicalJson;
        Check(report,"real-native-window-eleven-controls",host.HasNativeWindow&&host.ControlCount==11&&host.NativeHierarchyCount==7,"Actual hidden HWND, nine BUTTONs, seven-item hierarchy and read-only Inspector.");
        Check(report,"initial-frozen-3d-palette",PaletteImage(initial),"Actual GPU readback contains only frozen opaque box/background colors, at least three visible box colors, >100 geometry and >1000 background pixels.");
        host.Click(CourseGameViewHost.PauseId);host.TimerMessage();host.TimerMessage();
        Check(report,"pause-keeps-tick-zero",host.Session.State.Tick==0&&!host.Session.IsPlaying&&host.Session.State.CanonicalJson==initialState,"Paused timer messages preserve complete State.");
        host.Click(CourseGameViewHost.StepId);
        Check(report,"step-advances-one-fixed-input",host.Session.State.Tick==1&&host.Session.State.Player==new Vec3Raw(-23*Fix64.Scale/4,Fix64.Scale/2,Fix64.Scale/4),"One real BM_CLICK applies only the first fixed raw X/Z input.");
        host.Click(CourseGameViewHost.PlayId);host.TimerMessage();host.Click(CourseGameViewHost.PauseId);host.TimerMessage();
        Check(report,"play-timer-and-pause-route",host.Session.State.Tick==2&&!host.Session.IsPlaying,"Play advances one timer Tick, then Pause holds Tick2.");
        host.SelectIndex(1);
        Check(report,"hierarchy-inspector-three-axes",host.Bundle.SelectedEntityId==host.Session.Scene.Boxes[0].Id.ToString()&&host.ReadNativeInspector().Contains("Saved (read only)",StringComparison.Ordinal)&&host.ReadNativeInspector().Contains("Half XYZ raw:",StringComparison.Ordinal)&&host.ReadNativeInspector().Contains("Runtime (read only)",StringComparison.Ordinal),"Native list notification selects stable box UUID and actual inspector presents saved/runtime XYZ raw fields.");
        host.SelectIndex(0);host.Click(CourseGameViewHost.ResetId);
        Check(report,"reset-fresh-state-and-real-frame",host.Session.State.CanonicalJson==initialState&&host.History.Count==1&&initial.AsSpan().SequenceEqual(host.Rgba),"Reset restores saved Tick0 canonical State and exact GPU image without saving a file.");
        StepTo(host,16);
        Check(report,"before-running-tick16",At(host,16,"RUNNING",-2*Fix64.Scale,Fix64.Scale/2,Fix64.Scale)&&host.Session.Scene.Revision==7,"Frozen point immediately before support is lost: x=-2,y=.5,z=1.");
        host.Click(CourseGameViewHost.CaptureId);
        Check(report,"before-tick16-frame-captured",Captured(host,1,16,"7"),"capture-0001 bundles the actual Tick16 GPU image and canonical State.");
        host.Click(CourseGameViewHost.StepId);
        Check(report,"before-fall-tick17",At(host,17,"FALL",-7*Fix64.Scale/4,-Fix64.Scale/2,Fix64.Scale)&&host.Session.State.FailureCode=="FALL"&&host.Session.State.FailureTick==17,"Frozen bridge width fails at Tick17 with y reduced by 1m, explicit first-failure code/Tick.");
        CourseState terminal=host.Session.State;byte[] fallFrame=host.Rgba.ToArray();host.Click(CourseGameViewHost.RunFixedInputId);
        Check(report,"terminal-run-fixed-input-inert",host.Session.State==terminal&&host.History.Count==18&&fallFrame.AsSpan().SequenceEqual(host.Rgba),"Running remaining fixed input after terminal preserves exact State/history/GPU image.");
        host.Click(CourseGameViewHost.CaptureId);
        Check(report,"fall-frame-captured",Captured(host,2,17,"7"),"capture-0002 records original FALL17, source revision7 and real readback.");
        CourseState[] before=host.History.ToArray();
        using(JsonDocument reply=InvokeCli("before",cli,["course","run","--scene",scene,"--input",input,"--output",Path.Combine(output,"cli-before")],output,report))
            Check(report,"actual-cli-before-all-states-equal",CliStatesEqual(reply.RootElement,before,host),"Separate CLI process returns Tick0..17 canonical JSON/hash exactly equal to UI session.");
        host.Click(CourseGameViewHost.ApplyAllowedPatchId);
        CourseCommandResult applied=host.LastCommand??throw new InvalidOperationException("Apply patch button did not reach Handler.");
        Check(report,"ui-legal-two-field-patch",applied.Success&&applied.Status=="applied"&&applied.CurrentRevision=="8"&&applied.Diff.Length==2&&
            applied.Diff.Any(d=>d.EntityId==CourseSchema.BridgeIdText&&d.Field=="halfExtents.z"&&d.Before=="0.375"&&d.After=="1.5")&&
            applied.Diff.Any(d=>d.EntityId==CourseSchema.DoorIdText&&d.Field=="open"&&d.Before=="false"&&d.After=="true"),"Actual native button uses common transaction Handler; only permitted bridge/door fields change.");
        byte[] patched=CourseCommands.ReadBytes(scene,CourseSchema.MaximumSourceBytes);File.WriteAllBytes(Path.Combine(output,"patched.jsonc"),patched);
        string cliCopy=Path.Combine(output,"cli-scene.jsonc");File.WriteAllBytes(cliCopy,original);
        using(JsonDocument reply=InvokeCli("patch",cli,["course","patch","--scene",cliCopy,"--patch",patch],output,report))
            Check(report,"actual-cli-patch-source-equals-ui",CommandSucceeded(reply,"applied","8")&&patched.AsSpan().SequenceEqual(CourseCommands.ReadBytes(cliCopy,CourseSchema.MaximumSourceBytes)),"Actual CLI patch on identical controlled source produces full bytes identical to UI Handler candidate.");
        host.Click(CourseGameViewHost.ReloadId);
        Check(report,"reload-patched-fresh-tick-zero",host.Session.Scene.Revision==8&&host.Session.State.Tick==0&&host.History.Count==1&&host.Session.State.Status=="RUNNING"&&host.Session.Input.Sha256==FrameBundle.Hash(File.ReadAllBytes(input)),"Native Reload publishes validated saved source and fixed input together, then starts fresh Tick0.");
        StepTo(host,24);byte[] bridgeFrame=host.Rgba.ToArray();
        Check(report,"patched-bridge-passed-tick24",At(host,24,"RUNNING",0,Fix64.Scale/2,Fix64.Scale)&&host.Session.Scene.Boxes.Single(b=>b.Kind=="bridge").HalfExtents.Z==3*Fix64.Scale/2&&
            host.Session.Scene.Boxes.Single(b=>b.Kind=="door").Open&&!bridgeFrame.AsSpan().SequenceEqual(fallFrame),"Fixed input reaches bridge center at x0,z1; widened bridge and raised open-door presentation are actual raw proxies.");
        host.Click(CourseGameViewHost.CaptureId);
        Check(report,"patched-bridge-frame-captured",Captured(host,3,24,"8"),"capture-0003 binds patched revision8 Tick24 and actual perspective image.");
        host.Click(CourseGameViewHost.RunFixedInputId);
        Check(report,"patched-fixed-input-success-tick55",At(host,55,"SUCCESS",31*Fix64.Scale/4,Fix64.Scale/2,Fix64.Scale)&&host.Session.State.FailureCode is null&&host.History.Count==56,"Same immutable input reaches goal left edge x7.75 at Tick55 without collision/fall.");
        host.Click(CourseGameViewHost.CaptureId);
        Check(report,"success-frame-captured",Captured(host,4,55,"8"),"capture-0004 records SUCCESS55 complete State and real GPU readback.");
        using(JsonDocument reply=InvokeCli("patched",cli,["course","run","--scene",scene,"--input",input,"--output",Path.Combine(output,"cli-patched")],output,report))
            Check(report,"actual-cli-patched-all-states-equal",CliStatesEqual(reply.RootElement,host.History,host),"Actual CLI returns all Tick0..55 canonical State/hash equal to native UI traversal.");
        CourseScene cachedScene=host.Session.Scene;CourseInputTape cachedInput=host.Session.Input;CourseState cachedState=host.Session.State;
        CourseState[] cachedHistory=host.History.ToArray();byte[] cachedFrame=host.Rgba.ToArray();bool cachedPlaying=host.Session.IsPlaying;
        byte[] external=ExternalNameChange(patched);
        CourseScene externalScene=CourseCompiler.RequireScene(System.Text.Encoding.UTF8.GetString(external));
        File.WriteAllBytes(Path.Combine(output,"stale-source-same-revision.jsonc"),external);
        try
        {
            // Controlled negative fixture: simulate another writer after loading revision8, without notifying/reloading this UI session.
            File.WriteAllBytes(scene,external);host.Click(CourseGameViewHost.RestoreId);
            CourseCommandResult stale=host.LastCommand??throw new InvalidOperationException("Stale-source Restore did not reach Handler.");
            File.WriteAllText(Path.Combine(output,"ui-stale-restore.json"),JsonSerializer.Serialize(stale,ConsoleJsonContext.Default.CourseCommandResult)+"\n");
            Check(report,"ui-stale-source-restore-rejected-file-state-frame-held",externalScene.Revision==cachedScene.Revision&&externalScene.Player.Name!=cachedScene.Player.Name&&externalScene.SourceSha256!=cachedScene.SourceSha256&&
                !stale.Success&&stale.Status=="rejected"&&stale.Diagnostics.Length==1&&stale.Diagnostics[0].Code=="COURSE_SOURCE_CONFLICT"&&
                external.AsSpan().SequenceEqual(CourseCommands.ReadBytes(scene,CourseSchema.MaximumSourceBytes))&&ReferenceEquals(host.Session.Scene,cachedScene)&&ReferenceEquals(host.Session.Input,cachedInput)&&
                ReferenceEquals(host.Session.State,cachedState)&&host.Session.IsPlaying==cachedPlaying&&StatesEqual(cachedHistory,host.History)&&cachedFrame.AsSpan().SequenceEqual(host.Rgba)&&
                host.Bundle.CanonicalState==cachedState.CanonicalJson&&host.Bundle.SavedSourceSha256==cachedScene.SourceSha256,
                "Same-revision valid external name change rejects native Restore using the loaded candidate hash; external file bytes, cached scene/input, full State/history and GPU frame stay exact. Harness then restores exact patched fixture bytes only for the following normal Restore control.");
        }
        finally
        {
            // Test-harness counter cleanup, not a Domain Restore: return only this controlled file to the verified patched bytes; do not reload or change Runtime.
            File.WriteAllBytes(scene,patched);
        }
        host.Click(CourseGameViewHost.RestoreId);
        CourseCommandResult restored=host.LastCommand??throw new InvalidOperationException("Restore button did not reach Handler.");
        using(JsonDocument reply=InvokeCli("restore",cli,["course","restore","--scene",cliCopy,"--original",Path.Combine(output,"original.jsonc"),"--expectedRevision","8","--expectedSourceSha256",FrameBundle.Hash(patched)],output,report))
            Check(report,"ui-cli-restore-full-original-bytes",restored.Success&&restored.Status=="restored"&&restored.CurrentRevision=="7"&&CommandSucceeded(reply,"restored","7")&&
                original.AsSpan().SequenceEqual(CourseCommands.ReadBytes(scene,CourseSchema.MaximumSourceBytes))&&original.AsSpan().SequenceEqual(CourseCommands.ReadBytes(cliCopy,CourseSchema.MaximumSourceBytes)),"Both actual save entrances atomically restore original complete source bytes with expected candidate revision/hash.");
        host.Click(CourseGameViewHost.ReloadId);
        Check(report,"restore-reload-fresh-original-state",host.Session.Scene.Revision==7&&host.Session.State.CanonicalJson==initialState&&host.History.Count==1&&initial.AsSpan().SequenceEqual(host.Rgba),"Saved Restore followed by native Reload starts the original fresh State/image; Runtime Reset is a separate route.");
        host.Click(CourseGameViewHost.RunFixedInputId);
        Check(report,"restored-fall-replay-all-states-equal",At(host,17,"FALL",-7*Fix64.Scale/4,-Fix64.Scale/2,Fix64.Scale)&&StatesEqual(before,host.History)&&fallFrame.AsSpan().SequenceEqual(host.Rgba),"Original source replay reproduces every before Tick canonical JSON/hash, first failure and full GPU bytes.");
        host.Click(CourseGameViewHost.CaptureId);
        Check(report,"restored-fall-frame-captured",Captured(host,5,17,"7"),"capture-0005 binds restored original source/input to FALL17 real readback.");
        using(JsonDocument reply=InvokeCli("restored",cli,["course","run","--scene",scene,"--input",input,"--output",Path.Combine(output,"cli-restored")],output,report))
            Check(report,"actual-cli-restored-all-states-equal",CliStatesEqual(reply.RootElement,before,host)&&StatesEqual(before,host.History),"Actual restored CLI fresh run, original UI and restored UI all agree for the complete trace.");
        Check(report,"all-nine-native-button-routes-hit",Enumerable.Range(CourseGameViewHost.PlayId,9).All(host.RoutedCommands.ContainsKey),"Nine real BM_CLICK command routes reached common Course handlers.");
        host.PaintMessage();
        Check(report,"native-paint-real-dc-and-scanlines",host.PaintCalls>0&&host.NativePaintDcCount>0&&host.GdiCopiedScanlines>0,"WM_PAINT copies actual GPU RGBA through GDI with real HWND DC and nonzero scanlines.");
        Check(report,"five-frame-bundles-source-state-build-linked",BundlesLinked(host,original,patched,input),"All five saved bundles link exact State/hash, RGBA/PNG, source/input bytes, 3D raw boxes, fixed camera, shader/device and mandatory app/runtime hashes.");
        Check(report,"no-native-handler-error",host.LastError is null,host.LastError??"No exception crossed native callback boundary.");
        DepthControls(host.Renderer,output,report);
        report.CaptureDirectories=host.CaptureDirectories.Select(Path.GetFileName).Select(name=>name!).ToArray();
        report.RoutedCommands=host.RoutedCommands.Select(item=>new ButtonRoute(item.Key,item.Value)).OrderBy(item=>item.Id).ToArray();
        report.PaintCalls=host.PaintCalls;report.NativePaintDcCount=host.NativePaintDcCount;report.GdiCopiedScanlines=host.GdiCopiedScanlines;
        report.Status=report.Checks.Count==35&&report.Checks.All(check=>check.Passed)?"passed":"failed";
    }
    private static byte[] ExternalNameChange(byte[] source)
    {
        using JsonDocument document=JsonDocument.Parse(source);using var output=new MemoryStream();
        using(var writer=new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            foreach(JsonProperty property in document.RootElement.EnumerateObject())
            {
                if(property.Name!="player"){property.WriteTo(writer);continue;}
                writer.WritePropertyName("player");writer.WriteStartObject();
                foreach(JsonProperty playerProperty in property.Value.EnumerateObject())
                    if(playerProperty.Name=="name")writer.WriteString("name",playerProperty.Value.GetString()+" External writer");else playerProperty.WriteTo(writer);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return output.ToArray();
    }
    private static void StepTo(CourseGameViewHost host,int tick)
    {while(host.Session.State.Tick<tick&&host.Session.State.Status=="RUNNING")host.Click(CourseGameViewHost.StepId);}
    private static bool At(CourseGameViewHost host,int tick,string status,long x,long y,long z)=>host.Session.State.Tick==tick&&host.Session.State.Status==status&&host.Session.State.Player==new Vec3Raw(x,y,z);
    private static bool Captured(CourseGameViewHost host,int count,int tick,string revision)
    {
        if(host.CaptureDirectories.Count!=count)return false;
        using JsonDocument document=JsonDocument.Parse(File.ReadAllText(Path.Combine(host.CaptureDirectories[^1],"bundle.json")));
        return document.RootElement.GetProperty("tick").GetString()==tick.ToString(CultureInfo.InvariantCulture)&&document.RootElement.GetProperty("sceneRevision").GetString()==revision;
    }
    private static bool StatesEqual(IReadOnlyList<CourseState> expected,IReadOnlyList<CourseState> actual)=>expected.Count==actual.Count&&
        expected.Select((state,index)=>state.Tick==actual[index].Tick&&state.CanonicalJson==actual[index].CanonicalJson&&state.Sha256==actual[index].Sha256).All(equal=>equal);
    private static bool CliStatesEqual(JsonElement reply,IReadOnlyList<CourseState> expected,CourseGameViewHost host)
    {
        if(!reply.GetProperty("success").GetBoolean()||reply.GetProperty("event").GetString()!="engine.course.run"||reply.GetProperty("status").GetString()!=expected[^1].Status||
            reply.GetProperty("sceneRevision").GetString()!=host.Session.Scene.Revision.ToString(CultureInfo.InvariantCulture)||reply.GetProperty("sourceSha256").GetString()!=host.Session.Scene.SourceSha256||
            reply.GetProperty("inputSha256").GetString()!=host.Session.Input.Sha256||reply.GetProperty("ruleInputSha256").GetString()!=host.Session.Input.RuleInputSha256)return false;
        JsonElement states=reply.GetProperty("states");if(states.GetArrayLength()!=expected.Count)return false;
        for(int i=0;i<expected.Count;i++)if(states[i].GetProperty("tick").GetString()!=expected[i].Tick.ToString(CultureInfo.InvariantCulture)||states[i].GetProperty("canonicalJson").GetString()!=expected[i].CanonicalJson||states[i].GetProperty("sha256").GetString()!=expected[i].Sha256)return false;
        return true;
    }
    private static bool CommandSucceeded(JsonDocument reply,string status,string revision)=>reply.RootElement.GetProperty("success").GetBoolean()&&reply.RootElement.GetProperty("status").GetString()==status&&reply.RootElement.GetProperty("currentRevision").GetString()==revision;
    private static JsonDocument InvokeCli(string name,string executable,string[] arguments,string output,CourseProbeReport report)
    {
        string full=Path.GetFullPath(executable);var start=new ProcessStartInfo(full){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string argument in arguments)start.ArgumentList.Add(argument);
        using Process process=Process.Start(start)??throw new InvalidOperationException("Failed to start course CLI child.");
        Task<string> stdout=process.StandardOutput.ReadToEndAsync(),stderr=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(30000)){process.Kill(entireProcessTree:true);throw new TimeoutException("Course CLI child exceeded 30 seconds.");}
        string json=stdout.GetAwaiter().GetResult(),diagnostic=stderr.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(output,"cli-"+name+".stdout.json"),json);File.WriteAllText(Path.Combine(output,"cli-"+name+".stderr.log"),diagnostic);
        report.Cli.Add(new(name,full,FrameBundle.Hash(File.ReadAllBytes(full)),process.Id,process.ExitCode,arguments));
        if(process.ExitCode!=0)throw new InvalidOperationException("Course CLI "+name+" exited "+process.ExitCode+": "+diagnostic);
        return JsonDocument.Parse(json);
    }
    private static bool BundlesLinked(CourseGameViewHost host,byte[] original,byte[] patched,string input)
    {
        if(host.CaptureDirectories.Count!=5)return false;
        int[] ticks=[16,17,24,55,17];string[] revisions=["7","7","8","8","7"];
        for(int i=0;i<5;i++)
        {
            string directory=host.CaptureDirectories[i];using JsonDocument document=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,"bundle.json")));JsonElement bundle=document.RootElement;
            byte[] source=i is 2 or 3?patched:original;
            if(bundle.GetProperty("tick").GetString()!=ticks[i].ToString(CultureInfo.InvariantCulture)||bundle.GetProperty("sceneRevision").GetString()!=revisions[i]||
                bundle.GetProperty("stateSha256").GetString()!=FrameBundle.Hash(File.ReadAllBytes(Path.Combine(directory,"state.json")))||
                bundle.GetProperty("canonicalState").GetString()!=File.ReadAllText(Path.Combine(directory,"state.json"))||
                bundle.GetProperty("rgbaSha256").GetString()!=FrameBundle.Hash(File.ReadAllBytes(Path.Combine(directory,"frame.rgba")))||
                bundle.GetProperty("pngSha256").GetString()!=FrameBundle.Hash(File.ReadAllBytes(Path.Combine(directory,"frame.png")))||
                bundle.GetProperty("savedSourceSha256").GetString()!=FrameBundle.Hash(source)||!source.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(directory,"scene.jsonc")))||
                bundle.GetProperty("inputSha256").GetString()!=FrameBundle.Hash(File.ReadAllBytes(input))||!File.ReadAllBytes(input).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(directory,"input.json")))||
                bundle.GetProperty("boxes").GetArrayLength()!=7||bundle.GetProperty("appArtifacts").GetArrayLength()!=(RuntimeFeature.IsDynamicCodeSupported?12:1)||
                (RuntimeFeature.IsDynamicCodeSupported&&!bundle.GetProperty("appArtifacts").EnumerateArray().Any(file=>Path.GetFileName(file.GetProperty("path").GetString())=="Engine.Rendering.dll"))||
                bundle.GetProperty("appBuildHash").GetString()!=FrameBundle.BuildHash(host.Bundle.AppArtifacts)||bundle.GetProperty("runtimeHost").ValueKind!=JsonValueKind.Object||
                bundle.GetProperty("depthTestEnabled").GetBoolean()!=true||bundle.GetProperty("depthWriteEnabled").GetBoolean()!=true)return false;
        }
        return true;
    }
    private static bool PaletteImage(byte[] rgba)
    {
        byte[][] colors=[[5,6,10,255],[242,89,38,255],[51,153,77,255],[191,140,51,255],[179,64,51,255],[153,64,191,255],[38,140,242,255]];
        int[] counts=new int[colors.Length];if(rgba.Length!=256*256*4)return false;
        for(int i=0;i<rgba.Length;i+=4)
        {if(rgba[i+3]!=255)return false;int match=Array.FindIndex(colors,color=>Near(rgba.AsSpan(i,4),color));if(match<0)return false;counts[match]++;}
        return counts[0]>1000&&counts.Skip(1).Sum()>100&&counts.Skip(1).Count(count=>count>0)>=3;
    }
    private static void DepthControls(BoxSceneRenderer renderer,string output,CourseProbeReport report)
    {
        string directory=Path.Combine(output,"depth-control");Directory.CreateDirectory(directory);
        var camera=new PerspectiveCamera(new(0,0,8),Vector3.Zero,Vector3.UnitY,MathF.PI/4,.1f,100f);
        var near=new RenderBox("near",0,0,Fix64.Scale,Fix64.Scale,Fix64.Scale,Fix64.Scale,new(.95f,.35f,.15f,1));
        var far=new RenderBox("far",0,0,-Fix64.Scale,Fix64.Scale,Fix64.Scale,Fix64.Scale,new(.15f,.55f,.95f,1));
        byte[] normal=renderer.Capture([near,far],camera),reverse=renderer.Capture([far,near],camera),farOnly=renderer.Capture([far],camera),disabled=renderer.Capture([near,far],camera,depthEnabled:false);
        var controls=new DepthControlReport{DepthFormat=renderer.DepthFormat,Camera=CourseCameraEvidence.From(camera),Device=renderer.DeviceInfo,VertexShaderSha256=renderer.VertexSha256,FragmentShaderSha256=renderer.ActiveFragmentSha256};
        string[] names=["enabled-near-first","enabled-far-first","far-only","disabled-near-first"];byte[][] frames=[normal,reverse,farOnly,disabled];RenderBox[][] boxes=[[near,far],[far,near],[far],[near,far]];
        for(int i=0;i<names.Length;i++)
        {
            string raw=Path.Combine(directory,names[i]+".rgba"),png=Path.Combine(directory,names[i]+".png");
            File.WriteAllBytes(raw,frames[i]);PngCapture.Write(png,frames[i],256,256);
            controls.Captures.Add(new(names[i],names[i]+".rgba",names[i]+".png",FrameBundle.Hash(frames[i]),FrameBundle.Hash(File.ReadAllBytes(png)),i!=3,i!=3,boxes[i].Select(RenderBoxEvidence.From).ToArray()));
        }
        File.WriteAllText(Path.Combine(directory,"report.json"),JsonSerializer.Serialize(controls,ConsoleJsonContext.Default.DepthControlReport)+"\n");
        Check(report,"real-depth-supported-format",renderer.DepthFormat is "D32Sfloat" or "D16Unorm","Actual GPU depth attachment format supports depth-stencil attachment and is recorded.");
        Check(report,"depth-nearest-orange-order-independent",normal.AsSpan().SequenceEqual(reverse)&&Near(Pixel(normal,128,128),[242,89,38,255]),"Depth LESS/write/clear1 selects nearer orange surface; reversing both draw orders gives entire identical RGBA.");
        Check(report,"depth-far-only-blue-control",Near(Pixel(farOnly,128,128),[38,140,242,255])&&!normal.AsSpan().SequenceEqual(farOnly),"Independent far-only GPU capture has frozen blue center and differs from the occluded near/far frame.");
        Check(report,"depth-disabled-blue-negative-control",Near(Pixel(disabled,128,128),[38,140,242,255])&&!normal.AsSpan().SequenceEqual(disabled),"Actual depth-test/write-disabled pipeline lets later far box replace center with blue, demonstrating necessary depth behavior.");
    }
    private static ReadOnlySpan<byte> Pixel(byte[] rgba,int x,int y)=>rgba.AsSpan((y*256+x)*4,4);
    private static bool Near(ReadOnlySpan<byte> actual,ReadOnlySpan<byte> expected)
    {if(actual.Length!=4||expected.Length!=4)return false;for(int i=0;i<4;i++)if(Math.Abs(actual[i]-expected[i])>2)return false;return true;}
    private static void Check(CourseProbeReport report,string name,bool passed,string detail)=>report.Checks.Add(new(name,passed,detail));
}
internal sealed record CourseCliEvidence(string Name,string Executable,string Sha256,int ProcessId,int ExitCode,string[] Arguments);
internal sealed class CourseProbeReport
{
    public string Event {get;set;}="engine.course.gameview.probe";
    public string SuiteVersion {get;set;}="w11-course-gameview-v1";
    public string Status {get;set;}="failed";
    public string Mode {get;set;}="";
    public string RuntimeVersion {get;set;}="";
    public string Architecture {get;set;}="";
    public string RuntimeIdentifier {get;set;}="";
    public bool HiddenWindow {get;set;}
    public string? SourceCommit {get;set;}
    public List<CourseCliEvidence> Cli {get;set;}=[];
    public int PaintCalls {get;set;}
    public int NativePaintDcCount {get;set;}
    public int GdiCopiedScanlines {get;set;}
    public List<GameViewCheck> Checks {get;set;}=[];
    public string[] CaptureDirectories {get;set;}=[];
    public ButtonRoute[] RoutedCommands {get;set;}=[];
    public string DepthControlDirectory {get;set;}="depth-control";
    public string? Failure {get;set;}
    public string[] Limitations {get;set;}=["Real hidden Win32 controls/message routes, actual perspective/depth Vulkan image readback.","Limited kinematic 3D course; no general rigid-body solver or XR loop.","Human-visible appearance, keyboard/DPI/accessibility and manual usability unverified.","GPU timestamp performance, ARM64 and other platforms unverified."];
}
internal sealed record DepthControlCapture(string Name,string RgbaFile,string PngFile,string RgbaSha256,string PngSha256,bool DepthTestEnabled,bool DepthWriteEnabled,RenderBoxEvidence[] Boxes);
internal sealed class DepthControlReport
{
    public string ContractId {get;set;}="w11-depth-control-v1";
    public string DepthFormat {get;set;}="";
    public string DepthCompare {get;set;}="LESS; clear=1";
    public int Width {get;set;}=256;
    public int Height {get;set;}=256;
    public string Format {get;set;}="R8G8B8A8_UNORM; positive viewport; row0=y0 (top).";
    public CourseCameraEvidence Camera {get;set;}=new();
    public VulkanDeviceInfo? Device {get;set;}
    public string VertexShaderSha256 {get;set;}="";
    public string FragmentShaderSha256 {get;set;}="";
    public List<DepthControlCapture> Captures {get;set;}=[];
}
