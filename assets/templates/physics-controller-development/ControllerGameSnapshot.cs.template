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
        writer.Write("PHYCGM20"u8); writer.Write(20); writer.Write((int)ControllerProfile); writer.Write(Stabilized); writer.Write(score);
        writer.Write(tape.Count); writer.Write(initial.Length); writer.Write(current.Length); writer.Write(initial); writer.Write(current);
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
        if(owner.Profile!=Profile || owner.Contract!=Contract || owner.TickHz!=TickHz) throw new DevelopmentException("CONTROLLER_GAME_SAVE_PROFILE");
        if(!owner.initial.AsSpan().SequenceEqual(initial)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_SCENE");
        return owner;
    }
    public static PhysicsControllerGame FromSave(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return FromSave(bytes.AsSpan()); }
    public static PhysicsControllerGame FromSave(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is < 69 or > MaximumSaveBytes) throw new DevelopmentException("CONTROLLER_GAME_SAVE_SIZE");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..])) throw new DevelopmentException("CONTROLLER_GAME_SAVE_HASH");
        var reader=new SaveReader(bytes[..^32]);
        if(!reader.Bytes(8).SequenceEqual("PHYCGM20"u8) || reader.Int()!=20) throw new DevelopmentException("CONTROLLER_GAME_SAVE_VERSION");
        var profile=(PhysicsControllerProfile)reader.Int(); byte mode=reader.Bytes(1)[0]; if(mode>1 || profile==PhysicsControllerProfile.Yaw17 && mode!=0) throw new DevelopmentException("CONTROLLER_GAME_SAVE_MODE");
        long score=reader.Long(); int count=reader.Count(MaximumCommands), first=reader.Count(MaximumSaveBytes), second=reader.Count(MaximumSaveBytes);
        if(first==0 || second==0 || (long)first+second>reader.Remaining) throw new DevelopmentException("CONTROLLER_GAME_SAVE_LENGTH");
        var initial=reader.Bytes(first); var current=reader.Bytes(second).ToArray(); var owner=FromNumeric(profile,initial);
        var decoded=FromNumeric(profile,current);
        if(owner.Stabilized!=(mode!=0) || decoded.Stabilized!=owner.Stabilized) throw new DevelopmentException("CONTROLLER_GAME_SAVE_MODE");
        if(!owner.NumericSave().AsSpan().SequenceEqual(initial) || !decoded.NumericSave().AsSpan().SequenceEqual(current)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_NUMERIC");
        for(int i=0;i<count;i++)
        {
            long sequence=reader.Long(), tick=reader.Long(), before=reader.Long(), after=reader.Long(); string action=reader.Text(64);
            int length=reader.Count(32); var args=new string[length]; for(int j=0;j<length;j++) args[j]=reader.Text(65536);
            var command=new DevelopmentCommand(action,args); DevelopmentFormat.ValidateCommand(command);
            if(sequence!=i+1L || tick!=owner.Tick || action!="step" && (before!=0 || after!=0)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_TAPE");
            var primary=owner.Expand(command);
            if(primary.Action!=command.Action || !primary.Arguments.AsSpan().SequenceEqual(command.Arguments)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_PRIMARY");
            var result=owner.Apply(command,(state,delta)=> { if(state!=before || delta!=1) throw new DevelopmentException("CONTROLLER_GAME_SAVE_LOGIC_INPUT"); return after; });
            if(result.Before!=before || result.After!=after) throw new DevelopmentException("CONTROLLER_GAME_SAVE_LOGIC");
            owner.tape.Add(new(sequence,tick,Clone(command),before,after));
        }
        if(reader.Remaining!=0 || owner.score!=score || !owner.NumericSave().AsSpan().SequenceEqual(current)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_REPLAY");
        if(!owner.Save().AsSpan().SequenceEqual(bytes)) throw new DevelopmentException("CONTROLLER_GAME_SAVE_CANONICAL"); return owner;
    }
    public bool Replay()
    {
        if(busy) throw new DevelopmentException("CONTROLLER_GAME_REENTRANT"); busy=true;
        try { var owner=FromSave(Save()); dynamicOwner=owner.dynamicOwner; jointOwner=owner.jointOwner; yawOwner=owner.yawOwner; score=owner.score; tape=owner.tape; saved=owner.saved; return true; }
        finally { busy=false; }
    }
    private static void WriteText(BinaryWriter writer,string value) { var bytes=DevelopmentFormat.Utf8.GetBytes(value); writer.Write(bytes.Length); writer.Write(bytes); }
    private ref struct SaveReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining=bytes; public readonly int Remaining=>remaining.Length;
        public ReadOnlySpan<byte> Bytes(int count) { if(count<0 || count>remaining.Length) throw new DevelopmentException("CONTROLLER_GAME_SAVE_TRUNCATED"); var result=remaining[..count]; remaining=remaining[count..]; return result; }
        public int Int()=>BinaryPrimitives.ReadInt32LittleEndian(Bytes(4)); public long Long()=>BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        public int Count(int maximum) { int count=Int(); if(count<0 || count>maximum) throw new DevelopmentException("CONTROLLER_GAME_SAVE_COUNT"); return count; }
        public string Text(int maximum) { try { return DevelopmentFormat.Utf8.GetString(Bytes(Count(maximum))); } catch(System.Text.DecoderFallbackException) { throw new DevelopmentException("CONTROLLER_GAME_SAVE_UTF8"); } }
    }
}
