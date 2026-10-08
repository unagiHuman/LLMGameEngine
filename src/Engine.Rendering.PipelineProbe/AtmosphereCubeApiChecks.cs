using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void AtmosphereCubeApiChecks()
    {
        var faces=Enumerable.Range(0,6).Select(_=>new float[]{3,2,4,1}).ToArray();
        var cube=new TextureCubeAsset(1,faces);
        var color=new RenderShaderBuilder(RenderShaderKind.Color);var graph=color.Graph;
        var sample=graph.SampleCube(color.Cube("sky",cube),graph.Constant(Vector3.UnitY,ShaderSemantic.WorldDirection),graph.Constant(0f));
        var definition=color.Build("cubeColor",sample);
        Check("atmosphere-cube-ir-roundtrip",definition.Program.IrSchemaVersion==18&&
            ShaderProgram.ParseJson(definition.Program.CanonicalJson).IrSha256==definition.Program.IrSha256,
            "Generic Color Cube has its own strict Compute IR18; Fragment Surface IR8 remains distinct.");
        var generated=ColorShaderAuthoring.Generate(definition.Program);
        Check("atmosphere-cube-abi-roundtrip",generated.Success&&RenderCubeSampling.UsesCubeAbi(generated.Manifest!.BindingAbi)&&
            !ShaderCompiler.Generate(definition.Program).Success,"Generic Cube uses an explicit sampler ABI and refuses an unqualified ABI.");
        var compute=new RenderShaderBuilder(RenderShaderKind.Compute);var cg=compute.Graph;
        var numerical=AtmosphereProbeNumeric(cg,cg.SampleCube(compute.Cube("sky",cube),
            cg.Constant(Vector3.UnitZ,ShaderSemantic.WorldDirection),cg.Constant(0f)));
        var numeric=compute.Build("cubeNumeric",numerical);
        Check("atmosphere-cube-numeric-ir-roundtrip",ShaderProgram.ParseJson(numeric.Program.CanonicalJson).IrSha256==numeric.Program.IrSha256&&
            ComputeShaderAuthoring.Generate(numeric.Program).Success,"Numerical Compute owns the same HDR Cube and parses its explicit IR18.");
        bool downgradeRejected=false;
        try{_=ShaderProgram.ParseJson(definition.Program.CanonicalJson.Replace("\"schemaVersion\":18","\"schemaVersion\":3",StringComparison.Ordinal));}
        catch(ShaderBuildException e){downgradeRejected=e.Diagnostic.Code=="SHADER_SCHEMA_UNSUPPORTED";}
        Check("atmosphere-cube-ir-downgrade-rejected",downgradeRejected,"Cube-bearing Compute cannot masquerade as a legacy non-Cube IR.");
        var material=new RenderShaderBuilder(RenderShaderKind.Material);var surface=material.MaterialSurface();var mg=material.Graph;
        var radiance=mg.Rgb(mg.SampleCube(material.Cube("sky",cube),mg.Constant(Vector3.UnitY,ShaderSemantic.WorldDirection),mg.Constant(0f)));
        var fragment=material.BuildSurface("cubeSurface",surface with{LightingRadiance=radiance});
        Check("atmosphere-cube-material-ir-preserved",fragment.Program.IrSchemaVersion==8&&
            ShaderProgram.ParseJson(fragment.Program.CanonicalJson).IrSha256==fragment.Program.IrSha256,
            "Existing opaque Fragment Cube surfaces retain IR8 and their canonical roundtrip.");
    }
}
