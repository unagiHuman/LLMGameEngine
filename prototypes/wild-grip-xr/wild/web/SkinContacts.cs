using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

public sealed partial class MeatSkin
{
    // See skin-contact.c for the matching layout. No managed object is handed to a worker.
    [StructLayout(LayoutKind.Sequential)]
    private struct LayerPlane
    {
        public Vector3 Center;
        public float RadiusSquared;
        public int A, B, C;
        public Vector3 Edge1, Edge2, Normal;
        public float Area, Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Contact
    {
        public int Point, Face;
        public float U, W, Far;
    }

    private void UpdatePlane(int t)
    {
        ref var p = ref layerPlanes[t];
        (p.A, p.B, p.C) = faces[t];
        var a = x[p.A]; var b = x[p.B]; var c = x[p.C];
        p.Edge1 = b - a; p.Edge2 = c - a;
        p.Normal = Vector3.Cross(p.Edge1, p.Edge2);
        p.Area = p.Normal.LengthSquared();
        p.Length = MathF.Sqrt(p.Area);
        // Tolerate barycentric coordinates down to -.05 (scale 1.15 around
        // the centroid). Bypass the bound on very thin triangles.
        p.Center = (a + b + c) / 3;
        float r2 = MathF.Max(Vector3.DistanceSquared(p.Center, a), MathF.Max(Vector3.DistanceSquared(p.Center, b), Vector3.DistanceSquared(p.Center, c)));
        p.RadiusSquared = p.Length < .01f * r2 ? float.PositiveInfinity : 1.35f * r2 + 1e-9f;
        layerStamp[t] = -1;
    }

    private int[] queries = [];
    private Contact[] contacts = [];

    [DllImport("__Internal", EntryPoint = "web_skin_contacts")]
    private static extern unsafe int Search(int points, int triangles, int entries, int active, int capacity,
        Vector3* positions, Vector3* prior, Vector3* restPositions, int* sheets, LayerPlane* planes,
        int* start, int* index, int* ids, Contact* result);
    [DllImport("__Internal", EntryPoint = "web_skin_ready")]
    private static extern int WorkerReady();

    private unsafe int ParallelContacts()
    {
        int count = x.Count;
        if (count < 192 || WorkerReady() == 0 || sizeof(LayerPlane) != 72 || sizeof(Contact) != 20) return -1;
        if (queries.Length < count) queries = new int[count];
        int q = 0;
        for (int n = 0; n < count; n++) if (stepKnown[n]) queries[q++] = n;
        if (q < 192) return -1; // Keep short searches local.
        if (contacts.Length < count * 4) contacts = new Contact[count * 4];
        for (int t = 0; t < faces.Count; ++t) if (layerStamp[t] == 0) UpdatePlane(t);
        fixed (Vector3* positions = CollectionsMarshal.AsSpan(x), prior = earlier, restPositions = home)
        fixed (int* sheets = sheet, start = starts, index = lying, ids = queries)
        fixed (LayerPlane* planes = layerPlanes)
        fixed (Contact* result = contacts)
            return Search(count, faces.Count, starts[Slots], q, contacts.Length, positions, prior, restPositions,
                          sheets, planes, start, index, ids, result);
    }
}
