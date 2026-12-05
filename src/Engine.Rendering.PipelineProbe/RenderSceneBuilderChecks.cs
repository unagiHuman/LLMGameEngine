using System.Numerics;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ForwardBinding SceneBuilderBinding(string buildHash)
    {
        const string state = "render-scene-builder-fixture";
        return new("render-scene-builder", buildHash, state, Hash(Encoding.UTF8.GetBytes(state)),
            Hash("scene-builder-fixture-assets-v1"u8), 0, 1, 1);
    }

    /// <summary>A game-side scene assembled solely through public ID-based APIs; pass the returned frame to existing GPU checks.</summary>
    private static ForwardFrameInput SceneBuilderInput(string buildHash)
    {
        var texture = new Texture2DAsset(2, 2,
            [255, 255, 255, 255, 80, 160, 255, 255, 80, 160, 255, 255, 255, 255, 255, 255]);
        return new RenderSceneBuilder()
            .AddInstance("fixture/quad", "fixture-quad", "fixture-material", Matrix4x4.CreateScale(1.6f, 1.6f, 1), 101, false)
            .AddMesh(ForwardGeometry.Quad("fixture-quad"))
            .AddOpaqueMaterial("fixture-material", new(.8f, .45f, .2f, 1), textureId: "fixture-texture")
            .AddTexture("fixture-texture", texture)
            .AddCamera("main", ForwardCamera.Patch with { Ambient = 1 })
            .AddDirectionalLight("sun", RenderDirectionalLight.FromCamera(ForwardCamera.Patch) with { Intensity = 0 })
            .AddUi(new(.03f, .03f, .12f, .04f, new(.1f, .2f, .3f, 1)))
            .BuildFrame(SceneBuilderBinding(buildHash), "main", "sun", shadowEnabled: false)
            .ToForwardFrameInput();
    }

    private static void SceneBuilderCpuChecks()
    {
        var binding = SceneBuilderBinding(new string('0', 64));
        var sourceMesh = ForwardGeometry.Quad("mesh-z");
        var sourceMaterial = new ForwardMaterial("material-z", Vector4.One, 0, .5f,
            [48, 96, 192, 255], Hash("scene-material"u8), "RenderSceneBuilderChecks");
        var camera = ForwardCamera.Patch with { Ambient = .4f, Exposure = 1.25f };
        var light = new RenderDirectionalLight(Matrix4x4.Identity, Vector3.UnitZ, new(.7f, .8f, .9f), 3);
        var builder = new RenderSceneBuilder()
            .AddInstance("object-z", "mesh-z", "material-z", Matrix4x4.Identity, 22, false)
            .AddMesh(sourceMesh).AddMesh(ForwardGeometry.Quad("mesh-a"))
            .AddMaterial(sourceMaterial).AddOpaqueMaterial("material-a", new(.1f, .2f, .3f, 1))
            .AddCamera("main", camera).AddCamera("alternate", camera with { Exposure = 2 })
            .AddDirectionalLight("sun", light)
            .AddInstance("object-a", "mesh-a", "material-a", Matrix4x4.CreateTranslation(.1f, 0, 0), 11)
            .AddUi(new(.1f, .1f, .1f, .1f, Vector4.One));
        sourceMesh.Vertices[0].Position = new(999, 999, 999); sourceMesh.Indices[0] = 999;
        sourceMaterial.BaseColorSrgbRgba[0] = 255;
        var frame = builder.BuildFrame(binding, "main", "sun", shadowEnabled: false);
        var exported = frame.ToForwardFrameInput(); ForwardFrameValidation.Validate(exported);
        Check("scene-builder-id-resolution", exported.Scene.Meshes.Select(m => m.Id).SequenceEqual(["mesh-a", "mesh-z"]) &&
            exported.Scene.Materials.Select(m => m.Id).SequenceEqual(["material-a", "material-z"]) &&
            exported.Scene.Instances.Select(i => (i.SourceEntityId, i.ObjectId, i.MeshIndex, i.MaterialIndex)).SequenceEqual(
                [("object-a", 11u, 0, 0), ("object-z", 22u, 1, 1)]),
            "Stable IDs resolve independently of registration order; the instance's source/object identity is preserved.");
        Check("scene-builder-source-ownership", exported.Scene.Meshes[1].Vertices[0].Position.X == -.5f &&
            exported.Scene.Meshes[1].Indices[0] == 0 && exported.Scene.Materials[1].BaseColorSrgbRgba[0] == 48,
            "Mutable caller vertices, indices and texel bytes were copied at registration.");
        Check("scene-builder-camera-light", frame.CameraId == "main" && frame.LightId == "sun" &&
            exported.Scene.Camera.LightIntensity == 3 && exported.Scene.Camera.LightColor == light.Color &&
            exported.Scene.Camera.Ambient == .4f && exported.Scene.Camera.Exposure == 1.25f,
            "Selected ID light overrides only directional fields; camera ambient/exposure retain their values.");
        Check("scene-builder-frame-binding", exported.Binding == binding && !exported.ShadowEnabled && exported.Instanced &&
            frame.MeshCount == 2 && frame.MaterialCount == 2 && frame.InstanceCount == 2,
            "Validated build/simulation identity and requested renderer settings pass through unchanged.");
        exported.Scene.Meshes[1].Vertices[0].Position = Vector3.Zero;
        exported.Scene.Meshes[1].Indices[0] = 3; exported.Scene.Materials[1].BaseColorSrgbRgba[0] = 0;
        exported.Scene.Meshes[0] = sourceMesh; exported.Scene.Instances[0] = exported.Scene.Instances[0] with { World = default };
        exported.Ui[0] = new(0, 0, 1, 1, new(1, 0, 0, 1));
        var second = frame.ToForwardFrameInput();
        Check("scene-builder-export-ownership", second.Scene.Meshes[1].Vertices[0].Position.X == -.5f &&
            second.Scene.Meshes[1].Indices[0] == 0 && second.Scene.Materials[1].BaseColorSrgbRgba[0] == 48 &&
            second.Scene.Meshes[0].Id == "mesh-a" && second.Scene.Instances[0].World.M41 == .1f && second.Ui[0].ColorLinear == Vector4.One,
            "Exported mutable arrays and nested mesh/material arrays cannot mutate a frozen frame.");
        builder.SetTransform("object-z", Matrix4x4.CreateTranslation(.2f, 0, 0)).SetCamera("main", camera with { Exposure = 3 });
        var updated = builder.BuildFrame(binding with { Tick = 1 }, "main", "sun").ToForwardFrameInput();
        Check("scene-builder-snapshot-update", frame.ToForwardFrameInput().Scene.Instances[1].World.M41 == 0 &&
            frame.ToForwardFrameInput().Scene.Camera.Exposure == 1.25f && updated.Scene.Instances[1].World.M41 == .2f &&
            updated.Scene.Camera.Exposure == 3 && updated.Binding.Tick == 1,
            "Presentation updates produce a new frame without mutating prior snapshots or their bindings.");
        var alternate = builder.BuildFrame(binding, "alternate").ToForwardFrameInput();
        Check("scene-builder-camera-selection", alternate.Scene.Camera.Exposure == 2 && alternate.Scene.Camera.LightIntensity == camera.LightIntensity,
            "A different selected camera remains a single view; no explicit light preserves legacy camera light fields.");

        void RejectCode(string name, string code, Action action, params string[] expectedDetail)
        {
            try { action(); }
            catch (RenderContractException error)
            {
                Check(name, error.Code == code && expectedDetail.All(part => error.Message.Contains(part, StringComparison.Ordinal)), error.Message);
                return;
            }
            throw new RenderContractException("VERIFY_REJECTION_" + name);
        }
        RejectCode("scene-builder-duplicate-mesh", "SCENE_BUILDER_DUPLICATE_ID", () => builder.AddMesh(ForwardGeometry.Quad("mesh-a")));
        RejectCode("scene-builder-duplicate-object", "SCENE_BUILDER_OBJECT_ID", () => builder.AddInstance("new", "mesh-a", "material-a", Matrix4x4.Identity, 11));
        RejectCode("scene-builder-zero-object", "SCENE_BUILDER_OBJECT_ID", () => builder.AddInstance("new", "mesh-a", "material-a", Matrix4x4.Identity, 0));
        RejectCode("scene-builder-empty-id", "SCENE_BUILDER_ID", () => builder.AddCamera(" ", camera));
        RejectCode("scene-builder-unknown-camera", "SCENE_BUILDER_REFERENCE", () => builder.BuildFrame(binding, "missing"),
            "camera 'missing'", "register it before use");
        RejectCode("scene-builder-unknown-light", "SCENE_BUILDER_REFERENCE", () => builder.BuildFrame(binding, "main", "missing"));
        RejectCode("scene-builder-invalid-transform", "INSTANCE_INVALID", () => builder.SetTransform("object-z", default));
        RejectCode("scene-builder-light-capability", "SCENE_BUILDER_LIGHT_CAPABILITY", () => builder.AddDirectionalLight("another", light));
        RejectCode("scene-builder-transparent-material", "MATERIAL_UNSUPPORTED", () => builder.AddOpaqueMaterial("transparent", new(1, 1, 1, .5f)));
        RejectCode("scene-builder-data-texture", "SCENE_BUILDER_TEXTURE_UNSUPPORTED", () => builder.AddTexture("data", new(1, 1, [1, 2, 3, 255], TextureColorSpace.Data)));
        Check("scene-builder-alpha-texture", ReferenceEquals(builder.AddTexture("alpha", new(1, 1, [1, 2, 3, 0])), builder),
            "sRGB alpha textures can be registered; each bound material retains its own opacity contract.");
        RejectCode("scene-builder-bad-binding", "FRAME_STATE_HASH", () => builder.BuildFrame(binding with { StateSha256 = new string('f', 64) }, "main"));
        RejectCode("scene-builder-bad-profile", "FRAME_PROFILE", () => builder.BuildFrame(binding, "main", profile: "UnknownTarget"));
        Check("scene-builder-rejection-retains-scene", builder.BuildFrame(binding with { Tick = 1 }, "main", "sun").ToForwardFrameInput().Scene.Instances
            .SequenceEqual(updated.Scene.Instances), "Rejected additions, transform and frame requests leave the last valid scene intact.");

        var unresolved = new RenderSceneBuilder().AddCamera("main", camera)
            .AddMesh(ForwardGeometry.Quad("quad")).AddInstance("object", "quad", "paint", Matrix4x4.Identity, 1);
        RejectCode("scene-builder-unknown-mesh-edit", "SCENE_BUILDER_REFERENCE", () => unresolved.SetInstanceGeometry("object", "missing-mesh"),
            "mesh 'missing-mesh'", "register it once and add instances");
        RejectCode("scene-builder-unknown-material", "SCENE_BUILDER_REFERENCE", () => unresolved.BuildFrame(binding, "main"));
        unresolved.AddOpaqueMaterial("paint", Vector4.One, textureId: "texture");
        RejectCode("scene-builder-unknown-texture", "SCENE_BUILDER_REFERENCE", () => unresolved.BuildFrame(binding, "main"));
        var texture = new Texture2DAsset(2, 1, [0, 0, 0, 255, 255, 255, 255, 255], filter: TextureFilter.Linear, generateMips: true);
        unresolved.AddTexture("texture", texture);
        var textured = unresolved.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("scene-builder-late-reference-recovery", textured.Scene.Materials[0].BaseTexture?.ContentSha256 == texture.ContentSha256 &&
            textured.Scene.Materials[0].ImportTextureSha256 == texture.ContentSha256 && textured.Scene.Instances[0].MaterialIndex == 0,
            "Missing references reject the snapshot; completing declarations allows the same builder to produce a valid frame.");
        Check("scene-builder-material-content-identity", RenderMath.Hash(textured.Scene.Materials[0].AssetSha256) &&
            textured.Scene.Materials[0].AssetSha256 == unresolved.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Materials[0].AssetSha256 &&
            textured.Scene.Materials[0].AssetSha256 != new string('0', 64),
            "Convenience materials have repeatable owned-content identities, including the bound texture.");
        var mip = textured.Scene.Materials[0].BaseTexture!.CopyMip(0); mip[0] = 123;
        Check("scene-builder-texture-ownership", unresolved.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Materials[0].BaseTexture!.CopyMip(0)[0] == 0,
            "Shared Texture2DAsset exposes copied mip pixels and cannot be mutated through a frame.");
        var bounded = new RenderSceneBuilder();
        for (int i = 0; i < 128; i++) bounded.AddMesh(ForwardGeometry.Quad("mesh-" + i));
        RejectCode("scene-builder-existing-asset-bound", "SCENE_BUILDER_CAPACITY", () => bounded.AddMesh(ForwardGeometry.Quad("overflow")));
        var sample = SceneBuilderInput(binding.BuildHash); ForwardFrameValidation.Validate(sample);
        Check("scene-builder-gpu-sample", sample.Scene.Meshes.Length == 1 && sample.Scene.Materials[0].BaseTexture?.Width == 2 &&
            sample.Scene.Instances[0].ObjectId == 101 && sample.Scene.Camera.Ambient == 1 && sample.Scene.Camera.LightIntensity == 0,
            "Public API fixture is a valid textured, GPU-visible quad with bounded UI and independently selected camera/light.");
    }
}
