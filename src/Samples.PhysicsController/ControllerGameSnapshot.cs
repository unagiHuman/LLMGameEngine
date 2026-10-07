using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Development;

namespace Samples.PhysicsController;

public sealed partial class PhysicsControllerGame
{
    public byte[] Save()
    {
        if(saved is {} bytes) return bytes.ToArray();
        Validate(); byte[] current=NumericSave();
        using var stream=new MemoryStream(); using var writer=new BinaryWriter(stream,DevelopmentFormat.Utf8,true);
        writer.Write(UsesConvexHullSaveFormat?"PHYCGM30"u8:SupportsJointTypes?"PHYCGM28"u8:SupportsMaterials?"PHYCGM27"u8:coupledOwner is not null?"PHYCGM26"u8:routeOwner is not null?"PHYCGM25"u8:integratedOwner is not null?"PHYCGM24"u8:locomotionOwner is not null?"PHYCGM23"u8:SceneEditing?"PHYCGM22"u8:"PHYCGM21"u8); writer.Write(UsesConvexHullSaveFormat?30:SupportsJointTypes?28:SupportsMaterials?27:coupledOwner is not null?26:routeOwner is not null?25:integratedOwner is not null?24:locomotionOwner is not null?23:SceneEditing?22:21); writer.Write((int)ControllerProfile); writer.Write(Stabilized);
        writer.Write((int)History); writer.Write(score); writer.Write(acceptedSequence);
        WriteCheckpoint(writer,checkpoint); WriteCheckpoint(writer,latestCheckpoint);
        writer.Write(tape.Count); writer.Write(initial.Length); writer.Write(current.Length);
        writer.Write(initial); writer.Write(checkpoint.Numeric); writer.Write(latestCheckpoint.Numeric); writer.Write(current);
        foreach(var item in tape)
        {
            writer.Write(item.Sequence); writer.Write(item.TickBefore); writer.Write(item.LogicBefore); writer.Write(item.LogicAfter);
            WriteText(writer,item.Command.Action); writer.Write(item.Command.Arguments.Length);
            foreach(string text in item.Command.Arguments) WriteText(writer,text);
            if(stream.Length+32>MaximumSaveBytes) throw new DevelopmentException("CONTROLLER_GAME_SAVE_SIZE");
        }
        writer.Flush(); if(stream.Length+32>MaximumSaveBytes) throw new DevelopmentException("CONTROLLER_GAME_SAVE_SIZE");
        byte[] payload=stream.ToArray(); saved=[..payload,..SHA256.HashData(payload)]; return saved.ToArray();
    }
    public IDevelopmentGame Load(byte[] bytes)
    {
        var owner=FromSave(bytes);
        if(owner.Profile!=Profile || owner.Contract!=Contract || owner.TickHz!=TickHz || owner.History!=History) throw new DevelopmentException("CONTROLLER_GAME_SAVE_PROFILE");
        if(!owner.initial.AsSpan().SequenceEqual(initial)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_SCENE");
        return owner;
    }
    public static PhysicsControllerGame FromSave(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return FromSave(bytes.AsSpan()); }
    public static PhysicsControllerGame FromSave(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is < 137 or > MaximumSaveBytes) throw new DevelopmentException("CONTROLLER_GAME_SAVE_SIZE");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..])) throw new DevelopmentException("CONTROLLER_GAME_SAVE_HASH");
        var reader=new SaveReader(bytes[..^32]);
        var magic=reader.Bytes(8); bool convex=magic.SequenceEqual("PHYCGM30"u8); bool jointTypes=magic.SequenceEqual("PHYCGM28"u8); bool materials=magic.SequenceEqual("PHYCGM27"u8); bool coupled=magic.SequenceEqual("PHYCGM26"u8); bool routed=magic.SequenceEqual("PHYCGM25"u8); bool integrated=magic.SequenceEqual("PHYCGM24"u8); bool locomotion=magic.SequenceEqual("PHYCGM23"u8); bool editable=convex||jointTypes||materials||coupled||routed||integrated||locomotion||magic.SequenceEqual("PHYCGM22"u8);
        if(!editable&&!magic.SequenceEqual("PHYCGM21"u8) || reader.Int()!=(convex?30:jointTypes?28:materials?27:coupled?26:routed?25:integrated?24:locomotion?23:editable?22:21)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_VERSION");
        var profile=(PhysicsControllerProfile)reader.Int(); byte mode=reader.Bytes(1)[0]; if(mode>1 || profile==PhysicsControllerProfile.Yaw17 && mode!=0) throw new DevelopmentException("CONTROLLER_GAME_SAVE_MODE");
        if(convex)
        {jointTypes=profile==PhysicsControllerProfile.Joint28;materials=profile==PhysicsControllerProfile.Material27;coupled=profile==PhysicsControllerProfile.Coupled26;if(!jointTypes&&!materials&&!coupled)throw new DevelopmentException("CONTROLLER_GAME_HULL_PROFILE_REQUIRED");}
        if(jointTypes!=(profile==PhysicsControllerProfile.Joint28)||materials!=(profile==PhysicsControllerProfile.Material27)||coupled!=(profile==PhysicsControllerProfile.Coupled26)||routed!=(profile==PhysicsControllerProfile.Route25)||integrated!=(profile==PhysicsControllerProfile.Integrated24)||locomotion!=(profile==PhysicsControllerProfile.Locomotion23)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_PROFILE");
        var history=(ControllerReplayHistory)reader.Int(); int interval=PhysicsControllerHistory.WindowTicks(history);
        long score=reader.Long(), sequenceEnd=reader.Long();
        long baseTick=reader.Long(), baseScore=reader.Long(), baseSequence=reader.Long(); int baseLength=reader.Count(MaximumSaveBytes);
        long latestTick=reader.Long(), latestScore=reader.Long(), latestSequence=reader.Long(); int latestLength=reader.Count(MaximumSaveBytes);
        int count=reader.Count(MaximumCommands), first=reader.Count(MaximumSaveBytes), second=reader.Count(MaximumSaveBytes);
        if(first==0 || second==0 || baseLength==0 || latestLength==0 || (long)first+second+baseLength+latestLength>reader.Remaining)
            throw new DevelopmentException("CONTROLLER_GAME_SAVE_LENGTH");
        var initial=reader.Bytes(first); var baseNumeric=reader.Bytes(baseLength).ToArray();
        var latestNumeric=reader.Bytes(latestLength).ToArray(); var current=reader.Bytes(second).ToArray();
        var owner=FromNumeric(profile,initial,history); var decoded=FromNumeric(profile,current,history);
        long initialTick=owner.Tick;
        if(owner.SceneEditing!=editable || decoded.SceneEditing!=editable || owner.Stabilized!=(mode!=0) || decoded.Stabilized!=owner.Stabilized) throw new DevelopmentException("CONTROLLER_GAME_SAVE_MODE");
        if(!owner.NumericSave().AsSpan().SequenceEqual(initial) || !decoded.NumericSave().AsSpan().SequenceEqual(current)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_NUMERIC");
        owner.RestoreNumeric(baseNumeric);
        if(owner.Tick!=baseTick || !owner.NumericSave().AsSpan().SequenceEqual(baseNumeric)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_CHECKPOINT");
        owner.checkpoint=owner.latestCheckpoint=new(baseTick,baseScore,baseSequence,baseNumeric);
        owner.score=baseScore; owner.acceptedSequence=baseSequence;
        var latest=FromNumeric(profile,initial,history); latest.RestoreNumeric(latestNumeric);
        if(latest.Tick!=latestTick || latest.Stabilized!=owner.Stabilized || !latest.NumericSave().AsSpan().SequenceEqual(latestNumeric))
            throw new DevelopmentException("CONTROLLER_GAME_SAVE_CHECKPOINT");
        if(baseTick<initialTick || baseTick>latestTick || latestTick>decoded.Tick || baseScore<0 || latestScore<0 || score<0
            || baseSequence==0 && (baseScore!=0 || !baseNumeric.AsSpan().SequenceEqual(initial))
            || baseSequence<0 || baseSequence>latestSequence || latestSequence>sequenceEnd || sequenceEnd-baseSequence!=count
            || interval!=0 && (decoded.Tick-latestTick>=interval || decoded.Tick-baseTick>=2L*interval
                || latestTick-baseTick!=0 && latestTick-baseTick!=interval)
            || interval==0 && (baseTick!=latestTick || baseScore!=latestScore || baseSequence!=latestSequence
                || baseScore!=0 || !baseNumeric.AsSpan().SequenceEqual(initial))
            || latestSequence==baseSequence && (baseTick!=latestTick || baseScore!=latestScore || !baseNumeric.AsSpan().SequenceEqual(latestNumeric)))
            throw new DevelopmentException("CONTROLLER_GAME_SAVE_HISTORY");
        bool latestObserved=latestSequence==baseSequence;
        for(int i=0;i<count;i++)
        {
            long sequence=reader.Long(), tick=reader.Long(), before=reader.Long(), after=reader.Long(); string action=reader.Text(64);
            int length=reader.Count(32); var args=new string[length]; for(int j=0;j<length;j++) args[j]=reader.Text(65536);
            var command=new DevelopmentCommand(action,args); DevelopmentFormat.ValidateCommand(command);
            if(sequence!=checked(baseSequence+i+1L) || tick!=owner.Tick || action=="reset" || action!="step" && (before!=0 || after!=0))
                throw new DevelopmentException("CONTROLLER_GAME_SAVE_TAPE");
            var primary=owner.Expand(command);
            if(primary.Action!=command.Action || !primary.Arguments.AsSpan().SequenceEqual(command.Arguments)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_PRIMARY");
            var result=owner.Apply(command,(state,delta)=> { if(state!=before || delta!=1) throw new DevelopmentException("CONTROLLER_GAME_SAVE_LOGIC_INPUT"); return after; });
            if(result.Before!=before || result.After!=after) throw new DevelopmentException("CONTROLLER_GAME_SAVE_LOGIC");
            owner.acceptedSequence=sequence;
            owner.tape.Add(new(sequence,tick,Clone(command),before,after));
            owner.UpdateHistory(false);
            if(sequence==latestSequence)
            {
                if(owner.Tick!=latestTick || owner.score!=latestScore || !owner.NumericSave().AsSpan().SequenceEqual(latestNumeric))
                    throw new DevelopmentException("CONTROLLER_GAME_SAVE_CHECKPOINT_REPLAY");
                latestObserved=true;
            }
        }
        if(reader.Remaining!=0 || !latestObserved || owner.acceptedSequence!=sequenceEnd || owner.score!=score
            || owner.checkpoint.Tick!=baseTick || owner.checkpoint.Sequence!=baseSequence || owner.checkpoint.Score!=baseScore
            || owner.latestCheckpoint.Tick!=latestTick || owner.latestCheckpoint.Sequence!=latestSequence || owner.latestCheckpoint.Score!=latestScore
            || !owner.NumericSave().AsSpan().SequenceEqual(current)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_REPLAY");
        if(!owner.Save().AsSpan().SequenceEqual(bytes)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_CANONICAL"); return owner;
    }
    public bool Replay()
    {
        if(busy) throw new DevelopmentException("CONTROLLER_GAME_REENTRANT"); busy=true;
        try { var owner=FromSave(Save()); dynamicOwner=owner.dynamicOwner; jointOwner=owner.jointOwner; yawOwner=owner.yawOwner; sceneOwner=owner.sceneOwner; locomotionOwner=owner.locomotionOwner; integratedOwner=owner.integratedOwner; routeOwner=owner.routeOwner; coupledOwner=owner.coupledOwner; score=owner.score; tape=owner.tape; saved=owner.saved;
            checkpoint=owner.checkpoint; latestCheckpoint=owner.latestCheckpoint; acceptedSequence=owner.acceptedSequence; return true; }
        finally { busy=false; }
    }
    private static void WriteText(BinaryWriter writer,string value) { var bytes=DevelopmentFormat.Utf8.GetBytes(value); writer.Write(bytes.Length); writer.Write(bytes); }
    private static void WriteCheckpoint(BinaryWriter writer,Checkpoint value)
    { writer.Write(value.Tick); writer.Write(value.Score); writer.Write(value.Sequence); writer.Write(value.Numeric.Length); }
    private ref struct SaveReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining=bytes; public readonly int Remaining=>remaining.Length;
        public ReadOnlySpan<byte> Bytes(int count) { if(count<0 || count>remaining.Length) throw new DevelopmentException("CONTROLLER_GAME_SAVE_TRUNCATED"); var result=remaining[..count]; remaining=remaining[count..]; return result; }
        public int Int()=>BinaryPrimitives.ReadInt32LittleEndian(Bytes(4)); public long Long()=>BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        public int Count(int maximum) { int count=Int(); if(count<0 || count>maximum) throw new DevelopmentException("CONTROLLER_GAME_SAVE_COUNT"); return count; }
        public string Text(int maximum) { try { return DevelopmentFormat.Utf8.GetString(Bytes(Count(maximum))); } catch(System.Text.DecoderFallbackException) { throw new DevelopmentException("CONTROLLER_GAME_SAVE_UTF8"); } }
    }
}
