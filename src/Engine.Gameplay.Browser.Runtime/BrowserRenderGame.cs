using System.Text;
using System.Text.Json;

namespace Engine.Gameplay.Browser;

/// <summary>Copies the exact prepared UTF8 into a caller-owned transport. The span must not escape the synchronous call.</summary>
public delegate void BrowserRenderProposalUtf8(ReadOnlySpan<byte> proposal);

/// <summary>
/// Bounded owner-thread state transaction for an arbitrary statically compiled render game.
/// Preparation owns its JSON before publication; successful Commit only swaps prepared references.
/// </summary>
public sealed class BrowserRenderGame : IDisposable
{
    public const int MaximumUtf8Bytes = 1_048_576;
    public const int MaximumInputs = 32;
    public const int MaximumInstances = 4096;
    public const int MaximumUniforms = 96;
    public const int FrameUniformFloats = 52;
    public const int InstanceFloats = 40;
    public const int MaximumProposalUtf8Bytes=32*1024*1024;
    public const int MaximumMeshes=128;
    public const int MaximumMeshBytes=16*1024*1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly IBrowserRenderGame module;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private string acceptedState;
    private int acceptedSequence, acceptedTick, nextSequence;
    private double acceptedTime;
    private Pending? pending;
    private bool preparing, disposed;
    private BrowserRenderPreparationDiagnostics? diagnostics;
    private sealed class Pending(int sequence,int tick,double time,string state,string? json,byte[]? utf8)
    {
        public readonly int Sequence=sequence,Tick=tick;
        public readonly double Time=time;
        public readonly string State=state;
        private string? text=json;
        public string Json=>text??=StrictUtf8.GetString(utf8!);
    }

    public BrowserRenderGame(IBrowserRenderGame module)
    {
        ArgumentNullException.ThrowIfNull(module);
        this.module = module;
        acceptedState = ValidateState(module.InitialState);
    }

    public string AcceptedState { get { Owner(); return acceptedState; } }
    public int AcceptedSequence { get { Owner(); return acceptedSequence; } }
    public int AcceptedTick { get { Owner(); return acceptedTick; } }
    public double AcceptedTimeSeconds { get { Owner(); return acceptedTime; } }
    public int? PendingSequence { get { Owner(); return pending?.Sequence; } }
    public string? ProposalJson { get { Owner(); return pending?.Json; } }
    /// <summary>Tool-only opt-in. A pending proposal must be acknowledged before changing instrumentation.</summary>
    public void SetPreparationDiagnostics(bool enabled){Available();diagnostics=enabled?new BrowserRenderPreparationDiagnostics():null;}
    /// <summary>Tool-only read; does not acknowledge or mutate the pending game transaction.</summary>
    public string? PreparationDiagnosticsJson {get{Owner();return diagnostics?.Json();}}
    private BrowserRenderPreparationDiagnostics? DiagnosticOwner=>Environment.CurrentManagedThreadId==ownerThread&&!disposed&&!preparing?diagnostics:null;

    public string PrepareJson(string json)
    {
        Available();
        var recorder=DiagnosticOwner;using var attempt=BrowserRenderPreparationDiagnostics.BeginAttempt(recorder,acceptedSequence,acceptedTick,acceptedTime,pending?.Sequence,null);
        try{BrowserRenderInput input;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.InputJsonParsing))input=BrowserRenderJson.ParseInput(json);return PrepareOwned(input,null).Json;}
        catch(Exception error){recorder?.Failed(error);throw;}
    }

    public string Prepare(BrowserRenderInput input)
    {
        var recorder=DiagnosticOwner;using var attempt=BrowserRenderPreparationDiagnostics.BeginAttempt(recorder,acceptedSequence,acceptedTick,acceptedTime,pending?.Sequence,null);
        try{return PrepareOwned(input,null).Json;}catch(Exception error){recorder?.Failed(error);throw;}
    }

    /// <summary>The C ABI retains strict input/schema/duplicate checks and writes the serialized bytes without a UTF16 roundtrip.
    /// A failed transport consumes its sequence, like the original C ABI allocation/discard path, but publishes no pending state.</summary>
    public void PrepareUtf8(ReadOnlySpan<byte> input,BrowserRenderProposalUtf8 publish)
    {
        ArgumentNullException.ThrowIfNull(publish);
        var recorder=DiagnosticOwner;using var attempt=BrowserRenderPreparationDiagnostics.BeginAttempt(recorder,acceptedSequence,acceptedTick,acceptedTime,pending?.Sequence,input.Length);
        try
        {
            using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.InputUtf8Validation))BrowserRenderJson.ValidateInputUtf8(input);
            Available();BrowserRenderInput parsed;
            using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.InputJsonParsing))parsed=BrowserRenderJson.ParseValidatedInputUtf8(input);
            _=PrepareOwned(parsed,publish);
        }
        catch(Exception error){recorder?.Failed(error);throw;}
    }

    private Pending PrepareOwned(BrowserRenderInput input,BrowserRenderProposalUtf8? publish)
    {
        Available();
        BrowserRenderInput ownedInput;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.InputOwnership))ownedInput=OwnInput(input);
        if (nextSequence == int.MaxValue || acceptedTick == int.MaxValue)
            throw new GameException("BROWSER_RENDER_CLOCK_BOUNDS");
        double time = acceptedTime + ownedInput.DeltaSeconds;
        if (!double.IsFinite(time)) throw new GameException("BROWSER_RENDER_CLOCK_BOUNDS");
        preparing = true;
        try
        {
            BrowserRenderUpdate update;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.ModuleUpdate))update=module.Update(acceptedState, ownedInput)??throw new GameException("BROWSER_RENDER_UPDATE_NULL");
            string state;float[]? uniform;
            using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputStateAndFrameOwnership)){state=ValidateState(update.State);uniform=update.FrameUniform is null?null:OwnFloats(update.FrameUniform,FrameUniformFloats,"BROWSER_RENDER_FRAME_UNIFORM");}
            BrowserRenderInstance[] instances;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputInstancesOwnership))instances=OwnInstances(update.Instances);
            BrowserRenderUniform[] uniforms;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputUniformsOwnership))uniforms=OwnUniforms(update.Uniforms);
            BrowserRenderMeshUpdate[] meshes;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputMeshesOwnership))meshes=OwnMeshes(update.MeshUpdates??[]);
            BrowserRenderPreparationDiagnostics.RecordOutput(instances,uniforms,meshes);
            int sequence = nextSequence + 1, tick = acceptedTick + 1;
            var proposal = new BrowserRenderProposal(1, sequence, tick, time, state, uniform, instances, uniforms,meshes);
            string? json=null;byte[]? bytes=null;
            using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.ProposalSerialization))
            {
                if(publish is null)
                {
                    json=JsonSerializer.Serialize(proposal,BrowserRenderJson.Default.BrowserRenderProposal);
                    int byteCount=StrictUtf8.GetByteCount(json);if(byteCount>MaximumProposalUtf8Bytes)throw new GameException("BROWSER_RENDER_PROPOSAL_BOUNDS");BrowserRenderPreparationDiagnostics.RecordProposalBytes(byteCount);
                }
                else
                {
                    bytes=JsonSerializer.SerializeToUtf8Bytes(proposal,BrowserRenderJson.Default.BrowserRenderProposal);
                    if(bytes.Length>MaximumProposalUtf8Bytes)throw new GameException("BROWSER_RENDER_PROPOSAL_BOUNDS");BrowserRenderPreparationDiagnostics.RecordProposalBytes(bytes.Length);
                }
            }
            var candidate = new Pending(sequence, tick, time, state, json,bytes);
            // No externally visible candidate exists until validation and serialization finish.
            nextSequence = sequence;
            if(publish is not null){using var publication=BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.ProposalPublication);publish(bytes!);}
            pending = candidate;
            diagnostics?.Succeeded(sequence);
            return candidate;
        }
        finally { preparing = false; }
    }

    /// <summary>Allocation-free successful path, called only after the matching frame succeeds.</summary>
    public void Commit(int sequence)
    {
        var candidate = Matching(sequence);
        acceptedState = candidate.State;
        acceptedSequence = candidate.Sequence;
        acceptedTick = candidate.Tick;
        acceptedTime = candidate.Time;
        pending = null;
    }

    public void Discard(int sequence)
    {
        _ = Matching(sequence);
        pending = null;
    }

    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId != ownerThread) throw new GameException("BROWSER_RENDER_OWNER_THREAD");
        if (disposed) return;
        Available();
        if(module is IDisposable disposable)disposable.Dispose();
        disposed = true;diagnostics=null;
    }

    private Pending Matching(int sequence)
    {
        Owner();
        if (preparing) throw new GameException("BROWSER_RENDER_BUSY");
        if (pending is not { } candidate || sequence != candidate.Sequence)
            throw new GameException("BROWSER_RENDER_SEQUENCE");
        return candidate;
    }
    private void Available()
    {
        Owner();
        if (preparing || pending is not null) throw new GameException("BROWSER_RENDER_PENDING");
    }
    private void Owner()
    {
        if (Environment.CurrentManagedThreadId != ownerThread) throw new GameException("BROWSER_RENDER_OWNER_THREAD");
        if (disposed) throw new GameException("BROWSER_RENDER_DISPOSED");
    }

    private static BrowserRenderInput OwnInput(BrowserRenderInput input)
    {
        if (input is null || !double.IsFinite(input.DeltaSeconds) || input.DeltaSeconds is < 0 or > .1)
            throw new GameException("BROWSER_RENDER_DELTA_SECONDS");
        if (input.Input is null || input.Input.Length > MaximumInputs)
            throw new GameException("BROWSER_RENDER_INPUT_BOUNDS");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var values = new BrowserRenderValue[input.Input.Length];
        for (int i = 0; i < values.Length; i++)
        {
            var value = input.Input[i];
            if (value is null || !Identifier(value.Name) || !float.IsFinite(value.Value) || !names.Add(value.Name))
                throw new GameException("BROWSER_RENDER_INPUT_VALUE");
            values[i] = new(value.Name, value.Value);
        }
        return new(input.DeltaSeconds, values, OwnFloats(input.FrameUniform, FrameUniformFloats, "BROWSER_RENDER_FRAME_UNIFORM"),input.CameraOverride);
    }
    private static BrowserRenderInstance[] OwnInstances(BrowserRenderInstance[] instances)
    {
        if (instances is null || instances.Length > MaximumInstances) throw new GameException("BROWSER_RENDER_INSTANCE_BOUNDS");
        var ids = new HashSet<uint>();
        var owned = new BrowserRenderInstance[instances.Length];
        for (int i = 0; i < owned.Length; i++)
        {
            var instance = instances[i];
            if (instance is null || instance.ObjectId == 0 || !ids.Add(instance.ObjectId))
                throw new GameException("BROWSER_RENDER_INSTANCE_ID");
            owned[i] = new(instance.ObjectId, OwnFloats(instance.Values, InstanceFloats, "BROWSER_RENDER_INSTANCE_VALUES"));
        }
        return owned;
    }
    private static BrowserRenderMeshUpdate[] OwnMeshes(BrowserRenderMeshUpdate[] meshes)
    {
        if(meshes.Length>MaximumMeshes)throw new GameException("BROWSER_RENDER_MESH_BOUNDS");
        var ids=new HashSet<string>(StringComparer.Ordinal);long total=0;
        var owned=new BrowserRenderMeshUpdate[meshes.Length];
        for(int i=0;i<meshes.Length;i++)
        {
            var mesh=meshes[i];
            if(mesh is null||!Identifier(mesh.MeshId)||!ids.Add(mesh.MeshId)||mesh.VertexCount is <3 or >65536
                ||mesh.VertexBytesBase64 is null||mesh.VertexBytesBase64.Length>MaximumMeshBytes*4/3+4
                ||mesh.IndexSha256 is null||mesh.IndexSha256.Length!=64||mesh.IndexSha256.Any(c=>c is not (>= '0' and <= '9') and not(>= 'a' and <= 'f')))
                throw new GameException("BROWSER_RENDER_MESH_VALUE");
            byte[] bytes;
            using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputMeshBase64Decode))
                try{bytes=Convert.FromBase64String(mesh.VertexBytesBase64);}catch(FormatException){throw new GameException("BROWSER_RENDER_MESH_VALUE");}
            total+=bytes.Length;
            if(bytes.Length!=checked(mesh.VertexCount*32)||total>MaximumMeshBytes)throw new GameException("BROWSER_RENDER_MESH_BOUNDS");
            using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputMeshFiniteValidation))
                for(int offset=0;offset<bytes.Length;offset+=4)
                    if(!float.IsFinite(BitConverter.Int32BitsToSingle(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset,4)))))throw new GameException("BROWSER_RENDER_MESH_NONFINITE");
            // FromBase64String has already checked the alphabet/padding. A canonical length
            // excludes whitespace; checking unused tail bits also excludes alternate encodings.
            // Noncanonical strings retain the original normalization path, including whitespace.
            string canonical;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.OutputMeshCanonicalBase64))canonical=CanonicalBase64(mesh.VertexBytesBase64,bytes.Length)?mesh.VertexBytesBase64:Convert.ToBase64String(bytes);
            owned[i]=mesh with{VertexBytesBase64=canonical};
        }
        return owned;
    }
    private static bool CanonicalBase64(string text,int bytes)
    {
        if(text.Length!=checked((bytes+2)/3*4))return false;
        int remainder=bytes%3;
        if(remainder==0)return true;
        int value=Base64Value(text[^(remainder==1?3:2)]);
        return text[^1]=='='&&(remainder!=1||text[^2]=='=')&&value>=0
            &&(value&(remainder==1?15:3))==0;
    }
    private static int Base64Value(char value)=>value is >= 'A' and <= 'Z'?value-'A'
        :value is >= 'a' and <= 'z'?value-'a'+26:value is >= '0' and <= '9'?value-'0'+52:value=='+'?62:value=='/'?63:-1;
    private static BrowserRenderUniform[] OwnUniforms(BrowserRenderUniform[] uniforms)
    {
        if (uniforms is null || uniforms.Length > MaximumUniforms) throw new GameException("BROWSER_RENDER_UNIFORM_BOUNDS");
        var names = new HashSet<(string, string)>();
        var owned = new BrowserRenderUniform[uniforms.Length];
        for (int i = 0; i < owned.Length; i++)
        {
            var uniform = uniforms[i];
            if (uniform is null || !Identifier(uniform.PassId) || !Identifier(uniform.Name)
                || uniform.Values is null || uniform.Values.Length is < 1 or > 4 || !names.Add((uniform.PassId, uniform.Name)))
                throw new GameException("BROWSER_RENDER_UNIFORM");
            owned[i] = new(uniform.PassId, uniform.Name, OwnFloats(uniform.Values, uniform.Values.Length, "BROWSER_RENDER_UNIFORM"));
        }
        return owned;
    }
    private static float[] OwnFloats(float[] values, int count, string code)
    {
        if (values is null || values.Length != count) throw new GameException(code);
        var owned = values.ToArray();
        if (owned.Any(v => !float.IsFinite(v))) throw new GameException(code);
        return owned;
    }
    private static bool Identifier(string? value) => value is { Length: >= 1 and <= 64 }
        && value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-');
    private static string ValidateState(string value)
    {
        CheckText(value, "BROWSER_RENDER_STATE_BOUNDS");
        if (value.Contains('\0')) throw new GameException("BROWSER_RENDER_STATE_NUL");
        return value;
    }
    internal static byte[] EncodeText(string value, string code)
    {
        CheckText(value, code);
        return StrictUtf8.GetBytes(value);
    }
    private static void CheckText(string value, string code)
    {
        if (value is null || value.Length > MaximumUtf8Bytes) throw new GameException(code);
        try { if (StrictUtf8.GetByteCount(value) > MaximumUtf8Bytes) throw new GameException(code); }
        catch (EncoderFallbackException) { throw new GameException(code); }
    }
}
