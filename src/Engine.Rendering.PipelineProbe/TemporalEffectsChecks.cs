using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class TemporalEffectsFixture
    {
        internal readonly RenderSceneBuilder Builder=new();
        private readonly string hash;
        internal TemporalEffectsFixture(string hash,bool owned=false)
        {
            this.hash=hash;var material=Input(hash).Scene.Materials[0];Builder.AddMesh(ForwardGeometry.Quad());
            Builder.AddMaterial(material with{Id="plane",ProgramBinding=owned?null:TemporalEffectsMaterial().MaterialBinding("plane")});
            Builder.AddMaterial(material with{Id="target",ProgramBinding=owned?null:SfxMaterial(target:true).MaterialBinding("target")});
            Builder.AddInstance("plane","quad","plane",Matrix4x4.CreateScale(1.4f,1.8f,1)*Matrix4x4.CreateTranslation(-.6f,0,0),0x80000000u,false);
            Builder.AddInstance("target","quad","target",Matrix4x4.CreateScale(.65f,1,1)*Matrix4x4.CreateTranslation(.5f,0,.4f),0xffffffffu,false);
            Builder.AddCamera("view",SfxCamera());
        }
        internal RenderSceneFrame Frame(int tick,float targetX=.5f,ForwardCamera? camera=null)
        {
            Builder.SetTransform("target",Matrix4x4.CreateScale(.65f,1,1)*Matrix4x4.CreateTranslation(targetX,0,.4f));
            Builder.SetCamera("view",camera??SfxCamera());return Builder.BuildFrame(Input(hash).Binding with{Tick=tick},"view",shadowEnabled:false);
        }
    }
    private sealed class TemporalEffectsDefinitions
    {
        internal RenderShaderDefinition Ao=null!,Reflection=null!;
        internal RenderShaderParameter<ShaderFloat> AoWeight=null!,ReflectionWeight=null!;
    }
    private static RenderColor TemporalEffectsCompose(RenderAuthoringComposer c,TemporalEffectsDefinitions definitions,
        float weight=.8f,float normalCos=.9f,bool synthetic=false)
    {
        c.Material("plane",TemporalEffectsMaterial());c.Material("target",SfxMaterial(target:true));var scene=c.Forward("scene","world","view");
        var guideHistory=c.Resources.NumericHistory("guide",new(1,0,0,0));var idHistory=c.Resources.NumericHistory("identity");
        var aoHistory=c.Resources.NumericHistory("ao",new(1,0,0,0));var reflectionHistory=c.Resources.History("reflection");
        var guideBuffer=c.Resources.StorageBuffer("guide",RenderBufferExtent.Render);var idBuffer=c.Resources.StorageBuffer("identity",RenderBufferExtent.Render);
        var rawAoBuffer=c.Resources.StorageBuffer("ao-current",RenderBufferExtent.Render);var resolvedAoBuffer=c.Resources.StorageBuffer("ao-resolved",RenderBufferExtent.Render);
        var guide=new RenderShaderBuilder(RenderShaderKind.Compute);var guv=guide.Graph.Input<ShaderFloat2>("uv");
        c.Compute("guide",guideBuffer,guide.Build("temporalSurfaceGuide",TemporalScreenSpaceEffects.SurfaceGuideRecord(guide.Graph,
            guide.Graph.SampleDepth(guide.Depth("depth",scene.Depth),guv),guide.Graph.SampleNormal(guide.Normal("normal",scene.Normal),guv))));
        var ids=new RenderShaderBuilder(RenderShaderKind.Compute);var iuv=ids.Graph.Input<ShaderFloat2>("uv");
        c.Compute("identity",idBuffer,ids.Build("exactSurfaceIdentity",RenderMotionShader.SurfaceIdentity(ids.Graph,ids.Motion("motion",scene.Motion),iuv)));
        var motion=new RenderShaderBuilder(RenderShaderKind.Compute);var muv=motion.Graph.Input<ShaderFloat2>("uv");
        c.Compute("motion",c.Resources.StorageBuffer("motion",RenderBufferExtent.Render),motion.Build("rawMotion",motion.Graph.SampleMotion(motion.Motion("motion",scene.Motion),muv)));
        var ao=new RenderShaderBuilder(RenderShaderKind.Compute);var auv=ao.Graph.Input<ShaderFloat2>("uv");
        var currentGuide=ao.Graph.Sample(ao.Buffer("guide",guideBuffer,TextureFilter.Nearest),auv,ao.Graph.Constant(0f));
        var visibility=synthetic?TemporalEffectsNoise(ao,auv):ScreenSpaceAmbientOcclusion.Visibility(ao.Graph,ao.Depth("depth",scene.Depth),ao.Normal("normal",scene.Normal),ao.Uniform("radius",.8f).Expression,ao.Uniform("bias",.02f).Expression,16);
        c.Compute("ao-current",rawAoBuffer,ao.Build("currentAo",TemporalScreenSpaceEffects.AmbientOcclusionRecord(ao.Graph,visibility,currentGuide)));
        var ssr=new RenderShaderBuilder();var suv=ssr.Graph.Input<ShaderFloat2>("uv");
        ShaderExpr<ShaderFloat4> rawReflection;
        if(synthetic)
        {
            var signal=TemporalEffectsNoise(ssr,suv);ssr.Graph.RegisterNative(new("syntheticReflection",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                [new("v",ShaderValueType.Float)],"float4(0.2+v,0.1+v*0.5,0.3+v*0.2,0.6)",[ShaderStage.Compute],[]));
            rawReflection=ssr.Graph.Call<ShaderFloat4>("syntheticReflection",null,ShaderValue.From(signal));
        }
        else
        {
            var trace=ScreenSpaceReflection.Trace(ssr.Graph,ssr.Color("source",scene.Color,TextureFilter.Nearest),ssr.Depth("depth",scene.Depth),ssr.Normal("normal",scene.Normal),ssr.Roughness("roughness",scene.Roughness),
                ssr.Uniform("distance",2.4f).Expression,ssr.Uniform("thickness",.08f).Expression,ssr.Uniform("maxRoughness",.5f).Expression,32);
            rawReflection=TemporalScreenSpaceEffects.ReflectionRecord(ssr.Graph,trace);
        }
        var rawColor=c.Color("reflection-current",scene.Color,ssr.Build("currentReflection",rawReflection));
        ShaderTemporalSurface Surface(RenderShaderBuilder shader,ShaderExpr<ShaderFloat2> uv)
        {
            var current=shader.Graph.Sample(shader.Buffer("currentGuide",guideBuffer,TextureFilter.Nearest),uv,shader.Graph.Constant(0f));
            return TemporalScreenSpaceEffects.Reproject(shader.Graph,shader.Motion("motion",scene.Motion),current,
                shader.NumericHistory("oldGuide",guideHistory),shader.NumericHistory("oldIdentity",idHistory),shader.Uniform("depthTolerance",.001f).Expression,shader.Uniform("normalCos",normalCos).Expression);
        }
        var decision=new RenderShaderBuilder(RenderShaderKind.Compute);var surface=Surface(decision,decision.Graph.Input<ShaderFloat2>("uv"));
        c.Compute("decision",c.Resources.StorageBuffer("decision",RenderBufferExtent.Render),decision.Build("temporalSurfaceDecision",surface.Decision));
        var resolveAo=new RenderShaderBuilder(RenderShaderKind.Compute);var ruv=resolveAo.Graph.Input<ShaderFloat2>("uv");
        var aoSource=resolveAo.Buffer("current",rawAoBuffer,TextureFilter.Nearest);var a=resolveAo.Graph.Sample(aoSource,ruv,resolveAo.Graph.Constant(0f));
        definitions.AoWeight=resolveAo.Uniform("weight",weight);
        var aoResult=TemporalScreenSpaceEffects.ResolveAmbientOcclusion(resolveAo.Graph,a,aoSource,resolveAo.NumericHistory("previous",aoHistory),Surface(resolveAo,ruv),definitions.AoWeight.Expression);
        definitions.Ao=resolveAo.Build("temporalAo",aoResult.Record);c.Compute("ao-resolved",resolvedAoBuffer,definitions.Ao);
        var resolveSsr=new RenderShaderBuilder();var color=resolveSsr.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        definitions.ReflectionWeight=resolveSsr.Uniform("weight",weight);
        var reflection=TemporalScreenSpaceEffects.ResolveReflection(resolveSsr.Graph,color,resolveSsr.Color("current",rawColor,TextureFilter.Nearest),resolveSsr.History("previous",reflectionHistory,TextureFilter.Nearest),Surface(resolveSsr,resolveSsr.Graph.Input<ShaderFloat2>("uv")),definitions.ReflectionWeight.Expression);
        definitions.Reflection=resolveSsr.Build("temporalReflection",reflection.Record);var resolvedColor=c.Color("reflection-resolved",rawColor,definitions.Reflection);
        c.Resources.StoreHistory(guideHistory,guideBuffer);c.Resources.StoreHistory(idHistory,idBuffer);c.Resources.StoreHistory(aoHistory,resolvedAoBuffer);c.Resources.StoreHistory(reflectionHistory,resolvedColor);
        var composite=new RenderShaderBuilder();var cg=composite.Graph;var uv2=cg.Input<ShaderFloat2>("uv");var source=cg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var aoData=cg.Sample(composite.Buffer("ao",resolvedAoBuffer,TextureFilter.Nearest),uv2,cg.Constant(0f));var sr=cg.Sample(composite.Color("reflection",resolvedColor,TextureFilter.Nearest),uv2,cg.Constant(0f));
        var shaded=TemporalScreenSpaceEffects.ApplyAmbientOcclusion(cg,source,aoData,composite.Uniform("aoStrength",.6f).Expression);
        return c.Color("composite",scene.Color,composite.Build("temporalComposite",TemporalScreenSpaceEffects.AddReflection(cg,shaded,sr,composite.Uniform("reflectionStrength",.6f).Expression)));
    }
    private static RenderShaderDefinition TemporalEffectsMaterial()
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();
        return b.BuildSurface("temporalMirror",surface with{Normal=b.Uniform("surfaceNormal",Vector3.Normalize(new(.55f,0,.835f)),ShaderSemantic.WorldNormal).Expression,
            Roughness=b.Graph.Constant(.08f),LightingRadiance=b.Graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),Emission=b.Graph.Constant(new Vector3(.15f,.2f,.25f),ShaderSemantic.LinearColor)});
    }
    private static ForwardFrameInput TemporalEffectsNormal(ForwardFrameInput input,Vector3 normal)
        =>input with{Scene=input.Scene with{Materials=input.Scene.Materials.Select(m=>m.Id=="plane"?m with{ProgramBinding=TemporalEffectsMaterial().MaterialBinding("plane").WithUniforms(new Dictionary<string,float[]>{{"surfaceNormal",[normal.X,normal.Y,normal.Z]}})}:m).ToArray()}};
    private static ShaderExpr<ShaderFloat> TemporalEffectsNoise(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> uv)
    {
        var g=b.Graph;
        g.RegisterNative(new("controlledNoise",ShaderValueType.Float,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("phase",ShaderValueType.Float)],"0.5+(frac((floor(uv.x*64)+floor(uv.y*48))*0.5)!=0.0?0.15:-0.15)+phase*0.1",[ShaderStage.Compute],[]));
        return g.Call<ShaderFloat>("controlledNoise",null,ShaderValue.From(uv),ShaderValue.From(b.Uniform("phase",1f).Expression));
    }
    private static void TemporalEffectsCpu()
    {
        void Rejection(string name,Action action)
        {try{action();}catch(RenderContractException e){Check(name,true,e.Code);return;}catch(ShaderBuildException e){Check(name,true,e.Diagnostic.Code);return;}throw new RenderContractException("VERIFY_REJECTION_"+name);}
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var motion=g.Motion2D("motion");
        var identity=g.Build("identity",g.SampleSurfaceIdentity(motion,uv));
        Check("temporal-effects-identity-ir11",identity.IrSchemaVersion==11&&ComputeShaderAuthoring.Generate(identity).Success,"Explicit exact integer identity sampling shares Motion binding and uses IR11.");
        Check("temporal-effects-identity-json-roundtrip",ShaderProgram.ParseJson(identity.CanonicalJson).IrSha256==identity.IrSha256,"Owned IR11 canonical representation round-trips.");
        var forged=System.Text.Json.Nodes.JsonNode.Parse(identity.CanonicalJson)!.AsObject();forged["schemaVersion"]=10;
        Rejection("temporal-effects-identity-schema-forgery",()=>ShaderProgram.ParseJson(forged.ToJsonString()));
        Rejection("temporal-effects-identity-cpu-refused",()=>ShaderEvaluator.Evaluate(identity,new Dictionary<string,Vector4>{{"uv",new(.5f,.5f,0,0)}},(_,_,_)=>Vector4.One));
        var other=new ShaderGraphBuilder();Rejection("temporal-effects-identity-graph-owner",()=>other.SampleSurfaceIdentity(motion,other.Constant(Vector2.Zero)));
        var a=new ShaderGraphBuilder();var m=a.Motion2D("motion");var guide=a.Constant(new Vector4(.5f,0,0,1));
        var decision=TemporalScreenSpaceEffects.Reproject(a,m,guide,a.StorageBuffer("guide"),a.StorageBuffer("identity"),a.Constant(.001f),a.Constant(.9f));
        Rejection("temporal-effects-decision-owner",()=>TemporalScreenSpaceEffects.ResolveAmbientOcclusion(other,other.Constant(Vector4.One),other.StorageBuffer("a"),other.StorageBuffer("previous"),decision,other.Constant(.8f)));
        Rejection("temporal-effects-wrong-guide-kind",()=>TemporalScreenSpaceEffects.Reproject(a,m,guide,a.ColorBuffer("color"),a.StorageBuffer("ids"),a.Constant(.001f),a.Constant(.9f)));
        var decisionProgram=a.Build("decision",decision.Decision);Check("temporal-effects-public-decision-generation",ComputeShaderAuthoring.Generate(decisionProgram).Success,"Public Decision exposes configuration and same-donor rejection in numerical Compute.");
    }
    private static (float[] Decision,float[] Ao,float[] Reflection,int Accepted,int IdRejected,int NormalRejected) TemporalEffectsOracle(
        float[] guide,float[] identities,float[] currentAo,float[] currentReflection,float[] oldGuide,float[] oldIds,float[] oldAo,float[] oldReflection,float[] motion,float weight=.8f,float normalCos=.9f)
    {
        var decision=new float[TemporalWidth*TemporalHeight*4];var ao=currentAo.ToArray();var reflection=currentReflection.ToArray();int accepted=0,idRejected=0,normalRejected=0;
        for(int y=0;y<TemporalHeight;y++)for(int x=0;x<TemporalWidth;x++)
        {
            int o=(y*TemporalWidth+x)*4;int px=Math.Clamp((int)(motion[o]*TemporalWidth),0,TemporalWidth-1),py=Math.Clamp((int)(motion[o+1]*TemporalHeight),0,TemporalHeight-1),donor=(py*TemporalWidth+px)*4;
            Vector3 n=new(guide[o+1],guide[o+2],guide[o+3]),oldN=new(oldGuide[donor+1],oldGuide[donor+2],oldGuide[donor+3]);
            bool valid=guide[o]>=0&&guide[o]<1&&n.LengthSquared() is >=.99f and <=1.01f&&oldGuide[donor]>=0&&oldGuide[donor]<1&&oldN.LengthSquared() is >=.99f and <=1.01f;
            bool identity=identities[o+3]==1&&oldIds[donor+3]==1&&identities[o]==oldIds[donor]&&identities[o+1]==oldIds[donor+1];
            bool normal=Vector3.Dot(n,oldN)/MathF.Max(MathF.Sqrt(n.LengthSquared()*oldN.LengthSquared()),1e-8f)>=normalCos;
            bool depth=MathF.Abs(oldGuide[donor]-motion[o+2])<=.001f;bool use=motion[o+3]==1&&valid&&identity&&normal&&depth;
            if(use)accepted++;if(motion[o+3]==1&&valid&&!identity)idRejected++;if(motion[o+3]==1&&valid&&identity&&depth&&!normal)normalRejected++;
            decision[o]=(px+.5f)/TemporalWidth;decision[o+1]=(py+.5f)/TemporalHeight;decision[o+2]=use?1:0;decision[o+3]=1;
            bool aoUse=use&&currentAo[o+3]==1&&oldAo[donor+3]==1;float lo=currentAo[o],hi=lo;
            var rgb=new Vector3(currentReflection[o],currentReflection[o+1],currentReflection[o+2]);var min=rgb;var max=rgb;
            for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
            {
                int q=(Math.Clamp(y+dy,0,TemporalHeight-1)*TemporalWidth+Math.Clamp(x+dx,0,TemporalWidth-1))*4;
                if(currentAo[q+3]==1){lo=MathF.Min(lo,currentAo[q]);hi=MathF.Max(hi,currentAo[q]);}
                if(currentReflection[q+3]>0){var neighbor=new Vector3(currentReflection[q],currentReflection[q+1],currentReflection[q+2]);min=Vector3.Min(min,neighbor);max=Vector3.Max(max,neighbor);}
            }
            if(currentAo[o+3]==1)ao[o]=currentAo[o]+(Math.Clamp(oldAo[donor],lo,hi)-currentAo[o])*(aoUse?weight:0);
            else{ao[o]=1;ao[o+1]=ao[o+2]=ao[o+3]=0;}
            bool reflectionUse=use&&currentReflection[o+3]>0&&oldReflection[donor+3]>0;
            if(currentReflection[o+3]<=0){Array.Clear(reflection,o,4);continue;}
            var previous=Vector3.Clamp(new(oldReflection[donor],oldReflection[donor+1],oldReflection[donor+2]),min,max);
            var result=rgb+(previous-rgb)*(reflectionUse?weight:0);reflection[o]=result.X;reflection[o+1]=result.Y;reflection[o+2]=result.Z;
            reflection[o+3]=currentReflection[o+3]+(oldReflection[donor+3]-currentReflection[o+3])*(reflectionUse?weight:0);
        }return(decision,ao,reflection,accepted,idRejected,normalRejected);
    }
}
