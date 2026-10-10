using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class WaterFilmApiChecks
{
    internal static IReadOnlyList<PipelineCheck> Run()
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool passed,string detail="")=>checks.Add(new("water-film-"+name,passed,detail));
        void Reject(string name,Action action)
        {
            try{action();Check(name,false,"Invalid input accepted.");}
            catch(RenderContractException e){Check(name,true,e.Code);}
        }
        var options=new WaterFilmOptions();
        var groundSlope=new Vector2(.17f,-.04f);var waterSlope=new Vector2(-.02f,.03f);
        var dry=WaterFilmAuthoring.Evaluate(-.02f,waterSlope,0,groundSlope,options);
        Check("dry-below-terrain",MathF.Abs(dry.Height+options.DrySeparation)<1e-7f&&dry.HeightGradient==groundSlope);
        var deep=WaterFilmAuthoring.Evaluate(.2f,waterSlope,0,groundSlope,options);
        Check("full-surface",MathF.Abs(deep.Height-.2f)<1e-7f&&Vector2.Distance(deep.HeightGradient,waterSlope)<1e-7f);
        const float delta=1e-5f;
        foreach(float thickness in new[]{0f,.004f,.01499f,.01501f,.024f,.03f})
        {
            var center=WaterFilmAuthoring.Evaluate(thickness,waterSlope,0,groundSlope,options);
            var plus=WaterFilmAuthoring.Evaluate(thickness+waterSlope.X*delta,waterSlope,groundSlope.X*delta,groundSlope,options);
            var minus=WaterFilmAuthoring.Evaluate(thickness-waterSlope.X*delta,waterSlope,-groundSlope.X*delta,groundSlope,options);
            Check("derivative-"+thickness.ToString("R",System.Globalization.CultureInfo.InvariantCulture),
                MathF.Abs((plus.Height-minus.Height)/(2*delta)-center.HeightGradient.X)<.0005f,"Analytic tangent against independent finite difference across the old threshold and transition endpoints.");
        }
        var left=WaterFilmAuthoring.Evaluate(.015f-delta,waterSlope,0,groundSlope,options);
        var right=WaterFilmAuthoring.Evaluate(.015f+delta,waterSlope,0,groundSlope,options);
        Check("no-old-threshold-jump",MathF.Abs(left.Height-right.Height)<.0001f);
        Check("coverage-endpoints",WaterFilmAuthoring.EvaluateCoverage(-.1f,0)==0&&WaterFilmAuthoring.EvaluateCoverage(.025f,0)==1);
        var coverage=Enumerable.Range(0,101).Select(i=>WaterFilmAuthoring.EvaluateCoverage(i*.00025f,0)).ToArray();
        Check("coverage-monotonic",coverage.Zip(coverage.Skip(1),(a,b)=>b>=a).All(v=>v));
        Reject("invalid-input",()=>WaterFilmAuthoring.Evaluate(float.NaN,Vector2.Zero,0,Vector2.Zero));
        Reject("overflow-envelope",()=>WaterFilmAuthoring.Evaluate(float.MaxValue,Vector2.Zero,0,Vector2.Zero));
        Reject("invalid-options",()=>new WaterFilmOptions{TransitionThickness=0}.Validate());
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;
        var film=WaterFilmAuthoring.Surface(shader,g.Constant(.02f),g.Constant(waterSlope),g.Constant(0f),g.Constant(groundSlope));
        g.EnsureNative(new("filmRecord",ShaderValueType.Float4,ShaderSemantic.None,
            [new("height",ShaderValueType.Float),new("slope",ShaderValueType.Float2)],"float4(height,slope,1.0)",[ShaderStage.Compute],["float32"]));
        var result=shader.Build("filmMain",g.Call<ShaderFloat4>("filmRecord",null,ShaderValue.From(film.Height),ShaderValue.From(film.HeightGradient)));
        Check("public-compute",result.Program.Nodes.Length>0);
        return checks;
    }
}
