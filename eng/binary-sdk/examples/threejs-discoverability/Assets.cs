using System.Numerics;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Assets;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

sealed partial class ThreeJsExamples
{
    public void Gltf()
    {
        // The bundled Fox is rigged. Derive an in-memory static bind-pose asset for the static API.
        var asset = GltfSceneImporter.Import(StaticFox());
        var scene = new RenderSceneBuilder().AddCamera("view", Camera(new(2, 1.4f, 3), new(0, .5f, 0)));
        using var model = GltfRenderBinding.Register(asset, scene, "fox");
        using var fox = model.Instantiate("fox", Matrix4x4.CreateScale(.015f));
        Capture("gltf", Frame(scene));

        // A per-material adapter is passed to the static binding. This example keeps base color.
        // An adapter can instead bind a game-authored typed material program to consume other maps.
        var adapted = new RenderSceneBuilder();
        using var custom = GltfRenderBinding.Register(asset, adapted, "custom", (material, id) =>
        {
            Texture2DAsset? texture = material.BaseColorTexture is { } info
                ? asset.Textures[info.TextureIndex].Image.ToTexture(TextureColorSpace.Srgb, ignoreAlpha: true) : null;
            return new(id, material.BaseColor, material.Metallic, Math.Max(.045f, material.Roughness),
                [255, 255, 255, 255], asset.ContentSha256, "game-material-adapter")
                { BaseTexture = texture };
        });
        using var customFox = custom.Instantiate("customFox");
    }

    private byte[] StaticFox()
    {
        byte[] glb = File.ReadAllBytes(Model("scene-animation-mixer", "Fox.glb"));
        int jsonBytes = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        var json = JsonNode.Parse(glb.AsSpan(20, jsonBytes))!.AsObject();
        json.Remove("animations");
        json.Remove("skins");
        foreach (var node in json["nodes"]!.AsArray()) node!.AsObject().Remove("skin");
        foreach (var mesh in json["meshes"]!.AsArray())
        foreach (var primitive in mesh!["primitives"]!.AsArray())
        {
            var attributes = primitive!["attributes"]!.AsObject();
            attributes.Remove("JOINTS_0");
            attributes.Remove("WEIGHTS_0");
        }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) json.WriteTo(writer);
        byte[] encoded = stream.ToArray();
        int paddedLength = (encoded.Length + 3) & ~3;
        byte[] result = new byte[20 + paddedLength + glb.Length - 20 - jsonBytes];
        glb.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), paddedLength);
        result.AsSpan(20, paddedLength).Fill((byte)' ');
        encoded.CopyTo(result, 20);
        glb.AsSpan(20 + jsonBytes).CopyTo(result.AsSpan(20 + paddedLength));
        return result;
    }

    public void Animation()
    {
        var scene = new RenderSceneBuilder().AddCamera("view", Camera(new(2, 1.45f, 4.1f), new(0, .65f, 0)));
        var fox = GltfSceneImporter.ImportFile(Model("scene-animation-mixer", "Fox.glb"), new(IncludeSkinsAndAnimations: true));
        using var left = GltfAnimatedInstance.Register(fox, scene, "fox",
            Matrix4x4.CreateScale(.015f) * Matrix4x4.CreateTranslation(-.9f, 0, 0), 1);
        var mixer = new GltfAnimationMixer(fox);
        mixer.Crossfade(1, .6);
        mixer.Advance(.3);
        mixer.Apply(left); // GltfAnimatedInstance applies CpuSkinning to its owned mesh.

        var cesium = GltfSceneImporter.ImportFile(Model("scene-skeletal", "CesiumMan.glb"), new(IncludeSkinsAndAnimations: true));
        using var right = GltfAnimatedInstance.Register(cesium, scene, "person", Matrix4x4.CreateTranslation(.9f, 0, 0), 10);
        var player = new GltfAnimationPlayer(cesium);
        player.Advance(.5);
        player.Apply(right);
        Capture("animation", Frame(scene));
    }

    public void Texture()
    {
        // 2x2 PNG generated for this example, with opaque red, green, blue and white pixels.
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAEklEQVR4nGP4z8DwHwyBNBgAAEnICfdF2pVUAAAAAElFTkSuQmCC");
        var texture = ImageAssetCooker.Cook(png).ToTexture(TextureColorSpace.Srgb,
            TextureFilter.Nearest, TextureAddress.Repeat, generateMips: true);
        if (texture.MipCount != 2) throw new InvalidOperationException("Expected two mip levels.");

        var quad = ForwardGeometry.Quad();
        for (int i = 0; i < quad.Vertices.Length; i++)
        {
            var uv = quad.Vertices[i].Uv;
            quad.Vertices[i].Uv = new(uv.X * 3, (1 - uv.Y) * 3);
        }
        var scene = new RenderSceneBuilder().AddMesh(quad)
            .AddCamera("view", Camera(new(0, 0, 3), Vector3.Zero, .7f));
        var handle = scene.CreateTexture("checker", texture);
        scene.CreateOpaqueMaterial("image", Vector4.One, texture: handle);
        scene.AddInstance("image", quad.Id, "image", Matrix4x4.CreateScale(1.45f), 1, false);
        Capture("texture", Frame(scene));
    }

    public void Text()
    {
        var raster = WindowsTextRasterizer.Cook("World label", new(FontSize: 36, Width: 256, Height: 64));
        var quad = ForwardGeometry.Quad();
        var placement = Matrix4x4.CreateScale(2.6f, .65f, 1);
        for (int i = 0; i < quad.Vertices.Length; i++)
        {
            quad.Vertices[i].Position = Vector3.Transform(quad.Vertices[i].Position, placement);
            quad.Vertices[i].Uv.Y = 1 - quad.Vertices[i].Uv.Y;
        }
        var shader = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var glyph = graph.Sample(shader.Texture("glyph", raster.Texture), uv, graph.Constant(0f));
        var white = graph.Constant(Vector3.One, ShaderSemantic.LinearColor);
        var surface = shader.MaterialSurface() with
        {
            BaseColor = graph.Compose(white, graph.Component(glyph, 3)),
            LightingRadiance = white
        };
        var label = shader.BuildPremultipliedSurface("label", surface);
        var scene = new RenderSceneBuilder().AddMesh(quad)
            .AddMaterial(new("label", Vector4.One, 0, .5f, [255, 255, 255, 255],
                raster.Texture.ContentSha256, "ThreeJsExamples.Text")
                { Blend = ForwardMaterialBlend.Premultiplied, ProgramBinding = label.MaterialBinding("label") })
            .AddInstance("label", "quad", "label", Matrix4x4.Identity, 1, false)
            .AddCamera("view", Camera(new(1.2f, .9f, 4), Vector3.Zero, .7f));
        Capture("text", Frame(scene), c =>
        {
            c.Material("label", label);
            return Forward(c);
        }, profile: new("windows-label", 1, "windows", ["forward-v1"],
            requiredFeatures: ["forward-premultiplied-hdr-v1"]));
    }
}
