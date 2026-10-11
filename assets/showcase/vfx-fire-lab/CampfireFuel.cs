using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Samples.VfxFire;

public static class CampfireFuel
{
    internal static ForwardMesh Mesh(string id,List<ForwardVertex> vertices,List<uint> indices)
    {
        var v=vertices.ToArray();var ix=indices.ToArray();
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(v.AsSpan()));hash.AppendData(MemoryMarshal.AsBytes(ix.AsSpan()));
        return new(id,v,ix,Convert.ToHexStringLower(hash.GetHashAndReset()),"CampfireFuel");
    }
    public static ForwardMesh Log()
    {
        const int sides=16,rows=9;var v=new List<ForwardVertex>();var ix=new List<uint>();
        for(int row=0;row<=rows;row++)for(int side=0;side<=sides;side++)
        {
            float length=(float)row/rows,angle=2*MathF.PI*side/sides;
            var normal=new Vector3(0,MathF.Cos(angle),MathF.Sin(angle));
            // Long, irregular bark furrows remain visible in silhouette; the top tapers toward the fire.
            float furrow=MathF.Pow(.5f+.5f*MathF.Sin(angle*7+.22f*MathF.Sin(length*12)),6);
            float radius=(1-.16f*length)*(.95f+.065f*MathF.Sin(angle*3+.6f)
                +.035f*MathF.Sin(angle*5+length*8)-.10f*furrow);
            float bend=.035f*MathF.Sin(length*MathF.PI);
            v.Add(new(new Vector3(length*2-1,normal.Y*radius+bend,normal.Z*radius),normal,new((float)side/sides,length)));
        }
        for(uint row=0;row<rows;row++)for(uint side=0;side<sides;side++)
        {uint a=row*(sides+1)+side,b=a+sides+1;ix.AddRange([a,a+1,b,a+1,b+1,b]);}
        for(int end=0;end<2;end++)
        {
            uint center=(uint)v.Count;float x=end==0?-1:1;var normal=end==0?-Vector3.UnitX:Vector3.UnitX;
            v.Add(new(new Vector3(x,0,0),normal,new(.5f)));
            for(int side=0;side<sides;side++)
            {var p=v[(end==0?0:rows*(sides+1))+side].Position;v.Add(new(p,normal,new(.5f+p.Y*.5f,.5f+p.Z*.5f)));}
            for(uint side=0;side<sides;side++)
            {uint a=center+1+side,b=center+1+(side+1)%sides;ix.AddRange(end==0?[center,b,a]:[center,a,b]);}
        }
        return Mesh("camp-log",v,ix);
    }
    public static ForwardMesh Coal()
        => Lump("camp-coal",5,10,.14f);

    public static ForwardMesh Stone()
        => Lump("camp-stone",6,12,.20f);

    private static ForwardMesh Lump(string id,int rows,int sides,float unevenness)
    {
        var v=new List<ForwardVertex>();var ix=new List<uint>();
        for(int row=0;row<=rows;row++)for(int side=0;side<=sides;side++)
        {
            float phi=MathF.PI*row/rows,theta=2*MathF.PI*side/sides;
            var normal=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));
            float irregular=1+unevenness*(.57f*MathF.Sin(theta*3+phi*2+.7f)
                +.29f*MathF.Sin(theta*5-phi*3)+.14f*MathF.Cos(theta*7+phi*5));
            v.Add(new(normal*irregular,normal,new((float)side/sides,(float)row/rows)));
        }
        for(uint row=0;row<rows;row++)for(uint side=0;side<sides;side++)
        {uint a=row*(uint)(sides+1)+side,b=a+(uint)sides+1;ix.AddRange([a,a+1,b,a+1,b+1,b]);}
        return Mesh(id,v,ix);
    }

    /// <summary>A small flared trunk; the roots are part of its silhouette rather than separate boxes.</summary>
    public static ForwardMesh Trunk()
    {
        const int rows=7,sides=14;var v=new List<ForwardVertex>();var ix=new List<uint>();
        for(int row=0;row<=rows;row++)for(int side=0;side<=sides;side++)
        {
            float height=(float)row/rows,angle=2*MathF.PI*side/sides;
            float roots=(.25f+.75f*MathF.Pow(.5f+.5f*MathF.Sin(angle*5+.6f),4))*MathF.Exp(-height*21);
            float radius=(1-.19f*height+roots)*(.96f+.035f*MathF.Sin(angle*7+height*2));
            var normal=new Vector3(MathF.Cos(angle),.025f,MathF.Sin(angle));
            v.Add(new(new(radius*MathF.Cos(angle)+height*height*.18f,height,radius*MathF.Sin(angle)),
                Vector3.Normalize(normal),new((float)side/sides,height)));
        }
        for(uint row=0;row<rows;row++)for(uint side=0;side<sides;side++)
        {uint a=row*(sides+1)+side,b=a+sides+1;ix.AddRange([a,b,a+1,a+1,b,b+1]);}
        return Mesh("camp-tree-trunk",v,ix);
    }
}
