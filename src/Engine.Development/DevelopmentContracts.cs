using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Timing;

namespace Engine.Development;

public sealed class DevelopmentException(string code) : Exception(code);
public sealed record DevelopmentCommand(string Action,string[] Arguments);
public sealed record DevelopmentField(string ComponentId,string FieldId,string Name,string Kind,string Value,bool Writable);
public sealed record DevelopmentEntity(string Id,int Index,uint Generation,string Name,DevelopmentField[] Fields);
public interface IDevelopmentGame
{
    string Profile {get;}
    string Contract {get;}
    int TickHz => FixedStepLoop.DefaultTickHz;
    long Tick {get;}
    byte[] Save();
    IDevelopmentGame Load(byte[] save);
    void Execute(DevelopmentCommand command,Func<long,long,long> logic);
    DevelopmentEntity[] Inspect();
}
public sealed record DevelopmentCodeResult(string Classification,bool Applied,string SourceSha256,string? ModuleVersionId,int Generation,string[] Diagnostics);
/// <summary>Optional owned copy of already accepted state. External Load remains the strict codec.</summary>
public interface IDevelopmentGameFork:IDevelopmentGame { IDevelopmentGame Fork(); }
/// <summary>Opt-in retained replay window. A changed checkpoint sequence tells the host to rebase its current-source journal to the accepted current state.</summary>
public interface IDevelopmentGameBoundedHistory:IDevelopmentGame
{
    bool UsesBoundedHistory {get;}
    long HistoryCheckpointSequence {get;}
}
public interface IDevelopmentCode : IDisposable
{
    string Source {get;}
    string ModuleVersionId {get;}
    int Generation {get;}
    bool MethodSupported {get;}
    long Step(long state,long delta);
    DevelopmentCodeResult Apply(string source,string output);
}
public sealed record DevelopmentBranch(long Epoch,string Source,byte[] InitialGame,DevelopmentCommand[] Commands);
public sealed record DevelopmentControl(int Version,string Profile,string Contract,int TickHz,string RunMode,long Revision,long SimEpoch,DevelopmentBranch[] Branches);
public sealed record DevelopmentRequest(int Sequence,string Action,string[] Arguments,string? Source=null);
public sealed record DevelopmentReply(int Sequence,string Status,string? Code,int ProcessId,string Runtime,string BuildHash,
    string Profile,long Tick,string RunMode,long Revision,long SimEpoch,string SaveSha256,string FrameCanonical,string FrameStateSha256,string RgbaSha256,
    DevelopmentEntity[] Entities,bool MethodSupported,string ModuleVersionId,int CodeGeneration,DevelopmentCodeResult? CodeResult=null);
public sealed record DevelopmentPacket(uint Kind,byte[] Metadata,byte[] State,byte[] Image);

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevelopmentControl))]
[JsonSerializable(typeof(DevelopmentRequest))]
[JsonSerializable(typeof(DevelopmentReply))]
[JsonSerializable(typeof(DevelopmentFrameCommitment))]
public partial class DevelopmentJson : JsonSerializerContext;

public sealed record DevelopmentFrameCommitment(int Version,string Profile,string Contract,string SaveSha256,long Tick,long SimEpoch,string BuildHash,int ProcessId);

public static class DevelopmentFormat
{
    public static readonly UTF8Encoding Utf8=new(false,true);
    public const int MaximumGameBytes=16*1024*1024,MaximumCheckpointBytes=64*1024*1024,MaximumControlBytes=48*1024*1024;
    public static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string Hash(string text)=>Hash(Utf8.GetBytes(text));
    public static void StrictJson(byte[] bytes,int maximum)
    {
        if(bytes.Length>maximum)throw new DevelopmentException("DEVELOPMENT_JSON_SIZE");
        try { _=Utf8.GetString(bytes);using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=64});Visit(doc.RootElement); }
        catch(JsonException){throw new DevelopmentException("DEVELOPMENT_JSON");}
        catch(DecoderFallbackException){throw new DevelopmentException("DEVELOPMENT_UTF8");}
    }
    private static void Visit(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var p in value.EnumerateObject()){if(!names.Add(p.Name))throw new DevelopmentException("DEVELOPMENT_DUPLICATE_JSON");_=Utf8.GetByteCount(p.Name);Visit(p.Value);}}
        else if(value.ValueKind==JsonValueKind.Array)foreach(var child in value.EnumerateArray())Visit(child);
        else if(value.ValueKind==JsonValueKind.String)_=Utf8.GetByteCount(value.GetString()!);
    }
    public static void ValidateCommand(DevelopmentCommand command)
    {
        if(command is null||string.IsNullOrEmpty(command.Action)||command.Action.Length>64||command.Action.Any(char.IsControl)||command.Arguments is null||command.Arguments.Length>32||command.Arguments.Any(a=>a is null||Utf8.GetByteCount(a)>65536))throw new DevelopmentException("DEVELOPMENT_COMMAND");
    }
}
