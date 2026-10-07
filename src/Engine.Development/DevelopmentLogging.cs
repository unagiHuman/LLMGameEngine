using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Development;

/// <summary>Disk diagnostics only. Checkpoints, wire replies and replay history are unaffected.</summary>
public enum DevelopmentLogLevel { Play,Test,Detailed }

public static class DevelopmentLogging
{
    public const int MaximumTestFileBytes=256*1024;
    public static DevelopmentLogLevel Parse(string value)=>value switch
    {
        "play"=>DevelopmentLogLevel.Play,
        "test"=>DevelopmentLogLevel.Test,
        "detailed"=>DevelopmentLogLevel.Detailed,
        _=>throw new DevelopmentException("DEVELOPMENT_LOG_LEVEL")
    };
    internal static void Validate(DevelopmentLogLevel value)
    {if(value is not(DevelopmentLogLevel.Play or DevelopmentLogLevel.Test or DevelopmentLogLevel.Detailed))throw new DevelopmentException("DEVELOPMENT_LOG_LEVEL");}
}

// This is a bounded diagnostic tail, not the authoritative replay tape.
internal sealed record DevelopmentTestOperation(int Version,int Sequence,string Action,bool ActionTruncated,
    string Status,long Tick,string? Error,bool ErrorTruncated,string SaveSha256,string RgbaSha256,long DiscardedOperations);

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevelopmentTestOperation))]
internal partial class DevelopmentLogJson:JsonSerializerContext;

internal sealed class DevelopmentOperationLogStore(string output,DevelopmentLogLevel level)
{
    private string DirectoryPath=>Path.Combine(output,"operations");
    private string TestPath=>Path.Combine(DirectoryPath,"test.ndjson");
    private string PreviousTestPath=>Path.Combine(DirectoryPath,"test.previous.ndjson");
    internal PreparedOperationLog? Prepare(DevelopmentRequest request,DevelopmentPacket response)
    {
        if(level==DevelopmentLogLevel.Play)return null;
        Directory.CreateDirectory(DirectoryPath);
        if(level==DevelopmentLogLevel.Detailed)
        {
            string path=Path.Combine(DirectoryPath,request.Sequence.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".packet");
            string pending=path+".pending";using(var stream=File.Create(pending))DevelopmentWire.Write(stream,response);
            return new(pending,path);
        }
        byte[] current=ReadTestFile(TestPath);
        long discarded=ReadDiscarded(current);
        var reply=JsonSerializer.Deserialize(response.Metadata,DevelopmentJson.Default.DevelopmentReply)??throw new DevelopmentException("DEVELOPMENT_REPLY");
        string action=request.Action??"";string? error=reply.Code;
        var entry=new DevelopmentTestOperation(1,request.Sequence,Limit(action,64)!,action.Length>64,
            reply.Status,reply.Tick,Limit(error,256),error?.Length>256,reply.SaveSha256,reply.RgbaSha256,discarded);
        byte[] line=Line(entry);bool rotate=current.Length+line.Length>DevelopmentLogging.MaximumTestFileBytes;
        if(rotate)
        {
            discarded=checked(discarded+CountLines(ReadTestFile(PreviousTestPath)));
            line=Line(entry with{DiscardedOperations=discarded});
        }
        if(line.Length>DevelopmentLogging.MaximumTestFileBytes)throw new DevelopmentException("DEVELOPMENT_TEST_LOG_SIZE");
        string pendingTest=TestPath+".pending";
        using(var stream=File.Create(pendingTest))
        {if(!rotate)stream.Write(current);stream.Write(line);}
        string? previousPending=null;
        if(rotate){previousPending=PreviousTestPath+".pending";File.WriteAllBytes(previousPending,current);}
        return new(pendingTest,TestPath,previousPending,PreviousTestPath);
    }
    internal static void Promote(PreparedOperationLog? prepared)
    {
        if(prepared is null)return;
        // The two renames are part of normal publication, not a crash-atomic transaction.
        if(prepared.PreviousPending is not null)File.Move(prepared.PreviousPending,prepared.PreviousPath!,true);
        File.Move(prepared.Pending,prepared.Path,true);
    }
    private static byte[] ReadTestFile(string path)
    {
        if(!File.Exists(path))return[];
        if(new FileInfo(path).Length>DevelopmentLogging.MaximumTestFileBytes)throw new DevelopmentException("DEVELOPMENT_TEST_LOG_SIZE");
        byte[] bytes=File.ReadAllBytes(path);
        if(bytes.Length>DevelopmentLogging.MaximumTestFileBytes||bytes.Length>0&&bytes[^1]!=(byte)'\n')throw new DevelopmentException("DEVELOPMENT_TEST_LOG_FORMAT");
        return bytes;
    }
    private static long ReadDiscarded(byte[] bytes)
    {
        if(bytes.Length==0)return 0;
        int start=bytes.AsSpan(0,bytes.Length-1).LastIndexOf((byte)'\n')+1;
        var entry=JsonSerializer.Deserialize(bytes.AsSpan(start,bytes.Length-start-1),DevelopmentLogJson.Default.DevelopmentTestOperation)
            ??throw new DevelopmentException("DEVELOPMENT_TEST_LOG_FORMAT");
        if(entry.Version!=1||entry.DiscardedOperations<0)throw new DevelopmentException("DEVELOPMENT_TEST_LOG_FORMAT");
        return entry.DiscardedOperations;
    }
    private static long CountLines(byte[] bytes)
    {long count=0;foreach(byte value in bytes)if(value==(byte)'\n')count++;return count;}
    private static string? Limit(string? value,int maximum)=>value is null||value.Length<=maximum?value:value[..maximum];
    private static byte[] Line(DevelopmentTestOperation entry)
    {
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(entry,DevelopmentLogJson.Default.DevelopmentTestOperation);
        var bytes=new byte[json.Length+1];json.CopyTo(bytes,0);bytes[^1]=(byte)'\n';return bytes;
    }
}

internal sealed record PreparedOperationLog(string Pending,string Path,string? PreviousPending=null,string? PreviousPath=null);
