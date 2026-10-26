using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Development;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

/// <summary>The Lab owns a Game and a transient pause clock. Explicit saves are
/// exactly LMUTGM01; selected full lifetimes and pending input belong to Game.</summary>
internal sealed class LargeMutableLabSession
{
    internal PhysicsLargeMutableGame Game { get; private set; }
    internal bool Paused { get; private set; } = true;
    private JobScheduler? jobs;
    internal LargeMutableLabSession(PhysicsLargeMutableGame game) => Game = game;
    internal void UseJobs(JobScheduler scheduler) { jobs = scheduler; Game.UseJobs(scheduler); }
    internal void Pause(bool value) => Paused = value;
    internal void Execute(string name, params string[] arguments) => Game.Execute(new(name, arguments), static (a, b) => checked(a + b));
    internal LargeMutableLabSession Fork() => new((PhysicsLargeMutableGame)Game.Fork()) { jobs = this.jobs, Paused = this.Paused };
    internal void Adopt(LargeMutableLabSession candidate) { Game = candidate.Game; Game.UseJobs(jobs); Paused = candidate.Paused; }
    internal byte[] Save() => Game.Save();
    internal void Load(byte[] bytes) { Game = (PhysicsLargeMutableGame)Game.Load(bytes); Game.UseJobs(jobs); Paused = true; }
    internal string Commitment(string build) => JsonSerializer.Serialize(new DevelopmentFrameCommitment(1, Game.Profile, Game.Contract,
        DevelopmentFormat.Hash(Game.Save()), Game.Tick, checked((long)Game.SceneEpoch), build, Environment.ProcessId), DevelopmentJson.Default.DevelopmentFrameCommitment);
}

internal static class LargeMutableLabCapture
{
    internal static LabCapturedPixels Apply(LargeMutableLabSession owner, Action<LargeMutableLabSession> action, string build,
        Func<IDevelopmentGame, string, long, IDevelopmentCaptureCandidate> prepare)
    {
        var candidate = owner.Fork(); action(candidate); _ = candidate.Game.MeasureSnapshotLength();
        string canonical = candidate.Commitment(build);
        IDevelopmentCaptureCandidate? lease = null;
        bool sharedTouched = false, commitAttempted = false, teardownFailed = false;
        try
        {
            lease = prepare(candidate.Game, canonical, checked((long)candidate.Game.SceneEpoch));
            sharedTouched = !lease.Isolated;
            byte[] result = lease.Capture();
            if (result.Length != 256 * 256 * 4) throw new InvalidDataException("LARGE_MUTABLE_LAB_PIXEL_COUNT");
            var rgba = result.ToArray(); var bgra = result.ToArray();
            for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            commitAttempted = true; lease.Commit(); lease.Dispose(); lease = null;
            owner.Adopt(candidate); return new(rgba, bgra);
        }
        catch (Exception error)
        {
            if (lease is not null) try { lease.Dispose(); } catch { teardownFailed = true; }
            throw new LabCaptureExchangeException(error, sharedTouched || commitAttempted || teardownFailed);
        }
    }
}
