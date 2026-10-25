namespace Engine.Rendering;

/// <summary>Population v5 opt-in world regions. Integer millimetres and max-axis rise
/// keep placement independent of camera/window, with the same thresholds in the Surface.</summary>
public static class RenderGrassRegion
{
    public static int DrynessPermille(int xMm,int yMm,int risePermille)=>Math.Max(
        Math.Clamp(xMm-32000,0,46000)*1000/46000,Math.Max(
        Math.Clamp(yMm-10000,0,12000)*1000/12000,
        Math.Clamp(risePermille-250,0,350)*1000/350));

    public static int DrynessPermille(TerrainHeightfield t,int x,int z)
    {
        int s=t.SpacingMm,ix=Math.Min((x-t.OriginXmm)/s,t.Width-2),iz=Math.Min((z-t.OriginZmm)/s,t.Depth-2);
        int tx=x-t.OriginXmm-ix*s,tz=z-t.OriginZmm-iz*s;
        int a=t.Knot(ix,iz),b=t.Knot(ix+1,iz),c=t.Knot(ix,iz+1),d=t.Knot(ix+1,iz+1);
        int dx=tx+tz<=s?b-a:d-c,dz=tx+tz<=s?c-a:d-b;
        return DrynessPermille(x,t.HeightMm(x,z),Math.Max(Math.Abs(dx),Math.Abs(dz))*1000/s);
    }

    // Clamp before multiplication: all products fit the existing portable signed32 envelope.
    public static string Expression(string x,string y,string rise)=>
        $"max(clamp(({x})-32000,0,46000)*1000/46000,max(clamp(({y})-10000,0,12000)*1000/12000,clamp(({rise})-250,0,350)*1000/350))";
    // Surface native expressions intentionally expose float32 only. Same region thresholds;
    // placement keeps the exact integer division, Surface interpolates continuously between them.
    public static string SurfaceExpression=>Expression("p.x*1000","p.y*1000","max(abs(n.x),abs(n.z))*1000/max(n.y,0.0001)")+"/1000";
}
