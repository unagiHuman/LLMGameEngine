using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Development;
using Engine.Physics.Session;

namespace Samples.PhysicsMutableController;

public sealed partial class PhysicsMutableControllerGame
{
    public byte[] Save()
    {
        if(acceptedGameBytes is {} saved)return saved.ToArray();
        Validate();byte[] current=AcceptedSessionBytes;using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,DevelopmentFormat.Utf8,true);
        writer.Write("MUTCGM01"u8);writer.Write(1);writer.Write(tape.Count);writer.Write(initial.Length);writer.Write(current.Length);writer.Write(initial);writer.Write(current);
        foreach(var item in tape)
        {
            writer.Write(item.Sequence);writer.Write(item.TickBefore);writer.Write(item.LogicBefore);writer.Write(item.LogicAfter);
            WriteText(writer,item.Command.Action);writer.Write(item.Command.Arguments.Length);foreach(string text in item.Command.Arguments)WriteText(writer,text);
            if(stream.Length+32>MaximumSaveBytes)throw new DevelopmentException("MUTCGAME_SAVE_SIZE");
        }
        writer.Flush();var payload=stream.ToArray();if(payload.Length+32>MaximumSaveBytes)throw new DevelopmentException("MUTCGAME_SAVE_SIZE");acceptedGameBytes=[..payload,..SHA256.HashData(payload)];return acceptedGameBytes.ToArray();
    }
    public IDevelopmentGame Load(byte[] bytes)=>FromSave(bytes);
    public static PhysicsMutableControllerGame FromSave(byte[] bytes){ArgumentNullException.ThrowIfNull(bytes);return FromSave(bytes.AsSpan());}
    public static PhysicsMutableControllerGame FromSave(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <56 or >MaximumSaveBytes)throw new DevelopmentException("MUTCGAME_SAVE_SIZE");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..]))throw new DevelopmentException("MUTCGAME_SAVE_HASH");
        var reader=new SaveReader(bytes[..^32]);if(!reader.Bytes(8).SequenceEqual("MUTCGM01"u8)||reader.Int()!=1)throw new DevelopmentException("MUTCGAME_SAVE_VERSION");
        int count=reader.Count(MaximumCommands),first=reader.Count(MutableControllerSession.MaximumSnapshotBytes),second=reader.Count(MutableControllerSession.MaximumSnapshotBytes);
        if(first==0||second==0||(long)first+second>reader.Remaining)throw new DevelopmentException("MUTCGAME_SAVE_LENGTH");
        var start=reader.Bytes(first);var current=reader.Bytes(second).ToArray();var owner=new PhysicsMutableControllerGame();
        if(!start.SequenceEqual(owner.initial))throw new DevelopmentException("MUTCGAME_SAVE_INITIAL");
        var decoded=MutableControllerSession.Load(current);if(decoded.Tick is <0 or >MaximumTicks||!decoded.Save().AsSpan().SequenceEqual(current))throw new DevelopmentException("MUTCGAME_SAVE_SESSION");
        for(int i=0;i<count;i++)
        {
            long sequence=reader.Long(),tick=reader.Long(),before=reader.Long(),after=reader.Long();string action=reader.Text(256);int length=reader.Count(32);var args=new string[length];
            for(int j=0;j<length;j++)args[j]=reader.Text(65536);var command=new DevelopmentCommand(action,args);DevelopmentFormat.ValidateCommand(command);
            if(sequence!=i+1L||tick!=owner.Tick||action!="step"&&(before!=0||after!=0))throw new DevelopmentException("MUTCGAME_SAVE_TAPE");
            // Convenient inputs must already be expanded in the primary tape.
            if(!SameCommand(owner.Expand(command),command))throw new DevelopmentException("MUTCGAME_SAVE_PRIMARY");
            var applied=owner.Apply(command,(state,delta)=>{if(state!=before||delta!=1)throw new DevelopmentException("MUTCGAME_SAVE_LOGIC_INPUT");return after;});
            if(applied.Before!=before||applied.After!=after)throw new DevelopmentException("MUTCGAME_SAVE_LOGIC");owner.tape.Add(new(sequence,tick,command,before,after));
        }
        if(reader.Remaining!=0||!owner.AcceptedSessionBytes.AsSpan().SequenceEqual(current))throw new DevelopmentException("MUTCGAME_SAVE_REPLAY");
        owner.last=null;if(!owner.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("MUTCGAME_SAVE_CANONICAL");return owner;
    }
    public bool Replay()
    {
        if(busy)throw new DevelopmentException("MUTCGAME_REENTRANT");busy=true;
        try{var replay=FromSave(Save());session=replay.session;effective=replay.effective;tape=replay.tape;last=null;acceptedSessionBytes=replay.acceptedSessionBytes;acceptedGameBytes=replay.acceptedGameBytes;return true;}finally{busy=false;}
    }
    private static bool SameCommand(DevelopmentCommand a,DevelopmentCommand b)=>a.Action==b.Action&&a.Arguments.AsSpan().SequenceEqual(b.Arguments);
    private static void WriteText(BinaryWriter writer,string text){var bytes=DevelopmentFormat.Utf8.GetBytes(text);writer.Write(bytes.Length);writer.Write(bytes);}
    private ref struct SaveReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining=bytes;public readonly int Remaining=>remaining.Length;
        public ReadOnlySpan<byte> Bytes(int count){if(count<0||count>remaining.Length)throw new DevelopmentException("MUTCGAME_SAVE_TRUNCATED");var result=remaining[..count];remaining=remaining[count..];return result;}
        public int Int()=>BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));public long Long()=>BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        public int Count(int max){int value=Int();if(value<0||value>max)throw new DevelopmentException("MUTCGAME_SAVE_COUNT");return value;}
        public string Text(int max){try{return DevelopmentFormat.Utf8.GetString(Bytes(Count(max)));}catch(System.Text.DecoderFallbackException){throw new DevelopmentException("MUTCGAME_SAVE_UTF8");}}
    }
}
