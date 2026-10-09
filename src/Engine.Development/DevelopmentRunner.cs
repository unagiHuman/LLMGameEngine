using System.Text.Json;

namespace Engine.Development;

/// <summary>Single owner, candidate publication, immutable full checkpoint before acknowledgement.</summary>
public sealed class DevelopmentRunner
{
    private DevelopmentOwner owner;
    private readonly IDevelopmentCode code;
    private readonly Func<IDevelopmentGame,string,long,byte[]>? capture;
    private readonly IDevelopmentCapture? stagedCapture;
    private readonly string output,build,runtime;
    private readonly DevelopmentOperationLogStore operationLogs;
    private int sequence;
    private byte[] lastImage=[];
    private string lastCanonical="";
    private bool poisoned;
    public DevelopmentLogLevel LogLevel {get;}
    public DevelopmentOwner Owner=>DevelopmentOwner.Load(owner.Save(),owner.Game,code.Step);
    public DevelopmentRunner(DevelopmentOwner owner,IDevelopmentCode code,Func<IDevelopmentGame,string,long,byte[]> capture,string output,string build,string runtime,DevelopmentLogLevel logLevel=DevelopmentLogLevel.Detailed)
    {DevelopmentLogging.Validate(logLevel);this.owner=owner;this.code=code;this.capture=capture;this.output=output;this.build=build;this.runtime=runtime;LogLevel=logLevel;operationLogs=new(output,logLevel);if(code.Source!=owner.ActiveSource)throw new DevelopmentException("DEVELOPMENT_CODE_SOURCE");}
    public DevelopmentRunner(DevelopmentOwner owner,IDevelopmentCode code,IDevelopmentCapture capture,string output,string build,string runtime,DevelopmentLogLevel logLevel=DevelopmentLogLevel.Detailed)
    {DevelopmentLogging.Validate(logLevel);this.owner=owner;this.code=code;stagedCapture=capture;this.output=output;this.build=build;this.runtime=runtime;LogLevel=logLevel;operationLogs=new(output,logLevel);if(code.Source!=owner.ActiveSource)throw new DevelopmentException("DEVELOPMENT_CODE_SOURCE");}
    public DevelopmentPacket Ready()
    {
        EnsureHealthy();
        string canonical=Canonical(owner);_=ReplyMetadata(0,"ready",null,null,owner,canonical,[]);
        if(stagedCapture is null)
        {lastImage=Capture(owner,canonical);lastCanonical=canonical;var reply=Reply(0,"ready",null,null,owner,lastCanonical,lastImage);SaveCheckpoint(owner.SnapshotAccepted());return reply;}
        using var staged=stagedCapture.Prepare(owner.Game,canonical,owner.SnapshotAccepted().SimEpoch);
        var image=ValidateImage(staged.Capture());var ready=Reply(0,"ready",null,null,owner,canonical,image);
        using(var validation=new MemoryStream())DevelopmentWire.Write(validation,ready);
        string checkpoint=PrepareCheckpoint(owner.SnapshotAccepted());staged.Commit();File.Move(checkpoint,CheckpointPath,true);
        lastImage=image;lastCanonical=canonical;return ready;
    }
    public DevelopmentPacket Execute(DevelopmentRequest request,byte[]? restored=null)
    {
        EnsureHealthy();
        if(request.Sequence!=sequence+1||request.Arguments is null)throw new DevelopmentException("DEVELOPMENT_SEQUENCE");
        sequence=request.Sequence;DevelopmentOwner? candidate=null;DevelopmentCodeResult? update=null;bool applyStarted=false;string status="ok";string? error=null;string? candidateCanonical=null;
        try
        {
            if(request.Action=="capture"||request.Action=="exit")
            {if(request.Arguments.Length!=0||request.Source is not null||restored is {Length:>0})throw new DevelopmentException("DEVELOPMENT_ARGUMENTS");}
            else if(request.Action=="restore")
            {
                if(request.Arguments.Length!=0||request.Source is not null||restored is not {Length:>0}||DevelopmentOwner.SourceOf(restored)!=code.Source)throw new DevelopmentException("DEVELOPMENT_RESTORE_CODE");
                candidate=DevelopmentOwner.Load(restored,owner.Game,code.Step);
                var accepted=owner.SnapshotAccepted();var loaded=candidate.SnapshotAccepted();
                // A live connection is pinned to this game contract. Startup may load
                // a legacy factory result, but Restore cannot change its live profile.
                if(loaded.Profile!=accepted.Profile||loaded.Contract!=accepted.Contract||loaded.TickHz!=accepted.TickHz)throw new DevelopmentException("DEVELOPMENT_RESTORE_PROFILE");
            }
            else if(request.Action=="fixed-step")
            {
                if(request.Source is not null||restored is {Length:>0}||request.Arguments.Length!=1
                    ||!int.TryParse(request.Arguments[0],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int count)
                    ||count.ToString(System.Globalization.CultureInfo.InvariantCulture)!=request.Arguments[0])throw new DevelopmentException("DEVELOPMENT_FIXED_STEP_ARGUMENTS");
                candidate=owner.PrepareFixedSteps(count,code.Step);
            }
            else if(request.Action=="method")
            {
                if(request.Arguments.Length!=0||restored is {Length:>0}||request.Source is null)throw new DevelopmentException("DEVELOPMENT_ARGUMENTS");
                if(!code.MethodSupported)throw new DevelopmentException("DEVELOPMENT_METHOD_UNSUPPORTED_RUNTIME");
                candidate=owner.PrepareCode(request.Source);
                // All candidate State and metadata budgets precede irreversible IL application.
                candidateCanonical=Canonical(candidate);_=ReplyMetadata(sequence,"ok",null,null,candidate,candidateCanonical,lastImage);
                applyStarted=true;
                update=code.Apply(request.Source,Path.Combine(output,"method-"+sequence.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)));
                if(!update.Applied){applyStarted=false;candidate=null;status="rejected";error=update.Classification;}
                else if(code.Source!=request.Source)throw new DevelopmentException("DEVELOPMENT_METHOD_IDENTITY");
            }
            else
            {
                if(request.Source is not null||restored is {Length:>0})throw new DevelopmentException("DEVELOPMENT_ARGUMENTS");
                candidate=owner.Prepare(new(request.Action,request.Arguments),code.Step);
            }
            // Actual serialized Inspector budgets precede every capture/native mutation.
            if(candidate is not null)
            {candidateCanonical??=Canonical(candidate);_=ReplyMetadata(sequence,status,error,update,candidate,candidateCanonical,lastImage);}
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {if(applyStarted){poisoned=true;throw new DevelopmentException("DEVELOPMENT_POISON_AFTER_METHOD: "+e.Message);}candidate=null;status="rejected";error=e.Message;}
        catch(OutOfMemoryException){if(applyStarted)poisoned=true;throw;}
        if(candidate is not null)
        {
            IDevelopmentCaptureCandidate? staged=null;bool captureStarted=false,publicationStarted=false;
            try
            {
                var saved=candidate.SnapshotAccepted();string canonical=candidateCanonical!;byte[] image;
                if(stagedCapture is null){captureStarted=true;image=Capture(candidate,canonical);}
                else {staged=stagedCapture.Prepare(candidate.Game,canonical,saved.SimEpoch);captureStarted=true;image=ValidateImage(staged.Capture());}
                var reply=Reply(sequence,status,error,update,candidate,canonical,image);
                using(var validation=new MemoryStream())DevelopmentWire.Write(validation,reply);
                string checkpoint=PrepareCheckpoint(saved);var operation=operationLogs.Prepare(request,reply);
                // After this point failure is uncertain. Disk promotion and native
                // reference publication are not claimed to be one crash transaction.
                publicationStarted=true;staged?.Commit();File.Move(checkpoint,CheckpointPath,true);
                owner=candidate;lastCanonical=canonical;lastImage=image;
                DevelopmentOperationLogStore.Promote(operation);return reply;
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                if(stagedCapture is not null&&!applyStarted&&!publicationStarted&&(!captureStarted||staged?.Isolated==true))
                {
                    try{staged?.Dispose();staged=null;}catch{poisoned=true;throw;}
                    var held=Reply(sequence,"rejected",e.Message,update,owner,lastCanonical,lastImage);
                    try{SaveOperation(request,held);}catch{poisoned=true;throw;}return held;
                }
                poisoned=true;throw;
            }
            catch{poisoned=true;throw;}
            finally {if(staged is not null)try{staged.Dispose();}catch{poisoned=true;throw;}}
        }
        var unchanged=Reply(sequence,status,error,update,owner,lastCanonical,lastImage);SaveOperation(request,unchanged);return unchanged;
    }
    public void Run(Stream input,Stream outputStream)
    {
        DevelopmentWire.Write(outputStream,Ready());
        while(DevelopmentWire.Read(input) is { } packet)
        {
            if(packet.Kind!=1)throw new DevelopmentException("DEVELOPMENT_PACKET_KIND");
            var request=JsonSerializer.Deserialize(packet.Metadata,DevelopmentJson.Default.DevelopmentRequest)??throw new DevelopmentException("DEVELOPMENT_REQUEST");
            var reply=Execute(request,packet.State);DevelopmentWire.Write(outputStream,reply);if(request.Action=="exit"&&ReadReply(reply).Status=="ok")break;
        }
    }
    public static DevelopmentReply ReadReply(DevelopmentPacket packet)
    {
        if(packet.Kind!=2)throw new DevelopmentException("DEVELOPMENT_REPLY_KIND");
        var reply=JsonSerializer.Deserialize(packet.Metadata,DevelopmentJson.Default.DevelopmentReply)??throw new DevelopmentException("DEVELOPMENT_REPLY");
        if(DevelopmentFormat.Hash(packet.State)!=reply.SaveSha256||DevelopmentFormat.Hash(packet.Image)!=reply.RgbaSha256||DevelopmentFormat.Hash(reply.FrameCanonical)!=reply.FrameStateSha256)throw new DevelopmentException("DEVELOPMENT_REPLY_BINDING");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(reply.FrameCanonical),4096);
        var binding=JsonSerializer.Deserialize(reply.FrameCanonical,DevelopmentJson.Default.DevelopmentFrameCommitment)??throw new DevelopmentException("DEVELOPMENT_FRAME_COMMITMENT");
        var control=DevelopmentOwner.ControlOf(packet.State);
        if(binding.Version!=1||binding.SaveSha256!=reply.SaveSha256||binding.Profile!=reply.Profile||binding.Contract!=control.Contract||binding.Tick!=reply.Tick||binding.SimEpoch!=reply.SimEpoch||binding.BuildHash!=reply.BuildHash||binding.ProcessId!=reply.ProcessId||reply.Profile!=control.Profile||reply.RunMode!=control.RunMode||reply.Revision!=control.Revision||reply.SimEpoch!=control.SimEpoch)throw new DevelopmentException("DEVELOPMENT_FRAME_IDENTITY");
        return reply;
    }
    private string Canonical(DevelopmentOwner current)
    {
        var saved=current.SnapshotAccepted();
        return JsonSerializer.Serialize(new DevelopmentFrameCommitment(1,saved.Profile,saved.Contract,saved.Sha256,saved.Tick,saved.SimEpoch,build,Environment.ProcessId),DevelopmentJson.Default.DevelopmentFrameCommitment);
    }
    private byte[] Capture(DevelopmentOwner current,string canonical)
    {return ValidateImage(capture!(current.Game,canonical,current.SnapshotAccepted().SimEpoch));}
    private static byte[] ValidateImage(byte[] image)
    {if(image is null||image.Length is not(0 or DevelopmentWire.MaximumImageBytes))throw new DevelopmentException("DEVELOPMENT_IMAGE_LENGTH");return image.ToArray();}
    private DevelopmentPacket Reply(int seq,string status,string? error,DevelopmentCodeResult? update,DevelopmentOwner current,string canonical,byte[] image)
    {
        var metadata=ReplyMetadata(seq,status,error,update,current,canonical,image);
        return new(2,metadata,current.SnapshotAccepted().CopyBytes(),image.ToArray());
    }
    private byte[] ReplyMetadata(int seq,string status,string? error,DevelopmentCodeResult? update,DevelopmentOwner current,string canonical,byte[] image)
    {
        var saved=current.SnapshotAccepted();var game=current.Game;
        var metadata=new DevelopmentReply(seq,status,error,Environment.ProcessId,runtime,build,game.Profile,game.Tick,saved.RunMode,saved.Revision,saved.SimEpoch,saved.Sha256,canonical,DevelopmentFormat.Hash(canonical),DevelopmentFormat.Hash(image),game.Inspect(),code.MethodSupported,code.ModuleVersionId,code.Generation,update);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(metadata,DevelopmentJson.Default.DevelopmentReply);if(bytes.Length>DevelopmentWire.MaximumMetadataBytes)throw new DevelopmentException("DEVELOPMENT_REPLY_SIZE");return bytes;
    }
    private void EnsureHealthy(){if(poisoned)throw new DevelopmentException("DEVELOPMENT_RUNNER_POISONED");}
    private string CheckpointPath=>Path.Combine(output,"last-checkpoint.devhost");
    private string PrepareCheckpoint(DevelopmentOwner.AcceptedSnapshot saved)
    {string pending=CheckpointPath+".pending";saved.WriteToFile(pending);return pending;}
    private void SaveCheckpoint(DevelopmentOwner.AcceptedSnapshot saved)
    {File.Move(PrepareCheckpoint(saved),CheckpointPath,true);}
    private void SaveOperation(DevelopmentRequest request,DevelopmentPacket response)
    {DevelopmentOperationLogStore.Promote(operationLogs.Prepare(request,response));}
}
