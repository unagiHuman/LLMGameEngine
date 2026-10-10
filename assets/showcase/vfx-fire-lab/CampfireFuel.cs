using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Samples.VfxFire;

public static class CampfireFuel
{
    private static ForwardMesh Mesh(string id,List<ForwardVertex> vertices,List<uint> indices)
    {
        var v=vertices.ToArray();var ix=indices.ToArray();
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(v.AsSpan()));hash.AppendData(MemoryMarshal.AsBytes(ix.AsSpan()));
        return new(id,v,ix,Convert.ToHexStringLower(hash.GetHashAndReset()),"CampfireFuel");
    }
    public static ForwardMesh Log()
    {
        const int sides=12;var v=new List<ForwardVertex>();var ix=new List<uint>();
        for(int row=0;row<3;row++)for(int side=0;side<=sides;side++)
        {
            float angle=2*MathF.PI*side/sides;
            var normal=new Vector3(0,MathF.Cos(angle),MathF.Sin(angle));
            float radius=(row==1?1:row==0?.88f:.92f)*(.90f+.06f*MathF.Sin(3*angle+.6f)+.04f*MathF.Sin(7*angle-.3f));
            v.Add(new(new Vector3(row-1,normal.Y*radius,normal.Z*radius),normal,new(row*.5f,(float)side/sides)));
        }
        for(uint row=0;row<2;row++)for(uint side=0;side<sides;side++)
        {uint a=row*(sides+1)+side,b=a+sides+1;ix.AddRange([a,a+1,b,a+1,b+1,b]);}
        for(int end=0;end<2;end++)
        {
            uint center=(uint)v.Count;float x=end==0?-1:1;var normal=end==0?-Vector3.UnitX:Vector3.UnitX;
            v.Add(new(new Vector3(x,0,0),normal,new(.5f)));
            for(int side=0;side<sides;side++)
            {var p=v[(end==0?0:2*(sides+1))+side].Position;v.Add(new(p,normal,new(.5f+p.Y*.5f,.5f+p.Z*.5f)));}
            for(uint side=0;side<sides;side++)
            {uint a=center+1+side,b=center+1+(side+1)%sides;ix.AddRange(end==0?[center,b,a]:[center,a,b]);}
        }
        return Mesh("camp-log",v,ix);
    }
    public static ForwardMesh Coal()
    {
        const int rows=4,sides=8;var v=new List<ForwardVertex>();var ix=new List<uint>();
        for(int row=0;row<=rows;row++)for(int side=0;side<=sides;side++)
        {
            float phi=MathF.PI*row/rows,theta=2*MathF.PI*side/sides;
            var normal=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));
            v.Add(new(normal,normal,new((float)side/sides,(float)row/rows)));
        }
        for(uint row=0;row<rows;row++)for(uint side=0;side<sides;side++)
        {uint a=row*(sides+1)+side,b=a+sides+1;ix.AddRange([a,b,a+1,a+1,b,b+1]);}
        return Mesh("camp-coal",v,ix);
    }
}
