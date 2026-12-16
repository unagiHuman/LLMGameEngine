using System.Text.Json;
using Engine.Rendering;

namespace Engine.Three;

// These are the immutable Vulkan facts visible to scene code, not transient free memory.
internal sealed record ThreeCapabilityProfile(uint TextureSize, uint CubeSize, uint Textures,
    uint Attributes, uint Samples, uint UniformVectors, uint Varyings, uint Anisotropy)
{
    // v1 saved the device maximum, but used the old implicit FXAA policy.
    // v2 records the actual default framebuffer choice, including 1 (no MSAA).
    internal uint? ScreenSamples { get; init; }
    internal bool LegacyScreenFxaa => ScreenSamples is null;

    internal void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("threeCapabilities");
        writer.WriteNumber("version", LegacyScreenFxaa ? 1 : 2);
        if (ScreenSamples is { } samples) writer.WriteNumber("screenSamples", samples);
        writer.WriteNumber("maxTextureSize", TextureSize);
        writer.WriteNumber("maxCubemapSize", CubeSize);
        writer.WriteNumber("maxTextures", Textures);
        writer.WriteNumber("maxAttributes", Attributes);
        writer.WriteNumber("maxSamples", Samples);
        writer.WriteNumber("uniformVectors", UniformVectors);
        writer.WriteNumber("maxVaryings", Varyings);
        writer.WriteNumber("anisotropy", Anisotropy);
        writer.WriteEndObject();
    }

    internal static ThreeCapabilityProfile Read(JsonElement value)
    {
        static RenderContractException Invalid() => new("THREE_CAPABILITIES_FORMAT",
            "Invalid saved Three renderer capabilities. Re-Cook the scene.");
        uint ReadNumber(string name) =>
            value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number &&
            property.TryGetUInt32(out uint number) && (number != 0 || name == "anisotropy") ? number : throw Invalid();
        if (value.ValueKind != JsonValueKind.Object) throw Invalid();
        uint version = ReadNumber("version");
        if (version is not (1 or 2) || value.EnumerateObject().Count() != (version == 1 ? 9 : 10))
            throw Invalid();
        var result = new ThreeCapabilityProfile(ReadNumber("maxTextureSize"), ReadNumber("maxCubemapSize"),
            ReadNumber("maxTextures"), ReadNumber("maxAttributes"), ReadNumber("maxSamples"),
            ReadNumber("uniformVectors"), ReadNumber("maxVaryings"), ReadNumber("anisotropy"))
        {
            ScreenSamples = version == 1 ? null : ReadNumber("screenSamples")
        };
        if (result.ScreenSamples is { } samples && (samples is not (1 or 2 or 4) || samples > result.Samples))
            throw Invalid();
        if (!System.Numerics.BitOperations.IsPow2(result.Samples) || result.Samples > 64 ||
            result.Anisotropy == 1 || result.Anisotropy > TextureSampler.MaximumAnisotropy) throw Invalid();
        return result;
    }

    internal void Require(ThreeCapabilityProfile available, string device)
    {
        void Check(string name, uint required, uint actual)
        {
            if (actual < required)
                throw new RenderContractException("THREE_CAPABILITIES_UNSUPPORTED",
                    $"renderer.capabilities.{name} requires {required} from Cook, but {device} supports {actual}. Re-Cook on the playback GPU.");
        }
        Check("maxTextureSize", TextureSize, available.TextureSize);
        Check("maxCubemapSize", CubeSize, available.CubeSize);
        Check("maxTextures", Textures, available.Textures);
        Check("maxAttributes", Attributes, available.Attributes);
        Check("maxSamples", Samples, available.Samples);
        Check("maxVertexUniforms/maxFragmentUniforms", UniformVectors, available.UniformVectors);
        Check("maxVaryings", Varyings, available.Varyings);
        Check("getMaxAnisotropy()", Anisotropy, available.Anisotropy);
    }
}
