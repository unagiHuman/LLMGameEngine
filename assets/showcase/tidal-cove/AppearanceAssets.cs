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
    private const int TextureSize = 64;
    // Sand Data reuses its existing slot for a bounded world contact field. Outside this square it
    // is sampled at a neutral border, never wrapped around the rest of the coast.
    private static readonly Vector2 ContactOrigin = new(-8, -8), ContactSize = new(10, 10);
    private static readonly Maps Plain = new(
        new(1, 1, [255, 255, 255, 255], TextureColorSpace.Srgb),
        new(1, 1, [128, 128, 255, 255], TextureColorSpace.Data),
        new(1, 1, [128, 128, 128, 255], TextureColorSpace.Data), 0);
    private static readonly Maps Sand = CreateMaps(Kind.Sand, .14f);
    private static readonly Maps Stone = CreateMaps(Kind.Rock, .40f);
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
             new("axis", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("kind", ShaderValueType.Float), new("octave", ShaderValueType.Float)],
            // A stable box projection is evaluated in world coordinates. The explicit normal-map
            // frame uses the same positive U direction and the cross(normal,U) positive V direction.
            "kind>0.5&&kind<1.5&&octave>1.5?(point.xz-float2(-8.0,-8.0))/10.0:" +
            "float2(dot(point,axis),dot(point,normalize(cross(" +
            "(abs(normal.y)>=max(abs(normal.x),abs(normal.z))?float3(0.0,sign(normal.y),0.0):" +
            "abs(normal.z)>=abs(normal.x)?float3(0.0,0.0,sign(normal.z)):float3(sign(normal.x),0.0,0.0)),axis))))" +
            "*(kind<1.5?float2(2.0,2.0):kind<2.5?float2(1.2,1.2):float2(0.6,3.5))" +
            "*(octave>0.5?1.613:1.0)+float2(0.055*sin(dot(point,float3(0.31,0.03,0.43)))," +
            "0.047*cos(dot(point,float3(-0.37,0.07,0.19))))+octave*float2(0.371,0.719)");
        ShaderExpr<ShaderFloat2> Uv(float octave) => g.Call<ShaderFloat2>("tidalAppearanceUv", null,
            ShaderValue.From(world), ShaderValue.From(surface.Normal), ShaderValue.From(axis), ShaderValue.From(kind), ShaderValue.From(g.Constant(octave)));
        var uv = Uv(0); var secondaryUv = Uv(1); var dataUv = Uv(2);
        var lod = g.Min(g.Max(ShaderTextureFootprint.MipLevel(g, uv, g.Constant(new Vector2(TextureSize))), g.Constant(0f)),
            g.Constant((float)BitOperations.Log2(TextureSize)));
        ShaderExpr<ShaderFloat> Mip(ShaderExpr<ShaderFloat2> at) => g.Min(g.Max(
            ShaderTextureFootprint.MipLevel(g, at, g.Constant(new Vector2(TextureSize))), g.Constant(0f)), g.Constant(6f));
        var albedoMap = b.Texture("appearanceAlbedo", Plain.Albedo);
        // A second incommensurate scale and a slow world warp break the 64px tile cadence without
        // expanding owned assets. Only Albedo receives the second fetch; grain normals stay filtered.
        var albedo = g.Lerp(g.Sample(albedoMap, uv, lod), g.Sample(albedoMap, secondaryUv, Mip(secondaryUv)), g.Constant(.34f));
        var mapped = g.Sample(b.Texture("appearanceNormal", Plain.Normal), uv, lod);
        var data = g.Sample(b.Texture("appearanceData", Plain.Data), dataUv, Mip(dataUv));
        Native(g, "tidalAppearanceNormalStrength", ShaderValueType.Float, ShaderSemantic.None,
            [new("strength", ShaderValueType.Float), new("wet", ShaderValueType.Float), new("kind", ShaderValueType.Float), new("lod", ShaderValueType.Float)],
            // Subpixel grains move into roughness rather than leaving bright, unstable normal spikes.
            "strength*(kind>0.5&&kind<1.5?lerp(1.0,0.28,saturate(wet)):1.0)*saturate((6.5-lod)/3.0)");
        var detailStrength = g.Call<ShaderFloat>("tidalAppearanceNormalStrength", null, ShaderValue.From(strength), ShaderValue.From(wetness), ShaderValue.From(kind), ShaderValue.From(lod));
        var normal = MaterialNormalMapping.ToWorld(g, MaterialNormalMapping.Decode(g, mapped, detailStrength), tangent, bitangent, surface.Normal);
        Native(g, "tidalAppearanceColour", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("base", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("detail", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("kind", ShaderValueType.Float), new("data", ShaderValueType.Float4)],
            "float4(base.rgb*detail.rgb*(kind>1.5&&kind<2.5?" +
            "lerp(float3(0.88,0.91,0.92),float3(1.04,1.01,0.95),0.5+0.5*sin(point.y*7.0+0.8*sin(point.x*0.83+point.z*0.61)))" +
            "*lerp(0.82,1.0,data.y):kind>0.5&&kind<1.5&&all(point.xz>=float2(-8.0,-8.0))&&all(point.xz<=float2(2.0,2.0))?" +
            "float3(data.z,data.z,data.z):float3(1.0,1.0,1.0)),base.a)");
        Native(g, "tidalAppearanceRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("rough", ShaderValueType.Float), new("data", ShaderValueType.Float4), new("kind", ShaderValueType.Float), new("lod", ShaderValueType.Float)],
            "kind<0.5?rough:clamp(rough+(data.x-0.5)*0.19+(kind<1.5?0.025*saturate(lod/7.0):0.0),0.06,0.99)");
        return surface with
        {
            BaseColor = g.Call<ShaderFloat4>("tidalAppearanceColour", null, ShaderValue.From(surface.BaseColor), ShaderValue.From(albedo), ShaderValue.From(world), ShaderValue.From(kind), ShaderValue.From(data)),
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
        // Low harmonics give separate silhouettes; a weaker cross-axis erosion avoids identical
        // parallel rings. The radial surface remains star-shaped for outward triangle orientation.
        float radius = 1 + .13f * MathF.Sin(theta * 3 + phase) * s * s
            + .075f * MathF.Sin(theta * 5 - y * 3.7f + phase) * s
            + .045f * MathF.Sin(theta * 2 + y * 7.1f - phase) * s * s;
        float width = .81f + variant * .065f, depth = .75f + (2 - variant) * .055f;
        return new(MathF.Cos(theta) * s * radius * width + y * .10f,
            y * (.69f + variant * .055f) + .055f * MathF.Sin(theta * 4 + phase) * s * s,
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
                    // Periodic sediment ridges resolve through the same explicit mip chain as the grains.
                    // These change shading only; the shared terrain remains the authority for water depth.
                    float ridge = MathF.Sin(v * 2 * MathF.PI * 2 + .64f * MathF.Sin(u * 2 * MathF.PI * 2) + .7f * low);
                    float mineral = MathF.Pow(MathF.Max(0, grain - .48f) * 1.92f, 3);
                    height = .095f * ridge + .075f * medium + .09f * fine + .10f * grain + .08f * mineral;
                    shade = .86f + .06f * low + .035f * ridge + .035f * medium - .06f * mineral; break;
                case Kind.Rock:
                    float strata = MathF.Sin((v * 7 + u * 2) * 2 * MathF.PI + 1.7f * low + .6f * medium);
                    float vein = MathF.Pow(MathF.Max(0, strata), 12) * (.4f + .6f * low);
                    height = .12f * medium + .075f * fine + .035f * strata - .05f * vein;
                    shade = .77f + .16f * low + .10f * medium + .075f * vein - .035f * fine; break;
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
            // Rock G carries smooth cavity shading rather than harsh per-texel grain occlusion.
            data[at + 1] = Byte(kind == Kind.Rock ? .55f + .4f * medium + .05f * fine : grain);
            data[at + 2] = kind == Kind.Sand ? Byte(ContactVisibility(
                ContactOrigin + new Vector2((x + .5f) / TextureSize, (y + .5f) / TextureSize) * ContactSize)) : (byte)255;
            data[at + 3] = 255;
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
        Texture2DAsset Texture(byte[] bytes, TextureColorSpace space, TextureAddress address = TextureAddress.Repeat)
            => new(TextureSize, TextureSize, bytes, space, TextureFilter.Linear, address, generateMips: true);
        return new(Texture(colour, TextureColorSpace.Srgb), Texture(normal, TextureColorSpace.Data),
            Texture(data, TextureColorSpace.Data, kind == Kind.Sand ? TextureAddress.Clamp : TextureAddress.Repeat), normalStrength);
    }
    private static float ContactVisibility(Vector2 point)
    {
        // A soft bounded artistic contact term, baked once in the existing 64px Data slot.
        // Actual visibility and lighting still come from Scene Shadow/caustic receiver geometry.
        float visibility = 1;
        foreach (var stone in TidalCoveScene.SeabedStones)
        {
            var delta = point - new Vector2(stone.Position.X, stone.Position.Z);
            float c = MathF.Cos(stone.Rotation.Y), s = MathF.Sin(stone.Rotation.Y);
            var local = new Vector2(delta.X * c - delta.Y * s, delta.X * s + delta.Y * c);
            var normalized = local / new Vector2(stone.Scale.X * 1.07f + .045f, stone.Scale.Z * 1.04f + .045f);
            visibility *= 1 - .23f * MathF.Exp(-Vector2.Dot(normalized, normalized) * 1.65f);
        }
        return Math.Clamp(visibility, .58f, 1);
    }
    /// <summary>
    /// CPU counterpart of the shared Albedo/material response for the bounded offscreen bake.
    /// Explicit lod is a reference footprint, not an inference of the current GPU camera derivatives.
    /// Normal/roughness lighting is evaluated separately by the caller; wetness applies the same
    /// authored .62 sand darkening used after ApplySurface in the visible material recipe.
    /// </summary>
    internal static Vector3 SampleGroundAlbedo(Vector3 world, Vector3 geometricNormal, Kind kind,
        Vector3 baseColor, float wetness, float lod = 2)
    {
        if (!Enum.IsDefined(kind) || !float.IsFinite(world.X + world.Y + world.Z)
            || !float.IsFinite(geometricNormal.X + geometricNormal.Y + geometricNormal.Z)
            || geometricNormal.LengthSquared() < 1e-8f || !float.IsFinite(lod)
            || !float.IsFinite(baseColor.X + baseColor.Y + baseColor.Z) || wetness is < 0 or > 1 || !float.IsFinite(wetness))
            throw new ArgumentOutOfRangeException(nameof(world));
        var maps = kind switch { Kind.Sand => Sand, Kind.Rock => Stone, Kind.Wood => Timber, _ => Plain };
        var a = maps.Albedo.Sample(ProjectUv(world, geometricNormal, kind, 0), lod);
        var z = maps.Albedo.Sample(ProjectUv(world, geometricNormal, kind, 1), lod + MathF.Log2(1.613f));
        var detail = Vector4.Lerp(a, z, .34f);
        float dataLod = kind == Kind.Sand ? MathF.Max(0, lod - MathF.Log2(20)) : lod + MathF.Log2(1.613f);
        var data = maps.Data.Sample(ProjectUv(world, geometricNormal, kind, 2), dataLod);
        var tint = Vector3.One;
        if (kind == Kind.Rock)
        {
            float stripe = .5f + .5f * MathF.Sin(world.Y * 7 + .8f * MathF.Sin(world.X * .83f + world.Z * .61f));
            tint = Vector3.Lerp(new(.88f, .91f, .92f), new(1.04f, 1.01f, .95f), stripe) * (.82f + .18f * data.Y);
        }
        else if (kind == Kind.Sand && world.X is >= -8 and <= 2 && world.Z is >= -8 and <= 2)
            tint = new(data.Z);
        return baseColor * new Vector3(detail.X, detail.Y, detail.Z) * tint * (1 - .38f * wetness);
    }
    private static Vector2 ProjectUv(Vector3 world, Vector3 normal, Kind kind, float octave)
    {
        if (kind == Kind.Sand && octave > 1.5f) return (new Vector2(world.X, world.Z) - ContactOrigin) / ContactSize;
        var axis = kind == Kind.Wood && MathF.Abs(normal.Y) < .7f ? Vector3.UnitY
            : MathF.Abs(normal.Y) >= MathF.Max(MathF.Abs(normal.X), MathF.Abs(normal.Z)) || MathF.Abs(normal.Z) >= MathF.Abs(normal.X)
                ? Vector3.UnitX : Vector3.UnitZ;
        var dominant = MathF.Abs(normal.Y) >= MathF.Max(MathF.Abs(normal.X), MathF.Abs(normal.Z))
            ? new Vector3(0, MathF.Sign(normal.Y), 0) : MathF.Abs(normal.Z) >= MathF.Abs(normal.X)
                ? new Vector3(0, 0, MathF.Sign(normal.Z)) : new Vector3(MathF.Sign(normal.X), 0, 0);
        var uv = new Vector2(Vector3.Dot(world, axis), Vector3.Dot(world, Vector3.Normalize(Vector3.Cross(dominant, axis))));
        uv *= kind is Kind.Plain or Kind.Sand ? new Vector2(2) : kind == Kind.Rock ? new(1.2f) : new(.6f, 3.5f);
        uv *= octave > .5f ? 1.613f : 1;
        return uv + new Vector2(.055f * MathF.Sin(Vector3.Dot(world, new(.31f, .03f, .43f))),
            .047f * MathF.Cos(Vector3.Dot(world, new(-.37f, .07f, .19f)))) + octave * new Vector2(.371f, .719f);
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

/// <summary>Owned periodic Data texels for irregular foam density (R) and small pore/grain
/// attenuation (G), with a separate growing tail-hole level set (B). Coverage and age
/// select sheet, tail and residual appearance; this texture owns neither foam mass nor
/// a fracture graph, and does not move with the elapsed clock.</summary>
internal static class CoastalFoamDetail
{
    internal static FoamDetailTexture Create(int resolution, uint seed, bool irregular = false)
    {
        if (resolution is < 32 or > 256 || (resolution & (resolution - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(resolution));
        var pixels = new byte[resolution * resolution * 4];
        var warpPhases = new Vector4(Random(0, seed ^ 0x68bc21eb), Random(0, seed ^ 0x02e5be93),
            Random(0, seed ^ 0x967a889b), Random(0, seed ^ 0x368cc8b7)) * (2 * MathF.PI);
        var holePhases = new Vector4(Random(0, seed ^ 0xd1b54a35), Random(0, seed ^ 0x94d049bb),
            Random(0, seed ^ 0x369dea0f), Random(0, seed ^ 0xdb4f0b91)) * (2 * MathF.PI);
        var holeSeeds = CreateTailHoleSeeds(seed);
        var openings = irregular ? CreateConnectedOpenings(seed) : [];
        for (int y = 0; y < resolution; y++) for (int x = 0; x < resolution; x++)
        {
            var uv = new Vector2((x + .5f) / resolution, (y + .5f) / resolution);
            var warped = WarpDensity(uv, warpPhases);
            // Coprime integer bands remain periodic at the tile boundary without outlining
            // every Voronoi cell. Coarse density forms irregular masses; the smaller bands
            // cut ragged gaps as the caller's coverage/age erosion threshold grows.
            float density = .48f * PeriodicNoise(warped, 2, seed ^ 0x68bc21eb)
                + .28f * PeriodicNoise(warped, 5, seed ^ 0x02e5be93)
                + .16f * PeriodicNoise(warped, 11, seed ^ 0x967a889b)
                + .08f * PeriodicNoise(warped, 23, seed ^ 0x368cc8b7);
            float ragged = .65f * PeriodicNoise(warped, 17, seed ^ 0x6d2b79f5)
                + .35f * PeriodicNoise(warped, 31, seed ^ 0x85ebca6b);
            float patch = Smooth(.24f, .72f, density + .18f * (ragged - .5f));
            if (irregular)
            {
                // Broad unequal drainage masses survive the Geometry reader's 2x2
                // area mip. Small noise alone cannot change those closed branches.
                float mass = .78f * PeriodicNoise(warped, 2, seed ^ 0x4f1bbcdc)
                    + .14f * PeriodicNoise(warped, 5, seed ^ 0x8a5cd789)
                    + .08f * PeriodicNoise(warped, 11, seed ^ 0x121fd215);
                patch = Smooth(.20f, .74f, mass + .15f * (ragged - .5f));
            }
            // Filled foam with varied small holes and grain, rather than a repeated ring
            // lattice. G is an attenuation in [0,1], so the existing helper's BubbleMean
            // remains its correct unresolved-footprint area average.
            float poreNoise = .60f * PeriodicNoise(uv, 13, seed ^ 0x9e3779b9)
                + .40f * PeriodicNoise(uv, 29, seed ^ 0x27d4eb2d);
            float pore = Smooth(.60f, .77f, poreNoise);
            float grain = .82f + .18f * PeriodicNoise(uv, 43, seed ^ 0xc2b2ae35);
            float bubble = (.14f + .86f * (1 - .90f * pore)) * grain;
            int i = (y * resolution + x) * 4;
            pixels[i] = Byte(patch); pixels[i + 1] = Byte(bubble);
            pixels[i + 2] = Byte(irregular ? ConnectedHoleLevelSet(uv, holePhases, openings, seed)
                : TailHoleLevelSet(uv, holePhases, holeSeeds, seed));
            // A stores the height of a fine porous cap, not alpha. The original
            // RGB coverage/age fields keep their meanings. Raised pore rims and
            // depressed interiors share G, so Fragment's existing four taps can
            // shade them without an additional sampled resource or animated noise.
            float poreWall = 4 * pore * (1 - pore);
            pixels[i + 3] = Byte((.55f * (1 - pore) + .45f * poreWall) * grain);
        }
        // Public owned-texture payload preserves the numerical channel/sampler contract,
        // regenerates the same area mips and needs no engine helper or Shader extension.
        var texture = new Texture2DAsset(resolution, resolution, pixels, TextureColorSpace.Data,
            TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
        return FoamDetailTexture.Load(ForwardTexturePayload.Encode(texture));
    }
    // Two static periodic shears vary the density while retaining an analytic inverse.
    // Each shear has determinant one; unlike simultaneous displacement, the continuous
    // map cannot fold. R keeps this original map. G pores keep their original
    // coordinates; B uses an independently seeded map with the same inverse property.
    private static Vector2 WarpDensity(Vector2 uv, Vector4 phases)
    {
        float u = uv.X + .11f * MathF.Sin(6 * MathF.PI * uv.Y + phases.X)
            + .04f * MathF.Sin(2 * MathF.PI * uv.Y + phases.Y);
        float v = uv.Y + .08f * MathF.Sin(4 * MathF.PI * u + phases.Z)
            + .026f * MathF.Sin(6 * MathF.PI * u + phases.W);
        return new(u, v);
    }
    private readonly record struct TailHoleSeed(Vector2 Centre, Vector2 InverseRadius, float Cos, float Sin);
    private readonly record struct OpeningSegment(Vector2 A, Vector2 B, float RadiusA, float RadiusB);
    private static OpeningSegment[] CreateConnectedOpenings(uint seed)
    {
        // Four unequal meandering openings, with occasional side arms, rather
        // than one ellipse in each grid cell. Whole chains have a single static
        // identity; growing the scalar threshold joins their concave openings.
        var result = new List<OpeningSegment>();
        for (int group = 0; group < 4; group++)
        {
            uint id = (uint)group;
            var start = new Vector2(Random(id, seed ^ 0x853c49e6), Random(id, seed ^ 0xda3e39cb));
            float angle = 2 * MathF.PI * Random(id, seed ^ 0xb9584d1b);
            int pieces = 2 + (int)(3 * Random(id, seed ^ 0xcb1ab31f));
            float total = .17f + .26f * Random(id, seed ^ 0xf13c6d91);
            float radius = .040f + .046f * Random(id, seed ^ 0x536f87a9);
            var a = start;
            float ra = radius * (.55f + .70f * Random(id, seed ^ 0x75f9e03d));
            for (int part = 0; part < pieces; part++)
            {
                uint piece = (uint)(group * 8 + part);
                angle += 1.15f * (Random(piece, seed ^ 0x174ddb91) - .5f);
                float length = total / pieces * (.65f + .70f * Random(piece, seed ^ 0x2d85f019));
                var next = a + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * length;
                float rb = radius * (.60f + .80f * Random(piece, seed ^ 0x673aa26b));
                result.Add(new(a, next, ra, rb));
                if ((group + part) % 3 == 0)
                {
                    float side = angle + (group % 2 == 0 ? 1.2f : -1.4f);
                    var arm = next + new Vector2(MathF.Cos(side), MathF.Sin(side)) * length * .75f;
                    result.Add(new(next, arm, rb * .70f, rb * .40f));
                }
                a = next; ra = rb;
            }
        }
        // Sparse small openings fill some of the dense areas. They are not
        // distributed on a second grid and do not set the coarse topology.
        for (uint id = 0; id < 9; id++)
        {
            var p = new Vector2(Random(id, seed ^ 0x8fe53219), Random(id, seed ^ 0xc7b342f1));
            float r = .017f + .022f * Random(id, seed ^ 0xe26aaf37);
            result.Add(new(p, p, r, r));
        }
        return result.ToArray();
    }
    private static float ConnectedHoleLevelSet(Vector2 uv, Vector4 phases, OpeningSegment[] openings, uint seed)
    {
        float u = uv.X + .065f * MathF.Sin(4 * MathF.PI * uv.Y + phases.X)
            + .025f * MathF.Sin(10 * MathF.PI * uv.Y + phases.Y);
        float v = uv.Y + .055f * MathF.Sin(6 * MathF.PI * u + phases.Z)
            + .020f * MathF.Sin(14 * MathF.PI * u + phases.W);
        var p = new Vector2(u, v); float nearest = float.PositiveInfinity;
        foreach (var opening in openings)
        {
            var delta = p - opening.A;
            delta.X -= MathF.Round(delta.X); delta.Y -= MathF.Round(delta.Y);
            var axis = opening.B - opening.A;
            float length2 = Vector2.Dot(axis, axis);
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
            {
                var d = delta + new Vector2(x, y);
                float t = length2 > 0 ? Math.Clamp(Vector2.Dot(d, axis) / length2, 0, 1) : 0;
                float radius = opening.RadiusA + (opening.RadiusB - opening.RadiusA) * t;
                nearest = MathF.Min(nearest, (d - axis * t).Length() / radius);
            }
        }
        float edge = .70f * PeriodicNoise(p, 11, seed ^ 0x6c8e9cf5)
            + .30f * PeriodicNoise(p, 23, seed ^ 0xb5297a4d);
        return Math.Clamp(.07f + .30f * nearest * (.82f + .36f * edge), 0, 1);
    }
    private static TailHoleSeed[] CreateTailHoleSeeds(uint seed)
    {
        // Nine larger openings and twenty-five smaller openings share one periodic
        // tile. Jitter, unequal radii and rotated anisotropy erase square-cell rows.
        // Growing low-B regions eventually meet, sever white bridges and leave
        // curved branches/islands; no independently animated threshold noise is used.
        var result = new TailHoleSeed[34]; int at = 0;
        void Add(int cells, bool large)
        {
            for (int y = 0; y < cells; y++) for (int x = 0; x < cells; x++)
            {
                uint index = (uint)at;
                float radius = large ? .060f + .065f * Random(index, seed ^ 0xa24baed5)
                    : .016f + .020f * Random(index, seed ^ 0x9fb21c65);
                float aspect = large ? 1.3f + 1.6f * Random(index, seed ^ 0xc13fa9a9)
                    : 1.1f + 1.0f * Random(index, seed ^ 0x91e10da5);
                float rootAspect = MathF.Sqrt(aspect);
                float angle = 2 * MathF.PI * Random(index, seed ^ 0xd192ed03);
                var centre = new Vector2((x + .5f + .84f * (Random(index, seed ^ 0x8cb92baa) - .5f)) / cells,
                    (y + .5f + .84f * (Random(index, seed ^ 0x58f38ded) - .5f)) / cells);
                result[at++] = new(centre, new(1 / (radius * rootAspect), rootAspect / radius),
                    MathF.Cos(angle), MathF.Sin(angle));
            }
        }
        Add(3, true); Add(5, false);
        return result;
    }
    private static float TailHoleLevelSet(Vector2 uv, Vector4 phases, TailHoleSeed[] seeds, uint seed)
    {
        // Sequential periodic shears have determinant one and an explicit inverse:
        // undo v(v,u), then u(u,v). The static material map cannot fold or jump.
        float u = uv.X + .065f * MathF.Sin(4 * MathF.PI * uv.Y + phases.X)
            + .025f * MathF.Sin(10 * MathF.PI * uv.Y + phases.Y);
        float v = uv.Y + .055f * MathF.Sin(6 * MathF.PI * u + phases.Z)
            + .020f * MathF.Sin(14 * MathF.PI * u + phases.W);
        var p = new Vector2(u, v);
        float nearest = float.PositiveInfinity;
        foreach (var site in seeds)
        {
            var delta = p - site.Centre;
            delta.X -= MathF.Round(delta.X); delta.Y -= MathF.Round(delta.Y);
            // Rotated anisotropic distance needs all neighbouring torus images;
            // a nearest-axis wrap alone would create artificial far-field seams.
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
            {
                float dx = delta.X + x, dy = delta.Y + y;
                float a = (dx * site.Cos + dy * site.Sin) * site.InverseRadius.X;
                float b = (-dx * site.Sin + dy * site.Cos) * site.InverseRadius.Y;
                nearest = MathF.Min(nearest, a * a + b * b);
            }
        }
        float ragged = .75f * PeriodicNoise(p, 19, seed ^ 0x6c8e9cf5)
            + .25f * PeriodicNoise(p, 31, seed ^ 0xb5297a4d);
        // A fixed scalar set makes every larger threshold contain the older holes.
        // Low centres seed small holes; distance expands and connects those holes.
        // R/G remain the exact former filled-density and fine-pore texels.
        return Math.Clamp(.07f + .30f * MathF.Sqrt(nearest) * (.83f + .34f * ragged), 0, 1);
    }
    private static float PeriodicNoise(Vector2 uv, int cells, uint seed)
    {
        Vector2 p = uv * cells; int ix = (int)MathF.Floor(p.X), iy = (int)MathF.Floor(p.Y);
        float sx = Fade(p.X - ix), sy = Fade(p.Y - iy);
        float At(int x, int y)
        {
            int wx = (x % cells + cells) % cells, wy = (y % cells + cells) % cells;
            return Random((uint)(wy * cells + wx), seed);
        }
        float a = At(ix, iy), b = At(ix + 1, iy), c = At(ix, iy + 1), d = At(ix + 1, iy + 1);
        return (a + (b - a) * sx) * (1 - sy) + (c + (d - c) * sx) * sy;
    }
    private static float Fade(float t) => t * t * t * (10 + t * (-15 + 6 * t));
    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    private static float Smooth(float low, float high, float value)
    { float t = Math.Clamp((value - low) / (high - low), 0, 1); return t * t * (3 - 2 * t); }
    private static uint Hash(uint value)
    { value ^= value >> 16; value *= 0x7feb352d; value ^= value >> 15; value *= 0x846ca68b; return value ^ (value >> 16); }
    private static float Random(uint site, uint seed) => (Hash(site ^ seed) & 0xffffff) / 16777216f;
}
