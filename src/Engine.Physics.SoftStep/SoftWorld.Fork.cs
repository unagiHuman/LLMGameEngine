namespace Engine.Physics.SoftStep;

public sealed partial class SoftWorld
{
    /// <summary>
    /// An independent copy of the accepted state (bodies with sleep state, remembered contacts,
    /// tick, settings, planes). It continues exactly as this world would: the same Save bytes
    /// now and after every later Step. Contact diagnostics of the last tick are not copied.
    /// </summary>
    public SoftWorld Fork()
    {
        var w = new SoftWorld(settings);
        w.planes = planes;   // never changed after construction
        w.tick = tick;
        w.bodies.CopyFrom(bodies);
        w.bodies.ClearWorldSlot();
        w.contacts.CopyFrom(contacts);
        int n = bodies.Count;
        if (w.lookupIds.Length < n) { w.lookupIds = new uint[lookupIds.Length]; w.lookupIndex = new int[lookupIndex.Length]; }
        Array.Copy(lookupIds, w.lookupIds, n);
        Array.Copy(lookupIndex, w.lookupIndex, n);
        w.EnsureOrderCapacity(n);
        Array.Copy(order, w.order, n);
        w.LastStatistics = LastStatistics;
        w.SimdMode = SimdMode;
        return w;
    }
}
