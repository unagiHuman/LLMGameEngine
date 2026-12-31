using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

public sealed partial class MeatSkin
{
    // The solver can move the same point several times in a substep. Only
    // contact geometry in rest space and the agreed side stay fixed.
    [StructLayout(LayoutKind.Sequential)]
    private struct Separation
    {
        public int Point, A, B, C;
        public Vector3 Share;
        public float Side, Minimum;
    }

    private Separation[] separations = [];
    private bool separationsDirty = true;
    private int separationKnit = -1;
    private Vector3[]? separationHome;
    private float[] minimumArea = [];

    [DllImport("__Internal", EntryPoint = "skin_apart")]
    private static extern unsafe void SkinApart(Vector3* positions, Vector3* previous, float* weights,
                                                Separation* ordered, int count, float thickness);

    private unsafe void ResolveContacts(float[] give, Vector3[] was, bool firstSubstep)
    {
        // Broad peeling alternates contact searches. Reuse the ordered
        // descriptors until Layers refreshes the shares and agreed sides.
        if (firstSubstep && (separationsDirty || separationKnit != knitted || separationHome != home))
        {
            if (sizeof(Separation) != 36 || sizeof(Vector3) != 12) throw new InvalidOperationException("Invalid skin_apart layout.");
            if (separations.Length < layers.Length) separations = new Separation[layers.Length + layers.Length / 4];
            var triangles = CollectionsMarshal.AsSpan(faces);
            // A face can occur in many point contacts. Its crushed-area
            // cutoff changes only with the rest pose or the triangulation.
            if (minimumArea.Length < triangles.Length) minimumArea = new float[triangles.Length];
            else if (separationKnit != knitted || separationHome != home) Array.Clear(minimumArea);
            for (int i = 0; i < layers.Length; ++i)
            {
                var (n, t, share, side) = layers[i];
                var (a, b, c) = triangles[t];
                ref float minimum = ref minimumArea[t];
                if (minimum == 0) minimum = .3f * Vector3.Cross(home[b] - home[a], home[c] - home[a]).Length();
                separations[i] = new() { Point = n, A = a, B = b, C = c, Share = share, Side = side, Minimum = minimum };
            }
            separationHome = home;
            separationKnit = knitted;
            separationsDirty = false;
        }
        fixed (Vector3* positions = CollectionsMarshal.AsSpan(x), previous = was)
        fixed (float* weights = give)
        fixed (Separation* ordered = separations)
            SkinApart(positions, previous, weights, ordered, layers.Length, Thick);
    }
}
