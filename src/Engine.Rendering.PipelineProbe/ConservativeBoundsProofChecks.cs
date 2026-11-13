using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ConservativeBoundsProofChecks()
    {
        var source=Input(new string('a',64));var mesh=ForwardGeometry.Cube("bounds-proof");
        ConservativeMeshProof.Attach(mesh,null);
        static string Outcome(Action action){try{action();return "accepted";}catch(RenderContractException error){return error.Code;}}
        static bool Proves(ForwardMesh m,Matrix4x4 world,ForwardCamera camera)
        {
            if(RenderInstanceDiagnostics.TransformReason(world,out var inverse) is not null)return false;
            return ConservativeMeshProof.Proves(m,world,camera,world*camera.ViewProjection,
                world*camera.LightViewProjection,Matrix4x4.Transpose(inverse));
        }
        var random=new Random(0x513a);int passed=0,fallback=0;string? violation=null;
        for(int i=0;i<2400;i++)
        {
            int exp=random.Next(-5,110);float scale=MathF.ScaleB(1f,exp);
            var world=Matrix4x4.CreateTranslation((float)(random.NextDouble()*2-1)*MathF.Min(scale,1e19f),
                (float)(random.NextDouble()*2-1)*MathF.Min(scale,1e19f),(float)(random.NextDouble()*2-1)*MathF.Min(scale,1e19f));
            var projection=Matrix4x4.Identity;projection.M11=scale;projection.M22=scale;projection.M33=scale;
            var camera=ForwardCamera.Patch with{ViewProjection=projection,Eye=new((float)(random.NextDouble()*100),2,3),Orthographic=(i%2)==0};
            var instance=source.Scene.Instances[0] with{World=world};
            var input=source with{Scene=source.Scene with{Meshes=[mesh],Instances=[instance],Camera=camera}};
            if(Proves(mesh,world,camera))
            {
                passed++;
                string result=Outcome(()=>ForwardFrameValidation.Validate(input));
                if(result!="accepted"){violation=$"case={i}; code={result}; exp={exp}";break;}
            }
            else fallback++;
        }
        Check("bounds-no-false-accept",violation is null&&passed>100&&fallback>100,
            "2,400 deterministic finite extreme cases: every proven instance must pass the original complete public validator; "+(violation??$"proved={passed}, fallback={fallback}"));
        var baseCamera=ForwardCamera.Patch;var identity=Matrix4x4.Identity;
        Check("bounds-valid-inside",Proves(mesh,identity,baseCamera),"Ordinary validated private bounds and identity World prove safe.");
        float threshold=float.MaxValue/64f;var below=Matrix4x4.Identity;below.M11=MathF.BitDecrement(threshold);
        var above=Matrix4x4.Identity;above.M11=MathF.BitIncrement(threshold);
        var belowCamera=baseCamera with{ViewProjection=below};var aboveCamera=baseCamera with{ViewProjection=above};
        var boundaryScene=source.Scene with{Meshes=[mesh],Instances=[source.Scene.Instances[0] with{World=identity}]};
        Check("bounds-threshold-neighbors",Proves(mesh,identity,belowCamera)&&!Proves(mesh,identity,aboveCamera)
            &&Outcome(()=>ForwardFrameValidation.Validate(source with{Scene=boundaryScene with{Camera=belowCamera}}))=="accepted"
            &&Outcome(()=>ForwardFrameValidation.Validate(source with{Scene=boundaryScene with{Camera=aboveCamera}}))=="accepted",
            "Vertices on both AABB extrema around the float headroom boundary either prove safe or fall back without rejecting valid input.");
        var rotated=Matrix4x4.CreateRotationY(.4f);
        Check("bounds-normal-rotation",Proves(mesh,rotated,baseCamera),"An ordinary rotation has a conservative transformed-normal bound.");
        foreach(var world in new[]{Matrix4x4.CreateScale(2),Matrix4x4.CreateScale(.25f,2,8)*Matrix4x4.CreateRotationY(.37f),
            Matrix4x4.CreateScale(1,1,9999),Matrix4x4.CreateScale(1,1,10001),Matrix4x4.CreateScale(1,1,1e-30f),
            Matrix4x4.CreateScale(float.NaN,1,1),Matrix4x4.CreateScale(float.PositiveInfinity,1,1)})
        {
            var check=source with{Scene=source.Scene with{Meshes=[mesh],Instances=[source.Scene.Instances[0] with{World=world}],Camera=baseCamera}};
            bool proved=Proves(mesh,world,baseCamera);string original=Outcome(()=>ForwardFrameValidation.Validate(check));
            string optimized=Outcome(()=>ForwardFrameValidation.ValidateOwnedWithBounds(check,_=>false,null,
                (instance,clip,lightClip,normal)=>ConservativeMeshProof.Proves(mesh,instance.World,baseCamera,clip,lightClip,normal)));
            Check("bounds-normal-transform-"+world.M11+"-"+world.M33,(!proved||original=="accepted")&&optimized==original,
                "Rotation, nonuniform scale, threshold and invalid transforms match the original exact diagnostic: "+original);
        }
        int rotatedProved=0,rotatedFallback=0;string? rotatedViolation=null;
        for(int k=0;k<2400;k++)
        {
            float sx=MathF.Pow(2,random.Next(-40,40)),sy=MathF.Pow(2,random.Next(-40,40)),sz=MathF.Pow(2,random.Next(-40,40));
            var world=Matrix4x4.CreateScale(sx,sy,sz)*Matrix4x4.CreateFromYawPitchRoll((float)random.NextDouble()*6,(float)random.NextDouble()*6,(float)random.NextDouble()*6);
            var input=source with{Scene=source.Scene with{Meshes=[mesh],Instances=[source.Scene.Instances[0] with{World=world}],Camera=baseCamera}};
            if(Proves(mesh,world,baseCamera)){rotatedProved++;string outcome=Outcome(()=>ForwardFrameValidation.Validate(input));if(outcome!="accepted"){rotatedViolation=$"case={k} code={outcome}";break;}}
            else rotatedFallback++;
        }
        Check("bounds-rotated-no-false-accept",rotatedViolation is null&&rotatedProved>10&&rotatedFallback>10,
            "2,400 deterministic rotation and nonuniform-scale extremes: proven="+rotatedProved+", fallback="+rotatedFallback+" "+rotatedViolation);
        var extreme=Matrix4x4.Identity;extreme.M11=float.MaxValue;
        Check("bounds-extreme-fallback",!Proves(mesh,identity,baseCamera with{ViewProjection=extreme}),"A matrix at the upper float limit cannot be proven.");
        var nan=Matrix4x4.Identity;nan.M11=float.NaN;
        var inf=Matrix4x4.Identity;inf.M11=float.PositiveInfinity;
        Check("bounds-nan-inf-fallback",!Proves(mesh,identity,baseCamera with{ViewProjection=nan})&&!Proves(mesh,identity,baseCamera with{ViewProjection=inf}),"Non-finite matrices cannot receive a bound proof.");
        foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity})
        {
            var invalid=ForwardGeometry.Cube("invalid");var vertex=invalid.Vertices[0];vertex.Position.X=bad;invalid.Vertices[0]=vertex;
            var expected=Outcome(()=>invalid.Validate());var actual=Outcome(()=>new RenderSceneBuilder().AddMesh(invalid));
            Check("bounds-invalid-mesh-"+BitConverter.SingleToInt32Bits(bad),expected=="MESH_NONFINITE"&&actual==expected,"Registration rejects non-finite source vertices with the same code.");
            var invalidNormal=ForwardGeometry.Cube("invalid-normal");var nv=invalidNormal.Vertices[0];nv.Normal.Y=bad;invalidNormal.Vertices[0]=nv;
            expected=Outcome(()=>invalidNormal.Validate());actual=Outcome(()=>new RenderSceneBuilder().AddMesh(invalidNormal));
            Check("bounds-invalid-normal-"+BitConverter.SingleToInt32Bits(bad),expected=="MESH_NONFINITE"&&actual==expected,"Non-finite normals retain their original rejection code.");
        }
        var hugeMesh=ForwardGeometry.Cube("extreme");for(int i=0;i<hugeMesh.Vertices.Length;i++)hugeMesh.Vertices[i].Position*=2e20f;
        ConservativeMeshProof.Attach(hugeMesh,null);var perspective=baseCamera with{Orthographic=false};
        var hugeInput=source with{Scene=source.Scene with{Meshes=[hugeMesh],Instances=[source.Scene.Instances[0] with{World=identity}],Camera=perspective}};
        Check("bounds-overflow-rejected",!Proves(hugeMesh,identity,perspective)&&Outcome(()=>ForwardFrameValidation.Validate(hugeInput))=="INSTANCE_NONFINITE",
            "Unproven huge finite positions take the original loop and preserve INSTANCE_NONFINITE.");
    }
}
