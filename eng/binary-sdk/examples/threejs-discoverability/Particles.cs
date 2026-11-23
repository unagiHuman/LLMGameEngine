using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

sealed partial class ThreeJsExamples
{
    public void Particles()
    {
        var geometry = new GpuBillboardParticleOptions
        {
            AtlasColumns = 1, AtlasRows = 1, InterpolatedAppearance = true, TemporalAppearance = true,
            Shape = new(),
            Emitter = new()
            {
                Capacity = 32, PackStateHistory = true, Seed = 17, Rate = 12, LifetimeSeconds = 2,
                Radius = .22f, Origin = Vector3.Zero, OriginMinimum = new(-1), OriginMaximum = new(1),
                Velocity = new(0, .7f, 0), VelocitySpread = new(.32f, .1f, .22f), Gravity = Vector3.Zero
            }
        };
        byte[] pixels = new byte[16 * 16 * 4];
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            int i = (y * 16 + x) * 4;
            pixels[i] = 255; pixels[i + 1] = 115; pixels[i + 2] = 35;
            var uv = new Vector2(x - 7.5f, y - 7.5f) / 7.5f;
            pixels[i + 3] = (byte)(255 * Math.Clamp(1 - uv.LengthSquared(), 0, 1));
        }
        var atlas = new Texture2DAsset(16, 16, pixels, TextureColorSpace.Data,
            TextureFilter.Linear, TextureAddress.Clamp, generateMips: false);
        var options = new GpuParticleEffectOptions([new("sparks", geometry, new() { RadianceScale = 2 }, atlas)]);
        var clock = new GpuParticleEffectController(options);
        clock.Seek(1.5f);

        // Material slots are named before the scene exists. Bind those same IDs in the owned composition.
        var fields = new ColorPipelineBuilder();
        var binding = GpuParticleEffectAuthoring.Material(options,
            fields.StorageBuffer("sparks-centers", options.StateExtent),
            fields.StorageBuffer("sparks-sorted-slots", options.StateExtent),
            fields.StorageBuffer("sparks-previous-shape", options.StateExtent),
            fields.StorageBuffer("sparks-correspondence", options.StateExtent));
        var scene = new RenderSceneBuilder().AddMesh(GpuParticleEffectAuthoring.CreateMesh("billboards", options))
            .AddMaterial(new("sprite", new(0, 0, 0, 1), 0, .5f, [0, 0, 0, 255],
                new string('0', 64), "ThreeJsExamples.Particles")
                { Blend = ForwardMaterialBlend.Premultiplied, ProgramBinding = binding.MaterialBinding("sprite") })
            .AddInstance("billboards", "billboards", "sprite", Matrix4x4.Identity, 1, false)
            .AddCamera("view", Camera(new(0, .7f, 3), new(0, .7f, 0)));
        Capture("particles", Frame(scene), c =>
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
            var particles = GpuParticleEffectAuthoring.Build(c, "sparks", "billboards", options, clock.Frame());
            c.Material("sprite", GpuParticleEffectAuthoring.Material(particles));
            var view = c.Forward("geometry", "world", "view");
            return TransparentTemporalHistoryAuthoring.BuildFromImage(c, view, view.Color, "particleHistory").Color;
        }, profile: new("windows-vfx", 1, "windows", ["forward-v1"],
            requiredFeatures: ["forward-premultiplied-hdr-v1", ColorPipelinePlan.ForwardMaterialFieldCapability,
                ColorPipelinePlan.ScopedHistoryCapability, MaterialShaderAuthoring.TransparentTemporalCapability]));
    }
}
