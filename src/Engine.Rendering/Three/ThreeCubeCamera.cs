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
            if (dimension < 1 || CurrentLimits is { } limits && dimension > limits.Texture ||
                (decimal)dimension * dimension * 6 * 24 > (CurrentDataBudget?.NativeBytes ?? long.MaxValue))
                throw new RenderContractException("THREE_CUBE_SIZE",
                    $"Cube face {dimension}: check the device extent and memory for six faces. GPU budget {CurrentDataBudget?.NativeBytes} bytes.");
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
        private sealed record CubeDraw(CubeCamera Camera, ThreeDraw Selection, N.Vector3 Origin, int Size, TextureLayout Sampler, int Boundary);
        private CubeDraw? requestedCube, cookedCube, acceptedCube;
        private bool cubePrefilter;
        private RenderCubeMaterialInput[] cubeMaterialInputs = [];

        internal void RecordCube(CubeCamera camera, Scene scene, N.Vector3 origin)
        {
            if (requestedCube is not null)
                throw new RenderContractException("THREE_CUBE_ORDER", "CubeCamera.update was already called this frame. Call it once per frame.")
                { Hint = "Skipping the update keeps the last completed capture." };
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
                origin, target.width, target.texture.Layout, commands.Count == 0 ? 0 : commands[^1].CookIndex + 1);
        }

        // KeepSkippedTargets restores omitted Cook slots. A return can also insert
        // a depth/color restore in front of a call. Neither changes the call site.
        private int CubeBoundary(CubeDraw cube)
        {
            int end = cube.Boundary;
            if (returnSteps is not null)
                for (int i = 0; i < cube.Boundary; i++)
                    if (returnSteps[i].Restore is not null) end++;
            // Loaded draws and overlays can be omitted without a Hold entry.
            // Map the Cook slot back to this frame's compacted draw list.
            int next = 0;
            while (next < commands.Count && (commands[next].CookIndex < end || commands[next].Hold)) next++;
            return next;
        }

        private void CheckCubeOrder()
        {
            if (requestedCube is not { } cube) return;
            CheckCubeOrder(cube);
        }

        private void CheckCubeOrder(CubeDraw cube)
        {
            int end = CubeBoundary(cube);
            if (end < commands.Count && commands[end].LoadsTarget)
                throw new RenderContractException("THREE_CUBE_TARGET_LOAD",
                    $"CubeCamera.update splits a loaded raster pass at {commands[end].Id}. Finish the pass before capture.");

            // Numeric quads execute in the source prepass. Never let a cube see
            // a future write just because it ran early on the GPU.
            Dictionary<WebGLRenderTarget, string>? later = null;
            for (int i = end; i < mainDraw; i++)
            {
                var draw = commands[i];
                if (!draw.Hold && draw.Material is not null && draw.Target is { } target)
                    (later ??= []).TryAdd(target, draw.Id);
            }
            if (later is null) return;
            cube.Selection.Scene!.traverse(node =>
            {
                if (node is not Mesh mesh || cube.Selection.Hidden?.Contains(mesh) == true) return;
                if (mesh.material is ShaderMaterial shader)
                {
                    foreach (var name in shader.SamplerNames) Check(shader.SamplerValue(name), name);
                }
                else if (mesh.material is MeshColorMaterial { map: { } map }) Check(map, "map");
            });

            void Check(Texture texture, string name)
            {
                if (TextureTarget(texture) is { } target && later.TryGetValue(target, out string? id))
                    throw new RenderContractException("THREE_CUBE_READ_ORDER",
                        $"CubeCamera.update reads '{name}' before {id}. Finish writing the numeric target before capture.");
            }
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
            if (requestedCube is not { } cube)
            {
                if (acceptedCube is { } prior && prior.Camera.renderTarget.width != prior.Size)
                    throw new RenderContractException("THREE_CUBE_UPDATE_REQUIRED", "Call CubeCamera.update after changing the face size.");
                return;
            }
            if (cookedCube is null || cube.Camera != cookedCube.Camera || cube.Selection.Scene != cookedCube.Selection.Scene)
                throw new RenderContractException("THREE_CUBE_NOT_COOKED", "Record this CubeCamera and Scene in the first animation frame.");
            if (cube.Size != cube.Camera.renderTarget.width || cube.Sampler != cookedCube.Sampler)
                throw new RenderContractException("THREE_CUBE_LAYOUT_CHANGED", "Keep the cooked sampler and resize before CubeCamera.update.");
            acceptedCube = cube;
        }

        private void CheckCubeTexture(CubeRenderTargetTexture texture, string property)
        {
            if (cookedCube?.Camera.renderTarget != texture.Target)
                throw new RenderContractException("THREE_CUBE_NOT_COOKED", $"{property} requires the cube texture produced by the first recorded CubeCamera.update.");
            texture.Target.CheckSampler();
            if (texture.Layout != cookedCube.Sampler || texture.Target.width != acceptedCube?.Size)
                throw new RenderContractException("THREE_CUBE_LAYOUT_CHANGED", "Keep the cooked sampler and resize before CubeCamera.update.");
        }

        private RenderCubeCapture? SceneCube()
        {
            if (acceptedCube is not { } cube) return null;
            var target = cube.Camera.renderTarget;
            int end = CubeBoundary(cube);
            int preceding = 0;
            for (int i = 0; i < end; i++)
                if (commands[i].Scene is not null && !commands[i].LoadsTarget)
                    preceding += i == mainDraw && commands[i].ScreenRect is not null ? 2 : 1;
            return new(CubeId, cube.Origin, cube.Size, requestedCube is not null && animation is not null, ToFloat(cube.Camera.near), ToFloat(cube.Camera.far),
                cubeLayers, Prefilter: cubePrefilter ? new(8, 64) : null)
            {
                CaptureIfMissing = true,
                AfterViews = preceding,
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
