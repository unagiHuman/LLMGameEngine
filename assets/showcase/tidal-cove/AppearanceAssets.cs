using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Small, owned coastal assets and a public opaque Material recipe. All scales are rendering-only.</summary>
internal static class TidalCoveAppearanceAssets
{
    internal enum Kind { Plain, Sand, Rock, Wood }
    private sealed record Maps(Texture2DAsset Albedo, Texture2DAsset Normal, Texture2DAsset Data, float NormalStrength);
    private const int TextureSize = 128;
    private static readonly Maps Plain = new(
        new(1, 1, [255, 255, 255, 255], TextureColorSpace.Srgb),
        new(1, 1, [128, 128, 255, 255], TextureColorSpace.Data),
        new(1, 1, [128, 128, 128, 255], TextureColorSpace.Data), 0);
    private static readonly Maps Sand = CreateMaps(Kind.Sand, .18f);
    private static readonly Maps Stone = CreateMaps(Kind.Rock, .48f);
    private static readonly Maps Timber = CreateMaps(Kind.Wood, .28f);
    internal static Texture2DAsset SandAlbedo => Sand.Albedo;

    /// <summary>Attach all declared slots, including neutral slots for opaque lights and metal.</summary>
    internal static MaterialProgramBinding Attach(MaterialProgramBinding binding, Kind kind)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        var maps = kind switch { Kind.Sand => Sand, Kind.Rock => Stone, Kind.Wood => Timber, _ => Plain };
        var uniforms = binding.Uniforms.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        uniforms["appearanceKind"] = [(float)kind];
        uniforms["appearanceStrength"] = [maps.NormalStrength];
        var textures = binding.Textures.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        textures["appearanceAlbedo"] = maps.Albedo;
        textures["appearanceNormal"] = maps.Normal;
        textures["appearanceData"] = maps.Data;
        return new(binding.ProgramId, uniforms, textures, binding.Lighting, binding.Cubes, binding.Shadows, binding.Fields);
    }

    /// <summary>
    /// Use after MaterialSurface and before the caller's wet colour/roughness response. The same wetness
    /// weakens grain normal; incoming UV tangents are deliberately not used with world projection.
    /// The public Fragment footprint computes explicit texture mips from the projected UV.
    /// </summary>
    internal static ShaderMaterialSurface ApplySurface(RenderShaderBuilder b, ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat> wetness)
    {
        ArgumentNullException.ThrowIfNull(b);
        var g = b.Graph;
        var kind = b.Uniform("appearanceKind", 0f).Expression;
        var strength = b.Uniform("appearanceStrength", 0f).Expression;
        Native(g, "tidalAppearanceAxis", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("kind", ShaderValueType.Float)],
            "kind>2.5&&abs(normal.y)<0.7?float3(0.0,1.0,0.0):" +
            "(abs(normal.y)>=max(abs(normal.x),abs(normal.z))||abs(normal.z)>=abs(normal.x)?float3(1.0,0.0,0.0):float3(0.0,0.0,1.0))");
        var axis = g.Call<ShaderFloat3>("tidalAppearanceAxis", null, ShaderValue.From(surface.Normal), ShaderValue.From(kind));
        Native(g, "tidalAppearanceTangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("axis", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "normalize(axis-normal*dot(axis,normal)/max(dot(normal,normal),0.00000001))");
        var tangent = g.Call<ShaderFloat3>("tidalAppearanceTangent", null, ShaderValue.From(axis), ShaderValue.From(surface.Normal));
        Native(g, "tidalAppearanceBitangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("tangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(cross(normal,tangent))");
        var bitangent = g.Call<ShaderFloat3>("tidalAppearanceBitangent", null, ShaderValue.From(surface.Normal), ShaderValue.From(tangent));
        Native(g, "tidalAppearanceUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
             new("axis", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("kind", ShaderValueType.Float)],
            // A stable box projection is evaluated in world coordinates. The explicit normal-map
            // frame uses the same positive U direction and the cross(normal,U) positive V direction.
            "float2(dot(point,axis),dot(point,normalize(cross(" +
            "(abs(normal.y)>=max(abs(normal.x),abs(normal.z))?float3(0.0,sign(normal.y),0.0):" +
            "abs(normal.z)>=abs(normal.x)?float3(0.0,0.0,sign(normal.z)):float3(sign(normal.x),0.0,0.0)),axis))))" +
            "*(kind<1.5?float2(2.0,2.0):kind<2.5?float2(1.2,1.2):float2(0.6,3.5))");
        var uv = g.Call<ShaderFloat2>("tidalAppearanceUv", null, ShaderValue.From(world), ShaderValue.From(surface.Normal), ShaderValue.From(axis), ShaderValue.From(kind));
        var lod = g.Min(g.Max(ShaderTextureFootprint.MipLevel(g, uv, g.Constant(new Vector2(TextureSize))), g.Constant(0f)), g.Constant(7f));
        var albedo = g.Sample(b.Texture("appearanceAlbedo", Plain.Albedo), uv, lod);
        var mapped = g.Sample(b.Texture("appearanceNormal", Plain.Normal), uv, lod);
        var data = g.Sample(b.Texture("appearanceData", Plain.Data), uv, lod);
        Native(g, "tidalAppearanceNormalStrength", ShaderValueType.Float, ShaderSemantic.None,
            [new("strength", ShaderValueType.Float), new("wet", ShaderValueType.Float), new("kind", ShaderValueType.Float), new("lod", ShaderValueType.Float)],
            // Subpixel grains move into roughness rather than leaving bright, unstable normal spikes.
            "strength*(kind>0.5&&kind<1.5?lerp(1.0,0.28,saturate(wet)):1.0)*saturate((6.5-lod)/3.0)");
        var detailStrength = g.Call<ShaderFloat>("tidalAppearanceNormalStrength", null, ShaderValue.From(strength), ShaderValue.From(wetness), ShaderValue.From(kind), ShaderValue.From(lod));
        var normal = MaterialNormalMapping.ToWorld(g, MaterialNormalMapping.Decode(g, mapped, detailStrength), tangent, bitangent, surface.Normal);
        Native(g, "tidalAppearanceColour", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("base", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("detail", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("kind", ShaderValueType.Float)],
            "float4(base.rgb*detail.rgb*(kind>1.5&&kind<2.5?" +
            "lerp(float3(0.93,0.93,0.92),float3(1.03,1.01,0.95),0.5+0.5*sin(point.y*11.0+0.15*sin(point.x*1.7+point.z*1.3))):float3(1.0,1.0,1.0)),base.a)");
        Native(g, "tidalAppearanceRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("rough", ShaderValueType.Float), new("data", ShaderValueType.Float4), new("kind", ShaderValueType.Float), new("lod", ShaderValueType.Float)],
            "kind<0.5?rough:clamp(rough+(data.x-0.5)*0.13+(kind<1.5?0.025*saturate(lod/7.0):0.0),0.06,0.99)");
        return surface with
        {
            BaseColor = g.Call<ShaderFloat4>("tidalAppearanceColour", null, ShaderValue.From(surface.BaseColor), ShaderValue.From(albedo), ShaderValue.From(world), ShaderValue.From(kind)),
            Roughness = g.Call<ShaderFloat>("tidalAppearanceRoughness", null, ShaderValue.From(surface.Roughness), ShaderValue.From(data), ShaderValue.From(kind), ShaderValue.From(lod)),
            Normal = normal
        };
    }

    /// <summary>Three low-cost variants: smoothly eroded boulders, with shallow strata and asymmetric silhouettes.</summary>
    internal static ForwardMesh CreateRock(string id, int variant)
    {
        if (string.IsNullOrWhiteSpace(id) || variant is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(variant));
        const int slices = 24, rings = 12;
        var positions = new List<Vector3>(); var uvs = new List<Vector2>(); var indices = new List<uint>();
        // Shared spherical-ring vertices retain smooth lighting; duplicate seam UVs are unnecessary
        // because the opaque material is sampled from world projection, not lat-long coordinates.
        positions.Add(Point(0, 0, variant)); uvs.Add(new(.5f, 0));
        for (int ring = 1; ring < rings; ring++) for (int slice = 0; slice < slices; slice++)
        {
            float theta = 2 * MathF.PI * slice / slices, phi = MathF.PI * ring / rings;
            positions.Add(Point(theta, phi, variant)); uvs.Add(new((float)slice / slices, (float)ring / rings));
        }
        uint bottom = (uint)positions.Count; positions.Add(Point(0, MathF.PI, variant)); uvs.Add(new(.5f, 1));
        for (int slice = 0; slice < slices; slice++) indices.AddRange([0, (uint)(1 + slice), (uint)(1 + (slice + 1) % slices)]);
        for (int ring = 0; ring < rings - 2; ring++) for (int slice = 0; slice < slices; slice++)
        {
            uint a = (uint)(1 + ring * slices + slice), b = (uint)(1 + ring * slices + (slice + 1) % slices);
            uint c = a + slices, d = b + slices; indices.AddRange([a, c, b, b, c, d]);
        }
        uint last = (uint)(1 + (rings - 2) * slices);
        for (int slice = 0; slice < slices; slice++) indices.AddRange([last + (uint)slice, bottom, last + (uint)((slice + 1) % slices)]);
        var normals = new Vector3[positions.Count];
        // Orient every triangle outward and average area-weighted face normals. The shape remains
        // star-shaped around its origin, so the centroid dot product is an unambiguous orientation.
        for (int triangle = 0; triangle < indices.Count; triangle += 3)
        {
            int a = (int)indices[triangle], b = (int)indices[triangle + 1], c = (int)indices[triangle + 2];
            var normal = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
            if (Vector3.Dot(normal, positions[a] + positions[b] + positions[c]) < 0)
            { (indices[triangle + 1], indices[triangle + 2]) = (indices[triangle + 2], indices[triangle + 1]); normal = -normal; }
            normals[a] += normal; normals[b] += normal; normals[c] += normal;
        }
        var vertices = new ForwardVertex[positions.Count];
        for (int i = 0; i < vertices.Length; i++) vertices[i] = new(positions[i], Vector3.Normalize(normals[i]), uvs[i]);
        var triangles = indices.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(triangles.AsSpan()));
        var result = new ForwardMesh(id, vertices, triangles, Convert.ToHexStringLower(hash.GetHashAndReset()), "TidalCoveAppearanceAssets/Rock" + variant);
        result.Validate(); return result;
    }

    private static Vector3 Point(float theta, float phi, int variant)
    {
        float s = MathF.Sin(phi), y = MathF.Cos(phi), phase = variant * 1.73f;
        float radius = 1 + .11f * MathF.Sin(theta * 3 + phase) * s * s
            + .065f * MathF.Sin(theta * 5 - y * 4.3f + phase) * s
            + .038f * MathF.Sin(y * 20 + .6f * MathF.Sin(theta * 2 + phase)) * s;
        float width = .84f + variant * .045f, depth = .77f + (2 - variant) * .035f;
        return new(MathF.Cos(theta) * s * radius * width + y * .10f,
            y * (.76f + variant * .045f) + .035f * MathF.Sin(theta * 4 + phase) * s * s,
            MathF.Sin(theta) * s * radius * depth - y * .07f);
    }

    private static Maps CreateMaps(Kind kind, float normalStrength)
    {
        var colour = new byte[TextureSize * TextureSize * 4];
        var normal = new byte[colour.Length]; var data = new byte[colour.Length];
        var heights = new float[TextureSize * TextureSize];
        for (int y = 0; y < TextureSize; y++) for (int x = 0; x < TextureSize; x++)
        {
            float u = (float)x / TextureSize, v = (float)y / TextureSize;
            float low = Noise(u, v, 4, 41), medium = Noise(u, v, 16, 97), grain = Hash(x, y, 271);
            float fine = Noise(u, v, 32, 151), height, shade;
            switch (kind)
            {
                case Kind.Sand:
                    height = .055f * medium + .15f * fine + .27f * grain;
                    shade = .91f + .045f * low + .028f * medium + .022f * grain; break;
                case Kind.Rock:
                    float strata = MathF.Sin(v * 2 * MathF.PI * 9 + .23f * MathF.Sin(u * 2 * MathF.PI * 3));
                    height = .21f * medium + .12f * fine + .055f * strata;
                    shade = .85f + .095f * low + .035f * medium + .018f * strata; break;
                default:
                    float timber = MathF.Sin(v * 2 * MathF.PI * 17 + .62f * MathF.Sin(u * 2 * MathF.PI * 2) + .45f * low);
                    float pore = MathF.Pow(MathF.Max(0, timber), 6);
                    height = .05f * fine + .13f * pore + .025f * medium;
                    shade = .88f + .05f * low - .065f * pore + .025f * medium; break;
            }
            int at = (y * TextureSize + x) * 4;
            colour[at] = Byte(shade); colour[at + 1] = Byte(shade * (kind == Kind.Wood ? .97f : .99f));
            colour[at + 2] = Byte(shade * (kind == Kind.Sand ? .95f : kind == Kind.Wood ? .93f : .97f)); colour[at + 3] = 255;
            data[at] = Byte(.5f + .32f * (medium - .5f) + .12f * (fine - .5f));
            data[at + 1] = Byte(grain); data[at + 2] = 128; data[at + 3] = 255;
            heights[y * TextureSize + x] = height;
        }
        for (int y = 0; y < TextureSize; y++) for (int x = 0; x < TextureSize; x++)
        {
            float Height(int px, int py) => heights[((py + TextureSize) % TextureSize) * TextureSize + (px + TextureSize) % TextureSize];
            float dx = (Height(x + 1, y) - Height(x - 1, y)) * 1.7f, dy = (Height(x, y + 1) - Height(x, y - 1)) * 1.7f;
            var n = Vector3.Normalize(new Vector3(-dx, -dy, 1)); int at = (y * TextureSize + x) * 4;
            normal[at] = Byte(n.X * .5f + .5f); normal[at + 1] = Byte(n.Y * .5f + .5f);
            normal[at + 2] = Byte(n.Z * .5f + .5f); normal[at + 3] = 255;
        }
        Texture2DAsset Texture(byte[] bytes, TextureColorSpace space) => new(TextureSize, TextureSize, bytes, space, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
        return new(Texture(colour, TextureColorSpace.Srgb), Texture(normal, TextureColorSpace.Data), Texture(data, TextureColorSpace.Data), normalStrength);
    }
    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    private static float Hash(int x, int y, uint seed)
    {
        uint value = unchecked((uint)x * 0x9e3779b9u ^ (uint)y * 0x85ebca6bu ^ seed);
        value ^= value >> 16; value = unchecked(value * 0x7feb352du); value ^= value >> 15;
        value = unchecked(value * 0x846ca68bu); value ^= value >> 16;
        return (value & 0x00ffffffu) / 16777215f;
    }
    private static float Noise(float u, float v, int frequency, uint seed)
    {
        float px = u * frequency, py = v * frequency; int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
        float tx = px - x, ty = py - y; tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        float At(int ix, int iy) => Hash((ix % frequency + frequency) % frequency, (iy % frequency + frequency) % frequency, seed);
        float Lerp(float a, float b, float t) => a + (b - a) * t;
        return Lerp(Lerp(At(x, y), At(x + 1, y), tx), Lerp(At(x, y + 1), At(x + 1, y + 1), tx), ty);
    }
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] inputs, string expression)
        => graph.RegisterNative(new(name, type, semantic, inputs, expression, [ShaderStage.Fragment], ["float32"])
        { Source = new("<TidalCoveAppearanceAssets>", Symbol: name) });
}
