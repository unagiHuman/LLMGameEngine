using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Physics.Lab;

internal sealed partial class LabView
{
    private static ForwardMesh ConvexMesh(RigidConvexHull hull)
    {
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        foreach (var triangle in hull.Triangles)
        {
            var a=V(triangle.A); var b=V(triangle.B); var c=V(triangle.C);
            var normal=Vector3.Normalize(Vector3.Cross(b-a,c-a)); uint first=(uint)vertices.Count;
            vertices.AddRange([new(a,normal,new(0,0)),new(b,normal,new(1,0)),new(c,normal,new(0,1))]);
            indices.AddRange([first,first+1,first+2]);
        }
        var ownedVertices=vertices.ToArray(); var ownedIndices=indices.ToArray();
        var bytes=MemoryMarshal.AsBytes(ownedVertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(ownedIndices.AsSpan()).ToArray()).ToArray();
        var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
        return new("physics-lab/convex/"+hash,ownedVertices,ownedIndices,hash,"physics-convex-canonical-faces-v29");
    }
}

internal static partial class Program
{
    private static void VerifyConvexLab(string build)
    {
        var owner=new LabSession(LabScenario.ConvexHull);
        var before=owner.Save(); owner.QueueImpulse(1);
        var pending=owner.Save(); var loaded=new LabSession(LabScenario.ConvexHull); loaded.Load(pending);
        Check("convex-lab-pending-save",loaded.Save().AsSpan().SequenceEqual(pending),"Hull and pending raw impulse round-trip.");
        for(int i=0;i<16;i++){owner.Step();loaded.Step();}
        Check("convex-lab-step-resume",loaded.Save().AsSpan().SequenceEqual(owner.Save()),"Same pending impulse and 16 Tick reproduce full State.");
        var complete=owner.StateBytes; owner.Replay();
        Check("convex-lab-replay",owner.StateBytes.AsSpan().SequenceEqual(complete),"Ordinary Lab tape reproduces the cooked Hull State.");
        var frame=new LabView(build,"convex-lab-check").Initial(owner);
        Check("convex-lab-true-face-mesh",frame.Scene.Meshes.Any(m=>m.Id.StartsWith("physics-lab/convex/",StringComparison.Ordinal))
            &&frame.Scene.Instances.Any(i=>frame.Scene.Meshes[i.MeshIndex].Id.StartsWith("physics-lab/convex/",StringComparison.Ordinal)),"Cooked triangles, rather than a bounding box, are drawable.");
        loaded.Load(before); Check("convex-lab-load-initial",loaded.Tick==0&&loaded.World.Bodies[0].Geometry!.Hull is not null,"Initial load retains owned geometry.");
    }
}

internal sealed unsafe partial class LabWindow
{
    internal LabWindowObservation SmokeConvexHull()
    {
        if(session.Scenario!=LabScenario.ConvexHull)throw new InvalidOperationException("LAB_CONVEX_SCENARIO");
        Pump(); Click(ImpulseId); Click(SaveId); var pending=session.Save();
        for(int i=0;i<4;i++)Click(StepId); Click(LoadId);
        if(!session.Save().AsSpan().SequenceEqual(pending))throw new InvalidOperationException("LAB_CONVEX_PENDING_RESTORE");
        for(int i=0;i<16;i++)Click(StepId);
        var current=session.StateBytes; Click(ReplayId);
        if(!session.StateBytes.AsSpan().SequenceEqual(current))throw new InvalidOperationException("LAB_CONVEX_REPLAY");
        Capture("convex-hull-window.png"); Capture("gpu-final.png");
        NativeLab.Send(window,0x10,0,0); Pump(); Dispose(); return Observation();
    }
}
