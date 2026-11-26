using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardIndoorShadowsProbe(string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        const int width = 1920, height = 1080;
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Sphere());
        var matte = scene.CreateOpaqueMaterial("matte", new(.55f, .4f, .24f, 1), roughness: .56f);
        uint id = 0;
        void Box(Vector3 size, Vector3 position, bool casts = true, float roll = 0)
        {
            var transform = Matrix4x4.CreateScale(size * .5f) * Matrix4x4.CreateRotationZ(roll) * Matrix4x4.CreateTranslation(position);
            scene.AddInstance($"box{++id}", "cube", matte.Id, transform, id, casts);
        }
        Box(new(10, .10f, 8), new(0, -.05f, 0), false);
        Box(new(10, 4, .12f), new(0, 2, -3.8f), false);
        Box(new(.48f, 3.60f, .48f), new(-2, 1.8f, -1.8f));
        Box(new(.44f, 3.60f, .44f), new(2.55f, 1.8f, -1.55f));
        Box(new(2.2f, .15f, 1.2f), new(-.7f, .94f, .20f));
        foreach (float x in new[] { -.84f, .84f })
        foreach (float z in new[] { -.41f, .41f })
            Box(new(.16f, .89f, .16f), new(-.7f + x, .445f, .20f + z));
        var figure = new Vector3(1.25f, 0, -.4f);
        scene.AddInstance($"head{++id}", "sphere", matte.Id, Matrix4x4.CreateScale(.24f) *
            Matrix4x4.CreateTranslation(figure + new Vector3(0, 1.61f, 0)), id, true);
        Box(new(.43f, .54f, .27f), figure + new Vector3(0, 1.14f, 0));
        foreach (float side in new[] { -1f, 1f })
        {
            Box(new(.16f, .88f, .22f), figure + new Vector3(side * .14f, .44f, 0));
            Box(new(.15f, .56f, .19f), figure + new Vector3(side * .31f, 1.08f, 0), roll: side * .2f);
        }
        var lightPosition = new Vector3(-3.7f, 4.5f, 2.6f);
        var lightTarget = new Vector3(.2f, .55f, -.73f);
        var direction = Vector3.Normalize(lightTarget - lightPosition);
        var orthographic = Matrix4x4.CreateOrthographic(12, 12, .2f, 20);
        orthographic.M22 = -orthographic.M22;
        var sunProjection = Matrix4x4.CreateLookAt(lightPosition, lightTarget, Vector3.UnitY) * orthographic;
        ForwardCamera Camera(Vector3 eye, Vector3 aim)
        {
            var camera = ForwardCamera.Create(eye, aim, lightPosition, lightTarget);
            var lens = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
            lens.M22 = -lens.M22;
            return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * lens, LightIntensity = 0, Ambient = .11f };
        }
        scene.AddCamera("view", Camera(new(5.6f, 3.7f, 8.5f), new(0, 1, -.5f)));
        var frame = scene.BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled: false);
        var near = Camera(new(3.8f, 1.25f, 2.6f), new(.5f, .23f, -.3f));
        var paths = TranslucentPaths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height), effects, gpuPresentation: true);
        var original = renderer.CapturePipeline(frame.ToForwardFrameInput()).ColorRgba;
        var lights = new[]
        {
            RenderLight.Directional("sun", -direction, Vector3.One, 2.4f, castShadow: true),
            RenderLight.Point("point", lightPosition, Vector3.One, 75, 20),
            RenderLight.Spot("spot", lightPosition, direction, Vector3.One, 115, 20, .91f * .72f, .91f)
        };
        foreach (var light in lights)
        {
            byte[]? widePcf = null, nearPcf = null;
            foreach (var filter in new[] { ForwardLocalShadowFilter.Pcf, ForwardLocalShadowFilter.PcfSoft })
            {
                var shadow = new ForwardLightShadow(256, NormalBias: .009f, Radius: 4, Near: .2f, Far: 20)
                {
                    Filter = filter,
                    DirectionalProjection = light.Type == RenderLightType.Directional ? sunProjection : null
                };
                var lighting = new ForwardSceneLighting(new RenderLighting([light]), null, null,
                    new Dictionary<string, ForwardLightShadow> { [light.Id] = shadow });
                var lit = frame.WithLighting(lighting).ToForwardFrameInput();
                var sceneDocument = RenderSceneDocument.FromScene(lit.Scene);
                var restored = RenderSceneDocumentJson.Parse(sceneDocument.CanonicalJson);
                if (restored.CanonicalJson != sceneDocument.CanonicalJson)
                    throw new InvalidOperationException("Shadow configuration failed its canonical round-trip.");
                string label = $"{light.Id}-{filter}";
                var wideCapture = renderer.CapturePipeline(lit with { Scene = restored.ToForwardScene() });
                var nearInput = frame.WithCamera(near).WithLighting(lighting).ToForwardFrameInput();
                var nearCapture = renderer.CapturePipeline(nearInput);
                for (int sample = 0; sample < 4; sample++) nearCapture = renderer.CapturePipeline(nearInput);
                if (filter == ForwardLocalShadowFilter.PcfSoft &&
                    (!wideCapture.ColorRgba.SequenceEqual(widePcf!) || !nearCapture.ColorRgba.SequenceEqual(nearPcf!)))
                    throw new InvalidOperationException($"{label} does not match the r187 alias.");
                widePcf = wideCapture.ColorRgba;
                nearPcf = nearCapture.ColorRgba;
                PngCapture.Write(Path.Combine(output, label + "-wide.png"), widePcf, width, height);
                PngCapture.Write(Path.Combine(output, label + "-near.png"), nearPcf, width, height);
                foreach (var timing in nearCapture.PassTimings.Where(t => t.PassId is "shadow-pass" or "forward-pass"))
                    Console.WriteLine($"{label} {timing.PassId} gpu-ms={timing.GpuMilliseconds}");
                if (filter == ForwardLocalShadowFilter.Pcf && light.Type == RenderLightType.Directional)
                    File.WriteAllText(Path.Combine(output, "directional-scene.json"), sceneDocument.CanonicalJson);
            }
        }
        var window = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            int pixel = (y * 64 + x) * 4;
            bool open = x > 4 && x < 59 && y > 4 && y < 59 && Math.Abs(x - 32) > 2 && Math.Abs(y - 32) > 2;
            if (open) { window[pixel] = 255; window[pixel + 1] = 219; window[pixel + 2] = 170; }
            window[pixel + 3] = 255;
        }
        var spot = lights[2];
        var spotLights = new RenderLighting([spot]);
        var windowMap = new Texture2DAsset(64, 64, window, filter: TextureFilter.Linear);
        var windowMaps = new Dictionary<string, Texture2DAsset> { [spot.Id] = windowMap };
        var spotShadow = new Dictionary<string, ForwardLightShadow>
        {
            [spot.Id] = new(256, NormalBias: .009f, Radius: 4, Near: .2f, Far: 20) { Filter = ForwardLocalShadowFilter.Pcf }
        };
        var cookie = new ForwardSceneLighting(spotLights, null, null, spotShadow, windowMaps);
        var cookieInput = frame.WithLighting(cookie).ToForwardFrameInput();
        var cookieDocument = RenderSceneDocument.FromScene(cookieInput.Scene);
        var cookieRestored = RenderSceneDocumentJson.Parse(cookieDocument.CanonicalJson);
        if (cookieRestored.CanonicalJson != cookieDocument.CanonicalJson)
            throw new InvalidOperationException("Spot cookie failed its canonical round-trip.");
        var cookieWide = renderer.CapturePipeline(cookieInput with { Scene = cookieRestored.ToForwardScene() });
        var cookieNearInput = frame.WithCamera(near).WithLighting(cookie).ToForwardFrameInput();
        var cookieNear = renderer.CapturePipeline(cookieNearInput);
        for (int sample = 0; sample < 4; sample++) cookieNear = renderer.CapturePipeline(cookieNearInput);
        PngCapture.Write(Path.Combine(output, "cookie-wide.png"), cookieWide.ColorRgba, width, height);
        PngCapture.Write(Path.Combine(output, "cookie-near.png"), cookieNear.ColorRgba, width, height);
        var bareSpot = renderer.CapturePipeline(frame.WithLighting(new(spotLights)).ToForwardFrameInput());
        var onlyCookie = renderer.CapturePipeline(frame.WithLighting(new(spotLights, null, null, null, windowMaps)).ToForwardFrameInput());
        if (onlyCookie.ColorRgba.SequenceEqual(bareSpot.ColorRgba))
            throw new InvalidOperationException("Projected cookie did not affect a spot light without shadows.");
        foreach (var timing in cookieNear.PassTimings.Where(t => t.PassId is "shadow-pass" or "forward-pass"))
            Console.WriteLine($"cookie {timing.PassId} gpu-ms={timing.GpuMilliseconds}");
        try
        {
            _ = new ForwardSceneLighting(new RenderLighting([lights[0]]), null, null,
                new Dictionary<string, ForwardLightShadow> { ["sun"] = new() { Filter = ForwardLocalShadowFilter.Pcf } });
            throw new InvalidOperationException("Missing directional projection was accepted.");
        }
        catch (RenderContractException error) when (error.Code == "FORWARD_LOCAL_SHADOW_LIGHT_TYPE")
        {
            if (!renderer.CapturePipeline(frame.ToForwardFrameInput()).ColorRgba.SequenceEqual(original))
                throw new InvalidOperationException("Original image changed after a rejected shadow configuration.");
            Console.WriteLine(error.Code + " retained original image");
        }
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        A2Reclaimed(resources);
        return 0;
    }
}
