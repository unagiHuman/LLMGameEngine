using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>A render-only stage for inspecting HDR highlights, color, silhouettes and scaling.</summary>
internal static class PipelineDemoScene
{
    private const string State = "render-only/pipeline-demo/v1";
    private static readonly string StateHash = Hash(State);

    public static ForwardFrameInput Create(string buildHash, float angle,Texture2DAsset? texture=null)
    {
        if (!RenderMath.Hash(buildHash)) throw new RenderContractException("PIPELINE_DEMO_BUILD_HASH");
        if (!float.IsFinite(angle)) throw new RenderContractException("PIPELINE_DEMO_ANGLE");
        angle = MathF.IEEERemainder(angle, MathF.Tau);

        // Existing primitives use Y-up, a unit-radius sphere and a cube with corners at +/-1.
        // Fresh arrays keep each returned scene independent of subsequent demo frames.
        ForwardMesh[] meshes = [
            ForwardGeometry.Ground("demo-floor"),
            ForwardGeometry.Sphere("demo-sphere"),
            ForwardGeometry.Cube("demo-cube")
        ];
        ForwardMaterial[] materials = [
            Material("floor", new(.012f, .019f, .030f, 1), 0, .92f,
                "linear=.012,.019,.030,1;metallic=0;roughness=.92"),
            Material("orange", new(1, .075f, .012f, 1), .12f, .22f,
                "linear=1,.075,.012,1;metallic=.12;roughness=.22"),
            Material("cyan", new(.018f, .52f, 1, 1), .08f, .32f,
                "linear=.018,.52,1,1;metallic=.08;roughness=.32"),
            Material("magenta", new(.70f, .018f, .22f, 1), .18f, .18f,
                "linear=.70,.018,.22,1;metallic=.18;roughness=.18"),
            Material("ivory", new(1, .93f, .75f, 1), 0, .40f,
                "linear=1,.93,.75,1;metallic=0;roughness=.40")
        ];

        if(texture is not null)materials=materials.Select(m=>m with{BaseTexture=texture,AssetSha256=Hash(m.AssetSha256+";texture="+texture.ContentSha256)}).ToArray();
        ForwardInstance[] instances = [
            new(1, 0, 0, Matrix4x4.CreateScale(1.5f), false, "demo/floor"),
            new(2, 1, 1,
                Matrix4x4.CreateScale(.95f) * Matrix4x4.CreateRotationY(angle) *
                Matrix4x4.CreateTranslation(-1.35f, 1.02f + .06f * MathF.Sin(angle), .30f),
                true, "demo/orange-sphere"),
            new(3, 2, 2,
                Matrix4x4.CreateScale(.74f) * Matrix4x4.CreateRotationX(.12f) *
                Matrix4x4.CreateRotationZ(.28f) * Matrix4x4.CreateRotationY(angle + .30f) *
                Matrix4x4.CreateTranslation(1.10f, 1.16f, -.12f),
                true, "demo/cyan-cube"),
            new(4, 1, 3,
                Matrix4x4.CreateScale(.48f) * Matrix4x4.CreateRotationY(-angle) *
                Matrix4x4.CreateTranslation(.60f, .50f, 1.55f),
                true, "demo/magenta-sphere"),
            // Narrow, oblique silhouettes expose stair-stepping at the lower render resolution.
            new(5, 2, 4,
                Matrix4x4.CreateScale(.045f, .95f, .045f) * Matrix4x4.CreateRotationZ(-.52f) *
                Matrix4x4.CreateTranslation(-.65f, 1.45f, -1.65f),
                true, "demo/ivory-diagonal"),
            new(6, 2, 2,
                Matrix4x4.CreateScale(.040f, .70f, .040f) * Matrix4x4.CreateRotationZ(.62f) *
                Matrix4x4.CreateTranslation(.35f, 1.40f, -1.80f),
                true, "demo/cyan-diagonal")
        ];
        var camera = ForwardCamera.Create(new(4.10f, 3.30f, 7.0f), new(0, 1.05f, 0),
            new(-3, 7, 4), Vector3.Zero) with {
            LightColor = new(1, .96f, .90f), LightIntensity = 14, Ambient = .06f, Exposure = 1
        };
        string assetHash = Hash(string.Join('\n', meshes.Select(m => m.Id + "=" + m.AssetSha256)
            .Concat(materials.Select(m => m.Id + "=" + m.AssetSha256))));
        var binding = new ForwardBinding("pipeline-demo", buildHash, State, StateHash, assetHash, 0, 1, 1);

        // Angle changes presentation matrices only; this identity is not a Simulation checkpoint.
        return new(binding, new(meshes, materials, instances, camera), "Desktop", true, true, []);
    }

    private static ForwardMaterial Material(string id, Vector4 color, float metallic, float roughness,
        string description) => new("demo-" + id, color, metallic, roughness, [255, 255, 255, 255],
            Hash("pipeline-demo-material-v1;" + description + ";texture-srgb=ffffffff"),
            "PipelineDemoScene.Create/" + id);

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
