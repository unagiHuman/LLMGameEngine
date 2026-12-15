using System.Text;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering;

internal enum ThreeImageStorage { Rgba8, Srgb8, R8, Rgba32Float, R32Float, R16Float, TargetFloat, TargetHalf, ColorTarget }

internal readonly record struct ThreeImageSampler(TextureSampler Sampler, ThreeImageStorage Storage, bool FlipRows = false)
{
    internal bool IsTarget => Storage is ThreeImageStorage.TargetFloat or ThreeImageStorage.TargetHalf or ThreeImageStorage.ColorTarget;

    internal static ThreeImageSampler For(THREE.Texture texture)
    {
        static TextureWrap Wrap(THREE.Wrapping wrapping) => wrapping switch
        {
            THREE.RepeatWrapping => TextureWrap.Repeat,
            THREE.MirroredRepeatWrapping => TextureWrap.MirroredRepeat,
            _ => TextureWrap.Clamp
        };

        var min = texture.minFilter is THREE.LinearFilter or THREE.LinearMipmapNearestFilter or THREE.LinearMipmapLinearFilter
            ? TextureFilter.Linear : TextureFilter.Nearest;
        var mag = texture.magFilter == THREE.LinearFilter ? TextureFilter.Linear : TextureFilter.Nearest;
        var mip = !texture.HasMipmaps ? TextureMipFilter.None : texture.minFilter switch
        {
            THREE.LinearMipmapNearestFilter or THREE.NearestMipmapNearestFilter => TextureMipFilter.Nearest,
            THREE.LinearMipmapLinearFilter or THREE.NearestMipmapLinearFilter => TextureMipFilter.Linear,
            _ => TextureMipFilter.None
        };
        if (!Enum.IsDefined(texture.minFilter) || texture.magFilter is not (THREE.NearestFilter or THREE.LinearFilter) ||
            !Enum.IsDefined(texture.wrapS) || !Enum.IsDefined(texture.wrapT) ||
            !double.IsFinite(texture.anisotropy) || texture.anisotropy is < 1 or > TextureSampler.MaximumAnisotropy ||
            texture.anisotropy != Math.Truncate(texture.anisotropy))
            throw new RenderContractException("THREE_TEXTURE_SAMPLER", "Use defined wrapping and filter modes and an integer anisotropy from 1 to 16.");
        var sampler = new TextureSampler(min, mag, mip, Wrap(texture.wrapS), Wrap(texture.wrapT)) { Anisotropy = (int)texture.anisotropy };
        sampler.Validate();
        var storage = texture switch
        {
            THREE.DataTexture { type: THREE.HalfFloatType } => ThreeImageStorage.R16Float,
            THREE.DataTexture { type: THREE.FloatType, format: THREE.RedFormat } => ThreeImageStorage.R32Float,
            THREE.DataTexture { type: THREE.FloatType } => ThreeImageStorage.Rgba32Float,
            THREE.DataTexture { format: THREE.RedFormat } => ThreeImageStorage.R8,
            THREE.DataTexture => ThreeImageStorage.Rgba8,
            { colorSpace: THREE.SRGBColorSpace } => ThreeImageStorage.Srgb8,
            _ => ThreeImageStorage.Rgba8
        };
        return new(sampler, storage, texture is THREE.DataTexture { flipY: true });
    }
}

internal static class ThreeHardwareSampling
{
    internal static void Append(StringBuilder source, ShaderResourceBinding resource, string image, string binding, bool fragment)
    {
        string name = resource.Name;
        source.AppendLine($"[[vk::binding({binding})]] Sampler2D<float4> {image};");
        source.AppendLine($"float4 _engineSample_{name}(float2 uv,float lod){{return {image}.SampleLevel(uv,lod);}}");
        if (fragment)
            source.AppendLine($"float4 _engineSampleImage_{name}(float2 uv){{return {image}.Sample(uv);}}");
        source.AppendLine($"float4 _engineSampleImage_{name}(float2 uv,float2 dx,float2 dy){{return {image}.SampleGrad(uv,dx,dy);}}");
        source.AppendLine($"float2 _engineBufferExtent_{name}(float lod){{uint w,h,mips;{image}.GetDimensions(int(lod),w,h,mips);return float2(w,h);}}");
        source.AppendLine($"float4 _engineLoadBufferTexel_{name}(float2 p,float lod){{return {image}.Load(int3(int2(p),int(lod)));}}");
    }
}

public sealed partial class ShaderGraphBuilder
{
    // Full-size float color passes already write a tightly packed RGBA32F
    // buffer. Ordinary single-level samples can read it directly. Decide after
    // GLSL lowering so textureSize, texelFetch and gradients keep their image ABI.
    internal void UseThreePostBuffers(Func<string, bool> eligible)
    {
        var candidates = resources.Values.Where(r => r.ThreeSampler is { Storage: ThreeImageStorage.ColorTarget }
            && eligible(r.Name)).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        if (candidates.Count == 0) return;
        foreach (var node in nodes) Check(node);
        foreach (var function in graphFunctions.Values)
            foreach (var node in function.NodeData) Check(node);
        foreach (string name in candidates)
            resources[name] = resources[name] with { ThreeSampler = null };

        void Check(ShaderNode node)
        {
            if (node.Name is not null && node.Operation is ShaderOperation.SampleImageImplicit
                or ShaderOperation.BufferExtent or ShaderOperation.SampleBufferTexel)
                candidates.Remove(node.Name);
        }
    }

    internal ShaderSampled2D ThreeTargetImage(string name, THREE.RenderTargetTexture texture, bool color = false, bool history = false)
    {
        bool half = texture.Target.type == THREE.HalfFloatType;
        var storage = color ? ThreeImageStorage.ColorTarget :
            half ? ThreeImageStorage.TargetHalf : ThreeImageStorage.TargetFloat;
        return Resource(name, color ? "colorBuffer" : "storageBuffer", ShaderValueType.Float4,
            color ? ShaderSemantic.LinearColor : ShaderSemantic.None,
            color ? default : new(half, history ? TextureMipFilter.None : texture.SamplingMip), ThreeImageSampler.For(texture) with { Storage = storage });
    }

    internal ShaderSampled2D ThreeUploadedImage(string name, THREE.Texture texture)
        => Resource(name, "storageBuffer", ShaderValueType.Float4, ShaderSemantic.None,
            new(texture is THREE.DataTexture { IsHalf: true }, texture.SamplingMip), ThreeImageSampler.For(texture));
}
