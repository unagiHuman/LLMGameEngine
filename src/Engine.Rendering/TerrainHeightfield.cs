using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Owned, portable millimetre height knots. Mesh and ground queries use the h10-h01 diagonal.</summary>
public sealed class TerrainHeightfield
{
    public const int MaximumResolution=129;
    private readonly int[] heights;
    public int Width {get;} public int Depth {get;}
    public int OriginXmm {get;} public int OriginZmm {get;} public int SpacingMm {get;}
    public int EndXmm=>checked(OriginXmm+(Width-1)*SpacingMm);
    public int EndZmm=>checked(OriginZmm+(Depth-1)*SpacingMm);
    public string Sha256 {get;}
    public TerrainHeightfield(int width,int depth,int originXmm,int originZmm,int spacingMm,IReadOnlyList<int> heightMillimetres)
    {
        ArgumentNullException.ThrowIfNull(heightMillimetres);
        if(width is <2 or >MaximumResolution||depth is <2 or >MaximumResolution||spacingMm is <100 or >10000
            ||Math.Abs((long)originXmm)>1_000_000||Math.Abs((long)originZmm)>1_000_000||heightMillimetres.Count!=width*depth)
            throw new RenderContractException("TERRAIN_DOMAIN");
        var owned=heightMillimetres.ToArray();if(owned.Any(h=>Math.Abs((long)h)>100_000))throw new RenderContractException("TERRAIN_HEIGHT");
        Width=width;Depth=depth;OriginXmm=originXmm;OriginZmm=originZmm;SpacingMm=spacingMm;heights=owned;
        Sha256=Convert.ToHexStringLower(SHA256.HashData(Save()));
    }
    public int Knot(int x,int z){if(x<0||z<0||x>=Width||z>=Depth)throw new RenderContractException("TERRAIN_KNOT");return heights[z*Width+x];}
    public bool Contains(int x,int z,int inset=0)=>inset>=0&&x>=(long)OriginXmm+inset&&x<=(long)EndXmm-inset&&z>=(long)OriginZmm+inset&&z<=(long)EndZmm-inset;
    private (int A,int Dx,int Dz,int Tx,int Tz) Plane(int x,int z)
    {
        if(!Contains(x,z))throw new RenderContractException("TERRAIN_OUTSIDE");
        int ix=Math.Min((x-OriginXmm)/SpacingMm,Width-2),iz=Math.Min((z-OriginZmm)/SpacingMm,Depth-2);
        int tx=x-OriginXmm-ix*SpacingMm,tz=z-OriginZmm-iz*SpacingMm;
        int a=Knot(ix,iz),b=Knot(ix+1,iz),c=Knot(ix,iz+1),d=Knot(ix+1,iz+1);
        return tx+tz<=SpacingMm?(a,b-a,c-a,tx,tz):(b+c-d,d-c,d-b,tx,tz);
    }
    /// <summary>Floor towards -infinity; error below 1mm against the rendered triangle plane.</summary>
    public int HeightMm(int x,int z)
    {var p=Plane(x,z);long n=(long)p.A*SpacingMm+(long)p.Dx*p.Tx+(long)p.Dz*p.Tz;return checked((int)(n>=0?n/SpacingMm:-((-n+SpacingMm-1)/SpacingMm)));}
    public Vector3 Normal(int x,int z){var p=Plane(x,z);return Vector3.Normalize(new(-p.Dx,SpacingMm,-p.Dz));}
    public bool Walkable(int x,int z,int maximumRisePermille=650)
    {
        if(maximumRisePermille is <0 or >1000)throw new RenderContractException("TERRAIN_SLOPE");
        var p=Plane(x,z);return ((long)p.Dx*p.Dx+(long)p.Dz*p.Dz)*1_000_000L<=(long)SpacingMm*SpacingMm*maximumRisePermille*maximumRisePermille;
    }
    /// <summary>Exact rational partition by grid and cell-diagonal crossings; no narrow steep triangle is skipped.</summary>
    public bool WalkableSegment(int x,int z,int dx,int dz)
    {
        if(Math.Abs((long)dx)>1000||Math.Abs((long)dz)>1000)throw new RenderContractException("TERRAIN_WALK_DISTANCE");
        if(!Contains(x,z)||!Contains(x+dx,z+dz))return false;
        var cuts=new List<(long N,long D)>{(0,1),(1,1)};
        void Cut(int a,int delta){if(delta==0)return;int lo=Math.Min(a,a+delta),hi=Math.Max(a,a+delta);for(int knot=(lo/SpacingMm)*SpacingMm;knot<=hi;knot+=SpacingMm){long n=knot-(long)a,d=delta;if(d<0){n=-n;d=-d;}if(n>0&&n<d)cuts.Add((n,d));}}
        Cut(x-OriginXmm,dx);Cut(z-OriginZmm,dz);Cut(x-OriginXmm+z-OriginZmm,dx+dz);
        cuts.Sort((a,b)=>(a.N*b.D).CompareTo(b.N*a.D));
        for(int i=1;i<cuts.Count;i++){
            var a=cuts[i-1];var b=cuts[i];if(a.N*b.D==b.N*a.D)continue;
            long numerator=a.N*b.D+b.N*a.D,denominator=2*a.D*b.D;
            long rx=(long)(x-OriginXmm)*denominator+dx*numerator,rz=(long)(z-OriginZmm)*denominator+dz*numerator;
            int ix=Math.Min((int)(rx/(denominator*SpacingMm)),Width-2),iz=Math.Min((int)(rz/(denominator*SpacingMm)),Depth-2);
            long tx=rx-(long)ix*SpacingMm*denominator,tz=rz-(long)iz*SpacingMm*denominator;
            int h00=Knot(ix,iz),h10=Knot(ix+1,iz),h01=Knot(ix,iz+1),h11=Knot(ix+1,iz+1);
            bool first=tx+tz<=SpacingMm*denominator;long gx=first?h10-h00:h11-h01,gz=first?h01-h00:h11-h10;
            if((gx*gx+gz*gz)*1_000_000L>(long)SpacingMm*SpacingMm*650*650)return false;
        }
        return Walkable(x,z)&&Walkable(x+dx,z+dz);
    }
    public byte[] Save()
    {
        byte[] b=new byte[32+heights.Length*4];"THF1"u8.CopyTo(b);int[] header=[Width,Depth,OriginXmm,OriginZmm,SpacingMm,0,0];
        for(int i=0;i<header.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4+i*4),header[i]);
        for(int i=0;i<heights.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(32+i*4),heights[i]);return b;
    }
    public static TerrainHeightfield Load(ReadOnlySpan<byte> b)
    {
        if(b.Length<48||b.Length>32+MaximumResolution*MaximumResolution*4||!b[..4].SequenceEqual("THF1"u8))throw new RenderContractException("TERRAIN_SAVE");
        // A bounded owned copy also permits NativeAOT-safe header decoding without capturing a ref span.
        byte[] bCopy=b.ToArray();int I(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(bCopy.AsSpan(offset));int w=I(4),d=I(8);
        if(w is <2 or >MaximumResolution||d is <2 or >MaximumResolution||b.Length!=32+w*d*4||I(24)!=0||I(28)!=0)throw new RenderContractException("TERRAIN_SAVE");
        int[] h=new int[w*d];for(int i=0;i<h.Length;i++)h[i]=I(32+i*4);return new(w,d,I(12),I(16),I(20),h);
    }
}

/// <summary>Ground-constrained walking on one static single-valued heightfield, not a general capsule world.
/// Sweeps partition every crossed cell/diagonal, reject steep support or the radius-inset boundary, and commit atomically.
/// No jumping, overhang, obstacle body or moving terrain support.</summary>
public sealed class TerrainGroundWalker
{
    public TerrainHeightfield Terrain {get;private set;}
    public int Xmm {get;private set;} public int Zmm {get;private set;}
    public int FootYmm=>Terrain.HeightMm(Xmm,Zmm);
    public const int BoundaryRadiusMm=300,EyeHeightMm=1700;
    public Vector3 Eye=>new(Xmm*.001f,(FootYmm+EyeHeightMm)*.001f,Zmm*.001f);
    public TerrainGroundWalker(TerrainHeightfield terrain,int x,int z){Terrain=terrain??throw new ArgumentNullException(nameof(terrain));Validate(terrain,x,z);Xmm=x;Zmm=z;}
    private static void Validate(TerrainHeightfield t,int x,int z)
    {if(!t.Contains(x,z,BoundaryRadiusMm)||!t.Walkable(x,z))throw new RenderContractException("TERRAIN_WALK_SUPPORT");}
    public bool Move(int dxMm,int dzMm)
    {
        if(Math.Abs((long)dxMm)>1000||Math.Abs((long)dzMm)>1000)throw new RenderContractException("TERRAIN_WALK_DISTANCE");
        if(!Terrain.Contains(Xmm+dxMm,Zmm+dzMm,BoundaryRadiusMm)||!Terrain.WalkableSegment(Xmm,Zmm,dxMm,dzMm))return false;
        Xmm+=dxMm;Zmm+=dzMm;return true;
    }
    public void Replace(TerrainHeightfield candidate){ArgumentNullException.ThrowIfNull(candidate);Validate(candidate,Xmm,Zmm);Terrain=candidate;}
    public byte[] Save(){byte[] b=new byte[76];"TGW1"u8.CopyTo(b);Convert.FromHexString(Terrain.Sha256).CopyTo(b,4);BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(36),Xmm);BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40),Zmm);SHA256.HashData(b.AsSpan(0,44)).CopyTo(b,44);return b;}
    public void Restore(ReadOnlySpan<byte> b){if(b.Length!=76||!b[..4].SequenceEqual("TGW1"u8)||!b.Slice(4,32).SequenceEqual(Convert.FromHexString(Terrain.Sha256))||!SHA256.HashData(b[..44]).AsSpan().SequenceEqual(b[44..]))throw new RenderContractException("TERRAIN_WALK_SAVE");int x=BinaryPrimitives.ReadInt32LittleEndian(b[36..]),z=BinaryPrimitives.ReadInt32LittleEndian(b[40..]);Validate(Terrain,x,z);Xmm=x;Zmm=z;}
}
