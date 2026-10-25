namespace Engine.Rendering.PipelineProbe;

// Scalars only. Owner-call includes queued GPU work and private validation; it is
// separate from the backend's preparation/validation/commit measurements.
internal sealed class LiveMainSwitchTiming
{
    public double ActiveFrameMilliseconds { get; set; }
    public double ClassificationMilliseconds { get; set; }
    public double GpuOwnerCallMilliseconds { get; set; }
    public double AcceptanceMilliseconds { get; set; }
    public double PresentationDrainMilliseconds { get; set; }
}
