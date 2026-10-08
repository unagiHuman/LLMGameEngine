using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow:IDisposable
{
    private static PhysicsDevelopmentWindow? active;
    private readonly PhysicsDevelopmentController controller;
    private readonly string output;
    private nint window,entities,fields,value,source,command,status,joints,jointStatus,bodyDefinition,authoringStatus;
    private readonly Dictionary<int,nint> buttons=[];
    private Task? work;
    private string? error;
    private bool disposed,closing,closed,playing;
    private readonly DevelopmentFixedStepLoop fixedLoop;
    private bool rebaseClockAfterWork,pauseRequested,drivingClick;
    private int automaticStepCount;
    private long automaticTicks,catchUpFrames;
    private int lastAutomaticStepCount,maximumAutomaticStepCount;
    private int selectedEntity,selectedField,selectedJoint;
    private EntitySelection? entitySelection;
    private (string Component,string Field)? fieldSelection;
    private (uint Id,ulong Generation)? jointSelection;
    private string? nextSpawnId;
    private uint mutableId=300;
    private (string Entity,uint Body,int Index,uint Generation)? removed;
    private uint jointId=1;
    private JointView? removedJoint;
    private bool removedJointCommitted;
    private (EntitySelection Owner,uint Collider,string Kind)? removedTerrain;
    private string[]? previousBodyEdit;
    private const int MaximumCommandBytes=256*1024;
    private readonly record struct EntitySelection(string Id,int Index,uint Generation);
    private readonly record struct JointView(uint Id,ulong Generation,string Kind,string EntityA,int IndexA,uint GenerationA,string EntityB,int IndexB,uint GenerationB,string Summary);
    private bool Mutable=>ProductionSceneEditing||controller.Client.Reply.Profile is "physics-mutable-ecs-v1" or "physics-mutable-ecs-joints-v2" or "physics-mutable-ecs-authoring-v3";
    private bool JointEditing=>ProductionSceneEditing&&ProductionCapability("joints")||controller.Client.Reply.Profile is "physics-mutable-ecs-joints-v2" or "physics-mutable-ecs-authoring-v3";
    private bool AuthoringEditing=>ProductionSceneEditing||controller.Client.Reply.Profile=="physics-mutable-ecs-authoring-v3";
    internal int Actions{get;private set;}
    internal PhysicsDevelopmentWindow(PhysicsDevelopmentController controller,string output,int maximumCatchUpSteps=8)
    {
        if(maximumCatchUpSteps is <1 or >32)throw new ArgumentOutOfRangeException(nameof(maximumCatchUpSteps));
        this.controller=controller;this.output=output;
        fixedLoop=new(System.Diagnostics.Stopwatch.Frequency,DevelopmentOwner.ControlOf(controller.Client.Current.State).TickHz,maximumCatchUpSteps);
        fixedLoop.Reset(System.Diagnostics.Stopwatch.GetTimestamp(),paused:true);
        if(active is not null)throw new InvalidOperationException("One Console window.");active=this;
        nint name=Marshal.StringToHGlobalUni("Engine.PhysicsDevelopment.Console");
        var wc=new NativeWindow.WindowClass{Instance=NativeWindow.Module(null),Procedure=(nint)(delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nint>)&Procedure,ClassName=name,Background=6};
        try{if(NativeWindow.Register(ref wc)==0)throw new InvalidOperationException("Register Console");}finally{Marshal.FreeHGlobal(name);}
        window=NativeWindow.Create(0,"Engine.PhysicsDevelopment.Console",LargeMutable?"Large Mutable — Console / Reload":MixedRagdoll?"Ragdoll + Dynamic boxes / ECS / Jobs — Console / Reload":Ragdoll?"Ragdoll fixed bones / Physics / Recovery — Console / Reload":ProductionController?"Controller D16 / J18 / Yaw17 / Locomotion23 / Integrated24 / Route25 / Coupled26 / Material27 / Joint28 — Console / Reload":ControllerMutable?"Mutable Capsule Controller — ECS Console / Reload":Mutable?"Mutable Bodies — ECS Console / Reload":"Physics Walk — ECS Console / Reload",0x10cf0000,80,30,1180,ProductionJointTypes?1460:ProductionMaterials?1350:ProductionRoutes||ProductionCoupled?1270:ProductionPlatforms?1210:ProductionSceneEditing?1120:Mutable||LargeMutable||ControllerMutable||ProductionController?1000:820,0,0,wc.Instance,0);
        if(window==0)throw new InvalidOperationException("Create Console");
        entities=Control("LISTBOX","",0x50a00101,10,75,235,285,301);
        fields=Control("LISTBOX","",0x50a00101,255,75,450,285,302);
        value=Control("EDIT","",0x50800080,255,365,315,27,303);Button(12,"Set field",580,365,125);
        int x=10;foreach(var item in new[]{(1,"Step"),(2,"Play / Pause"),(3,LargeMutable?"Batch 128":Ragdoll?"Physics":Mutable?"Sphere":"Jump"),(4,LargeMutable?"Split 512":Ragdoll?"Recovery":Mutable?"Box":"Floor"),(5,"Save"),(6,"Load"),(7,"Replay"),(8,"Reset"),(9,"Restart")}){Button(item.Item1,item.Item2,x,10,item.Item1==2?110:80);x+=item.Item1==2?115:85;}
        Button(13,MixedRagdoll?"Hit ragdoll":"Spawn entity",10,365,115);Button(14,MixedRagdoll?"Launch box":"Destroy entity",130,365,115);Button(15,"Add label",10,400,115);Button(16,"Remove label",130,400,115);Button(17,"RNG",255,400,80);
        if(MixedRagdoll)Button(22,"Step x32",720,365,180);
        Button(19,LargeMutable?"Select next":Ragdoll?"Blend 50%":Mutable?"Capsule":"Move right",345,400,110);Button(20,LargeMutable?"Impulse":Ragdoll?"Blend 100%":Mutable?"Reuse body ID":"Move left",460,400,110);Button(21,LargeMutable?"Delete selected":Ragdoll?"Animation":Mutable?"Stale handle":"Stop move",575,400,130);
        Control("STATIC",LargeMutable?"Full lifetime: UUID, index, generation, collider. Batch: 128/512/1000; split drains up to 256 per Tick.":Ragdoll?"Commands: ragdoll-physics / ragdoll-recovery / ragdoll-blend [raw] / ragdoll-animation":ProductionJointTypes?"Commands: joint-spawn28 / joint-edit28; full Joint and endpoint lifetimes, canonical owned definition":ProductionMaterials?"Commands: material-edit UUID,index,generation,expected,replacement; inherit or raw3+combine2":ProductionCoupled?"Commands: controller-input / platform-angular / body-impulse (UUID,index,generation)":ProductionRoutes?"Commands: input / platform-route / platform-yaw / platform-stop (UUID,index,generation)":ProductionPlatforms?ProductionCapability("yawPlatforms")?"Commands: input / platform-motion / platform-yaw / platform-stop / platform-target (full handle)":"Commands: input / platform-motion / platform-stop / platform-target (full handle)":ProductionController?"Commands: right / left / clear-input; Yaw: yaw-right / yaw-left / clear-target":ControllerMutable?"Full command (JSON string array; input: UUID, slot, generation, dx, dy, dz, jump)":Mutable?"Body command: [\"body-spawn\",\"UUID\",\"ID\",\"Sphere\",\"0\",\"4294967296\",\"0\"]":"Full command (JSON string array, e.g. [\"input\",\"67108864\",\"0\",\"0\",\"false\"])",0x50000000,10,440,695,22,0);
        command=Control("EDIT","[\"step\"]",0x50800080,10,466,565,30,304);Button(10,"Execute",585,466,120);
        NativeWindow.Send(command,0xc5,MaximumCommandBytes,0);
        Control("STATIC",(ProductionController||Ragdoll?"PhysicsControllerLogic.cs":ControllerMutable?"PhysicsMutableControllerLogic.cs":LargeMutable||Mutable?"PhysicsMutableLogic.cs":"PhysicsWalkLogic.cs")+" — CoreCLR Method / build and restored process switch",0x50000000,10,510,695,22,0);
        source=Control("EDIT",DevelopmentOwner.SourceOf(controller.Client.Current.State),0x50b010c4,10,535,695,195,305);
        NativeWindow.Send(source,0xc5,65536,0);
        Button(11,"Apply method",720,535,180);Button(18,"Build / Reload",720,575,180);
        if(Mutable)
        {
            jointStatus=Control("STATIC","",0x50000000,720,615,420,25,0);
            joints=Control("LISTBOX","",0x50b00101,720,642,420,118,306);
            NativeWindow.Send(joints,0x194,1800,0);
            Button(22,"Ball socket",10,745,120);Button(23,"Hinge",135,745,100);Button(24,"Delete joint",240,745,120);Button(25,"Reuse joint ID",365,745,140);Button(26,"Stale joint",510,745,130);
            Button(27,"Wall",10,785,85);Button(28,"Flat mesh",100,785,110);Button(29,"Ramp mesh",215,785,110);
            Button(31,"Delete terrain",330,785,120);Button(32,"Reuse terrain ID",455,785,140);Button(33,"Stale terrain",600,785,120);
            Control("STATIC","Body raw definition [shape, dx, dy, dz, mass] — CAS uses the selected full lifetime and current raw definition",0x50000000,10,825,1110,22,0);
            bodyDefinition=Control("EDIT","[\"Capsule\",\"536870912\",\"536870912\",\"0\",\"8589934592\"]",0x50800080,10,852,695,30,307);
            Button(30,"Apply body CAS",720,852,155);Button(34,"Stale body CAS",880,852,155);
            authoringStatus=Control("STATIC","",0x50000000,10,895,1120,55,0);
        }
        status=Control("STATIC","",0x50000000,10,45,1110,28,0);
        var initial=controller.Client.Reply.Entities.FirstOrDefault();if(initial is not null)entitySelection=new(initial.Id,initial.Index,initial.Generation);
        if(Ragdoll)foreach(int id in MixedRagdoll?new[]{12,15,16,17}:new[]{12,13,14,15,16,17})NativeWindow.Enable(buttons[id],0);
        if(LargeMutable)CreateLargeMutableControls();if(ControllerMutable)CreateControllerControls();if(ProductionController)CreateProductionControllerControls();NativeWindow.SetTimer(window,1,16,0);Refresh();RebasePlayClock();NativeWindow.Show(window,5);NativeWindow.Update(window);
    }
    internal nint Handle=>window;
    private nint Control(string cls,string title,uint style,int x,int y,int w,int h,int id)=>NativeWindow.Create(0,cls,title,style,x,y,w,h,window,id,NativeWindow.Module(null),0);
    private void Button(int id,string label,int x,int y,int width)=>buttons[id]=Control("BUTTON",label,0x50010000,x,y,width,30,id);
    private static string ReadText(nint handle,int maximum=65536)
    {
        int length=checked((int)NativeWindow.Send(handle,0xe,0,0));if(length<0||length>maximum)throw new DevelopmentException("CONSOLE_TEXT_SIZE");
        char[] chars=new char[length+1];fixed(char* p=chars){int read=NativeWindow.GetText(handle,p,chars.Length);if(read!=length)throw new DevelopmentException("CONSOLE_TEXT_CHANGED");return new(chars,0,read);}
    }
    private static void Add(nint list,string text){nint p=Marshal.StringToHGlobalUni(text);try{NativeWindow.Send(list,NativeWindow.ListAdd,0,p);}finally{Marshal.FreeHGlobal(p);}}
    private DevelopmentEntity Selected()
    {
        if(entitySelection is not {} token)throw new DevelopmentException("CONSOLE_ENTITY_SELECTION");
        return controller.Client.Reply.Entities.SingleOrDefault(e=>e.Id==token.Id&&e.Index==token.Index&&e.Generation==token.Generation)
            ??throw new DevelopmentException("CONSOLE_ENTITY_LIFETIME");
    }
    private string Entity()=>Selected().Id;
    private void Refresh()
    {
        var reply=controller.Client.Reply;playing=error is null&&reply.RunMode=="playing";NativeWindow.Send(entities,NativeWindow.ListReset,0,0);
        foreach(var entity in reply.Entities)Add(entities,entity.Name+" ["+entity.Index+":"+entity.Generation+"] "+entity.Id);
        selectedEntity=entitySelection is {} token?Array.FindIndex(reply.Entities,e=>e.Id==token.Id&&e.Index==token.Index&&e.Generation==token.Generation):-1;
        if(selectedEntity<0){entitySelection=null;fieldSelection=null;}
        NativeWindow.Send(entities,NativeWindow.ListSetSelection,unchecked((nuint)selectedEntity),0);RefreshFields();
        RefreshJoints();
        RefreshAuthoring();
        if(LargeMutable)RefreshLargeMutable();if(ControllerMutable)RefreshController();if(ProductionController)RefreshProductionController();if(Ragdoll)RefreshRagdollControls();
        NativeWindow.Text(status,$"{reply.Runtime} PID {reply.ProcessId} · Tick {reply.Tick} · {reply.RunMode} · fixed {fixedLoop.TickHz}Hz x{lastAutomaticStepCount}/{fixedLoop.MaximumCatchUpSteps} · capped {fixedLoop.TotalDiscardedElapsedSeconds:F3}s · epoch {reply.SimEpoch} · {reply.Status} {reply.Code} {error}");NativeWindow.Invalidate(window,0,0);
    }
    private JointView[] JointViews()
    {
        if(!JointEditing)return [];
        var observed=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).SingleOrDefault(f=>f.Name=="PhysicsJoints.bindings");
        if(observed is null||observed.Kind!="Json"||observed.Writable||observed.ComponentId!="77000000-0000-4000-8000-000000000003"||observed.FieldId!="77100000-0000-4000-8000-000000000005")throw new DevelopmentException("CONSOLE_JOINT_INSPECT_CONTRACT");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(observed.Value),512*1024);
        using var document=JsonDocument.Parse(observed.Value);
        return document.RootElement.EnumerateArray().Select(j=>
        {
            uint id=j.GetProperty("id").GetUInt32();ulong generation=j.GetProperty("generation").GetUInt64();string kind=j.GetProperty("kind").GetString()!;
            string a=j.GetProperty("entityA").GetString()!,b=j.GetProperty("entityB").GetString()!;
            int indexA=j.GetProperty("indexA").GetInt32(),indexB=j.GetProperty("indexB").GetInt32();uint generationA=j.GetProperty("generationA").GetUInt32(),generationB=j.GetProperty("generationB").GetUInt32();
            string summary=$"Joint {id}:{generation} {kind} · A {a} [{indexA}:{generationA}] · B {b} [{indexB}:{generationB}] · anchor {j.GetProperty("anchorErrorRaw").GetInt64()} · axis {j.GetProperty("axisErrorRaw").GetInt64()} · angle {j.GetProperty("angleRaw").GetInt64()} raw";
            return new JointView(id,generation,kind,a,indexA,generationA,b,indexB,generationB,summary);
        }).OrderBy(j=>j.Id).ToArray();
    }
    private void RefreshJoints()
    {
        if(joints==0)return;
        var all=JointViews();NativeWindow.Send(joints,NativeWindow.ListReset,0,0);foreach(var joint in all)Add(joints,joint.Summary);
        selectedJoint=jointSelection is {} selected?Array.FindIndex(all,j=>j.Id==selected.Id&&j.Generation==selected.Generation):-1;
        if(selectedJoint<0)jointSelection=null;NativeWindow.Send(joints,NativeWindow.ListSetSelection,unchecked((nuint)selectedJoint),0);
        foreach(int id in new[]{22,23,24,25,26})NativeWindow.Enable(buttons[id],JointEditing?1:0);
        NativeWindow.Text(jointStatus,JointEditing?$"Joint lifetimes / raw error · {all.Length} active · read-only":"Joint editing disabled: legacy MUTGAME1 / RIGSES12.");
        if(removedJoint is {} token)
        {
            bool oldAlive=all.Any(j=>j.Id==token.Id&&j.Generation==token.Generation);
            if(removedJointCommitted&&oldAlive){removedJoint=null;removedJointCommitted=false;}
            else if(!oldAlive)removedJointCommitted=true;
        }
    }
    private JointView DeletedJoint()
    {
        if(removedJoint is not {} token)throw new DevelopmentException("CONSOLE_NO_REMOVED_JOINT");
        if(!removedJointCommitted||JointViews().Any(j=>j.Id==token.Id&&j.Generation==token.Generation))throw new DevelopmentException("CONSOLE_JOINT_DELETE_NOT_COMMITTED");
        return token;
    }
    private void SpawnJoint(string kind,JointView? reuse=null,string? selectedEndpoint=null)
    {
        if(!JointEditing)throw new DevelopmentException("CONSOLE_JOINT_LEGACY_DISABLED");
        const string floor="76000000-0000-4000-8000-000000000064",trigger="76000000-0000-4000-8000-0000000000c8";
        var all=controller.Client.Reply.Entities;
        var eligible=AuthoringEditing?AuthoringDefinitions().GetProperty("bodies").EnumerateArray().Where(b=>!b.GetProperty("static").GetBoolean()&&!b.GetProperty("kinematic").GetBoolean()&&(!b.TryGetProperty("pinned",out var pinned)||!pinned.GetBoolean())).Select(b=>b.GetProperty("entity").GetString()!).ToHashSet(StringComparer.Ordinal):null;
        var bodies=all.Where(e=>e.Id!=floor&&e.Id!=trigger&&e.Fields.Any(f=>f.Name=="physics-binding.colliderId")&&(eligible is null||eligible.Contains(e.Id))).ToArray();
        var a=all.SingleOrDefault(e=>e.Id==floor&&e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value=="100"));
        var b=reuse is {} old?bodies.SingleOrDefault(e=>e.Id==old.EntityB):bodies.SingleOrDefault(e=>e.Id==(selectedEndpoint??Entity()));
        if(ProductionSceneEditing)a=reuse is {} previous?bodies.SingleOrDefault(e=>e.Id==previous.EntityA):bodies.FirstOrDefault(e=>e.Id!=b?.Id);
        if(a is null||b is null)throw new DevelopmentException("CONSOLE_JOINT_ENDPOINTS");
        // A shortcut refers to both original endpoint lifetimes, even when a UUID is reused.
        if(reuse is {} token&&(token.EntityA!=a.Id||token.IndexA!=a.Index||token.GenerationA!=a.Generation||token.EntityB!=b.Id||token.IndexB!=b.Index||token.GenerationB!=b.Generation))throw new DevelopmentException("CONSOLE_JOINT_ENDPOINT_LIFETIME");
        var occupied=JointViews().Select(j=>j.Id).ToHashSet();while(occupied.Contains(jointId))jointId=checked(jointId+1);
        uint id=reuse?.Id??jointId; if(occupied.Contains(id))throw new DevelopmentException("CONSOLE_JOINT_ID_STILL_LIVE");
        if(reuse is null)jointId=checked(jointId+1);
        controller.Client.Send("joint-preset",[id.ToString(System.Globalization.CultureInfo.InvariantCulture),kind,a.Id,b.Id]);
    }
    private void RefreshFields()
    {
        NativeWindow.Send(fields,NativeWindow.ListReset,0,0);var all=controller.Client.Reply.Entities;if(selectedEntity<0||selectedEntity>=all.Length){selectedField=-1;NativeWindow.Text(value,"");return;}
        foreach(var f in all[selectedEntity].Fields)Add(fields,(f.Writable?"editable ":"physics ")+f.Name+" = "+f.Value+" · "+f.Kind+" · "+f.ComponentId+" / "+f.FieldId);
        var values=all[selectedEntity].Fields;selectedField=fieldSelection is {} selected?Array.FindIndex(values,f=>f.ComponentId==selected.Component&&f.FieldId==selected.Field):-1;
        if(selectedField<0)fieldSelection=null;NativeWindow.Send(fields,NativeWindow.ListSetSelection,unchecked((nuint)selectedField),0);NativeWindow.Text(value,selectedField>=0?values[selectedField].Value:"");
    }
    private void Begin(Action action,bool rebaseClock=false,bool clearError=true)
    {
        if(work is not null)return;if(clearError)error=null;Actions++;
        if(rebaseClock){fixedLoop.Pause(System.Diagnostics.Stopwatch.GetTimestamp());rebaseClockAfterWork=true;}
        work=Task.Run(()=>{try{action();}catch(Exception e){error=e.Message;}finally{NativeWindow.Post(window,NativeWindow.WorkCompleted,0,0);}});
    }
    private void RebasePlayClock()
    {
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        if(playing&&!closing)fixedLoop.Resume(now);else fixedLoop.Pause(now);
        rebaseClockAfterWork=false;
    }
    private void SetRunMode(bool play)
    {
        var reply=controller.Client.Send(play?"play":"pause");
        if(reply.Status=="rejected")throw new DevelopmentException(reply.Code??"CONSOLE_RUN_MODE_REJECTED");
    }
    private void PumpFixedUpdates()
    {
        if(!playing||closing||work is not null||drivingClick)return;
        var frame=fixedLoop.Advance(System.Diagnostics.Stopwatch.GetTimestamp());
        if(frame.StepCount==0)return;
        automaticStepCount=frame.StepCount;
        Begin(()=>
        {
            var reply=controller.Client.Send("fixed-step",[frame.StepCount.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
            if(reply.Status=="rejected")throw new DevelopmentException(reply.Code??"CONSOLE_FIXED_STEP_REJECTED");
        });
    }
    private void CompleteWork(nint hwnd)
    {
        work?.GetAwaiter().GetResult();work=null;
        bool stopAfterBatch=pauseRequested||(automaticStepCount>0&&error is not null);
        if(automaticStepCount>0&&error is null)
        {
            if(!pauseRequested)fixedLoop.ConsumeSteps(automaticStepCount);
            automaticTicks+=automaticStepCount;lastAutomaticStepCount=automaticStepCount;
            maximumAutomaticStepCount=Math.Max(maximumAutomaticStepCount,automaticStepCount);
            if(automaticStepCount>1)catchUpFrames++;
        }
        automaticStepCount=0;pauseRequested=false;
        if(stopAfterBatch)
        {
            playing=false;fixedLoop.Pause(System.Diagnostics.Stopwatch.GetTimestamp());
            if(controller.Client.Reply.RunMode=="playing")
            {
                Begin(()=>SetRunMode(false),rebaseClock:true,clearError:false);
                return;
            }
        }
        Refresh();
        if(rebaseClockAfterWork||fixedLoop.IsPaused==playing)RebasePlayClock();
        if(closing){NativeWindow.DestroyWindow(hwnd);return;}
        PumpFixedUpdates();
    }
    private void Invoke(int id)
    {
        if(id==2&&work is not null)
        {
            if(playing){playing=false;pauseRequested=true;fixedLoop.Pause(System.Diagnostics.Stopwatch.GetTimestamp());}
            return;
        }
        if(LargeMutable&&LargeMutableAction(id))return;
        if(MixedRagdoll&&id==22){Begin(()=>RagdollStep(32),rebaseClock:true);return;}
        if(MixedRagdoll&&id is 13 or 14){Begin(()=>RagdollAction(id));return;}
        if(Ragdoll&&id is 3 or 4 or 19 or 20 or 21){Begin(()=>RagdollAction(id));return;}
        if(Ragdoll&&id is 12 or 13 or 14 or 15 or 16 or 17){error="CONSOLE_RAGDOLL_READ_ONLY";return;}
        if(ProductionJointTypes&&id is 53 or 54){Begin(()=>JointTypesAction(id));return;}
        if(ProductionMaterials&&id is >=49 and <=52){Begin(()=>MaterialAction(id));return;}
        if(ProductionPlatforms&&id is >=35 and <=48){Begin(()=>ProductionControllerAction(id));return;}
        if(ProductionController&&id is 3 or 4 or 19 or 20 or 21){Begin(()=>ProductionControllerAction(id));return;}if(ProductionController&&(id is 12 or 13 or 15 or 16 or 17||id==14&&!ProductionSceneEditing)){error="CONSOLE_CONTROLLER_READ_ONLY";return;}if(ControllerMutable&&id>=35&&id<=43){Begin(()=>ControllerAction(id));return;}
        if(work is not null)return;
        if(id is >=27 and <=34&&!AuthoringEditing){error="CONSOLE_AUTHORING_LEGACY_DISABLED";return;}
        if(id is >=22 and <=26&&!JointEditing){error="CONSOLE_JOINT_LEGACY_DISABLED";return;}
        if(id==2){bool requestedPlay=!playing;playing=requestedPlay;Begin(()=>SetRunMode(requestedPlay),rebaseClock:true);return;}
        if(id==10){string text=ReadText(command,MaximumCommandBytes);Begin(()=>{DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(text),MaximumCommandBytes);using var json=JsonDocument.Parse(text);var a=json.RootElement.EnumerateArray().Select(v=>v.GetString()??throw new DevelopmentException("COMMAND_STRING")).ToArray();if(a.Length==0)throw new DevelopmentException("COMMAND_EMPTY");DevelopmentFormat.ValidateCommand(new(a[0],a[1..]));controller.Client.Send(a[0],a[1..]);},rebaseClock:true);return;}
        if(id is 11 or 18){string code=ReadText(source);Begin(()=>{if(id==11)controller.Client.Send("method",source:code);else controller.Reload(code);},rebaseClock:true);return;}
        if(id==12){var selected=Selected();if(selectedField<0||fieldSelection is not {} key)throw new DevelopmentException("CONSOLE_FIELD_SELECTION");var field=selected.Fields.Single(f=>f.ComponentId==key.Component&&f.FieldId==key.Field);string entity=selected.Id,text=ReadText(value);Begin(()=>controller.Client.Send("set",[entity,field.ComponentId,field.FieldId,text]));return;}
        if(id==30){string[] edit=BodyEditArguments(ReadText(bodyDefinition));Begin(()=>{if(controller.Client.Send("body-edit",edit).Status!="rejected")previousBodyEdit=edit.ToArray();});return;}
        if(id is 22 or 23){string endpoint=Entity();Begin(()=>SpawnJoint(id==22?"BallSocket":"Hinge",selectedEndpoint:endpoint));return;}
        if(id==31){var owner=Selected();var terrain=TerrainView(owner)??throw new DevelopmentException("CONSOLE_TERRAIN_SELECTION");Begin(()=>DestroyTerrain(owner,terrain));return;}
        if(id is 14 or 15 or 16)
        {
            var selected=Selected();string entity=selected.Id;
            if(id==14&&Mutable&&selected.Fields.Any(f=>f.Name=="physics-binding.colliderId"))
            {
                uint body=uint.Parse(selected.Fields.Single(f=>f.Name=="physics-binding.colliderId").Value,System.Globalization.CultureInfo.InvariantCulture);
                if(AuthoringEditing&&TerrainView(selected) is {} terrain){Begin(()=>DestroyTerrain(selected,terrain));}
                else
                {
                    if(ProductionSceneEditing&&BodyView(selected).GetProperty("pinned").GetBoolean()){error="CONSOLE_BODY_PINNED";return;}
                    Begin(()=>{var reply=controller.Client.Send("body-destroy",[entity,selected.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),selected.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]);if(reply.Status!="rejected")removed=(entity,body,selected.Index,selected.Generation);});
                }
            }
            else Begin(()=>controller.Client.Send(id==14?"destroy":id==15?"add-label":"remove-label",[entity]));return;
        }
        Begin(()=>
        {
            switch(id)
            {
                case 1:if(Ragdoll)RagdollStep();else controller.Client.Send("step");break;case 3:if(ControllerMutable)ControllerInput(0,true);else if(Mutable)SpawnBody("Sphere");else controller.Client.Send("jump");break;case 4:if(Mutable)SpawnBody("Box");else controller.Client.Send("floor");break;
                case 5:File.WriteAllBytes(Path.Combine(output,"user.devhost"),controller.Client.Current.State);break;
                case 6:if(controller.Client.Send("restore",state:File.ReadAllBytes(Path.Combine(output,"user.devhost"))).Status!="rejected"){removed=null;removedJoint=null;removedJointCommitted=false;removedTerrain=null;previousBodyEdit=null;controllerDeleted=null;}break;
                case 7:controller.Client.Send("replay");break;case 8:if(controller.Client.Send("reset").Status!="rejected"){removed=null;removedJoint=null;removedJointCommitted=false;removedTerrain=null;previousBodyEdit=null;controllerDeleted=null;entitySelection=null;fieldSelection=null;jointSelection=null;}break;
                case 9:controller.Reload();break;
                case 13:string entityId=nextSpawnId??Guid.NewGuid().ToString("D");nextSpawnId=null;controller.Client.Send("spawn",[entityId,"pickup"]);break;case 17:controller.Client.Send("rng");break;
                case 19:if(ControllerMutable)ControllerInput(4294967296L/256);else if(Mutable)SpawnBody("Capsule");else controller.Client.Send("input",["67108864","0","0","false"]);break;
                case 20:if(ControllerMutable)ControllerInput(-4294967296L/256);else if(Mutable){if(removed is {} token)SpawnBody("Sphere",token.Body);else throw new DevelopmentException("CONSOLE_NO_REMOVED_BODY");}else controller.Client.Send("input",["-67108864","0","0","false"]);break;
                case 21:if(ControllerMutable)ControllerInput(0);else if(Mutable){if(removed is {} stale)controller.Client.Send("body-destroy",[stale.Entity,stale.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),stale.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]);else throw new DevelopmentException("CONSOLE_NO_REMOVED_BODY");}else controller.Client.Send("input",["0","0","0","false"]);break;
                case 22:SpawnJoint("BallSocket");break;case 23:SpawnJoint("Hinge");break;
                case 24:
                    var live=JointViews();if(jointSelection is not {} jointToken)throw new DevelopmentException("CONSOLE_JOINT_SELECTION");var selected=live.SingleOrDefault(j=>j.Id==jointToken.Id&&j.Generation==jointToken.Generation);if(selected.Id==0)throw new DevelopmentException("CONSOLE_JOINT_LIFETIME");
                    if(controller.Client.Send("joint-destroy",[selected.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),selected.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]).Status!="rejected"){removedJoint=selected;removedJointCommitted=false;}break;
                case 25:var reused=DeletedJoint();SpawnJoint(reused.Kind,reused);break;
                case 26:var staleJoint=DeletedJoint();controller.Client.Send("joint-destroy",[staleJoint.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),staleJoint.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]);break;
                case 27:SpawnTerrain("Wall");break;case 28:SpawnTerrain("Flat");break;case 29:SpawnTerrain("Ramp");break;
                case 31:var terrainOwner=Selected();var terrain=TerrainView(terrainOwner)??throw new DevelopmentException("CONSOLE_TERRAIN_SELECTION");DestroyTerrain(terrainOwner,terrain);break;
                case 32:if(removedTerrain is not {} reusedTerrain)throw new DevelopmentException("CONSOLE_NO_REMOVED_TERRAIN");if(controller.Client.Reply.Entities.Any(e=>e.Id==reusedTerrain.Owner.Id&&e.Index==reusedTerrain.Owner.Index&&e.Generation==reusedTerrain.Owner.Generation))throw new DevelopmentException("CONSOLE_TERRAIN_DELETE_NOT_COMMITTED");SpawnTerrain(reusedTerrain.Kind=="Plane"?"Wall":"Flat",reusedTerrain.Collider);break;
                case 33:if(removedTerrain is not {} staleTerrain)throw new DevelopmentException("CONSOLE_NO_REMOVED_TERRAIN");controller.Client.Send("terrain-destroy",[staleTerrain.Owner.Id,Raw(staleTerrain.Owner.Index),Raw(staleTerrain.Owner.Generation)]);break;
                case 34:if(previousBodyEdit is not {} staleEdit)throw new DevelopmentException("CONSOLE_NO_BODY_EDIT");controller.Client.Send("body-edit",staleEdit.ToArray());break;
            }
        },rebaseClock:id is 1 or 6 or 7 or 8 or 9);
    }
    private void SpawnBody(string shape,uint? reuse=null)
    {
        string id=nextSpawnId??Guid.NewGuid().ToString("D");nextSpawnId=null;
        var occupied=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).Where(f=>f.Name=="physics-binding.colliderId").Select(f=>uint.Parse(f.Value,System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        while(occupied.Contains(mutableId))mutableId++;
        uint body=reuse??mutableId++;
        // Preset raw inputs are journaled. Rendering coordinates never feed back into Simulation.
        long x=((body%3) switch{0=>-1L,1=>1L,_=>2L})*4294967296L/2;
        controller.Client.Send("body-spawn",[id,body.ToString(System.Globalization.CultureInfo.InvariantCulture),shape,x.ToString(System.Globalization.CultureInfo.InvariantCulture),"4294967296","0"]);
    }
    private static string Raw(long raw)=>raw.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private JsonElement AuthoringDefinitions()
    {
        if(!AuthoringEditing)throw new DevelopmentException("CONSOLE_AUTHORING_LEGACY_DISABLED");
        var field=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).SingleOrDefault(f=>f.Name=="PhysicsAuthoring.definitions");
        if(field is null||field.Kind!="Json"||field.Writable||field.ComponentId!="77000000-0000-4000-8000-000000000004"||field.FieldId!="77100000-0000-4000-8000-000000000006")throw new DevelopmentException("CONSOLE_AUTHORING_INSPECT_CONTRACT");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(field.Value),DevelopmentWire.MaximumMetadataBytes);
        using var json=JsonDocument.Parse(field.Value);return json.RootElement.Clone();
    }
    private static bool SameOwner(JsonElement definition,DevelopmentEntity entity)
        =>definition.GetProperty("entity").GetString()==entity.Id&&definition.GetProperty("index").GetInt32()==entity.Index&&definition.GetProperty("generation").GetUInt32()==entity.Generation;
    private JsonElement? TerrainView(DevelopmentEntity entity)
    {
        var found=AuthoringDefinitions().GetProperty("terrain").EnumerateArray().SingleOrDefault(t=>SameOwner(t,entity));
        return found.ValueKind==JsonValueKind.Undefined?null:found;
    }
    private JsonElement BodyView(DevelopmentEntity entity)
    {
        var found=AuthoringDefinitions().GetProperty("bodies").EnumerateArray().SingleOrDefault(b=>SameOwner(b,entity));
        if(found.ValueKind==JsonValueKind.Undefined)throw new DevelopmentException("CONSOLE_BODY_SELECTION");return found;
    }
    private string[] BodyEditArguments(string text)
    {
        var entity=Selected();var body=BodyView(entity);if(body.GetProperty("pinned").GetBoolean())throw new DevelopmentException("CONSOLE_BODY_PINNED");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(text),65536);using var json=JsonDocument.Parse(text);
        var replacement=json.RootElement.EnumerateArray().Select(v=>v.GetString()??throw new DevelopmentException("CONSOLE_BODY_RAW_STRING")).ToArray();
        if(replacement.Length!=5)throw new DevelopmentException("CONSOLE_BODY_RAW_COUNT");
        string[] result=[entity.Id,Raw(entity.Index),Raw(entity.Generation),body.GetProperty("kind").GetString()!,
            Raw(body.GetProperty("dimensionsXRaw").GetInt64()),Raw(body.GetProperty("dimensionsYRaw").GetInt64()),Raw(body.GetProperty("dimensionsZRaw").GetInt64()),Raw(body.GetProperty("massRaw").GetInt64()),..replacement];
        DevelopmentFormat.ValidateCommand(new("body-edit",result));return result;
    }
    private void RefreshAuthoring()
    {
        if(authoringStatus==0)return;foreach(int id in new[]{27,28,29,30,31,32,33,34})NativeWindow.Enable(buttons[id],AuthoringEditing?1:0);
        if(!AuthoringEditing){NativeWindow.Text(authoringStatus,"Terrain / raw Body CAS editing disabled: "+controller.Client.Reply.Profile+" retains its original save contract.");return;}
        var definitions=AuthoringDefinitions();string summary=$"Read-only: {definitions.GetProperty("bodies").GetArrayLength()} Bodies, {definitions.GetProperty("terrain").GetArrayLength()} terrain · selected full lifetime required.";
        if(entitySelection is {} selected)
        {
            var entity=Selected();var body=definitions.GetProperty("bodies").EnumerateArray().SingleOrDefault(b=>SameOwner(b,entity));
            var terrain=definitions.GetProperty("terrain").EnumerateArray().SingleOrDefault(t=>SameOwner(t,entity));
            if(ProductionSceneEditing)
            {
                bool bodyEditable=body.ValueKind!=JsonValueKind.Undefined&&!body.GetProperty("pinned").GetBoolean();
                NativeWindow.Enable(buttons[14],bodyEditable||terrain.ValueKind!=JsonValueKind.Undefined?1:0);NativeWindow.Enable(buttons[30],bodyEditable?1:0);
            }
            if(body.ValueKind!=JsonValueKind.Undefined)summary=$"{selected.Id} [{selected.Index}:{selected.Generation}] · {body.GetProperty("kind").GetString()} dimensions raw ({body.GetProperty("dimensionsXRaw").GetInt64()},{body.GetProperty("dimensionsYRaw").GetInt64()},{body.GetProperty("dimensionsZRaw").GetInt64()}) · mass {body.GetProperty("massRaw").GetInt64()} · inertia raw ({body.GetProperty("inertiaXXRaw").GetInt64()},{body.GetProperty("inertiaYYRaw").GetInt64()},{body.GetProperty("inertiaZZRaw").GetInt64()})";
            else if(terrain.ValueKind!=JsonValueKind.Undefined)summary=terrain.GetProperty("kind").GetString()=="Plane"
                ?$"{selected.Id} [{selected.Index}:{selected.Generation}] · infinite Plane normal raw ({terrain.GetProperty("normalXRaw").GetInt64()},{terrain.GetProperty("normalYRaw").GetInt64()},{terrain.GetProperty("normalZRaw").GetInt64()}) offset {terrain.GetProperty("offsetRaw").GetInt64()} · finite display"
                :$"{selected.Id} [{selected.Index}:{selected.Generation}] · Mesh {terrain.GetProperty("triangleCount").GetInt32()} triangles · {terrain.GetProperty("sidedness").GetString()} · Cook {terrain.GetProperty("cookHash").GetString()}";
        }
        NativeWindow.Text(authoringStatus,summary);
    }
    private void SpawnTerrain(string kind,uint? reuse=null)
    {
        string entity=nextSpawnId??Guid.NewGuid().ToString("D");nextSpawnId=null;
        var occupied=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).Where(f=>f.Name=="physics-binding.colliderId").Select(f=>uint.Parse(f.Value,System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        while(occupied.Contains(mutableId))mutableId=checked(mutableId+1);uint collider=reuse??mutableId; if(reuse is null)mutableId=checked(mutableId+1);
        if(occupied.Contains(collider))throw new DevelopmentException("CONSOLE_TERRAIN_ID_STILL_LIVE");controller.Client.Send("terrain-preset",[entity,Raw(collider),kind]);
    }
    private void DestroyTerrain(DevelopmentEntity entity,JsonElement terrain)
    {
        uint collider=terrain.GetProperty("id").GetUInt32();string kind=terrain.GetProperty("kind").GetString()!;
        if(controller.Client.Send("terrain-destroy",[entity.Id,Raw(entity.Index),Raw(entity.Generation)]).Status!="rejected")removedTerrain=(new(entity.Id,entity.Index,entity.Generation),collider,kind);
    }
    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static nint Procedure(nint hwnd,uint msg,nuint wp,nint lp)
    {
        var self=active;if(self is null)return NativeWindow.Default(hwnd,msg,wp,lp);
        try
        {
            if(msg==NativeWindow.Command){int id=(int)(wp&65535),notification=(int)(wp>>16);if(id==301&&notification==1){self.selectedEntity=(int)NativeWindow.Send(self.entities,NativeWindow.ListGetSelection,0,0);var all=self.controller.Client.Reply.Entities;self.entitySelection=self.selectedEntity>=0&&self.selectedEntity<all.Length?new(all[self.selectedEntity].Id,all[self.selectedEntity].Index,all[self.selectedEntity].Generation):null;self.fieldSelection=null;self.RefreshFields();self.RefreshAuthoring();self.RefreshProductionPlatforms();self.RefreshMaterialControls();self.RefreshJointTypesControls();}else if(id==302&&notification==1){self.selectedField=(int)NativeWindow.Send(self.fields,NativeWindow.ListGetSelection,0,0);var all=self.Selected().Fields;self.fieldSelection=self.selectedField>=0&&self.selectedField<all.Length?(all[self.selectedField].ComponentId,all[self.selectedField].FieldId):null;self.RefreshFields();}else if(id==306&&notification==1){self.selectedJoint=(int)NativeWindow.Send(self.joints,NativeWindow.ListGetSelection,0,0);var all=self.JointViews();self.jointSelection=self.selectedJoint>=0&&self.selectedJoint<all.Length?(all[self.selectedJoint].Id,all[self.selectedJoint].Generation):null;self.RefreshJointTypesControls();}else if(notification==0&&self.buttons.ContainsKey(id))self.Invoke(id);return 0;}
            if(msg==NativeWindow.WorkCompleted){self.CompleteWork(hwnd);return 0;}
            if(msg==NativeWindow.Timer){self.PumpFixedUpdates();return 0;}
            if(msg==0x10){self.playing=false;self.closing=true;self.pauseRequested=true;self.fixedLoop.Pause(System.Diagnostics.Stopwatch.GetTimestamp());self.Lifecycle("close");if(self.work is null)NativeWindow.DestroyWindow(hwnd);return 0;}
            if(msg==NativeWindow.Destroy){self.closed=true;self.playing=false;self.fixedLoop.Pause(System.Diagnostics.Stopwatch.GetTimestamp());self.Lifecycle("destroy");NativeWindow.Quit(0);return 0;}
            if(msg==NativeWindow.Paint){self.Paint(hwnd);return 0;}
        }
        catch(Exception e){self.error=e.Message;}
        return NativeWindow.Default(hwnd,msg,wp,lp);
    }
    private void Paint(nint hwnd)
    {
        nint dc=NativeWindow.BeginPaint(hwnd,out var paint);try{var rgba=controller.Client.Current.Image;if(rgba.Length==0)return;var bgra=rgba.ToArray();for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);var bitmap=new NativeWindow.BitmapInfo{Size=40,Width=256,Height=-256,Planes=1,Bits=32};fixed(byte* p=bgra)NativeWindow.Stretch(dc,720,80,420,420,0,0,256,256,p,ref bitmap,0,0xcc0020);}finally{NativeWindow.EndPaint(hwnd,ref paint);}
    }
    private void Lifecycle(string phase)=>File.AppendAllText(Path.Combine(output,"window-lifecycle.txt"),phase+Environment.NewLine);
    internal void Run(){Lifecycle("run");while(!closed){Pump();if(!closed)Thread.Sleep(1);}work?.GetAwaiter().GetResult();work=null;Lifecycle("run-complete");}
    internal void Pump(){while(!closed&&NativeWindow.PeekMessage(out var msg,0,0,0,1)!=0){if(msg.Id==0x12){closed=true;Lifecycle("quit");break;}NativeWindow.Translate(ref msg);NativeWindow.Dispatch(ref msg);if(msg.Id==NativeWindow.WorkCompleted)return;}}
    internal void Click(int id)
    {
        drivingClick=true;
        try{NativeWindow.Send(buttons[id],NativeWindow.ButtonClick,0,0);var timer=System.Diagnostics.Stopwatch.StartNew();while(work is not null){Pump();if(timer.Elapsed.TotalSeconds>(ControllerMutable?720:180))throw new TimeoutException("Console control");Thread.Sleep(5);}Pump();if(error is not null)throw new DevelopmentException(error);}
        finally{drivingClick=false;}
    }
    internal void PumpFor(TimeSpan duration)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(timer.Elapsed<duration){Pump();Thread.Sleep(1);}
    }
    internal void SetSource(string text)=>NativeWindow.Text(source,text);
    internal void NextSpawn(string id)=>nextSpawnId=id;
    internal void SelectField(string entityId,string fieldName,string text)
    {
        var all=controller.Client.Reply.Entities;selectedEntity=Array.FindIndex(all,e=>e.Id==entityId);if(selectedEntity<0)throw new DevelopmentException("CONSOLE_ENTITY_SELECTION");
        var entity=all[selectedEntity];entitySelection=new(entity.Id,entity.Index,entity.Generation);
        selectedField=Array.FindIndex(entity.Fields,f=>f.Name==fieldName);if(selectedField<0)throw new DevelopmentException("CONSOLE_FIELD_SELECTION");var selected=entity.Fields[selectedField];fieldSelection=(selected.ComponentId,selected.FieldId);Refresh();NativeWindow.Text(value,text);
    }
    internal void SetCommand(string text)=>NativeWindow.Text(command,text);
    internal bool JointControlsEnabled=>buttons.TryGetValue(22,out nint button)&&NativeWindow.IsEnabled(button)!=0;
    internal bool AuthoringControlsEnabled=>buttons.TryGetValue(30,out nint button)&&NativeWindow.IsEnabled(button)!=0;
    internal string AuthoringDisabledReason=>authoringStatus==0?"":ReadText(authoringStatus);
    internal bool HasEntitySelection=>entitySelection is not null;
    internal void SetBodyDefinition(string text)=>NativeWindow.Text(bodyDefinition,text);
    internal string JointDisabledReason=>jointStatus==0?"":ReadText(jointStatus);
    internal void SelectJoint(uint id){var all=JointViews();selectedJoint=Array.FindIndex(all,j=>j.Id==id);if(selectedJoint<0)throw new DevelopmentException("CONSOLE_JOINT_SELECTION");jointSelection=(all[selectedJoint].Id,all[selectedJoint].Generation);NativeWindow.Send(joints,NativeWindow.ListSetSelection,(nuint)selectedJoint,0);}
    internal long AutomaticTicks=>automaticTicks;
    internal long CatchUpFrames=>catchUpFrames;
    internal int LastAutomaticStepCount=>lastAutomaticStepCount;
    internal int MaximumAutomaticStepCount=>maximumAutomaticStepCount;
    internal double DiscardedPlaySeconds=>fixedLoop.TotalDiscardedElapsedSeconds;
    public void Dispose(){if(disposed)return;disposed=true;playing=false;fixedLoop.Pause(System.Diagnostics.Stopwatch.GetTimestamp());work?.GetAwaiter().GetResult();NativeWindow.KillTimer(window,1);if(NativeWindow.IsWindow(window)!=0)NativeWindow.DestroyWindow(window);NativeWindow.Unregister("Engine.PhysicsDevelopment.Console",NativeWindow.Module(null));active=null;}
}
