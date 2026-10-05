using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void MutableCrossProfileRestoreSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string legacySnapshot,string output,Action<string,bool> check)
    {
        var file=new FileInfo(legacySnapshot);
        if(!file.Exists||file.Length is <56 or >DevelopmentFormat.MaximumCheckpointBytes)throw new DevelopmentException("CONSOLE_LEGACY_FIXTURE_SIZE");
        byte[] legacy=File.ReadAllBytes(legacySnapshot);var legacyControl=DevelopmentOwner.ControlOf(legacy);
        var legacyGame=PhysicsDevelopmentController.GameBytes(legacy);
        check("cross-profile-fixture-is-legacy-with-current-code",legacyControl.Profile=="physics-mutable-ecs-v1"
            &&legacyControl.Contract=="mutable-body64-fifo64-userpending63-game-tape-score-ledger-fullsave-v1"&&legacyControl.TickHz==64
            &&legacyGame.AsSpan(0,8).SequenceEqual("MUTGAME1"u8)&&DevelopmentOwner.SourceOf(legacy)==DevelopmentOwner.SourceOf(c.Client.Current.State));
        // This is a real canonical legacy Owner produced by the frozen SDK5.
        // A PROFILE rejection follows strict Factory.Load/replay, rather than a corrupt-save or code rejection.
        File.WriteAllBytes(Path.Combine(output,"cross-profile-input.devhost"),legacy);
        var held=c.Client.Current.State.ToArray();var image=c.Client.Current.Image.ToArray();var before=c.Client.Reply;
        string userFile=Path.Combine(output,"user.devhost");byte[] userSaved=File.ReadAllBytes(userFile);
        File.WriteAllBytes(userFile,legacy);
        try{w.Click(6);}finally{File.WriteAllBytes(userFile,userSaved);}
        var rejected=c.Client.Reply;
        check("valid-legacy-load-rejected-before-live-profile-switch",rejected.Status=="rejected"&&rejected.Code=="DEVELOPMENT_RESTORE_PROFILE");
        check("cross-profile-load-holds-complete-owner-and-frame",held.AsSpan().SequenceEqual(c.Client.Current.State)
            &&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&rejected.Profile==before.Profile&&rejected.ProcessId==before.ProcessId
            &&rejected.Tick==before.Tick&&rejected.Revision==before.Revision&&rejected.SimEpoch==before.SimEpoch&&rejected.RunMode==before.RunMode
            &&rejected.FrameCanonical==before.FrameCanonical&&rejected.FrameStateSha256==before.FrameStateSha256&&rejected.RgbaSha256==before.RgbaSha256
            &&rejected.ModuleVersionId==before.ModuleVersionId&&rejected.CodeGeneration==before.CodeGeneration);
        w.Click(6);var restored=c.Client.Reply;
        check("same-profile-restore-continues-after-profile-rejection",restored.Status=="ok"&&restored.ProcessId==before.ProcessId
            &&held.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
    }
    private static JsonElement[] InspectJoints(PhysicsDevelopmentController controller)
    {
        var field=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="PhysicsJoints.bindings");
        if(field.Kind!="Json"||field.Writable)throw new DevelopmentException("CONSOLE_JOINT_INSPECT_CONTRACT");
        using var document=JsonDocument.Parse(field.Value);
        return document.RootElement.EnumerateArray().Select(j=>j.Clone()).ToArray();
    }
    private static void MutableJointSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string actor,string output,Action<string,bool> check)
    {
        const string floor="76000000-0000-4000-8000-000000000064";
        w.SelectField(actor,"MutableLabel.name","joint endpoint");
        w.Click(22);w.Click(5);var pending=c.Client.Current.State.ToArray();
        check("ball-socket-is-pending-before-step",InspectJoints(c).Length==0);
        w.Click(1);var first=InspectJoints(c).Single();uint id=first.GetProperty("id").GetUInt32();ulong generation=first.GetProperty("generation").GetUInt64();
        check("ball-socket-full-lifetime-and-readonly-inspect",first.GetProperty("kind").GetString()=="BallSocket"&&generation>0&&first.GetProperty("entityA").GetString()==floor&&first.GetProperty("bodyA").GetUInt32()==100&&first.GetProperty("entityB").GetString()==actor&&first.GetProperty("generationA").GetUInt32()>0&&first.GetProperty("generationB").GetUInt32()>0);
        w.Click(6);check("pending-joint-save-load-exact",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&InspectJoints(c).Length==0);w.Click(1);
        first=InspectJoints(c).Single();generation=first.GetProperty("generation").GetUInt64();
        w.Click(5);var alive=c.Client.Current.State.ToArray();w.SelectJoint(id);w.Click(24);
        check("joint-delete-is-pending",InspectJoints(c).Any(j=>j.GetProperty("id").GetUInt32()==id));w.Click(1);
        check("joint-delete-commits-at-step",InspectJoints(c).Length==0);
        w.Click(25);w.Click(1);var replacement=InspectJoints(c).Single();
        check("same-joint-id-has-new-ulong-generation",replacement.GetProperty("id").GetUInt32()==id&&replacement.GetProperty("generation").GetUInt64()>generation);
        var held=c.Client.Current.State.ToArray();w.Click(26);
        check("stale-joint-button-rejects-and-holds-full-owner",c.Client.Reply.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(6);check("joint-load-restores-prior-lifetime-exact",alive.AsSpan().SequenceEqual(c.Client.Current.State));
        bool cleared=false;try{w.Click(26);}catch(DevelopmentException e){cleared=e.Message=="CONSOLE_NO_REMOVED_JOINT";}
        check("joint-load-clears-stale-shortcut",cleared&&alive.AsSpan().SequenceEqual(c.Client.Current.State));
        w.SelectJoint(id);w.Click(24);w.Click(1);
        w.SelectField(actor,"MutableLabel.name","joint endpoint");var oldBody=c.Client.Reply.Entities.Single(e=>e.Id==actor);
        w.Click(14);w.Click(1);w.NextSpawn(actor);w.Click(20);w.Click(1);var newBody=c.Client.Reply.Entities.Single(e=>e.Id==actor);
        check("same-endpoint-uuid-has-new-body-lifetime",newBody.Index!=oldBody.Index||newBody.Generation!=oldBody.Generation);
        held=c.Client.Current.State.ToArray();bool staleEndpoint=false;try{w.Click(25);}catch(DevelopmentException e){staleEndpoint=e.Message=="CONSOLE_JOINT_ENDPOINT_LIFETIME";}
        check("joint-reuse-refuses-retargeted-endpoint-and-holds-owner",staleEndpoint&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&InspectJoints(c).Length==0);
        w.SelectField(actor,"MutableLabel.name","joint endpoint");w.Click(23);w.Click(1);
        var hinge=InspectJoints(c).Single();uint hingeId=hinge.GetProperty("id").GetUInt32();
        check("hinge-preset-and-warm-raw-diagnostics-visible",hinge.GetProperty("kind").GetString()=="Hinge"&&hinge.GetProperty("generation").GetUInt64()>generation&&hinge.GetProperty("entityA").GetString()==floor&&hinge.GetProperty("entityB").GetString()==actor&&hinge.GetProperty("indexB").GetInt32()==newBody.Index&&hinge.GetProperty("generationB").GetUInt32()==newBody.Generation&&hinge.TryGetProperty("anchorErrorRaw",out _)&&hinge.TryGetProperty("axisErrorRaw",out _)&&hinge.TryGetProperty("angleRaw",out _)&&hinge.GetProperty("linearImpulseYRaw").GetInt64()!=0);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"mutable-joints.png"),c.Client.Current.Image,256,256);
        // Leave a committed warm Joint plus queued deletion/creation for the existing Method/Restart fixture.
        w.SelectJoint(hingeId);w.Click(24);w.Click(22);
        check("joint-create-and-delete-pending-for-reload",InspectJoints(c).Single().GetProperty("id").GetUInt32()==hingeId);
    }
}
