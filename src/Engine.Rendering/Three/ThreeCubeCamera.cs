using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class CubeRenderTargetTexture : Texture
    {
        internal CubeRenderTargetTexture(WebGLCubeRenderTarget target) => Target = target;
        internal WebGLCubeRenderTarget Target { get; }
        public TextureType type => Target.type;
    }

    public sealed class WebGLCubeRenderTarget
    {
        public int width { get; private set; }
        public int height => width;
        public TextureType type { get; }
        public CubeRenderTargetTexture texture { get; }

        public WebGLCubeRenderTarget(double size, WebGLRenderTargetOptions? options = null)
        {
            options ??= new();
            if (!options.depthBuffer || options.depthOnly || options.depthTexture is not null || options.format != RGBAFormat ||
                options.type is not (UnsignedByteType or FloatType or HalfFloatType))
                throw new RenderContractException("THREE_CUBE_FORMAT", "Cube capture requires RGBA and a host-owned depth buffer.");
            type = options.type;
            texture = new(this)
            {
                mapping = CubeReflectionMapping,
                generateMipmaps = options.generateMipmaps,
                minFilter = options.minFilter,
                magFilter = options.magFilter,
                wrapS = options.wrapS,
                wrapT = options.wrapT
            };
            setSize(size);
            CheckSampler();
            resourceRegistration?.CubeTargets.Add(this);
        }

        public void setSize(double size)
        {
            int dimension = FloorToInt(size);
            if (dimension < 1 || dimension > RenderCubeCapture.DeviceBudgetMaximumFaceSize || !N.BitOperations.IsPow2(dimension))
                throw new RenderContractException("THREE_CUBE_SIZE", "WebGLCubeRenderTarget size must be a power of two up to 512.");
            width = dimension;
        }

        internal void CheckSampler()
        {
            if (texture.mapping != CubeReflectionMapping || texture.colorSpace is not (NoColorSpace or LinearSRGBColorSpace))
                throw new RenderContractException("THREE_CUBE_MAPPING", "Use CubeReflectionMapping with a linear cube color space.");
            if (texture.wrapS != ClampToEdgeWrapping || texture.wrapT != ClampToEdgeWrapping || texture.magFilter != LinearFilter ||
                texture.minFilter != (texture.generateMipmaps ? LinearMipmapLinearFilter : LinearFilter))
                throw new RenderContractException("THREE_CUBE_SAMPLER", "Use linear clamp for a cube and LinearMipmapLinearFilter when generating mipmaps.");
        }
    }

    public sealed class CubeCamera : Object3D
    {
        public double near { get; }
        public double far { get; }
        public WebGLCubeRenderTarget renderTarget { get; }

        public CubeCamera(double near, double far, WebGLCubeRenderTarget renderTarget)
        {
            ArgumentNullException.ThrowIfNull(renderTarget);
            if (!float.IsFinite(ToFloat(near)) || !float.IsFinite(ToFloat(far)) || ToFloat(near) <= 0 || ToFloat(far) <= ToFloat(near))
                throw new RenderContractException("THREE_CUBE_CAMERA", "CubeCamera requires finite 0 < near < far.");
            (this.near, this.far, this.renderTarget) = (near, far, renderTarget);
        }

        public void update(WebGLRenderer renderer, Scene scene)
        {
            ArgumentNullException.ThrowIfNull(renderer);
            ArgumentNullException.ThrowIfNull(scene);
            RefreshAncestors();
            var basis = World;
            basis.Translation = N.Vector3.Zero;
            if (basis != N.Matrix4x4.Identity)
                throw new RenderContractException("THREE_CUBE_CAMERA_TRANSFORM", "CubeCamera uses a translation-only world transform.");
            renderer.RecordCube(this, scene, World.Translation);
        }
    }

    public sealed partial class WebGLRenderer
    {
        private const string CubeId = "threeCube";
        private sealed record CubeDraw(CubeCamera Camera, ThreeDraw Selection, N.Vector3 Origin, int Size, TextureLayout Sampler);
        private CubeDraw? requestedCube, cookedCube, acceptedCube;
        private bool cubePrefilter;
        private RenderCubeMaterialInput[] cubeMaterialInputs = [];

        internal void RecordCube(CubeCamera camera, Scene scene, N.Vector3 origin)
        {
            if (requestedCube is not null || commands.Count != 0)
                throw new RenderContractException("THREE_CUBE_ORDER", requestedCube is not null
                    ? "CubeCamera.update was already called this frame. Call it once per frame."
                    : $"CubeCamera.update was called after draw 1 ({commands[0].Label}). Call it once before the scene and fullscreen draws of the frame.")
                {
                    Hint = "The cube pass runs first in the frame. Move cubeCamera.update to the start of the frame, before numeric FullScreenQuad steps " +
                        "(they keep their own order after it); or call it only on frames that need a new capture, since skipping it keeps the last capture."
                };
            if (!RenderMath.Finite(origin))
                throw new RenderContractException("THREE_CUBE_CAMERA", "CubeCamera.position must be finite.");
            if (scene.overrideMaterial is not null)
                throw new RenderContractException("THREE_OVERRIDE_MATERIAL", "CubeCamera.update does not draw Scene.overrideMaterial.")
                { Hint = "Set scene.overrideMaterial = null before cubeCamera.update and restore it after." };
            var target = camera.renderTarget;
            target.CheckSampler();
            N.Vector4? clear = scene.background switch
            {
                Color background => new N.Vector4(background.value, 1),
                HDRTexture => null,
                null => clearValue ?? new N.Vector4(0, 0, 0, 1),
                _ => throw new RenderContractException("THREE_CUBE_BACKGROUND", "Use a Color or the main scene's HDR background for cube capture.")
            };
            requestedCube = new(camera, new(CubeId, null, scene, null, null, clear) { Hidden = HiddenMeshes(scene, camera) },
                origin, target.width, target.texture.Layout);
        }

        private void FreezeCube()
        {
            cookedCube = requestedCube;
            if (cookedCube is not { } cube) return;
            if (createdResources is { } resources && !resources.CubeTargets.Contains(cube.Camera.renderTarget))
                throw new RenderContractException("THREE_CUBE_OWNERSHIP", "Create WebGLCubeRenderTarget inside this ThreeScene.Create().");
            acceptedCube = cube;
            usesOffscreenCameras = true;
        }

        private void AcceptCube()
        {
            if (requestedCube is not { } cube) return;
            if (cookedCube is null || cube.Camera != cookedCube.Camera || cube.Selection.Scene != cookedCube.Selection.Scene)
                throw new RenderContractException("THREE_CUBE_NOT_COOKED", "Record this CubeCamera and Scene in the first animation frame.");
            if (cube.Size != cookedCube.Size || cube.Sampler != cookedCube.Sampler)
                throw new RenderContractException("THREE_CUBE_LAYOUT_CHANGED", "Set cube size and sampler before Cook.");
            acceptedCube = cube;
        }

        private void CheckCubeTexture(CubeRenderTargetTexture texture, string property)
        {
            if (cookedCube?.Camera.renderTarget != texture.Target)
                throw new RenderContractException("THREE_CUBE_NOT_COOKED", $"{property} requires the cube texture produced by the first recorded CubeCamera.update.");
            texture.Target.CheckSampler();
            if (texture.Layout != cookedCube.Sampler || texture.Target.width != cookedCube.Size)
                throw new RenderContractException("THREE_CUBE_LAYOUT_CHANGED", "Set cube size and sampler before Cook.");
        }

        private RenderCubeCapture? SceneCube()
        {
            if (acceptedCube is not { } cube) return null;
            var target = cube.Camera.renderTarget;
            return new(CubeId, cube.Origin, cube.Size, requestedCube is not null && animation is not null, ToFloat(cube.Camera.near), ToFloat(cube.Camera.far),
                cubeLayers, Prefilter: cubePrefilter ? new(8, 64) : null)
            {
                CaptureIfMissing = true,
                GenerateMipmaps = cube.Sampler.Mip,
                SampleColorFormat = target.type switch
                {
                    HalfFloatType => RenderViewColorFormat.Rgba16Float,
                    UnsignedByteType => RenderViewColorFormat.Rgba8Unorm,
                    _ => RenderViewColorFormat.Rgba32Float
                },
                ClearColor = cube.Selection.ClearColor
            };
        }
    }
}
