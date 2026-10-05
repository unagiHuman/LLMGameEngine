using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int TemporalWidth=64,TemporalHeight=48;
    private static RenderShaderDefinition TemporalMaterial(bool foreground=false)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var surface=b.MaterialSurface();
        var uv=g.Input<ShaderFloat2>("uv");
        g.RegisterNative(new("temporalPattern",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("coord",ShaderValueType.Float2)],foreground?"float3(1.5,0.03+coord.y*0.05,0.02)":"float3(coord.x<0.5?0.02:1.0,0.1+coord.y*0.8,coord.y>0.6?0.1:0.7)",[ShaderStage.Fragment],[]));
        return b.BuildSurface(foreground?"movingForeground":"temporalPlane",surface with
        {LightingRadiance=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),Emission=g.Call<ShaderFloat3>("temporalPattern",null,ShaderValue.From(uv))});
    }
    private sealed class TemporalFixture
    {
        internal readonly RenderSceneBuilder Builder=new();
        internal readonly string Hash;
        internal TemporalFixture(string hash,bool owned=false)
        {
            Hash=hash;var material=Input(hash).Scene.Materials[0];Builder.AddMesh(ForwardGeometry.Quad(z:0));
            Builder.AddMaterial(material with{Id="plane",ProgramBinding=owned?null:TemporalMaterial().MaterialBinding("plane")});
            Builder.AddMaterial(material with{Id="foreground",ProgramBinding=owned?null:TemporalMaterial(true).MaterialBinding("foreground")});
            Builder.AddInstance("plane","quad","plane",PlaneWorld(),0xf1234567u,false);
            Builder.AddInstance("foreground","quad","foreground",ForegroundWorld(-.42f),0xfffffffeu,false);
            Builder.AddCamera("view",SfxCamera(true));
        }
        internal static Matrix4x4 PlaneWorld(float offset=0,float angle=.22f)=>Matrix4x4.CreateScale(2.8f,2.6f,1)*Matrix4x4.CreateRotationY(angle)*Matrix4x4.CreateTranslation(offset,0,0);
        internal static Matrix4x4 ForegroundWorld(float x)=>Matrix4x4.CreateScale(.78f,.95f,1)*Matrix4x4.CreateTranslation(x,0,.7f);
        internal RenderSceneFrame Frame(int tick,ForwardCamera? camera=null,float planeX=0,float planeAngle=.22f,float foregroundX=-.42f)
        {
            Builder.SetTransform("plane",PlaneWorld(planeX,planeAngle));Builder.SetTransform("foreground",ForegroundWorld(foregroundX));
            Builder.SetCamera("view",camera??SfxCamera(true));
            return Builder.BuildFrame(Input(Hash).Binding with{Tick=tick},"view",shadowEnabled:false);
        }
    }
    private sealed class TemporalDefinitions
    {
        internal RenderShaderDefinition Resolve=null!;
        internal RenderShaderParameter<ShaderFloat> Weight=null!;
    }
    private static RenderColor TemporalCompose(RenderAuthoringComposer c,TemporalDefinitions definitions,float weight=.8f)
    {
        c.Material("plane",TemporalMaterial());c.Material("foreground",TemporalMaterial(true));
        var scene=c.Forward("scene","world","view");
        var depthBuffer=c.Resources.StorageBuffer("depth-record",RenderBufferExtent.Render);
        var fields=new RenderShaderBuilder(RenderShaderKind.Compute);var uv=fields.Graph.Input<ShaderFloat2>("uv");
        c.Compute("depth-record",depthBuffer,fields.Build("temporalDepth",TemporalAntiAliasing.DepthRecord(fields.Graph,fields.Graph.SampleDepth(fields.Depth("currentDepth",scene.Depth),uv))));
        var motionBuffer=c.Resources.StorageBuffer("motion",RenderBufferExtent.Render);
        var motion=new RenderShaderBuilder(RenderShaderKind.Compute);var mu=motion.Graph.Input<ShaderFloat2>("uv");
        c.Compute("motion",motionBuffer,motion.Build("motionInspection",motion.Graph.Sample(motion.Motion("motion",scene.Motion),mu,motion.Graph.Constant(0f))));
        var previous=c.Resources.History("color");var previousDepth=c.Resources.NumericHistory("depth",new(1,0,0,0));
        var resolve=new RenderShaderBuilder();var g=resolve.Graph;var color=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        definitions.Weight=resolve.Uniform("historyWeight",weight);
        var result=TemporalAntiAliasing.Resolve(g,color,resolve.Color("current",scene.Color,TextureFilter.Nearest),
            resolve.History("previousColor",previous,TextureFilter.Nearest),resolve.NumericHistory("previousDepth",previousDepth),
            resolve.Motion("motion",scene.Motion),definitions.Weight.Expression,resolve.Uniform("depthThreshold",.001f).Expression);
        definitions.Resolve=resolve.Build("temporalResolve",result.Color);
        var output=c.Color("resolve",scene.Color,definitions.Resolve);c.Resources.StoreHistory(previous,output);c.Resources.StoreHistory(previousDepth,depthBuffer);
        return output;
    }
    private static void TemporalCpuChecks()
    {
        void Rejection(string name,Action action)
        {try{action();}catch(RenderContractException e){Check(name,true,e.Code);return;}catch(ShaderBuildException e){Check(name,true,e.Diagnostic.Code);return;}throw new RenderContractException("VERIFY_REJECTION_"+name);}
        var b=new ColorPipelineBuilder();var numeric=b.NumericHistory("depth",new(1,0,0,0));
        Rejection("temporal-numeric-as-color-rejected",()=>ColorSampleBinding.History(numeric));
        Rejection("temporal-color-as-numeric-rejected",()=>ColorSampleBinding.NumericHistory(b.History("color")));
        Rejection("temporal-old-history-none-rejected",()=>b.History("old",ShaderSemantic.None));
        var buffer=b.StorageBuffer("depth",new(17,13));
        Rejection("temporal-history-independent-extent-rejected",()=>b.StoreHistory(numeric,buffer));
        // Test reuse in a graph already declaring uv, as normal authoring composes multiple effects.
        var graph=new ShaderGraphBuilder();_=graph.Input<ShaderFloat2>("uv");
        var color=graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var result=TemporalAntiAliasing.Resolve(graph,color,graph.ColorBuffer("current"),graph.ColorBuffer("previous"),
            graph.StorageBuffer("depth"),graph.Motion2D("motion"),graph.Constant(.8f),graph.Constant(.001f));
        var program=graph.Build("publicTemporal",result.Color);
        Check("temporal-public-color-generation",ColorShaderAuthoring.Generate(program).Success&&program.IrSchemaVersion==10,"Typed public Motion/history/resolve, reused UV input and nearest 3x3 neighborhood.");
        Check("temporal-ir-roundtrip",ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256,"Motion schema survives canonical ownership roundtrip.");
        var camera=SfxCamera(true);var offset=new Vector2(.25f,-.375f);
        var jittered=CameraJitter.ApplyPixels(camera,offset,TemporalWidth,TemporalHeight);
        var p=Vector4.Transform(new Vector4(.2f,-.1f,0,1),camera.ViewProjection);
        var q=Vector4.Transform(new Vector4(.2f,-.1f,0,1),jittered.ViewProjection);
        Check("temporal-jitter-independent-clip-oracle",Vector2.Distance(new Vector2(q.X/q.W-p.X/p.W,q.Y/q.W-p.Y/p.W),2*offset/new Vector2(TemporalWidth,TemporalHeight))<1e-7f,"Row-vector VP jitter is an exact normalized image offset for perspective.");
        Check("temporal-halton-owned-deterministic",CameraJitter.Halton8(0)==CameraJitter.Halton8(8)&&Enumerable.Range(0,8).Select(i=>CameraJitter.Halton8(i)).Distinct().Count()==8,"Public eight-frame sequence repeats with no simulation state.");
        Rejection("temporal-jitter-nonfinite",()=>CameraJitter.ApplyPixels(camera,new(float.NaN,0),TemporalWidth,TemporalHeight));
    }
    private static float[] TemporalMotionOracle(ForwardFrameInput current,ForwardFrameInput previous,float[] depth,uint[] ids)
    {
        var output=new float[TemporalWidth*TemporalHeight*4];Matrix4x4.Invert(current.Scene.Camera.ViewProjection,out var inverse);
        var currentObjects=current.Scene.Instances.ToDictionary(i=>i.ObjectId);var previousObjects=previous.Scene.Instances.ToDictionary(i=>i.ObjectId);
        for(int y=0;y<TemporalHeight;y++)for(int x=0;x<TemporalWidth;x++)
        {
            int pixel=y*TemporalWidth+x,o=pixel*4;uint id=ids[pixel];
            if(depth[pixel]>=1||!currentObjects.TryGetValue(id,out var instance)||!previousObjects.TryGetValue(id,out var old)
                ||instance.MotionIdentity!=old.MotionIdentity||instance.SourceEntityId!=old.SourceEntityId
                ||current.Scene.Meshes[instance.MeshIndex].AssetSha256!=previous.Scene.Meshes[old.MeshIndex].AssetSha256)continue;
            var uv=new Vector2((x+.5f)/TemporalWidth,(y+.5f)/TemporalHeight);
            var world=Vector4.Transform(new Vector4(2*uv-Vector2.One,depth[pixel],1),inverse);world/=world.W;
            Matrix4x4.Invert(instance.World,out var inverseWorld);var local=Vector4.Transform(world,inverseWorld);
            var previousWorld=Vector4.Transform(local,old.World);var clip=Vector4.Transform(previousWorld,previous.Scene.Camera.ViewProjection);
            if(clip.W<1e-8f||Vector3.Dot(new Vector3(previousWorld.X,previousWorld.Y,previousWorld.Z)-previous.Scene.Camera.Eye,-Vector3.Normalize(previous.Scene.Camera.ViewDirection))<0)continue;
            var projected=new Vector2(clip.X,clip.Y)/clip.W*.5f+new Vector2(.5f);float d=clip.Z/clip.W;
            if(projected.X is <0 or >1||projected.Y is <0 or >1||d is <0 or >=1)continue;
            output[o]=projected.X;output[o+1]=projected.Y;output[o+2]=d;output[o+3]=1;
        }return output;
    }
    private static (float[] Color,int Accepted,int Rejected) TemporalResolveOracle(float[] current,float[] history,float[] previousDepth,float[] motion,float weight=.8f)
    {
        var output=current.ToArray();int accepted=0,rejected=0;
        for(int y=0;y<TemporalHeight;y++)for(int x=0;x<TemporalWidth;x++)
        {
            int o=(y*TemporalWidth+x)*4;
            int px=Math.Clamp((int)(motion[o]*TemporalWidth),0,TemporalWidth-1),py=Math.Clamp((int)(motion[o+1]*TemporalHeight),0,TemporalHeight-1),donor=(py*TemporalWidth+px)*4;
            bool use=motion[o+3]==1&&previousDepth[donor+3]==1&&previousDepth[donor]>=0&&previousDepth[donor]<1&&MathF.Abs(previousDepth[donor]-motion[o+2])<=.001f;
            if(use)accepted++;else if(motion[o+3]==1)rejected++;
            if(!use)continue;
            for(int channel=0;channel<3;channel++)
            {
                float lo=current[o+channel],hi=lo;
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                {int n=(Math.Clamp(y+dy,0,TemporalHeight-1)*TemporalWidth+Math.Clamp(x+dx,0,TemporalWidth-1))*4+channel;lo=MathF.Min(lo,current[n]);hi=MathF.Max(hi,current[n]);}
                output[o+channel]=current[o+channel]+(Math.Clamp(history[donor+channel],lo,hi)-current[o+channel])*weight;
            }
        }return(output,accepted,rejected);
    }
}
