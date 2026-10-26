using Engine.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsMutable;

/// <summary>Pairs an owned derived projection with the existing staged Vulkan
/// capture. Neither projection nor renderer is accepted before Commit.</summary>
public sealed class PhysicsLargeMutableCapture : IDevelopmentCapture, IDisposable
{
    private readonly PhysicsLargeMutablePresentation presentation;
    private readonly ForwardShaderPaths shaderPaths;
    private ForwardRenderer? accepted;
    private string assets = "";
    private int generation;
    private bool leased, disposed;
    private long peak;
    private VulkanDeviceInfo? lastDevice;
    private readonly List<PhysicsLargeMutableCaptureObservation> retired = [];
    public PhysicsLargeMutableCapture(ForwardShaderPaths paths, string build) { shaderPaths = paths; presentation = new(build); }
    public LargeMutableDisplayToken? AcceptedToken => presentation.AcceptedToken;
    public LargeMutableProjectionKind? LastCommittedProjection => presentation.LastCommittedProjection;
    public PhysicsLargeMutableCaptureObservation[] Observations => retired.ToArray();
    public VulkanDeviceInfo DeviceInfo => accepted?.DeviceInfo ?? lastDevice ?? throw new InvalidOperationException("LARGE_MUTABLE_RENDERER_NOT_READY");
    public IDevelopmentCaptureCandidate Prepare(IDevelopmentGame game, string canonical, long epoch)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (leased) throw new InvalidOperationException("LARGE_MUTABLE_CAPTURE_LEASE");
        var projection = presentation.Prepare((PhysicsLargeMutableGame)game, canonical, epoch);
        try
        {
            leased = true;
            return new Candidate(this, projection, accepted is null || assets != projection.OwnedFrame.Binding.AssetHash);
        }
        catch { leased = false; projection.Dispose(); throw; }
    }
    public ForwardNativeResources Resources()
    {
        var all = retired.Select(x => x.Resources).Concat(accepted is null ? [] : [accepted.Resources()]).ToArray();
        return new(all.Sum(r => r.Created), all.Sum(r => r.Destroyed), all.Sum(r => r.Live), all.Sum(r => r.AllocationBytes), peak,
            all.Sum(r => r.SubmittedSerial), all.Sum(r => r.CompletedSerial), all.Any(r => r.Poisoned), all.FirstOrDefault(r => r.Poisoned)?.PoisonReason);
    }
    private void Retire(ForwardRenderer renderer, int id, string hash, bool committed)
    { try { renderer.Dispose(); } finally { retired.Add(new(id, hash, committed, renderer.Resources())); } }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (accepted is { } renderer) try { Retire(renderer, generation, assets, true); } finally { accepted = null; }
    }
    private sealed class Candidate(PhysicsLargeMutableCapture owner, PhysicsLargeMutablePresentation.PreparedFrame projection, bool isolated) : IDevelopmentCaptureCandidate
    {
        private ForwardRenderer? renderer, previous;
        private int oldGeneration; private string oldAssets = "";
        private bool attempted, captured, committed, disposed;
        public bool Isolated => isolated;
        public byte[] Capture()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (attempted) throw new InvalidOperationException("LARGE_MUTABLE_CAPTURE_ONCE"); attempted = true;
            renderer = isolated ? new ForwardRenderer(owner.shaderPaths) : owner.accepted!;
            try { var pixels = renderer.CaptureDevelopment(projection.OwnedFrame); captured = true; return pixels.ColorRgba; }
            finally { owner.peak = Math.Max(owner.peak, renderer.Resources().PeakAllocationBytes + (isolated ? owner.accepted?.Resources().AllocationBytes ?? 0 : 0)); }
        }
        public void Commit()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!captured || committed) throw new InvalidOperationException("LARGE_MUTABLE_CAPTURE_COMMIT");
            projection.Commit();
            if (isolated)
            {
                previous = owner.accepted; oldGeneration = owner.generation; oldAssets = owner.assets;
                owner.accepted = renderer; owner.lastDevice = renderer!.DeviceInfo; owner.assets = projection.OwnedFrame.Binding.AssetHash; owner.generation++;
            }
            committed = true;
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            try
            {
                if (isolated && !committed && renderer is not null) owner.Retire(renderer, owner.generation + 1, projection.OwnedFrame.Binding.AssetHash, false);
                if (previous is not null) owner.Retire(previous, oldGeneration, oldAssets, true);
            }
            finally { owner.leased = false; projection.Dispose(); }
        }
    }
}

public sealed record PhysicsLargeMutableCaptureObservation(int Generation, string AssetHash, bool Accepted, ForwardNativeResources Resources);
