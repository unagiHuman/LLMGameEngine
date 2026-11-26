using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

static class ProfileTests
{
    static void Check(bool value,string name) { if(!value)throw new Exception(name);Console.WriteLine("PASS "+name); }
    static void Reject(Action action,string code) { try { action();throw new Exception("accepted "+code); } catch(RenderContractException e) { if(!e.Code.StartsWith(code,StringComparison.Ordinal))throw new Exception("expected "+code+", got "+e.Code);Check(true,"reject-"+code); } }
    static RenderDeviceCapabilities Capabilities(string[]? implementations=null)=>new("fixture","1.3",true,true,true,true,true,8,128*1024*1024,1024,256,"D32_SFLOAT",false,implementations);
    public static void Run()
    {
        using var cooker=ShaderDevelopmentCooker.CreateDeclarationCapture();
        var caps=Capabilities();var profile=RenderTargetProfile.WindowsLight;
        var legacy=new RenderTargetCompositionBuilder();var input=legacy.Forward("geometry","world","view").Color;
        var old=legacy.Compile(input,profile,caps);
        Check(old.Composition!.ToneMapOperator==ToneMapOperator.Reinhard&&old.Composition.ToneMapExposure is null,"profile-legacy-settings");
        Check(RenderTargetCompositionJson.Write(old.Composition).Contains("RenderPipelineSettings"),"profile-legacy-inspect-source");
        var job=new RenderAuthoringJob(cooker);
        foreach(var op in new[]{ToneMapOperator.Reinhard,ToneMapOperator.AcesFilmic})
        {
            var built=job.Build(c=>{c.SetToneMap(op,2f);return c.Forward("geometry","world","view").Color;},profile,caps);
            Check(built.Succeeded,"profile-composer-"+op);
            var plan=built.RequirePlan();var declaration=plan.Composition!;
            Check(declaration.ToneMapOperator==op&&declaration.ToneMapExposure==2f,"profile-explicit-inspect-"+op);
            Check(RenderTargetCompositionJson.Write(declaration).Contains("\"exposureSource\": \"explicit\""),"profile-explicit-source-"+op);
            var recompiled=RenderTargetCompositionBuilder.Recompile(plan,profile,caps);
            Check(recompiled.Composition!.ToneMapOperator==op&&recompiled.Composition.ToneMapExposure==2f,"profile-recompile-"+op);
            var standard=RenderTargetCompositionBuilder.Recompile(plan,RenderTargetProfile.WindowsStandard,caps);
            Check(standard.Composition!.ToneMapOperator==op&&standard.Composition.ToneMapExposure==2f&&standard.Inspect().Any(p=>p.Kind=="bloom")&&standard.Inspect().Any(p=>p.Kind=="fxaa"),"profile-cross-profile-recompile-"+op);
            var program=RenderToneMapping.WithExposure(op,2f);
            var common=RenderAuthoringComposer.CaptureCommon(c=>{c.SetToneMap(op,2f);return c.Forward("geometry","world","view").Color;},profile);
            Check(common.Plan.InspectPasses().Any(p=>p.Id=="target-tone"&&p.Kind=="shader"&&p.Program?.IrSha256==program.IrSha256),"profile-common-export-preserves-tone-"+op);
            var actual=ShaderEvaluator.Evaluate(program,new Dictionary<string,Vector4>{{"color",new(.5f,.5f,.5f,1)}});
            double linear=op==ToneMapOperator.Reinhard?.5:Math.Clamp(1*(2.51+.03)/(1*(2.43+.59)+.14),0,1);
            double expected=1.055*Math.Pow(linear,1/2.4)-.055;
            Check(Math.Abs(actual.X-expected)<.00001,"profile-exposure-oracle-"+op);
            Reject(()=>RenderTargetCompositionBuilder.Recompile(plan,profile,Capabilities(["forward-v1","tone-v1"])),"TARGET_PASS_UNSUPPORTED");
        }
        Reject(()=>legacy.SetToneMap((ToneMapOperator)99,1,cooker),"TONEMAP_OPERATOR_UNSUPPORTED");
        Reject(()=>legacy.SetToneMap(ToneMapOperator.AcesFilmic,float.NaN,cooker),"TONEMAP_EXPOSURE_RANGE");
        foreach(float invalid in new[]{0f,.009f,16.01f,float.PositiveInfinity})Reject(()=>legacy.SetToneMap(ToneMapOperator.AcesFilmic,invalid,cooker),"TONEMAP_EXPOSURE_RANGE");
        Check(old.Composition.ToneMapExposure is null&&old.Inspect().Any(p=>p.Kind=="tone"),"profile-rejection-keeps-old");

        var display = BuildScreenPost(cooker);
        var passes = display.Inspect();
        Check(passes.Select(p => p.Id).SequenceEqual(["user-post-tone", "user-post", "user-target-fxaa"]),
            "postfx-display-after-tone-before-fxaa");
        Check(passes[1].ReadsSurface && passes[1].ReadsMotion && display.InspectHistory().Length == 1 &&
            passes[1].ViewUniformFloats == RenderViewInputs.CoordinateUniformFloatCount,
            "postfx-skeleton-guides-history-and-camera");
    }

    internal static ColorPipelinePlan BuildScreenPost(ShaderDevelopmentCooker cooker)
    {
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.ScreenPost(graph, displayColor: true);
        glsl.BindUniformMatrix("grade", 3);
        var rgba = glsl.CompilePost("""
            void mainImage(out vec4 fragColor, in vec2 fragCoord) {
                vec4 current = texture(iChannel0, vUv);
                vec3 surface = texture(sceneWorldNormal, vUv).rgb;
                vec4 motion = texture(sceneMotion, vUv);
                vec3 history = texture(previousSceneColor, vUv).rgb;
                float cameraWitness = cameraInverseViewProjection[0].x * 0.001;
                fragColor = vec4(grade * current.rgb + .01 * (surface + history) * motion.w + cameraWitness, current.a);
            }
            """);
        var shader = graph.Build("screenPostProbe", GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb));
        var cooked = cooker.Cook(shader, RenderShaderKind.Color).Package;
        return AuthorShaderComposition.BuildPostPlan(cooked, cooker,
            new(ToneMapOperator.Neutral, AfterToneMap: true), colors => new(colors.SceneColor,
                new Dictionary<string, float[]> { ["grade0"] = [1, 0, 0], ["grade1"] = [0, 1, 0], ["grade2"] = [0, 0, 1] }));
    }
}
