using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Course;
using Engine.Core.Numerics.Prototypes;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

/// <summary>One UI thread binds canonical course State to a real perspective/depth Vulkan readback.</summary>
internal sealed unsafe class CourseGameViewHost : IDisposable
{
    internal const int PlayId=201, PauseId=202, StepId=203, ResetId=204, CaptureId=205, ReloadId=206,
        RunFixedInputId=207, ApplyAllowedPatchId=208, RestoreId=209, HierarchyId=210;
    private static readonly Dictionary<nint,CourseGameViewHost> Hosts=[];
    private readonly Dictionary<int,nint> controls=[];
    private readonly string className="LlmCourseGameView-"+Guid.NewGuid().ToString("N");
    private readonly nint module;
    private readonly string scenePath,inputPath,patchPath,output;
    private readonly byte[] originalSource;
    private readonly string? commit;
    private readonly BoxSceneRenderer renderer;
    private readonly FileEvidence[] buildArtifacts;
    private readonly FileEvidence? runtimeHost;
    private nint window,inspector;
    private long frameNumber;
    private int captures,selectedIndex;
    internal CourseSession Session {get;}
    internal List<CourseState> History {get;}=[];
    internal byte[] Rgba {get;private set;}=[];
    internal CourseFrameBundle Bundle {get;private set;}=null!;
    internal string InspectorText {get;private set;}="";
    internal int PaintCalls {get;private set;}
    internal int NativePaintDcCount {get;private set;}
    internal int GdiCopiedScanlines {get;private set;}
    internal Dictionary<int,int> RoutedCommands {get;}=[];
    internal string? LastError {get;private set;}
    internal CourseCommandResult? LastCommand {get;private set;}
    internal List<string> CaptureDirectories {get;}=[];
    internal int ControlCount=>controls.Count+1;
    internal bool HasNativeWindow=>window!=0&&NativeWindow.IsWindow(window)!=0;
    internal int NativeHierarchyCount=>(int)NativeWindow.Send(controls[HierarchyId],0x18b,0,0);
    internal BoxSceneRenderer Renderer=>renderer;

    internal CourseGameViewHost(string scene,string input,string patch,string vertex,string fragment,string outputDirectory,string? sourceCommit,bool hidden)
    {
        scenePath=Path.GetFullPath(scene); inputPath=Path.GetFullPath(input); patchPath=Path.GetFullPath(patch); output=outputDirectory; commit=sourceCommit;
        originalSource=CourseCommands.ReadBytes(scenePath,CourseSchema.MaximumSourceBytes);
        Session=new(scenePath,inputPath); History.Add(Session.State);
        buildArtifacts=FrameBundle.BuildArtifacts();
        runtimeHost=Environment.ProcessPath is string process&&File.Exists(process)?new(process,FrameBundle.Hash(File.ReadAllBytes(process))):null;
        renderer=new(vertex,fragment); module=NativeWindow.Module(null);
        nint name=Marshal.StringToHGlobalUni(className);
        try
        {
            var nativeClass=new NativeWindow.WindowClass
            {
                Procedure=(nint)(delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nint>)&Procedure,
                Instance=module,ClassName=name,Background=(nint)6
            };
            if(NativeWindow.Register(ref nativeClass)==0) throw new InvalidOperationException("RegisterClassW failed: "+Marshal.GetLastPInvokeError());
            window=NativeWindow.Create(hidden?0x08000000u:0,className,"C# Engine GameView — 3D kinematic course",0x02cf0000,100,100,1100,650,0,0,module,0);
            if(window==0) throw new InvalidOperationException("CreateWindowExW failed: "+Marshal.GetLastPInvokeError());
            Hosts.Add(window,this);
            string[] buttons=["Play","Pause","Step","Reset","Capture","Reload saved","Run input","Apply patch","Restore file"];
            for(int i=0;i<buttons.Length;i++) controls.Add(PlayId+i,Child("BUTTON",buttons[i],0,10+i*118,10,112,35,PlayId+i));
            controls.Add(HierarchyId,Child("LISTBOX","",0x00800001,10,70,200,512,HierarchyId));
            inspector=Child("STATIC","",0,750,70,320,512,211);
            RefreshHierarchy(); SelectIndex(0); Render();
            if(!hidden) {NativeWindow.Show(window,1);NativeWindow.SetTimer(window,1,16,0);NativeWindow.Update(window);}
        }
        catch {Dispose();throw;}
        finally {Marshal.FreeHGlobal(name);}
    }
    private nint Child(string type,string text,uint style,int x,int y,int width,int height,int id)
    {
        nint child=NativeWindow.Create(0,type,text,0x50000000|style,x,y,width,height,window,(nint)id,module,0);
        if(child==0) throw new InvalidOperationException("Native control creation failed: "+Marshal.GetLastPInvokeError());
        return child;
    }
    private void RefreshHierarchy()
    {
        NativeWindow.Send(controls[HierarchyId],NativeWindow.ListReset,0,0);
        string[] names=[Session.Scene.Player.Name+"  "+Session.Scene.Player.Id,..Session.Scene.Boxes.Select(box=>box.Name+"  "+box.Id)];
        foreach(string item in names)
        {
            nint text=Marshal.StringToHGlobalUni(item);
            try {NativeWindow.Send(controls[HierarchyId],NativeWindow.ListAdd,0,text);} finally {Marshal.FreeHGlobal(text);}
        }
        selectedIndex=Math.Clamp(selectedIndex,0,names.Length-1);
        NativeWindow.Send(controls[HierarchyId],NativeWindow.ListSetSelection,(nuint)selectedIndex,0);
    }
    internal void SelectIndex(int index)
    {
        NativeWindow.Send(controls[HierarchyId],NativeWindow.ListSetSelection,(nuint)index,0);
        NativeWindow.Send(window,NativeWindow.Command,(nuint)((1<<16)|HierarchyId),controls[HierarchyId]);
    }
    internal void Click(int id)=>NativeWindow.Send(controls[id],NativeWindow.ButtonClick,0,0);
    internal void TimerMessage()=>NativeWindow.Send(window,NativeWindow.Timer,1,0);
    internal void PaintMessage()=>NativeWindow.Send(window,NativeWindow.Paint,0,0);
    internal string ReadNativeInspector()
    {
        char* buffer=stackalloc char[4096];int count=NativeWindow.GetText(inspector,buffer,4096);return new string(buffer,0,count);
    }
    private void RecordAdvance()
    {if(History[^1].Tick!=Session.State.Tick) History.Add(Session.State);}
    private void RestartHistory()
    {History.Clear();History.Add(Session.State);}
    private void Route(int id)
    {
        RoutedCommands[id]=RoutedCommands.TryGetValue(id,out int count)?count+1:1;
        switch(id)
        {
            case PlayId: Session.Play();break;
            case PauseId: Session.Pause();break;
            case StepId: Session.Step();RecordAdvance();break;
            case ResetId: Session.Reset();RestartHistory();break;
            case CaptureId:
                string capture=Path.Combine(output,"capture-"+(++captures).ToString("D4",CultureInfo.InvariantCulture));
                byte[] savedSource=CourseCommands.ReadBytes(scenePath,CourseSchema.MaximumSourceBytes),inputSource=CourseCommands.ReadBytes(inputPath,CourseSchema.MaximumInputBytes);
                if(Bundle.CanonicalState!=Session.State.CanonicalJson||FrameBundle.Hash(Rgba)!=Bundle.RgbaSha256||FrameBundle.Hash(savedSource)!=Bundle.SavedSourceSha256||FrameBundle.Hash(inputSource)!=Bundle.InputSha256)
                    throw new IOException("Loaded course/input differs from the source associated with this frame; reload before capture.");
                Bundle.Save(capture,Rgba);File.WriteAllBytes(Path.Combine(capture,"scene.jsonc"),savedSource);File.WriteAllBytes(Path.Combine(capture,"input.json"),inputSource);
                CaptureDirectories.Add(capture);break;
            case ReloadId: Session.Reload();RestartHistory();RefreshHierarchy();break;
            case RunFixedInputId:
                Session.Pause();
                for(int i=0;Session.State.Status=="RUNNING"&&i<CourseSchema.MaximumTicks;i++) {Session.Step();RecordAdvance();}
                break;
            case ApplyAllowedPatchId:
                LastCommand=CourseCommands.Patch(scenePath,CourseCommands.ReadText(patchPath,CourseSchema.MaximumPatchBytes));
                File.WriteAllText(Path.Combine(output,"ui-patch.json"),JsonSerializer.Serialize(LastCommand,ConsoleJsonContext.Default.CourseCommandResult)+"\n");
                if(LastCommand.Success) {Session.Reload();RestartHistory();RefreshHierarchy();} break;
            case RestoreId:
                LastCommand=CourseCommands.Restore(scenePath,originalSource,Session.Scene.Revision.ToString(CultureInfo.InvariantCulture),FrameBundle.Hash(CourseCommands.ReadBytes(scenePath,CourseSchema.MaximumSourceBytes)));
                File.WriteAllText(Path.Combine(output,"ui-restore.json"),JsonSerializer.Serialize(LastCommand,ConsoleJsonContext.Default.CourseCommandResult)+"\n");
                if(LastCommand.Success) {Session.Reload();RestartHistory();RefreshHierarchy();} break;
            case HierarchyId:
                int selected=(int)NativeWindow.Send(controls[HierarchyId],NativeWindow.ListGetSelection,0,0);
                if(selected>=0&&selected<=Session.Scene.Boxes.Count) selectedIndex=selected;break;
        }
        Render();
    }
    internal static RenderBox[] Boxes(CourseScene scene,CourseState state)
    {
        var boxes=scene.Boxes.Select(box=>new RenderBox(box.Id.ToString(),box.Center.X,
            checked(box.Center.Y+(box.Kind=="door"&&box.Open?3*Fix64.Scale:0)),box.Center.Z,
            box.HalfExtents.X,box.HalfExtents.Y,box.HalfExtents.Z,Palette(box.Kind))).ToList();
        boxes.Add(new(scene.Player.Id.ToString(),state.Player.X,state.Player.Y,state.Player.Z,scene.Player.Half.X,scene.Player.Half.Y,scene.Player.Half.Z,Palette("player")));
        return boxes.ToArray();
    }
    internal static Vector4 Palette(string kind)=>kind switch
    {
        "player"=>new(.95f,.35f,.15f,1),"support"=>new(.20f,.60f,.30f,1),"bridge"=>new(.75f,.55f,.20f,1),
        "door"=>new(.70f,.25f,.20f,1),"obstacle"=>new(.60f,.25f,.75f,1),"goal"=>new(.15f,.55f,.95f,1),
        _=>throw new InvalidDataException("Unknown course box kind.")
    };
    private void Render()
    {
        CourseState state=Session.CaptureState();RenderBox[] boxes=Boxes(Session.Scene,state);
        Rgba=renderer.Capture(boxes,PerspectiveCamera.Course);
        string selected=selectedIndex==0?Session.Scene.Player.Id.ToString():Session.Scene.Boxes[selectedIndex-1].Id.ToString();
        Bundle=new()
        {
            FrameNumber=(++frameNumber).ToString(CultureInfo.InvariantCulture),Tick=state.Tick.ToString(CultureInfo.InvariantCulture),
            SceneRevision=Session.Scene.Revision.ToString(CultureInfo.InvariantCulture),SceneId=Session.Scene.SceneId.ToString(),
            SavedSourceSha256=Session.Scene.SourceSha256,InputSha256=Session.Input.Sha256,NumericContract=Session.Scene.NumericContract,
            SourceCommit=commit,SourceCommitReason=commit is null?"Not supplied by harness.":"Supplied by source verification harness; matched there to compiled source.",
            SelectedEntityId=selected,CanonicalState=state.CanonicalJson,StateSha256=state.Sha256,RgbaSha256=FrameBundle.Hash(Rgba),
            VertexShaderSha256=renderer.VertexSha256,FragmentShaderSha256=renderer.ActiveFragmentSha256,Device=renderer.DeviceInfo,DepthFormat=renderer.DepthFormat,
            Boxes=boxes.Select(RenderBoxEvidence.From).ToArray(),Camera=CourseCameraEvidence.From(PerspectiveCamera.Course),
            AppArtifacts=buildArtifacts,AppBuildHash=FrameBundle.BuildHash(buildArtifacts),RuntimeHost=runtimeHost,
            RuntimeHostReason=runtimeHost is null?"Environment.ProcessPath did not identify an existing runtime host file.":null
        };
        Vec3Raw saved,runtime,half;string name,kind,open="";
        if(selectedIndex==0) {saved=Session.Scene.Player.Initial;runtime=state.Player;half=Session.Scene.Player.Half;name=Session.Scene.Player.Name;kind="player";}
        else
        {
            CourseBox box=Session.Scene.Boxes[selectedIndex-1];saved=box.Center;runtime=new(box.Center.X,checked(box.Center.Y+(box.Kind=="door"&&box.Open?3*Fix64.Scale:0)),box.Center.Z);
            half=box.HalfExtents;name=box.Name;kind=box.Kind;open="\r\nOpen: "+box.Open;
        }
        InspectorText=$"Tick {state.Tick}\r\nStatus {state.Status}\r\nRevision {Session.Scene.Revision}\r\n{name} ({kind})\r\n{selected}\r\n\r\nSaved (read only)\r\nXYZ raw: {Vector(saved)}\r\nHalf XYZ raw: {Vector(half)}{open}\r\n\r\nRuntime (read only)\r\nXYZ raw: {Vector(runtime)}\r\nFailure: {state.FailureCode}\r\nFailure tick: {state.FailureTick}\r\n\r\n{(Session.IsPlaying?"Playing":"Paused")}\r\n3D perspective/depth boxes\r\nKinematic course; fixed input\r\nPatch: bridge width/door only\r\nLast command: {LastCommand?.Status}";
        NativeWindow.Text(inspector,InspectorText);NativeWindow.Invalidate(window,0,0);NativeWindow.Update(window);
    }
    private static string Vector(Vec3Raw value)=>$"{value.X.ToString(CultureInfo.InvariantCulture)}, {value.Y.ToString(CultureInfo.InvariantCulture)}, {value.Z.ToString(CultureInfo.InvariantCulture)}";
    private void PaintWindow()
    {
        nint dc=NativeWindow.BeginPaint(window,out NativeWindow.PaintData paint);PaintCalls++;
        try
        {
            if(dc==0) throw new InvalidOperationException("BeginPaint did not return a native DC.");NativePaintDcCount++;
            if(Rgba.Length==0)return;
            byte[] bgra=Rgba.ToArray();for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);
            var bitmap=new NativeWindow.BitmapInfo {Size=40,Width=256,Height=-256,Planes=1,Bits=32,ImageBytes=(uint)bgra.Length};
            nint memoryDc=NativeWindow.CreateDc(dc);if(memoryDc==0)throw new InvalidOperationException("CreateCompatibleDC failed.");
            nint dib=0,previous=0;
            try
            {
                var surface=new NativeWindow.BitmapInfo{Size=40,Width=512,Height=-512,Planes=1,Bits=32,ImageBytes=512*512*4};
                dib=NativeWindow.CreateBitmap(memoryDc,ref surface,0,out _,0,0);if(dib==0)throw new InvalidOperationException("CreateDIBSection failed.");
                previous=NativeWindow.SelectObject(memoryDc,dib);int copied;
                fixed(byte* data=bgra)copied=NativeWindow.Stretch(memoryDc,0,0,512,512,0,0,256,256,data,ref bitmap,0,0x00cc0020);
                if(copied<=0)throw new InvalidOperationException("StretchDIBits did not copy scanlines.");GdiCopiedScanlines+=copied;
                if(NativeWindow.Copy(dc,220,70,512,512,memoryDc,0,0,0x00cc0020)==0)throw new InvalidOperationException("BitBlt of readback canvas failed.");
            }
            finally {if(previous!=0)NativeWindow.SelectObject(memoryDc,previous);if(dib!=0)NativeWindow.DeleteObject(dib);NativeWindow.DeleteDc(memoryDc);}
        }
        finally {NativeWindow.EndPaint(window,ref paint);}
    }
    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static nint Procedure(nint window,uint message,nuint wParam,nint lParam)
    {
        if(!Hosts.TryGetValue(window,out CourseGameViewHost? host))return NativeWindow.Default(window,message,wParam,lParam);
        try
        {
            if(message==NativeWindow.Command)
            {
                int id=(int)(wParam&0xffff),notification=(int)((wParam>>16)&0xffff);
                if(id==HierarchyId&&notification==1||id is >=PlayId and <=RestoreId&&notification==0){host.Route(id);return 0;}
            }
            if(message==NativeWindow.Timer){if(host.Session.Advance()){host.RecordAdvance();host.Render();}return 0;}
            if(message==NativeWindow.Paint){host.PaintWindow();return 0;}
            if(message==NativeWindow.Destroy){NativeWindow.Quit(0);return 0;}
        }
        catch(Exception error)
        {
            host.LastError=error.GetType().Name+": "+error.Message;host.Session.Pause();
            // The last complete frame remains evidence for its recorded Tick only; it must not be presented as current State.
            try {NativeWindow.Text(host.inspector,"ERROR: "+host.LastError+"\r\nCurrent session Tick "+host.Session.State.Tick+"\r\nLast completed frame Tick "+host.Bundle?.Tick+"\r\nCapture refuses mismatched State/source.\r\nReload or Reset to retry.");}
            catch(Exception displayError) {host.LastError+="; error display: "+displayError.GetType().Name;}
        }
        return NativeWindow.Default(window,message,wParam,lParam);
    }
    internal void MessageLoop()
    {
        while(true)
        {
            int result=NativeWindow.GetMessage(out NativeWindow.Message message,0,0,0);if(result==0)break;if(result<0)throw new InvalidOperationException("GetMessageW failed.");
            NativeWindow.Translate(ref message);NativeWindow.Dispatch(ref message);
        }
    }
    public void Dispose()
    {
        if(window!=0){NativeWindow.KillTimer(window,1);NativeWindow.DestroyWindow(window);Hosts.Remove(window);window=0;}
        NativeWindow.Unregister(className,module);renderer.Dispose();
    }
}
