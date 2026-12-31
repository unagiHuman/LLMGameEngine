using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

public sealed partial class MeatHeat
{
    // The worker never has a pointer into the game. The two compact blocks
    // below are copied only at submit/commit. Topology is cached until Ease
    // rebuilds it (cut, active set change, change of cooking method).
    private static int nextGraph, HeatBatches, Offloaded, Local, Rejected, MaxGrains;
    private static float HeatSeconds;
    private int heatGraph, submittedVersion;
    private float[] thermal = [], material = [];
    private byte[] heatNeighbours = [];

    [DllImport("__Internal", EntryPoint = "web_heat_ready")]
    private static extern int Ready();
    [DllImport("__Internal", EntryPoint = "web_heat_start")]
    private static extern unsafe int Submit(int graph, int count, int sy, int sz, int fine,
        int* grains, byte* mask, float* properties, float* input);
    [DllImport("__Internal", EntryPoint = "web_heat_finish")]
    private static extern unsafe int Receive(int job, int count, float* result);
    [DllImport("__Internal", EntryPoint = "web_xr_stats")]
    private static extern void Report(int steps, int points, int links, int active,
        int batches, float seconds, int jobs, int local, int rejected, int maxGrains);

    internal static void ReportXR() => Report((int)MeatSkin.CoarseSteps, (int)MeatSkin.CoarsePoints,
        (int)MeatSkin.CoarseLinks, (int)MeatSkin.CoarseActive,
        HeatBatches, HeatSeconds, Offloaded, Local, Rejected, MaxGrains);

    private unsafe int StartDiffusion(float dt, int fine)
    {
        int n = active.Length;
        MaxGrains = Math.Max(n, MaxGrains);
        if (n < 128 || soft.Version != seenVersion || Ready() == 0) return 0;
        if (thermal.Length < 2*n) { thermal = new float[2*n]; material = new float[2*n]; heatNeighbours = new byte[n]; }
        if (heatGraph == 0)
        {
            float h = (float)volume.H, spread = Conductivity / HeatPerVolume / (h*h);
            for (int k = 0; k < n; k++)
            {
                int i = active[k];
                heatNeighbours[k] = (byte)(near[k] | (((near[k] & 64) != 0 && volume.IsBone(i)) ? 128 : 0));
                material[k] = spread * Eased(i);
                material[k+n] = filled[i];
            }
            heatGraph = ++nextGraph;
        }
        for (int k = 0; k < n; k++)
        {
            int i = active[k];
            thermal[k] = Temperature[i];
            thermal[k+n] = dt * Slow(i);
        }
        submittedVersion = soft.Version;
        fixed (int* a = active)
        fixed (byte* b = heatNeighbours)
        fixed (float* c = material, d = thermal)
            return Submit(heatGraph,n,volume.Step(1),volume.Step(2),fine,a,b,c,d);
    }

    private unsafe bool FinishDiffusion(int job, int fine)
    {
        int n = active.Length;
        fixed (float* p = thermal)
        {
            if (job == 0 || submittedVersion != soft.Version || Receive(job,n,p) == 0)
            {
                if (job != 0) Rejected++;
                Local++;
                return false;
            }
        }
        // Skins reads the penultimate temperatures and adds to the final
        // diffusion result. The original Inside calls Keep between substeps.
        for (int k = 0; k < n; k++)
        {
            int i = active[k];
            if (fine > 1) Temperature[i] = thermal[k];
            next[i] = thermal[n+k];
        }
        Offloaded++;
        return true;
    }
}
