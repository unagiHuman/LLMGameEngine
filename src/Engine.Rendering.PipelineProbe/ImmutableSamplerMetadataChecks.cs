using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // No compiler/device is required. Exercise the real owner policy against publicly authored
    // resource/View/uniform declarations, then exact-byte canonicalization and the legacy switch.
    private static void ImmutableSamplerMetadataCpuChecks()
    {
        var resources=new ColorPipelineBuilder();
        var fixedBuffer=resources.StorageBuffer("fixed",new(64,64));
        var transient=resources.StorageBuffer("transient",new(64,64),lifetime:RenderResourceLifetime.FrameTransient);
        var renderBuffer=resources.StorageBuffer("render",RenderBufferExtent.Render);
        var relative=resources.StorageBuffer("relative",RenderBufferExtent.RenderLevel(1));
        var history=resources.NumericHistory("previous",new RenderBufferExtent(64,64));
        RenderShaderDefinition BufferDefinition(RenderStorageBuffer buffer,bool uniform=false,bool clock=false,bool view=false)
        {
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;
            var value=g.Sample(shader.Buffer("source",buffer,TextureFilter.Nearest),g.Input<ShaderFloat2>("uv"),g.Constant(0f));
            if(uniform)value=g.Scale(value,shader.Uniform("gain",0f).Expression);
            if(clock)value=g.Scale(value,shader.HistoryClockUniform("time",0f).Expression);
            if(view)
            {
                g.RegisterNative(new("metadataViewWitness",ShaderValueType.Float4,ShaderSemantic.None,
                    [new("value",ShaderValueType.Float4),new("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                    "value+float4(eye,0.0)",[ShaderStage.Compute],["float32"]));
                value=g.Call<ShaderFloat4>("metadataViewWitness",null,ShaderValue.From(value),ShaderValue.From(RenderViewShader.Eye(g)));
            }
            return shader.Build("metadataBufferWitness",value);
        }
        bool Eligible(RenderShaderDefinition definition)=>ImmutableColorSamplerMetadata.Eligible(definition.Program,definition.Samples,
            definition.Uniforms.Values.Sum(v=>v.Length),definition.Uniforms.Count,definition.HistoryClockUniforms.Count);
        var fixedDefinition=BufferDefinition(fixedBuffer);
        Check("immutable-metadata-fixed-buffer",Eligible(fixedDefinition)&&Eligible(BufferDefinition(transient)),
            "Fixed sampler metadata may share across Retained and FrameTransient numerical producers; outputs, producer generations and lifetimes remain separate.");
        Check("immutable-metadata-render-extent-excluded",!Eligible(BufferDefinition(renderBuffer))&&!Eligible(BufferDefinition(relative)),
            "Render and relative extents retain private metadata even when two owners currently resolve to the same dimensions.");
        Check("immutable-metadata-author-values-excluded",!Eligible(BufferDefinition(fixedBuffer,uniform:true))
            &&!ImmutableColorSamplerMetadata.Eligible(fixedDefinition.Program,fixedDefinition.Samples,1,0,0)
            &&!ImmutableColorSamplerMetadata.Eligible(fixedDefinition.Program,fixedDefinition.Samples,0,1,0),
            "Zero-valued shader uniforms and any authored value/count are excluded before later SetColorUniforms writes.");
        Check("immutable-metadata-history-clock-excluded",!Eligible(BufferDefinition(fixedBuffer,clock:true))
            &&!ImmutableColorSamplerMetadata.Eligible(fixedDefinition.Program,fixedDefinition.Samples,0,0,1),
            "History-clock declarations keep private buffers.");
        Check("immutable-metadata-view-excluded",!Eligible(BufferDefinition(fixedBuffer,view:true)),
            "A public Eye operation requires mutable View data and keeps a private buffer.");
        var numeric=new RenderShaderBuilder(RenderShaderKind.Compute);var ng=numeric.Graph;
        var numericDefinition=numeric.Build("metadataHistoryWitness",ng.Sample(numeric.NumericHistory("previous",history),ng.Input<ShaderFloat2>("uv"),ng.Constant(0f)));
        Check("immutable-metadata-history-excluded",!Eligible(numericDefinition),"Fixed-size NumericHistory remains excluded from this strictly buffer-producer policy.");
        var texture=new RenderShaderBuilder(RenderShaderKind.Compute);var tg=texture.Graph;
        var textureDefinition=texture.Build("metadataTextureWitness",tg.Sample(texture.Texture("sourceTexture",new Texture2DAsset(1,1,[1,2,3,4],TextureColorSpace.Data)),tg.Input<ShaderFloat2>("uv"),tg.Constant(0f)));
        Check("immutable-metadata-texture-excluded",!Eligible(textureDefinition),"Immutable texture inputs are deliberately outside the first reuse scope.");
        var depth=new RenderShaderBuilder(RenderShaderKind.Compute);var dg=depth.Graph;
        var depthDefinition=depth.Build("metadataDepthWitness",dg.Compose(dg.Broadcast(dg.SampleDepth(depth.Depth("depth",resources.SceneDepth),dg.Input<ShaderFloat2>("uv"))),dg.Constant(1f)));
        Check("immutable-metadata-depth-excluded",!Eligible(depthDefinition),"Same-frame Depth and its extent are excluded.");
        var shadow=new RenderShaderBuilder(RenderShaderKind.Compute);var sg=shadow.Graph;
        var sun=new RenderDirectionalShadow("sun","world",RenderLight.Directional("sun-light",-Vector3.UnitZ,Vector3.One,1f,true),Matrix4x4.Identity,16);
        var visibility=sg.ShadowVisibility(shadow.Shadow("sun",sun),sg.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
        var shadowDefinition=shadow.Build("metadataShadowWitness",sg.Compose(sg.Broadcast(visibility),sg.Constant(1f)));
        Check("immutable-metadata-shadow-excluded",!Eligible(shadowDefinition),"Directional-shadow updates cannot write into a shared metadata owner.");
        Check("immutable-metadata-incomplete-binding-excluded",!ImmutableColorSamplerMetadata.Eligible(fixedDefinition.Program,
            new Dictionary<string,ColorSampleBinding>(),0,0,0),"An incomplete sampler declaration cannot be reused.");

        // An independently written metadata payload specifies width/height/mip/filter/address,
        // with all remaining ABI words zero. Producer identity is intentionally absent.
        float[] data=[64f,64f,1f,(float)TextureFilter.Nearest,(float)TextureAddress.Clamp,0f,0f,0f,0f,0f,0f,0f,0f,0f,0f,0f];
        var bytes=MemoryMarshal.AsBytes(data.AsSpan()).ToArray();var reuse=new ImmutableColorSamplerMetadata(true);
        string first=reuse.Register("first",true,bytes),second=reuse.Register("second",true,bytes.ToArray());
        Check("immutable-metadata-one-canonical-resource",first=="user-uniform-first"&&second==first
            &&reuse.Resolve("first")==first&&reuse.Resolve("second")==first,
            "Independent identical immutable payloads resolve descriptors and actual Graph reads to the first canonical resource.");
        byte[] changed=bytes.ToArray();changed[^1]^=1;
        string different=reuse.Register("different",true,changed);
        Check("immutable-metadata-exact-bytes",different=="user-uniform-different"&&different!=first,
            "One different byte, including padding, requires a distinct owner; no digest collision or float equality is used.");
        string mutable=reuse.Register("mutable",false,bytes);
        Check("immutable-metadata-mutable-is-private",mutable=="user-uniform-mutable"&&mutable!=first,
            "Identical current bytes never alias a payload that has a later write path.");
        var legacy=new ImmutableColorSamplerMetadata(false);
        Check("immutable-metadata-legacy-owner-switch",legacy.Register("first",true,bytes)=="user-uniform-first"
            &&legacy.Register("second",true,bytes)=="user-uniform-second"&&legacy.Resolve("second")=="user-uniform-second",
            "The owner-construction legacy switch preserves distinct metadata resources for exact-output/allocation/recovery comparison.");
        Check("immutable-metadata-owner-isolation",new ImmutableColorSamplerMetadata(true).Register("second",true,bytes)=="user-uniform-second",
            "No metadata buffer or canonical ID is shared between renderer owners.");
    }
}
