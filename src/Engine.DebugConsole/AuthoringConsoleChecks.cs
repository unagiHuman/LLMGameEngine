using System.Globalization;
using System.Text.Json;
using Engine.Development;
using Engine.Physics;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void AuthoringSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check,string? legacySnapshot)
    {
        const long s=4294967296;
        const string actor="76000000-0000-4000-8000-000000000001";
        const string wall="79000000-0000-4000-8000-000000000001",flat="79000000-0000-4000-8000-000000000002",ramp="79000000-0000-4000-8000-000000000003";
        const string large="79000000-0000-4000-8000-000000000004",pendingWall="79000000-0000-4000-8000-000000000005";
        var first=c.Client.Current.State.ToArray();
        check("authoring-ready-profile-and-owned-magic",c.Client.Reply.Profile=="physics-mutable-ecs-authoring-v3"
            &&PhysicsDevelopmentController.GameBytes(first).AsSpan(0,8).SequenceEqual("MUTGAME3"u8)&&c.Client.Reply.Tick==0);
        check("authoring-controls-and-readonly-definitions",w.AuthoringControlsEnabled&&w.JointControlsEnabled&&Definitions(c).GetProperty("bodies").GetArrayLength()==3
            &&Definitions(c).GetProperty("terrain").GetArrayLength()==0);
        w.SelectField(actor,"physics-binding.colliderId","1");
        w.SetBodyDefinition("[\"Capsule\",\"536870912\",\"1073741824\",\"0\",\"8589934592\"]");w.Click(30);
        var editPending=c.Client.Current.State.ToArray();var editImage=c.Client.Current.Image.ToArray();var before=c.Client.Reply;
        check("authoring-cas-is-pending-before-step",Body(c,actor).GetProperty("kind").GetString()=="Sphere"&&!editPending.AsSpan().SequenceEqual(first));
        string initialRunner=c.Client.OutputDirectory;
        if(editImage.Length>0)
        {
            // This is a new private Runner output path. A directory at the exact
            // checkpoint pending filename forces IO failure after an isolated GPU capture.
            string blocker=Path.Combine(initialRunner,"last-checkpoint.devhost.pending");
            if(File.Exists(blocker)||Directory.Exists(blocker))throw new DevelopmentException("CONSOLE_AUTHORING_BLOCKER_EXISTS");
            Directory.CreateDirectory(blocker);
            try
            {
                w.Click(1);var rejected=c.Client.Reply;
                check("authoring-gpu-late-checkpoint-io-rejected",rejected.Status=="rejected"&&!c.Client.Process.HasExited);
                check("authoring-gpu-late-rejection-whole-owner-frame-held",editPending.AsSpan().SequenceEqual(c.Client.Current.State)
                    &&editImage.AsSpan().SequenceEqual(c.Client.Current.Image)&&rejected.ProcessId==before.ProcessId
                    &&rejected.FrameCanonical==before.FrameCanonical&&rejected.FrameStateSha256==before.FrameStateSha256
                    &&rejected.Tick==before.Tick&&rejected.Revision==before.Revision&&rejected.SimEpoch==before.SimEpoch
                    &&Body(c,actor).GetProperty("kind").GetString()=="Sphere");
                check("authoring-gpu-late-rejection-checkpoint-held",File.ReadAllBytes(Path.Combine(initialRunner,"last-checkpoint.devhost")).AsSpan().SequenceEqual(editPending));
                File.WriteAllBytes(Path.Combine(output,"late-io-held.devhost"),c.Client.Current.State);
                PngCapture.Write(Path.Combine(output,"late-io-held.png"),c.Client.Current.Image,256,256);
            }
            finally{Directory.Delete(blocker,false);}
        }
        w.Click(1);var edited=Body(c,actor);
        check("authoring-custom-capsule-and-mass-committed",c.Client.Reply.Status=="ok"&&c.Client.Reply.Tick==1
            &&edited.GetProperty("kind").GetString()=="Capsule"&&edited.GetProperty("dimensionsXRaw").GetInt64()==s/8
            &&edited.GetProperty("dimensionsYRaw").GetInt64()==s/4&&edited.GetProperty("massRaw").GetInt64()==2*s
            &&edited.GetProperty("inertiaXXRaw").GetInt64()>0&&edited.GetProperty("inertiaYYRaw").GetInt64()>0);
        var held=c.Client.Current.State.ToArray();var heldImage=c.Client.Current.Image.ToArray();w.Click(34);
        check("authoring-old-definition-cas-rejected-with-whole-state",c.Client.Reply.Status=="rejected"&&c.Client.Reply.Code=="MUTABLE_BODY_EDIT_CAS"
            &&held.AsSpan().SequenceEqual(c.Client.Current.State)&&heldImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.NextSpawn(wall);w.Click(27);w.NextSpawn(flat);w.Click(28);w.NextSpawn(ramp);w.Click(29);w.Click(5);
        var terrainPending=c.Client.Current.State.ToArray();check("authoring-wall-flat-ramp-pending",Definitions(c).GetProperty("terrain").GetArrayLength()==0);
        w.Click(1);check("authoring-wall-flat-ramp-committed",Terrain(c,wall).GetProperty("kind").GetString()=="Plane"
            &&Terrain(c,flat).GetProperty("triangleCount").GetInt32()==2&&Terrain(c,ramp).GetProperty("triangleCount").GetInt32()==2
            &&Terrain(c,flat).GetProperty("cookHash").GetString()!=Terrain(c,ramp).GetProperty("cookHash").GetString());
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"authoring-terrain.png"),c.Client.Current.Image,256,256);
        w.Click(6);check("authoring-pending-terrain-load-full-bytes",terrainPending.AsSpan().SequenceEqual(c.Client.Current.State));w.Click(1);
        var replayGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State).ToArray();var replayImage=c.Client.Current.Image.ToArray();w.Click(7);
        check("authoring-terrain-and-cas-game-replay-full-bytes",replayGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&replayImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.SelectField(flat,"physics-binding.colliderId",Terrain(c,flat).GetProperty("id").GetUInt32().ToString(CultureInfo.InvariantCulture));
        var oldFlat=c.Client.Reply.Entities.Single(e=>e.Id==flat);uint flatId=Terrain(c,flat).GetProperty("id").GetUInt32();w.Click(31);w.Click(1);
        check("authoring-terrain-delete-clears-full-lifetime-selection",!w.HasEntitySelection&&c.Client.Reply.Entities.All(e=>e.Id!=flat));
        w.NextSpawn(flat);w.Click(32);w.Click(1);var replacement=c.Client.Reply.Entities.Single(e=>e.Id==flat);
        check("authoring-same-uuid-id-new-terrain-lifetime",Terrain(c,flat).GetProperty("id").GetUInt32()==flatId
            &&(replacement.Index!=oldFlat.Index||replacement.Generation!=oldFlat.Generation)&&!w.HasEntitySelection);
        held=c.Client.Current.State.ToArray();heldImage=c.Client.Current.Image.ToArray();w.Click(33);
        check("authoring-stale-terrain-control-full-bytes-held",c.Client.Reply.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&heldImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.SelectField(flat,"physics-binding.colliderId",flatId.ToString(CultureInfo.InvariantCulture));w.Click(14);w.Click(1);
        check("authoring-generic-delete-routes-terrain-separately",c.Client.Reply.Status=="ok"&&c.Client.Reply.Entities.All(e=>e.Id!=flat)&&Definitions(c).GetProperty("bodies").GetArrayLength()==3);
        var triangles=new RigidMeshTriangle[1024];long grid=s/32;
        for(int i=0;i<triangles.Length;i++)
        {
            long x=(i%32)*grid,z=(i/32)*grid;
            triangles[i]=new(checked((uint)i+1),new(x,0,z),new(x,0,z+grid),new(x+grid,0,z));
        }
        var mesh=RigidStaticMesh.Cook(triangles,RigidMeshSidedness.FrontOnly);string encoded=Convert.ToBase64String(mesh.Save());
        string[] meshCommand=["mesh-spawn",large,"700",(-8*s).ToString(CultureInfo.InvariantCulture),"0",(-8*s).ToString(CultureInfo.InvariantCulture),encoded[..65536],encoded[65536..]];
        string commandJson=StringArrayJson(meshCommand);
        check("authoring-max-cook-canonical-two-chunks",mesh.Save().Length==RigidStaticMesh.MaximumSnapshotBytes&&encoded.Length==103880&&meshCommand[6].Length==65536&&meshCommand[7].Length==38344
            &&DevelopmentFormat.Utf8.GetByteCount(commandJson)>65536&&DevelopmentFormat.Utf8.GetByteCount(commandJson)<=256*1024);
        w.SetCommand(commandJson);w.Click(10);check("authoring-256k-command-owns-max-cook-before-step",c.Client.Reply.Status=="ok"&&c.Client.Reply.Entities.All(e=>e.Id!=large));w.Click(1);
        check("authoring-max-cook-compact-inspect-without-vertex-payload",Terrain(c,large).GetProperty("triangleCount").GetInt32()==1024&&Terrain(c,large).GetProperty("cookHash").GetString()==mesh.AssetHash
            &&c.Client.Current.Metadata.Length<=DevelopmentWire.MaximumMetadataBytes);
        w.SelectField(actor,"physics-binding.colliderId","1");w.Click(23);w.Click(1);var hinge=InspectJoints(c).Single();uint hingeId=hinge.GetProperty("id").GetUInt32();
        check("authoring-hinge-full-body-endpoints",hinge.GetProperty("kind").GetString()=="Hinge"&&hinge.GetProperty("entityB").GetString()==actor&&hinge.GetProperty("bodyA").GetUInt32()==100);
        w.SetBodyDefinition("[\"Sphere\",\"536870912\",\"0\",\"0\",\"8589934592\"]");w.Click(30);
        w.NextSpawn(pendingWall);w.Click(27);w.SelectJoint(hingeId);w.Click(24);w.Click(22);w.Click(17);w.Click(5);
        var beforeRestart=c.Client.Current.State.ToArray();var control=DevelopmentOwner.ControlOf(beforeRestart);int restartPid=c.Client.Process.Id;w.Click(9);
        var actualPaused=File.ReadAllBytes(Path.Combine(output,"candidate-1.devhost"));var paused=DevelopmentOwner.ControlOf(actualPaused);
        File.WriteAllBytes(Path.Combine(output,"startup-pending.devhost"),actualPaused);File.WriteAllBytes(Path.Combine(output,"authoring-reload-before.devhost"),actualPaused);
        check("authoring-mixed-pending-restart-actual-pause-full-bytes",c.Client.Process.Id!=restartPid&&actualPaused.AsSpan().SequenceEqual(c.Client.Current.State)
            &&PhysicsDevelopmentController.GameBytes(beforeRestart).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(actualPaused))
            &&paused.RunMode=="paused"&&paused.Revision==control.Revision+1&&paused.SimEpoch==control.SimEpoch);
        check("authoring-max-cook-and-active-joint-held-before-pending-flush",Terrain(c,large).GetProperty("cookHash").GetString()==mesh.AssetHash&&Body(c,actor).GetProperty("kind").GetString()=="Capsule"
            &&InspectJoints(c).Single().GetProperty("generation").GetUInt64()==hinge.GetProperty("generation").GetUInt64());
        if(editImage.Length>0)AssertAuthoringRetirement(initialRunner,check);
        string original=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=original.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        if(changed==original)throw new DevelopmentException("CONSOLE_AUTHORING_LOGIC_EXPRESSION");
        int methodPid=c.Client.Process.Id;string mvid=c.Client.Reply.ModuleVersionId;int generation=c.Client.Reply.CodeGeneration;long oldScore=Score(c.Client.Reply);
        var gameBefore=PhysicsDevelopmentController.GameBytes(c.Client.Current.State).ToArray();var imageBefore=c.Client.Current.Image.ToArray();
        w.SetSource(changed);if(c.Client.Reply.MethodSupported){c.Client.Send("pause");w.Click(11);}else w.Click(18);
        check("authoring-mixed-pending-method-or-native-reload-keeps-game-image",gameBefore.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&imageBefore.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("authoring-actual-runtime-method-or-native-new-pid",c.Client.Reply.MethodSupported
            ?c.Client.Process.Id==methodPid&&c.Client.Reply.ModuleVersionId==mvid&&c.Client.Reply.CodeGeneration==generation+1&&c.Client.Reply.CodeResult?.Applied==true
            :c.Client.Process.Id!=methodPid&&c.Client.Reply.Status=="ready");
        w.Click(1);check("authoring-mixed-pending-and-accepted-code-execute",Score(c.Client.Reply)==oldScore+2&&Body(c,actor).GetProperty("kind").GetString()=="Sphere"
            &&Terrain(c,pendingWall).GetProperty("kind").GetString()=="Plane"&&InspectJoints(c).Single().GetProperty("kind").GetString()=="BallSocket");
        replayGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State).ToArray();replayImage=c.Client.Current.Image.ToArray();w.Click(7);
        check("authoring-new-code-branch-full-game-and-image-replay",replayGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&replayImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        held=c.Client.Current.State.ToArray();heldImage=c.Client.Current.Image.ToArray();var invalid=c.Client.Send("method",source:"invalid C#");
        check("authoring-bad-method-keeps-full-owner-frame",invalid.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&heldImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        byte[] corrupt=held.ToArray();corrupt[^1]^=1;var rejectedRestore=c.Client.Send("restore",state:corrupt);
        check("authoring-corrupt-load-keeps-full-owner-frame",rejectedRestore.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&heldImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        int acceptedPid=c.Client.Process.Id;
        try{c.Reload("invalid C#");check("authoring-invalid-build-must-reject",false);}catch(DevelopmentException){check("authoring-bad-build-retains-paused-live-runner",c.Client.Process.Id==acceptedPid&&!c.Client.Process.HasExited
            &&PhysicsDevelopmentController.GameBytes(held).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&heldImage.AsSpan().SequenceEqual(c.Client.Current.Image));}
        w.Click(1);check("authoring-accepted-code-continues-after-rejection",Score(c.Client.Reply)==oldScore+4);
        var retryGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State).ToArray();var retryImage=c.Client.Current.Image.ToArray();long retryEpoch=c.Client.Reply.SimEpoch;int retryPid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(18);check("authoring-corrected-build-retry-new-pid-and-source",c.Client.Process.Id!=retryPid&&c.Client.Reply.SimEpoch==retryEpoch+1&&DevelopmentOwner.SourceOf(c.Client.Current.State)==changed);
        check("authoring-corrected-build-retry-full-game-image-held",retryGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&retryImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(1);check("authoring-corrected-build-code-runs",Score(c.Client.Reply)==oldScore+6);w.Click(5);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-game.png"),c.Client.Current.Image,256,256);
        if(legacySnapshot is not null)MutableCrossProfileRestoreSmoke(c,w,legacySnapshot,output,check);
        var saved=c.Client.Current.State.ToArray();w.Click(8);
        check("authoring-reset-retains-profile-and-clears-selection",c.Client.Reply.Profile=="physics-mutable-ecs-authoring-v3"&&c.Client.Reply.Tick==0&&!w.HasEntitySelection&&Definitions(c).GetProperty("terrain").GetArrayLength()==0);
        bool cleared=false;try{w.Click(33);}catch(DevelopmentException e){cleared=e.Message=="CONSOLE_NO_REMOVED_TERRAIN";}
        check("authoring-reset-clears-terrain-shortcut",cleared);w.Click(6);check("authoring-final-same-profile-save-restores-full-bytes",saved.AsSpan().SequenceEqual(c.Client.Current.State));
    }
    private static JsonElement Definitions(PhysicsDevelopmentController c)
    {
        var field=c.Client.Reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="PhysicsAuthoring.definitions");
        if(field.Kind!="Json"||field.Writable||field.ComponentId!="77000000-0000-4000-8000-000000000004"||field.FieldId!="77100000-0000-4000-8000-000000000006")throw new DevelopmentException("CONSOLE_AUTHORING_INSPECT_CONTRACT");
        using var json=JsonDocument.Parse(field.Value);return json.RootElement.Clone();
    }
    private static JsonElement Body(PhysicsDevelopmentController c,string entity)=>Definitions(c).GetProperty("bodies").EnumerateArray().Single(b=>b.GetProperty("entity").GetString()==entity);
    private static JsonElement Terrain(PhysicsDevelopmentController c,string entity)=>Definitions(c).GetProperty("terrain").EnumerateArray().Single(t=>t.GetProperty("entity").GetString()==entity);
    private static string StringArrayJson(string[] values)
    {using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream)){writer.WriteStartArray();foreach(string value in values)writer.WriteStringValue(value);writer.WriteEndArray();}return DevelopmentFormat.Utf8.GetString(stream.ToArray());}
    private static void AssertAuthoringRetirement(string runner,Action<string,bool> check)
    {
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(runner,"exit.json")));var root=json.RootElement;var resources=root.GetProperty("resources");
        check("authoring-initial-runner-normal-exit-resource-recovery",root.GetProperty("status").GetString()=="passed"&&resources.GetProperty("created").GetInt64()==resources.GetProperty("destroyed").GetInt64()
            &&resources.GetProperty("live").GetInt64()==0&&resources.GetProperty("allocationBytes").GetInt64()==0);
        var captures=root.GetProperty("captures").EnumerateArray().ToArray();var aborted=captures.Where(x=>!x.GetProperty("accepted").GetBoolean()).ToArray();
        check("authoring-real-gpu-aborted-renderer-is-preserved",aborted.Length==1&&aborted[0].GetProperty("resources").GetProperty("created").GetInt64()>0
            &&aborted[0].GetProperty("resources").GetProperty("created").GetInt64()==aborted[0].GetProperty("resources").GetProperty("destroyed").GetInt64()
            &&aborted[0].GetProperty("resources").GetProperty("live").GetInt64()==0&&aborted[0].GetProperty("resources").GetProperty("allocationBytes").GetInt64()==0
            &&captures.Any(x=>x.GetProperty("accepted").GetBoolean()&&x.GetProperty("assetHash").GetString()==aborted[0].GetProperty("assetHash").GetString()));
        check("authoring-all-observed-retired-renderers-recovered",captures.All(x=>x.GetProperty("resources").GetProperty("created").GetInt64()==x.GetProperty("resources").GetProperty("destroyed").GetInt64()
            &&x.GetProperty("resources").GetProperty("live").GetInt64()==0&&x.GetProperty("resources").GetProperty("allocationBytes").GetInt64()==0));
    }
}
