using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ProjectedReflectionCpu()
    {
        void Rejection(string name,Action action)
        {
            try{action();}
            catch(ShaderBuildException error){Check(name,true,error.Diagnostic.Code);return;}
            catch(RenderContractException error){Check(name,true,error.Code);return;}
            throw new RenderContractException("VERIFY_REJECTION_"+name);
        }
        ShaderProgram Build(int steps=32,int refinements=4,bool foreign=false)
        {
            var g=new ShaderGraphBuilder();var other=new ShaderGraphBuilder();
            var source=g.ColorBuffer("source");var depth=g.Depth2D("depth");var normal=g.Normal2D("normal");var roughness=g.Roughness2D("roughness");
            var hit=ScreenSpaceReflectionProjected.Trace(g,source,depth,normal,roughness,
                foreign?other.Constant(8f):g.Constant(8f),g.Constant(.12f),g.Constant(.55f),steps,refinements);
            return g.Build("projectedReflection",g.Compose(hit.Radiance,hit.Confidence));
        }
        var program=Build();var generated=ColorShaderAuthoring.Generate(program);
        Check("projected-ssr-public-build",generated.Success&&program.Nodes.Length<=ShaderGraphBuilder.MaximumNodes&&program.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions,
            "Default public graph: "+program.Nodes.Length+" nodes / "+program.NativeFunctions.Length+" Native functions; existing sampled View ABI.");
        Check("projected-ssr-owned-ir",ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256,
            "Projected trace uses existing canonical IR and ordinary sampled bindings.");
        Rejection("projected-ssr-step-bound",()=>Build(7));
        Rejection("projected-ssr-refine-bound",()=>Build(refinements:0));
        Rejection("projected-ssr-owner",()=>Build(foreign:true));
        // Independent geometric check: recovered world points must project onto the requested uniform UV line.
        // Native Slang is not interpreted by the generic CPU evaluator; this validates the camera relation only.
        double maximumError=0;
        foreach(bool perspective in new[]{false,true})
        {
            var camera=RenderViewInputs.Create(SfxCamera(perspective));
            var startWorld=new Vector3(-.65f,.25f,.4f);var endWorld=new Vector3(1.1f,-.35f,-2.1f);
            var start=camera.Project(startWorld);var middle=camera.Project((startWorld+endWorld)*.5f);var end=camera.Project(endWorld);
            if(!start.Valid||!middle.Valid||!end.Valid)throw new RenderContractException("PROJECTED_REFERENCE_CAMERA");
            Vector2 line=end.Uv-start.Uv;double midpoint=Vector2.Dot(middle.Uv-start.Uv,line)/line.LengthSquared();
            for(int i=0;i<=16;i++)
            {
                double progress=i/16.0;
                double parameter=progress*(1-midpoint)/(midpoint*(1-progress)+progress*(1-midpoint));
                var projected=camera.Project(Vector3.Lerp(startWorld,endWorld,(float)parameter));
                var expected=Vector2.Lerp(start.Uv,end.Uv,(float)progress);
                maximumError=Math.Max(maximumError,Vector2.Distance(projected.Uv,expected));
            }
        }
        Check("projected-ssr-projective-spacing",maximumError<.000002,
            "Perspective and orthographic recovered UV line maximum error="+maximumError+"; local camera arithmetic, separate from Scene hit quality.");
    }
}
