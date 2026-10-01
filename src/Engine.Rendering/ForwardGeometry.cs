using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace Engine.Rendering;

public static class ForwardGeometry
{
    private static ForwardMesh Mesh(string id,ForwardVertex[] vertices,uint[] indices,[CallerMemberName]string source="")
    {byte[] a=MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray(),b=MemoryMarshal.AsBytes(indices.AsSpan()).ToArray();return new(id,vertices,indices,Convert.ToHexStringLower(SHA256.HashData(a.Concat(b).ToArray())),"ForwardGeometry."+source);}
    public static ForwardMesh Quad(string id="quad",float z=.25f)=>Mesh(id,[new(new(-.5f,-.5f,z),Vector3.UnitZ,new(0,0)),new(new(.5f,-.5f,z),Vector3.UnitZ,new(1,0)),new(new(.5f,.5f,z),Vector3.UnitZ,new(1,1)),new(new(-.5f,.5f,z),Vector3.UnitZ,new(0,1))],[0,1,2,0,2,3]);
    public static ForwardMesh Ground(string id="ground")=>Mesh(id,[new(new(-3,0,-3),Vector3.UnitY,new(0,0)),new(new(3,0,-3),Vector3.UnitY,new(1,0)),new(new(3,0,3),Vector3.UnitY,new(1,1)),new(new(-3,0,3),Vector3.UnitY,new(0,1))],[0,1,2,0,2,3]);
    public static ForwardMesh Cube(string id="cube")
    {
        var v=new List<ForwardVertex>();var indices=new List<uint>();
        foreach(Vector3 normal in new[]{Vector3.UnitX,-Vector3.UnitX,Vector3.UnitY,-Vector3.UnitY,Vector3.UnitZ,-Vector3.UnitZ})
        {
            Vector3 u=MathF.Abs(normal.Y)>.5f?Vector3.UnitX:Vector3.UnitY;Vector3 w=Vector3.Cross(normal,u);uint first=(uint)v.Count;
            v.Add(new(normal-u-w,normal,new(0,0)));v.Add(new(normal+u-w,normal,new(1,0)));v.Add(new(normal+u+w,normal,new(1,1)));v.Add(new(normal-u+w,normal,new(0,1)));indices.AddRange([first,first+1,first+2,first,first+2,first+3]);
        }
        return Mesh(id,v.ToArray(),indices.ToArray());
    }
    public static ForwardMesh Sphere(string id="sphere")
    {
        const int rows=8,columns=16;var v=new List<ForwardVertex>();var indices=new List<uint>();
        for(int row=0;row<=rows;row++)for(int column=0;column<=columns;column++)
        {float phi=MathF.PI*row/rows,theta=2*MathF.PI*column/columns;var n=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));v.Add(new(n,n,new((float)column/columns,(float)row/rows)));}
        for(uint row=0;row<rows;row++)for(uint column=0;column<columns;column++){uint a=row*(columns+1)+column,b=a+(columns+1);indices.AddRange([a,b,a+1,a+1,b,b+1]);}
        return Mesh(id,v.ToArray(),indices.ToArray());
    }
}
