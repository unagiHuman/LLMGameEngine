using System.Diagnostics;

namespace Engine.Physics;

// Optional host-time diagnostics only; never part of simulation authority.
internal sealed class RigidNarrowTimingScope : IDisposable
{
    [ThreadStatic] private static RigidNarrowTimingScope? _current;
    internal static RigidNarrowTimingScope? Current => _current;
    private readonly RigidNarrowTimingScope? _previous;
    private long _boxTicks, _capsuleTicks, _sphereTicks, _planeTicks, _boundsTicks;
    private bool _disposed;

    internal double BoxMilliseconds => Milliseconds(_boxTicks);
    internal double CapsuleMilliseconds => Milliseconds(_capsuleTicks);
    internal double SphereMilliseconds => Milliseconds(_sphereTicks);
    internal double PlaneMilliseconds => Milliseconds(_planeTicks);
    internal double BoundsMilliseconds => Milliseconds(_boundsTicks);
    internal long BoxCalls { get; private set; }
    internal long CapsuleCalls { get; private set; }
    internal long SphereCalls { get; private set; }
    internal long PlaneCalls { get; private set; }
    internal long BoundsCalls { get; private set; }

    private RigidNarrowTimingScope()
    {
        _previous = _current;
        _current = this;
    }

    internal static RigidNarrowTimingScope Begin() => new();
    private static double Milliseconds(long ticks) => ticks * (1000d / Stopwatch.Frequency);
    internal void RecordBox(long started) { _boxTicks += Stopwatch.GetTimestamp() - started; BoxCalls++; }
    internal void RecordCapsule(long started) { _capsuleTicks += Stopwatch.GetTimestamp() - started; CapsuleCalls++; }
    internal void RecordSphere(long started) { _sphereTicks += Stopwatch.GetTimestamp() - started; SphereCalls++; }
    internal void RecordPlane(long started) { _planeTicks += Stopwatch.GetTimestamp() - started; PlaneCalls++; }
    internal void RecordBounds(long started) { _boundsTicks += Stopwatch.GetTimestamp() - started; BoundsCalls++; }

    public void Dispose()
    {
        if (_disposed) return;
        _current = _previous;
        _disposed = true;
    }
}
