using Engine.Simulation.Fast;
using static GuineaHerd.Tuning;
using static Engine.Numerics.Deterministic.SoftMath;

namespace GuineaHerd;

sealed class PigSense(Pigs p, Grid grid, Home[] homes, int take) : IFastSystem
{
    // Nearby groups drift into the vacated space at different depths.
    static float[] Follow(Home[] homes,int take)
    {
        var inward=new float[homes.Length];
        float area=homes[int.Min(take,homes.Length)-1].D2;
        for(int i=0;i<homes.Length;i++)
        {
            var h=homes[i];
            float patch=Home.Patch(h.X*.31f,h.Z*.31f,817617);
            float fill=.44f+.54f*patch+.15f*Noise(i+3305);
            inward[i]=1-Sqrt(Max(.043f,1-fill*area/Max(.001f,h.D2)));
        }
        return inward;
    }

    readonly float[] inward=Follow(homes,take);

    public void Run(in FastChunk c)
    {
        var x = c.Read(p.X); var z = c.Read(p.Z); var slots = c.Read(p.Slot);
        var vx = c.Read(p.Vx); var vz = c.Read(p.Vz);
        var hx = c.Read(p.HomeX); var hz = c.Read(p.HomeZ); var phase = c.Read(p.Phase);
        var ax = c.Write(p.Ax); var az = c.Write(p.Az);
        var f = grid.Now;
        if (f.State == Mode.Burst || grid.AllAssigned) { ax.Clear(); az.Clear(); return; }
        float approach=f.State==Mode.Giant ? 1 : f.State==Mode.Gathering ? Min(1,f.Age/96f) : 0;
        approach*=approach*(3-2*approach);
        for (int k = 0; k < c.Count; k++)
        {
            int i = c.Start + k;
            if (grid.Slot(i,slots[i]) >= 0) { ax[k] = az[k] = 0; continue; }
            float px = x[i], pz = z[i];
            int cell = Grid.CellAt(px,pz), left = Neighbours;
            float sx = 0, sz = 0;
            for (int row = cell-Grid.Side; row <= cell+Grid.Side && left > 0; row += Grid.Side)
            for (int a = row-1; a <= row+1 && left > 0; a++)
            for (int link = grid.Heads[a]; link != 0 && left > 0; link = grid.Next[link-1])
            {
                int j = link-1;
                if (i == j) continue;
                float dx = px-x[j], dz = pz-z[j], d = dx*dx+dz*dz;
                if (d >= Separation*Separation || d == 0) continue;
                float push = (Separation / Sqrt(d) - 1) * Repulsion;
                sx += dx*push; sz += dz*push; left--;
            }
            // Advect the flock with its leader, spring back to open space after a disturbance.
            float sway = (.5f - Abs(phase[i]*2-1)) * Sway;
            float tx = f.ShiftX*Hz, tz = f.ShiftZ*Hz;
            float radius=1-approach*inward[i];
            ax[k] = sx + Drag*(tx-vx[i]) + Spring*(f.HomeX+radius*hx[i]-px-f.ShiftX) + tz*sway;
            az[k] = sz + Drag*(tz-vz[i]) + Spring*(f.HomeZ+radius*hz[i]-pz-f.ShiftZ) - tx*sway;
        }
    }
}
