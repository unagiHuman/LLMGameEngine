using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Development;
using Engine.Core.Jobs;
using Engine.Physics.Session;
using Engine.Rendering;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

/// <summary>Complete Game authority plus the Lab's pause and bone selection. Old Lab codecs stay independent.</summary>
internal sealed class RagdollLabSession
{
    internal const int MaximumSaveBytes = RagdollGame.MaximumSaveBytes + 53;
    private static readonly RagdollGamePresentation Presentation = new();
    internal RagdollGame Game { get; private set; }
    private JobScheduler? jobs;
    internal bool Paused { get; private set; } = true;
    internal uint SelectedBoneId { get; private set; } = 1;
    internal string SaveMagic => Game.Mixed ? "PHYLABR2" : "PHYLABR1";
    internal RagdollLabSession(bool mixed = false, bool converged = false, bool coupled = false) => Game = new(mixed, converged, coupled);
    private RagdollLabSession(RagdollGame game, bool paused, uint selected)
    { Game = game; Paused = paused; SelectedBoneId = selected; ValidateSelection(); }
    internal void Pause(bool paused) => Paused = paused;
    internal void UseJobs(JobScheduler? scheduler) { jobs = scheduler; Game.UseJobs(scheduler); }
    internal void Reset() { Game = new(Game.Mixed, Game.Converged, Game.Coupled); Game.UseJobs(jobs); Paused = true; SelectedBoneId = 1; }
    internal void SelectNextBone()
    {
        var bones = Game.WorldBoneStates; int index = Array.FindIndex(bones, b => b.BoneId == SelectedBoneId);
        SelectedBoneId = bones[(index + 1) % bones.Length].BoneId;
    }
    internal void Execute(string name, params string[] arguments)
        => Game.Execute(new DevelopmentCommand(name, arguments), static (a,b) => checked(a+b));
    internal RagdollLabSession Fork()
    {
        var candidate = new RagdollLabSession((RagdollGame)Game.Fork(), Paused, SelectedBoneId);
        candidate.UseJobs(jobs); return candidate;
    }
    internal void Adopt(RagdollLabSession candidate)
    { Game = candidate.Game; Game.UseJobs(jobs); Paused = candidate.Paused; SelectedBoneId = candidate.SelectedBoneId; }
    internal ForwardFrameInput Frame(string build)
    {
        var frame = Presentation.Frame(Game, build);
        string canonical = SaveMagic + "/" + Convert.ToHexStringLower(SHA256.HashData(Save()));
        return frame with { Binding = frame.Binding with { RunId = Game.Mixed ? "physics-ragdoll-mixed-lab" : "physics-ragdoll-lab", CanonicalState = canonical,
            StateSha256 = DevelopmentFormat.Hash(canonical) } };
    }
    internal byte[] Save()
    {
        ValidateSelection(); byte[] game = Game.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(Game.Mixed ? "PHYLABR2"u8 : "PHYLABR1"u8); writer.Write(Game.Mixed ? 2u : 1u); writer.Write(Paused); writer.Write(SelectedBoneId); writer.Write(game.Length); writer.Write(game); writer.Flush();
        byte[] body = stream.ToArray(); writer.Write(SHA256.HashData(body)); writer.Flush();
        if (stream.Length > MaximumSaveBytes) throw new InvalidDataException("LAB_RAGDOLL_SAVE_SIZE");
        return stream.ToArray();
    }
    internal static RagdollLabSession FromSave(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <53 or >MaximumSaveBytes) throw new InvalidDataException("LAB_RAGDOLL_SAVE");
        bool mixed = bytes[..8].SequenceEqual("PHYLABR2"u8);
        if ((!mixed && !bytes[..8].SequenceEqual("PHYLABR1"u8))
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != (mixed ? 2u : 1u) || bytes[12] > 1
            || BinaryPrimitives.ReadInt32LittleEndian(bytes[17..]) != bytes.Length - 53
            || !SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))
            throw new InvalidDataException("LAB_RAGDOLL_SAVE");
        var result = new RagdollLabSession(RagdollGame.FromSave(bytes[21..^32]), bytes[12] != 0,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[13..]));
        if (result.Game.Mixed != mixed) throw new InvalidDataException("LAB_RAGDOLL_PROFILE");
        if (!result.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("LAB_RAGDOLL_CANONICAL");
        return result;
    }
    internal void Load(ReadOnlySpan<byte> bytes)
    {
        var candidate = FromSave(bytes);
        if (candidate.Game.Mixed != Game.Mixed || candidate.Game.Converged != Game.Converged || candidate.Game.Coupled != Game.Coupled) throw new InvalidDataException("LAB_RAGDOLL_PROFILE");
        Adopt(candidate);
    }
    private void ValidateSelection()
    { if (!Game.WorldBoneStates.Any(b => b.BoneId == SelectedBoneId)) throw new InvalidDataException("LAB_RAGDOLL_BONE_SELECTION"); }
}

internal static class RagdollLabCapture
{
    internal static LabCapturedPixels Apply(RagdollLabSession owner, Action<RagdollLabSession> action, string build,
        Func<ForwardFrameInput,IDevelopmentCaptureCandidate> prepare)
    {
        var candidate = owner.Fork(); action(candidate); _ = candidate.Save(); var frame = candidate.Frame(build);
        IDevelopmentCaptureCandidate? lease = null; bool sharedTouched = false, commitAttempted = false, teardownFailed = false;
        try
        {
            lease = prepare(frame); sharedTouched = !lease.Isolated; byte[] result = lease.Capture();
            if (result.Length != 256*256*4) throw new InvalidDataException("LAB_RAGDOLL_PIXEL_COUNT");
            byte[] rgba = result.ToArray(), bgra = result.ToArray();
            for (int i=0; i<bgra.Length; i+=4) (bgra[i],bgra[i+2]) = (bgra[i+2],bgra[i]);
            commitAttempted = true; lease.Commit(); lease.Dispose(); lease = null;
            owner.Adopt(candidate); return new(rgba,bgra);
        }
        catch (Exception error)
        {
            if (lease is not null) try { lease.Dispose(); } catch { teardownFailed = true; }
            throw new LabCaptureExchangeException(error, sharedTouched || commitAttempted || teardownFailed);
        }
    }
}
