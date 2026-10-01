using System.Text.Json;

namespace Engine.Diagnostics;

public sealed record RunnerRequest(int ProtocolVersion,int Sequence,string RunId,string Action,CourseCheckpoint? Checkpoint=null);
public sealed record RunnerReply(int ProtocolVersion,int Sequence,string RunId,string Status,string? ErrorCode,string BuildHash,string Mode,
    string RuntimeHostPath,string RuntimeHostSha256,int ProcessId,BuildFile[] BuildFiles,string CanonicalState,string StateSha256,DiagnosticFrame? Frame,
    CourseCheckpoint? Checkpoint,TelemetrySnapshot Telemetry,string? FrameUnavailableReason)
{
    public string RuntimeVersion {get;init;}=Environment.Version.ToString();
    public string Architecture {get;init;}=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString();
    public string RuntimeIdentifier {get;init;}=System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
}
public static class DiagnosticIpc
{
    public const int RequestBytes=32768,ReplyBytes=1_048_576;
    public static string? ReadLine(TextReader input,int maximum)
    {
        var text=new System.Text.StringBuilder(Math.Min(maximum,4096));while(true)
        {
            int next=input.Read();if(next<0)return text.Length==0?null:text.ToString();if(next=='\n')return text.ToString();
            if(next=='\r')throw new DiagnosticException("IPC_ENCODING");if(text.Length==maximum)throw new DiagnosticException("IPC_SIZE");text.Append((char)next);
        }
    }
    public static RunnerRequest ParseRequest(string line)
    {
        byte[] bytes=DiagnosticFiles.Utf8.GetBytes(line);using var document=DiagnosticFiles.Parse(bytes,RequestBytes);
        DiagnosticFiles.Object(document.RootElement,"protocolVersion","sequence","runId","action","checkpoint");
        var request=JsonSerializer.Deserialize(bytes,DiagnosticJsonContext.Default.RunnerRequest)??throw new DiagnosticException("IPC_SCHEMA");
        if(request.ProtocolVersion!=1||request.Sequence<1||!Guid.TryParseExact(request.RunId,"D",out Guid run)||run.ToString("D")!=request.RunId||request.Action is not("hello" or "step" or "reset" or "capture" or "run" or "checkpoint" or "restore" or "exit"))throw new DiagnosticException("IPC_SCHEMA");
        if((request.Action=="restore")!=(request.Checkpoint is not null))throw new DiagnosticException("IPC_SCHEMA");return request;
    }
    public static RunnerReply ParseReply(string line)
    {
        byte[] bytes=DiagnosticFiles.Utf8.GetBytes(line);using var document=DiagnosticFiles.Parse(bytes,ReplyBytes);
        var reply=JsonSerializer.Deserialize(bytes,DiagnosticJsonContext.Default.RunnerReply)??throw new DiagnosticException("IPC_SCHEMA");return reply;
    }
}
