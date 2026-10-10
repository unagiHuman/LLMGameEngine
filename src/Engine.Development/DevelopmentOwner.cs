using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace Engine.Development;

/// <summary>Complete host state owns bytes and primitive metadata, never plugin Types or callbacks.</summary>
public sealed class DevelopmentOwner
{
    private readonly IDevelopmentGame game;
    private readonly DevelopmentControl control;
    private readonly IDevelopmentGame branchStart;
    private AcceptedSnapshot? snapshot;
    public IDevelopmentGame Game=>Copy(game);
    public DevelopmentControl Control=>CloneControl(control);
    public string ActiveSource=>control.Branches[^1].Source;
    public DevelopmentOwner(IDevelopmentGame initial,string source)
    {
        game=Copy(initial);
        branchStart=Copy(initial);
        control=new(Bounded(game)?2:1,game.Profile,game.Contract,game.TickHz,"paused",0,1,[new(1,source,game.Save().ToArray(),[])]);Validate(control,game);_=SnapshotAccepted();
    }
    private DevelopmentOwner(IDevelopmentGame game,DevelopmentControl control,IDevelopmentGame branchStart){this.game=game;this.control=control;this.branchStart=branchStart;}
    public DevelopmentOwner Prepare(DevelopmentCommand command,Func<long,long,long> logic)
    {
        DevelopmentFormat.ValidateCommand(command);var candidate=Copy(game);var metadata=control;var start=branchStart;
        if(command.Action is "play" or "pause")
        {if(command.Arguments.Length!=0)throw new DevelopmentException("DEVELOPMENT_ARGUMENTS");metadata=metadata with{RunMode=command.Action=="play"?"playing":"paused",Revision=checked(metadata.Revision+1)};}
        else if(command.Action=="replay")
        {if(command.Arguments.Length!=0)throw new DevelopmentException("DEVELOPMENT_ARGUMENTS");candidate=ReplayAccepted(game,branchStart,metadata,logic);}
        else
        {
            candidate.Execute(command,logic);var branches=metadata.Branches.ToArray();var branch=branches[^1];
            if(metadata.Version==2&&CheckpointSequence(candidate)!=CheckpointSequence(game))
            {
                // The current state was accepted under this source. Rebasing to the
                // Game's older checkpoint could cross a previous Method boundary.
                start=Copy(candidate);branches[^1]=branch with{InitialGame=candidate.Save().ToArray(),Commands=[]};
            }
            else branches[^1]=branch with{Commands=[..branch.Commands,new(command.Action,command.Arguments.ToArray())]};
            metadata=metadata with{Revision=checked(metadata.Revision+1),Branches=branches};
        }
        var result=new DevelopmentOwner(candidate,metadata,start);Validate(metadata,candidate);_=result.SnapshotAccepted();return result;
    }
    /// <summary>Prepares a bounded play batch using the same fixed Step and journal as manual stepping.</summary>
    public DevelopmentOwner PrepareFixedSteps(int count,Func<long,long,long> logic)
    {
        if(count is <1 or >32)throw new DevelopmentException("DEVELOPMENT_FIXED_STEP_COUNT");
        if(control.RunMode!="playing")throw new DevelopmentException("DEVELOPMENT_FIXED_STEP_PAUSED");
        var candidate=this;
        for(int i=0;i<count;i++)candidate=candidate.Prepare(new("step",[]),logic);
        return candidate;
    }
    public DevelopmentOwner PrepareCode(string source)
    {
        var branches=control.Branches;long epoch=checked(control.SimEpoch+1);
        DevelopmentBranch next=new(epoch,source,game.Save().ToArray(),[]);
        var metadata=control with{RunMode="paused",Revision=checked(control.Revision+1),SimEpoch=epoch,Branches=control.Version==2?[next]:[..branches,next]};
        var result=new DevelopmentOwner(Copy(game),metadata,Copy(game));Validate(metadata,result.game);_=result.SnapshotAccepted();return result;
    }
    public byte[] Save()=>SnapshotAccepted().CopyBytes();
    // This owner publishes only replacements. A complete codec result remains
    // private; wire replies and public Save always receive independent arrays.
    internal AcceptedSnapshot SnapshotAccepted()
    {
        if(snapshot is { } accepted)return accepted;
        var saved=game.Save();Validate(control,game);if(!branchStart.Save().AsSpan().SequenceEqual(control.Branches[^1].InitialGame))throw new DevelopmentException("DEVELOPMENT_BRANCH_CACHE_IDENTITY");var metadata=JsonSerializer.SerializeToUtf8Bytes(control,DevelopmentJson.Default.DevelopmentControl);
        if(saved.Length>DevelopmentFormat.MaximumGameBytes||metadata.Length>DevelopmentFormat.MaximumControlBytes||(long)saved.Length+metadata.Length+56>DevelopmentFormat.MaximumCheckpointBytes)throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_SIZE");
        var result=new byte[checked(saved.Length+metadata.Length+56)];"DEVHOST1"u8.CopyTo(result);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),1);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),metadata.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16),saved.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20),0);
        metadata.CopyTo(result,24);saved.CopyTo(result,24+metadata.Length);SHA256.HashData(result.AsSpan(0,result.Length-32),result.AsSpan(result.Length-32));
        var complete=new AcceptedSnapshot(result,control,game.Tick);snapshot=complete;return complete;
    }
    internal sealed class AcceptedSnapshot
    {
        private readonly byte[] bytes;
        internal string Sha256 {get;}
        internal string Profile {get;}
        internal string Contract {get;}
        internal int TickHz {get;}
        internal long Tick {get;}
        internal string RunMode {get;}
        internal long Revision {get;}
        internal long SimEpoch {get;}
        internal AcceptedSnapshot(byte[] owned,DevelopmentControl control,long tick)
        {
            bytes=owned;Sha256=DevelopmentFormat.Hash(owned);Profile=control.Profile;Contract=control.Contract;TickHz=control.TickHz;
            Tick=tick;RunMode=control.RunMode;Revision=control.Revision;SimEpoch=control.SimEpoch;
        }
        internal byte[] CopyBytes()=>bytes.ToArray();
        internal void WriteToFile(string path)=>File.WriteAllBytes(path,bytes);
        internal bool SameBytes(ReadOnlySpan<byte> other)=>bytes.AsSpan().SequenceEqual(other);
    }
    private static DevelopmentControl CloneControl(DevelopmentControl value)=>value with
    {
        Branches=value.Branches.Select(branch=>branch with
        {
            InitialGame=branch.InitialGame.ToArray(),
            Commands=branch.Commands.Select(CloneCommand).ToArray()
        }).ToArray()
    };
    private static DevelopmentCommand CloneCommand(DevelopmentCommand command)=>command with{Arguments=command.Arguments.ToArray()};
    public static DevelopmentOwner Load(byte[] bytes,IDevelopmentGame factory,Func<long,long,long> logic,bool replay=true)
    {
        var parsed=Parse(bytes);var game=factory.Load(parsed.saved);Validate(parsed.control,game);
        if(!game.Save().AsSpan().SequenceEqual(parsed.saved))throw new DevelopmentException("DEVELOPMENT_GAME_CANONICAL");
        IDevelopmentGame? start=null;
        foreach(var branch in parsed.control.Branches)
        {start=factory.Load(branch.InitialGame.ToArray());if(!start.Save().AsSpan().SequenceEqual(branch.InitialGame))throw new DevelopmentException("DEVELOPMENT_BRANCH_GAME_CANONICAL");}
        if(parsed.control.Version==2&&CheckpointSequence(start!)!=CheckpointSequence(game))throw new DevelopmentException("DEVELOPMENT_BRANCH_CHECKPOINT");
        if(replay&&!ReplayCurrent(game,parsed.control,logic).Save().AsSpan().SequenceEqual(parsed.saved))throw new DevelopmentException("DEVELOPMENT_REPLAY");
        var owner=new DevelopmentOwner(game,parsed.control,start!);if(!owner.SnapshotAccepted().SameBytes(bytes))throw new DevelopmentException("DEVELOPMENT_CANONICAL");return owner;
    }
    public static string SourceOf(byte[] bytes)=>Parse(bytes).control.Branches[^1].Source;
    public static DevelopmentControl ControlOf(byte[] bytes)=>Parse(bytes).control;
    private static IDevelopmentGame Copy(IDevelopmentGame accepted)
    {
        var bytes=accepted.Save();var copy=accepted is IDevelopmentGameFork fork?fork.Fork():accepted.Load(bytes);
        if(ReferenceEquals(copy,accepted)||copy.Profile!=accepted.Profile||copy.Contract!=accepted.Contract||copy.TickHz!=accepted.TickHz||Bounded(copy)!=Bounded(accepted)||Bounded(accepted)&&CheckpointSequence(copy)!=CheckpointSequence(accepted)||!copy.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("DEVELOPMENT_FORK_IDENTITY");
        return copy;
    }
    private static bool Bounded(IDevelopmentGame value)=>value is IDevelopmentGameBoundedHistory {UsesBoundedHistory:true};
    private static long CheckpointSequence(IDevelopmentGame value)=>value is IDevelopmentGameBoundedHistory {UsesBoundedHistory:true} history?history.HistoryCheckpointSequence:throw new DevelopmentException("DEVELOPMENT_HISTORY_POLICY");
    private static IDevelopmentGame ReplayCurrent(IDevelopmentGame factory,DevelopmentControl control,Func<long,long,long> logic)
    {
        var branch=control.Branches[^1];var replay=factory.Load(branch.InitialGame.ToArray());foreach(var command in branch.Commands)replay.Execute(CloneCommand(command),logic);
        if(!replay.Save().AsSpan().SequenceEqual(factory.Save()))throw new DevelopmentException("DEVELOPMENT_REPLAY");return replay;
    }
    private static IDevelopmentGame ReplayAccepted(IDevelopmentGame current,IDevelopmentGame acceptedStart,DevelopmentControl control,Func<long,long,long> logic)
    {
        if(!acceptedStart.Save().AsSpan().SequenceEqual(control.Branches[^1].InitialGame))throw new DevelopmentException("DEVELOPMENT_BRANCH_CACHE_IDENTITY");
        var replay=Copy(acceptedStart);foreach(var command in control.Branches[^1].Commands)replay.Execute(CloneCommand(command),logic);
        if(!replay.Save().AsSpan().SequenceEqual(current.Save()))throw new DevelopmentException("DEVELOPMENT_REPLAY");return replay;
    }
    private static (DevelopmentControl control,byte[] saved) Parse(byte[] bytes)
    {
        if(bytes.Length is <56 or >DevelopmentFormat.MaximumCheckpointBytes||!bytes.AsSpan(0,8).SequenceEqual("DEVHOST1"u8)||BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8))!=1||BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(20))!=0)throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_HEADER");
        int meta=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)),game=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        if(meta is <1 or >DevelopmentFormat.MaximumControlBytes||game is <1 or >DevelopmentFormat.MaximumGameBytes||(long)meta+game+56!=bytes.Length)throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_LENGTH");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)),bytes.AsSpan(bytes.Length-32)))throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_HASH");
        var metadata=bytes.AsSpan(24,meta).ToArray();DevelopmentFormat.StrictJson(metadata,DevelopmentFormat.MaximumControlBytes);
        var control=JsonSerializer.Deserialize(metadata,DevelopmentJson.Default.DevelopmentControl)??throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_JSON");return(control,bytes.AsSpan(24+meta,game).ToArray());
    }
    private static void Validate(DevelopmentControl c,IDevelopmentGame game)
    {
        bool bounded=Bounded(game);
        if(c.Version!=(bounded?2:1)||bounded&&CheckpointSequence(game)<0||c.Profile!=game.Profile||c.Contract!=game.Contract||c.TickHz!=game.TickHz||c.RunMode is not("playing" or "paused")||c.Revision<0||c.SimEpoch<1||c.Branches is null||c.Branches.Length is <1 or >64||bounded&&c.Branches.Length!=1||!bounded&&c.Branches.Length!=c.SimEpoch)throw new DevelopmentException("DEVELOPMENT_CONTROL");
        long count=0;for(int i=0;i<c.Branches.Length;i++){var b=c.Branches[i];if(b is null||b.Epoch!=(bounded?c.SimEpoch:i+1)||b.Source is null||DevelopmentFormat.Utf8.GetByteCount(b.Source)>65536||b.InitialGame is null||b.InitialGame.Length is <1 or >DevelopmentFormat.MaximumGameBytes||b.Commands is null)throw new DevelopmentException("DEVELOPMENT_BRANCH");foreach(var cmd in b.Commands){DevelopmentFormat.ValidateCommand(cmd);if(cmd.Action is "play" or "pause" or "replay" or "method" or "capture" or "restore" or "exit")throw new DevelopmentException("DEVELOPMENT_JOURNAL_ACTION");}count+=b.Commands.Length;}
        if(count>16384)throw new DevelopmentException("DEVELOPMENT_COMMAND_LIMIT");
    }
}
