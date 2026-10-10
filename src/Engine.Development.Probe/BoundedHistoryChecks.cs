using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Development;

namespace Engine.Development.Probe;

internal static partial class Program
{
    private static void BoundedHistoryChecks()
    {
        var factory=new BoundedGame();var owner=new DevelopmentOwner(factory,Source1);
        Check("bounded.version-opt-in",owner.Control.Version==2&&owner.Control.Branches.Length==1);
        Check("bounded.legacy-version-held",Initial().Control.Version==1);
        byte[] initial=owner.Save();
        for(int i=0;i<3;i++)owner=owner.Prepare(new("step",[]),Logic1);
        Check("bounded.before-boundary-journal",owner.Control.Branches[0].Commands.Length==3);
        var before=owner;byte[] beforeBytes=before.Save();owner=owner.Prepare(new("step",[]),Logic1);
        Check("bounded.boundary-rebases",owner.Control.Branches[0].Commands.Length==0&&owner.Game.Tick==4);
        Equal("bounded.boundary-start-current",owner.Control.Branches[0].InitialGame,owner.Game.Save());
        Equal("bounded.candidate-holds-previous",before.Save(),beforeBytes);
        owner=owner.Prepare(new("step",[]),Logic1);
        Equal("bounded.rebased-external-replay",DevelopmentOwner.Load(owner.Save(),factory,Logic1).Save(),owner.Save());
        Equal("bounded.rebased-cached-replay",owner.Prepare(new("replay",[]),Logic1).Save(),owner.Save());
        owner=owner.PrepareCode(Source2);
        Check("bounded.method-one-active-source",owner.Control.Branches.Length==1&&owner.Control.Branches[0].Epoch==2&&owner.ActiveSource==Source2);
        for(int i=0;i<4;i++)owner=owner.Prepare(new("step",[]),Logic2);
        Check("bounded.method-new-logic",((BoundedGame)owner.Game).Value==13&&owner.Game.Tick==9);
        Equal("bounded.cross-method-external-replay",DevelopmentOwner.Load(owner.Save(),factory,Logic2).Save(),owner.Save());
        Equal("bounded.cross-method-cached-replay",owner.Prepare(new("replay",[]),Logic2).Save(),owner.Save());
        for(int i=0;i<70;i++)owner=owner.PrepareCode((i&1)==0?Source1:Source2);
        Check("bounded.more-than-64-method-boundaries",owner.Control.SimEpoch==72&&owner.Control.Branches.Length==1&&owner.Control.Branches[0].Epoch==72);
        Equal("bounded.many-methods-load",DevelopmentOwner.Load(owner.Save(),factory,Logic2).Save(),owner.Save());
        for(int i=0;i<17000;i++)owner=owner.Prepare(new("step",[]),Logic2);
        Check("bounded.more-than-16384-commands",owner.Game.Tick==17009&&owner.Control.Branches[0].Commands.Length<4&&owner.Control.Revision==17080);
        Check("bounded.checkpoint-size-stable",owner.Save().Length<2048);
        Equal("bounded.long-suffix-external-replay",DevelopmentOwner.Load(owner.Save(),factory,Logic2).Save(),owner.Save());
        Equal("bounded.long-suffix-cached-replay",owner.Prepare(new("replay",[]),Logic2).Save(),owner.Save());
        var control=owner.Control;byte[] game=owner.Game.Save(),stable=owner.Save();
        Reject("bounded.wrong-current-source-logic",()=>DevelopmentOwner.Load(stable,factory,Logic1),"DEVELOPMENT_REPLAY");
        Reject("bounded.failed-candidate-logic",()=>owner.Prepare(new("step",[]),(_,_)=>throw new DevelopmentException("FIXTURE_HISTORY_LOGIC")),"FIXTURE_HISTORY_LOGIC");
        Reject("bounded.reject-version-downgrade",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Version=1}),game),factory,Logic2),"DEVELOPMENT_CONTROL");
        Reject("bounded.reject-multiple-active-branches",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=[control.Branches[0],control.Branches[0]]}),game),factory,Logic2),"DEVELOPMENT_CONTROL");
        var branch=control.Branches[0];
        Reject("bounded.reject-active-epoch",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=[branch with{Epoch=1}]}),game),factory,Logic2),"DEVELOPMENT_BRANCH");
        Reject("bounded.reject-older-checkpoint-start",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=[branch with{InitialGame=factory.Save()}]}),game),factory,Logic2),"DEVELOPMENT_BRANCH_CHECKPOINT");
        Reject("bounded.reject-rehashed-journal",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=[branch with{Commands=[new("set",["99"])]}]}),game),factory,Logic2),"DEVELOPMENT_REPLAY");
        Equal("bounded.rejections-retain-current",owner.Save(),stable);
        owner=owner.Prepare(new("reset",[]),Logic2);
        Check("bounded.reset-rebases",owner.Game.Tick==0&&owner.Control.Branches[0].Commands.Length==0&&((BoundedGame)owner.Game).Sequence==17010);
        Equal("bounded.reset-start-current",owner.Control.Branches[0].InitialGame,owner.Game.Save());
        Equal("bounded.reset-external-replay",DevelopmentOwner.Load(owner.Save(),factory,Logic2).Save(),owner.Save());
        Equal("bounded.initial-retained",new DevelopmentOwner(factory,Source1).Save(),initial);
        var full=new DevelopmentOwner(new BoundedGame(false),Source1);
        Check("bounded.full-keeps-version-one",full.Control.Version==1);
        full=full.Prepare(new("step",[]),Logic1).PrepareCode(Source2);
        Check("bounded.full-keeps-past-branches",full.Control.Branches.Length==2&&full.Control.Branches[0].Commands.Length==1);
        Equal("bounded.full-legacy-load",DevelopmentOwner.Load(full.Save(),new BoundedGame(false),Logic2).Save(),full.Save());
        Reject("bounded.reject-version-upgrade",()=>DevelopmentOwner.Load(Checkpoint(Encode(full.Control with{Version=2,Branches=[full.Control.Branches[^1]]}),full.Game.Save()),new BoundedGame(false),Logic2),"DEVELOPMENT_CONTROL");
    }

    // Four-Tick checkpoints make host journal boundaries cheap to exercise. This
    // fixture has no physics, Method application, disk/GPU capture or source compilation.
    private sealed class BoundedGame(bool bounded=true):IDevelopmentGameFork,IDevelopmentGameBoundedHistory
    {
        public string Profile=>"fixture-retained-counter";
        public string Contract=>"fixture-retained-counter-v1";
        public int TickHz=>64;
        public long Tick {get;private set;}
        public long Value {get;private set;}
        public long Sequence {get;private set;}
        public bool UsesBoundedHistory=>bounded;
        public long HistoryCheckpointSequence {get;private set;}
        public IDevelopmentGame Fork()=>new BoundedGame(bounded){Tick=Tick,Value=Value,Sequence=Sequence,HistoryCheckpointSequence=HistoryCheckpointSequence};
        public DevelopmentEntity[] Inspect()=>[];
        public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
        {
            long sequence=checked(Sequence+1);
            switch(command.Action)
            {
                case "step":Value=logic(Value,1);Tick=checked(Tick+1);if(Tick%4==0)HistoryCheckpointSequence=sequence;break;
                case "reset":Tick=0;Value=0;HistoryCheckpointSequence=sequence;break;
                case "set":Value=long.Parse(command.Arguments[0],System.Globalization.CultureInfo.InvariantCulture);break;
                default:throw new DevelopmentException("FIXTURE_HISTORY_COMMAND");
            }
            Sequence=sequence;
        }
        public byte[] Save()
        {
            byte[] bytes=new byte[77];"FAKROLL1"u8.CopyTo(bytes);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),1);bytes[12]=bounded?(byte)1:(byte)0;
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(13),Tick);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(21),Value);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(29),Sequence);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(37),HistoryCheckpointSequence);
            SHA256.HashData(bytes.AsSpan(0,45),bytes.AsSpan(45));return bytes;
        }
        public IDevelopmentGame Load(byte[] bytes)
        {
            if(bytes.Length!=77||!bytes.AsSpan(0,8).SequenceEqual("FAKROLL1"u8)||BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8))!=1||bytes[12]!=(bounded?1:0)
                ||!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes.AsSpan(0,45)),bytes.AsSpan(45)))throw new DevelopmentException("FIXTURE_HISTORY_CODEC");
            var game=new BoundedGame(bounded){Tick=BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(13)),Value=BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(21)),
                Sequence=BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(29)),HistoryCheckpointSequence=BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(37))};
            if(game.Tick<0||game.Sequence<game.Tick||game.HistoryCheckpointSequence<0||game.HistoryCheckpointSequence>game.Sequence)throw new DevelopmentException("FIXTURE_HISTORY_STATE");
            return game;
        }
    }
}
