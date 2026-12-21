using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three.Addons
{
    public sealed class ReflectorOptions
    {
        /// <summary>Tint multiplied with the reflection: an int (0x889999) or a THREE.Color.</summary>
        public object? color { get; init; }
        public double textureWidth { get; init; } = 512;
        public double textureHeight { get; init; } = 512;
        /// <summary>Moves the clip plane along the normal so geometry touching the mirror does not leak into the reflection.</summary>
        public double clipBias { get; init; }
        /// <summary>Accepted for source compatibility; the reflection target is not multisampled.</summary>
        public double multisample { get; init; } = 4;
    }

    public sealed class WaterOptions
    {
        public double textureWidth { get; init; } = 512;
        public double textureHeight { get; init; } = 512;
        /// <summary>A tangent-space normal map (RepeatWrapping) whose scrolling layers make the waves.</summary>
        public THREE.Texture? waterNormals { get; init; }
        public THREE.Vector3? sunDirection { get; init; }
        /// <summary>An int (0xffffff) or a THREE.Color.</summary>
        public object? sunColor { get; init; }
        public object? waterColor { get; init; }
        public double distortionScale { get; init; } = 20;
        /// <summary>Surface opacity; the shader uniform is <c>uniforms["waterAlpha"]</c> (a fixed name kept for saved programs).</summary>
        public double alpha { get; init; } = 1;
        /// <summary>Normal map tiling: larger values give smaller waves.</summary>
        public double size { get; init; } = 1;
        public double clipBias { get; init; }
        /// <summary>Accepted for source compatibility; scene fog is not applied to the water surface.</summary>
        public bool fog { get; init; }
    }

    /// <summary>
    /// A planar mirror. Each <c>renderer.render(scene, camera)</c> that contains it first draws the scene from the camera
    /// reflected in the mirror plane into a private target (the mirror itself hidden, geometry behind the plane clipped
    /// by an oblique near plane), then the mirror samples that image through the reflected camera's projection.
    /// The mirror's front is the geometry's +Z side (a PlaneGeometry rotated with rotation.x = -π/2 faces +Y).
    /// </summary>
    public class Reflector : THREE.Mesh
    {
        private protected readonly THREE.WebGLRenderTarget target;
        private readonly THREE.PerspectiveCamera virtualCamera = new();
        private readonly THREE.Vector3 lookTarget = new();
        private protected readonly double bias;
        private readonly THREE.Matrix4 textureMatrix;
        internal static int Live;

        public Reflector(THREE.BufferGeometry geometry, ReflectorOptions? options = null)
            : this(geometry, NewTarget((options ??= new()).textureWidth, options.textureHeight), options.clipBias,
                target => MirrorMaterial(target, options.color)) { }

        private protected Reflector(THREE.BufferGeometry geometry, THREE.WebGLRenderTarget target, double clipBias,
            Func<THREE.WebGLRenderTarget, THREE.ShaderMaterial> material)
            : base(geometry, material(target))
        {
            if (!double.IsFinite(clipBias))
                throw new RenderContractException("THREE_REFLECTOR_VALUE", "Reflector clipBias must be finite.");
            this.target = target;
            bias = clipBias;
            textureMatrix = (THREE.Matrix4)this.material.uniforms["textureMatrix"].rawValue!;
            if (this is not ReflectorForSSRPass) Interlocked.Increment(ref Live);
        }

        private protected static THREE.WebGLRenderTarget NewTarget(double width, double height) => new(width, height);

        private static THREE.ShaderMaterial MirrorMaterial(THREE.WebGLRenderTarget target, object? color) => new(new()
        {
            uniforms = new()
            {
                ["color"] = new(ToColor(color, 0x7f7f7f)),
                ["tDiffuse"] = new(target.texture),
                ["textureMatrix"] = new(new THREE.Matrix4()),
            },
            vertexShader = MirrorVertex,
            fragmentShader = MirrorFragment,
        });

        public new THREE.ShaderMaterial material => (THREE.ShaderMaterial)base.material;
        public THREE.PerspectiveCamera camera => virtualCamera;
        public THREE.WebGLRenderTarget getRenderTarget() => target;

        public void dispose()
        {
            if (this is not ReflectorForSSRPass) Interlocked.Decrement(ref Live);
        }

        internal static THREE.Color ToColor(object? value, int fallback) => value switch
        {
            null => new THREE.Color(fallback),
            int hex => new THREE.Color(hex),
            THREE.Color color => color,
            _ => throw new RenderContractException("THREE_REFLECTOR_VALUE", "Use an int such as 0x889999 or a THREE.Color for a color option.")
        };

        /// <summary>Record the reflected view into the private target. Called by the renderer before the viewing camera's draw.</summary>
        internal void Record(THREE.WebGLRenderer renderer, THREE.Scene scene, THREE.PerspectiveCamera viewer)
        {
            RefreshAncestors();
            var world = World;
            var normal = N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitZ, world));
            var point = world.Translation;
            if (!RenderMath.Finite(normal) || !RenderMath.Finite(point))
                throw new RenderContractException("THREE_REFLECTOR_TRANSFORM", "Reflector requires a finite, non-degenerate world transform.");

            viewer.RefreshAncestors();
            var eye = viewer.World;
            var eyePosition = eye.Translation;
            var look = eyePosition + N.Vector3.Normalize(N.Vector3.TransformNormal(-N.Vector3.UnitZ, eye));
            var upVector = N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitY, eye));
            N.Vector3 ReflectPoint(N.Vector3 p) => p - 2 * N.Vector3.Dot(p - point, normal) * normal;
            N.Vector3 ReflectVector(N.Vector3 v) => v - 2 * N.Vector3.Dot(v, normal) * normal;

            // A proper (non-mirrored) camera at the reflected eye looking at the reflected target: its image of the
            // scene, projected back onto the mirror surface, is the reflection, and triangle winding is unchanged.
            virtualCamera.position.set(ReflectPoint(eyePosition));
            virtualCamera.up.set(ReflectVector(upVector));
            virtualCamera.lookAt(lookTarget.set(ReflectPoint(look)));
            (virtualCamera.fov, virtualCamera.aspect, virtualCamera.near, virtualCamera.far) = (viewer.fov, viewer.aspect, viewer.near, viewer.far);
            virtualCamera.zoom = viewer.zoom;
            virtualCamera.updateProjectionMatrix();
            var view = virtualCamera.View();
            var projection = this is ReflectorForSSRPass ? viewer.projectionMatrix.value : virtualCamera.projectionMatrix.value;

            // uv = 0.5 * clip.xy / clip.w + 0.5 (row-vector form: world * view * projection * bias).
            var toUv = new N.Matrix4x4(.5f, 0, 0, 0, 0, .5f, 0, 0, 0, 0, 1, 0, .5f, .5f, 0, 1);
            textureMatrix.set(view * projection * toUv);

            // Oblique near plane (Lengyel 2005): replace the depth row so the near plane is the mirror plane in view
            // space, keeping only geometry on the viewer's side. Points P kept satisfy dot(C, P) >= 0.
            var planeNormal = N.Vector3.Normalize(N.Vector3.TransformNormal(normal, view));
            var planePoint = N.Vector3.Transform(point + normal * (float)bias, view);
            var clipPlane = new N.Vector4(planeNormal, -N.Vector3.Dot(planeNormal, planePoint));
            var oblique = projection;
            if (clipPlane.W < 0)
            {
                // q: the view-space corner of the frustum opposite the plane, on the far plane.
                var q = new N.Vector4(
                    (MathF.Sign(clipPlane.X) + projection.M31) / projection.M11,
                    (MathF.Sign(clipPlane.Y) + projection.M32) / projection.M22,
                    -1,
                    (1 + projection.M33) / projection.M43);
                var c = clipPlane * (2 / N.Vector4.Dot(clipPlane, q));
                oblique.M13 = c.X;
                oblique.M23 = c.Y;
                oblique.M33 = c.Z + 1;
                oblique.M43 = c.W;
            }

            bool shown = visible;
            visible = false;
            try
            {
                if (this is ReflectorForSSRPass ground)
                    ground.PrepareGround(viewer, view, oblique);
                renderer.RecordReflection(target, scene, virtualCamera, view, oblique, this is ReflectorForSSRPass);
            }
            finally { visible = shown; }
        }

        private const string MirrorVertex = """
            uniform mat4 textureMatrix;
            varying vec4 vMirrorUv;
            void main() {
                vec4 world = modelMatrix * vec4(position, 1.0);
                vMirrorUv = textureMatrix * world;
                gl_Position = projectionMatrix * viewMatrix * world;
            }
            """;

        private const string MirrorFragment = """
            uniform vec3 color;
            uniform sampler2D tDiffuse;
            varying vec4 vMirrorUv;
            void main() {
                vec3 reflected = texture2D(tDiffuse, vMirrorUv.xy / vMirrorUv.w).rgb;
                gl_FragColor = vec4(reflected * color, 1.0);
                #include <tonemapping_fragment>
                #include <colorspace_fragment>
            }
            """;
    }

    /// <summary>
    /// A reflecting water surface built on <see cref="Reflector"/>: scrolling layers of <c>waterNormals</c> perturb the
    /// normal, which distorts the reflection (distortionScale), sets the Fresnel mix with waterColor and the sun
    /// highlight (sunDirection, sunColor). Advance <c>water.material.uniforms["time"].value</c> each frame.
    /// </summary>
    public sealed class Water : Reflector
    {
        public Water(THREE.BufferGeometry geometry, WaterOptions? options = null)
            : base(geometry, NewTarget((options ??= new()).textureWidth, options.textureHeight), options.clipBias,
                target => CreateMaterial(options, target)) { }

        private static THREE.ShaderMaterial CreateMaterial(WaterOptions options, THREE.WebGLRenderTarget target)
        {
            if (!double.IsFinite(options.distortionScale) || !double.IsFinite(options.size) || options.size <= 0 ||
                !(options.alpha >= 0 && options.alpha <= 1))
                throw new RenderContractException("THREE_WATER_VALUE", "Water requires finite distortionScale, size > 0 and alpha in [0, 1].");
            var normals = options.waterNormals ?? throw new RenderContractException("THREE_WATER_NORMALS",
                "Water requires waterNormals: a tangent-space normal map loaded with TextureLoader and wrapS = wrapT = THREE.RepeatWrapping.");
            var sun = options.sunDirection?.clone() ?? new THREE.Vector3(.70707, .70707, 0);
            return new THREE.ShaderMaterial(new()
            {
                uniforms = new()
                {
                    ["normalSampler"] = new(normals),
                    ["mirrorSampler"] = new(target.texture),
                    ["textureMatrix"] = new(new THREE.Matrix4()),
                    ["time"] = new(0.0),
                    ["size"] = new(options.size),
                    ["distortionScale"] = new(options.distortionScale),
                    ["waterAlpha"] = new(options.alpha),
                    ["sunColor"] = new(ToColor(options.sunColor, 0xffffff)),
                    ["sunDirection"] = new(sun),
                    ["waterColor"] = new(ToColor(options.waterColor, 0x7f7f7f)),
                },
                vertexShader = WaterVertex,
                fragmentShader = WaterFragment,
                transparent = options.alpha < 1,
            });
        }

        private const string WaterVertex = """
            uniform mat4 textureMatrix;
            varying vec4 vMirrorUv;
            varying vec3 vWaterWorld;
            varying vec3 vToEye;
            void main() {
                vec4 world = modelMatrix * vec4(position, 1.0);
                vWaterWorld = world.xyz;
                vToEye = cameraPosition - world.xyz;
                vMirrorUv = textureMatrix * world;
                gl_Position = projectionMatrix * viewMatrix * world;
            }
            """;

        // Four scrolling, rotated samples of the normal map approximate a small-wave spectrum. Reflectance uses
        // Schlick's approximation with F0 = 0.02 (water, n = 1.33); the sun highlight is Blinn-Phong.
        private const string WaterFragment = """
            uniform sampler2D normalSampler;
            uniform sampler2D mirrorSampler;
            uniform float time;
            uniform float size;
            uniform float distortionScale;
            uniform float waterAlpha;
            uniform vec3 sunColor;
            uniform vec3 sunDirection;
            uniform vec3 waterColor;
            varying vec4 vMirrorUv;
            varying vec3 vWaterWorld;
            varying vec3 vToEye;

            void main() {
                vec2 p = vWaterWorld.xz * size;
                vec2 a = p / 103.0 + vec2(time / 17.0, time / 29.0);
                vec2 b = p / 107.0 - vec2(time / -19.0, time / 31.0);
                vec2 c = p / vec2(8907.0, 9803.0) + vec2(time / 101.0, time / 97.0);
                vec2 d = p / vec2(1091.0, 1027.0) - vec2(time / 109.0, time / -113.0);
                vec3 waves = texture2D(normalSampler, a).rgb + texture2D(normalSampler, b).rgb +
                             texture2D(normalSampler, c).rgb + texture2D(normalSampler, d).rgb;
                waves = waves * 0.5 - 1.0;
                vec3 normal = normalize(vec3(waves.x, waves.z * 1.5, waves.y));
                vec3 toEye = vToEye;
                float eyeDistance = length(toEye);
                vec3 view = toEye / max(eyeDistance, 1e-4);

                vec3 sun = normalize(sunDirection);
                vec3 halfVector = normalize(sun + view);
                float highlight = pow(max(dot(normal, halfVector), 0.0), 120.0);
                float lit = max(dot(normal, sun), 0.0);

                vec2 offset = normal.xz * distortionScale * 0.02 / max(1.0, eyeDistance * 0.05);
                vec3 reflection = texture2D(mirrorSampler, vMirrorUv.xy / vMirrorUv.w + offset).rgb;

                float cosine = clamp(dot(normal, view), 0.0, 1.0);
                float fresnel = 0.02 + 0.98 * pow(1.0 - cosine, 5.0);
                vec3 body = waterColor * (0.3 + 0.7 * lit);
                vec3 color = mix(body, reflection, fresnel) + sunColor * highlight * 2.0;
                gl_FragColor = vec4(color, waterAlpha);
                #include <tonemapping_fragment>
                #include <colorspace_fragment>
            }
            """;
    }
}

namespace Engine.Three
{
    public static partial class THREE
    {
        public sealed partial class WebGLRenderer
        {
            private bool recordingReflection;
            private readonly List<Addons.Reflector> reflectors = [];

            /// <summary>Before a scene draw with a perspective camera, draw each visible Reflector's view.</summary>
            private void RecordReflectors(Scene scene, PerspectiveCamera camera)
            {
                if (Addons.Reflector.Live == 0 || recordingReflection) return;
                reflectors.Clear();
                scene.traverseVisible(node => { if (node is Addons.Reflector reflector && reflector is not Addons.ReflectorForSSRPass) reflectors.Add(reflector); });
                foreach (var reflector in reflectors)
                {
                    // One reflection per mirror and frame: a second render of the same scene reuses it.
                    var target = reflector.getRenderTarget();
                    if (commands.Any(draw => draw.Target == target)) continue;
                    reflector.Record(this, scene, camera);
                }
                reflectors.Clear();
            }

            internal void RecordReflection(WebGLRenderTarget target, Scene scene, PerspectiveCamera camera,
                N.Matrix4x4 view, N.Matrix4x4 obliqueProjection, bool ground)
            {
                var previous = activeTarget;
                bool clear = autoClear;
                recordingReflection = true;
                try
                {
                    autoClear = true;
                    setRenderTarget(target);
                    AddDraw(scene, camera, null);
                    var draw = commands[^1];
                    // Per-view shader parameters require the ordinary lens. Apply the
                    // oblique near plane to rasterization alone, as for other mirrors.
                    if (ground)
                    {
                        var clip = N.Matrix4x4.Identity;
                        clip.M22 = -1;
                        clip.M33 = clip.M43 = .5f;
                        if (draw.RenderCamera!.ViewProjection == view * obliqueProjection * clip) return;
                        commands[^1] = draw with
                        {
                            RenderCamera = camera.Forward(view, obliqueProjection, draw.RenderCamera.ClearColor, target.depthTexture?.type)
                        };
                        return;
                    }
                    commands[^1] = draw with
                    {
                        RenderCamera = camera.Forward(view, obliqueProjection) with { ClearColor = draw.RenderCamera!.ClearColor }
                    };
                }
                finally
                {
                    setRenderTarget(previous);
                    autoClear = clear;
                    recordingReflection = false;
                }
            }
        }
    }
}
