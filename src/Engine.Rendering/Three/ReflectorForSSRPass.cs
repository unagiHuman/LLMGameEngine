using Engine.Rendering;
using N = System.Numerics;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

public sealed class ReflectorForSSRPassOptions
{
    public object? color { get; init; }
    public double textureWidth { get; init; } = 512;
    public double textureHeight { get; init; } = 512;
    public double clipBias { get; init; }
    public bool useDepthTexture { get; init; }
    public THREE.Vector2? resolution { get; init; }
}

/// <summary>Planar ground for SSRPass, with optional height attenuation in the reflected view.</summary>
public sealed class ReflectorForSSRPass : Reflector
{
    public ReflectorForSSRPass(THREE.BufferGeometry geometry, ReflectorForSSRPassOptions? options = null)
        : base(geometry, GroundTarget(options ??= new()), -options.clipBias, GroundMaterial)
    {
        color = ToColor(options.color, 0x7f7f7f);
        resolution = options.resolution ?? new(THREE.window.innerWidth, THREE.window.innerHeight);
    }

    public string type => "ReflectorForSSRPass";
    public bool needsUpdate { get; set; }
    public double maxDistance { get; set; } = 180;
    public double opacity { get; set; } = .5;
    public THREE.Color color { get; set; }
    public THREE.Vector2 resolution { get; set; }
    public bool distanceAttenuation { get; set; } = true;
    public bool fresnel { get; set; } = true;

    public void doRender(THREE.WebGLRenderer renderer, THREE.Scene scene, THREE.PerspectiveCamera camera)
        => Record(renderer, scene, camera);

    private static THREE.WebGLRenderTarget GroundTarget(ReflectorForSSRPassOptions options) =>
        new(options.textureWidth, options.textureHeight, new()
        {
            type = THREE.HalfFloatType,
            depthTexture = options.useDepthTexture ? new(options.textureWidth, options.textureHeight, THREE.UnsignedIntType) : null
        });

    internal void PrepareGround(THREE.PerspectiveCamera viewer, N.Matrix4x4 view, N.Matrix4x4 projection)
    {
        var uniforms = material.uniforms;
        ((THREE.Color)uniforms["tint"].rawValue!).copy(color);
        if (target.depthTexture is null) return;
        if (!N.Matrix4x4.Invert(view * projection, out var inverse))
            throw new RenderContractException("THREE_REFLECTOR_TRANSFORM", "Choose a nonsingular reflection camera.");
        ((THREE.Matrix4)uniforms["groundInverse"].rawValue!).set(inverse);
        var eye = viewer.position.value;
        double factor = 1 - eye.Y * eye.Y / Math.Max(1e-12, eye.LengthSquared());
        ((THREE.Vector4)uniforms["response"].rawValue!).set(maxDistance, opacity, distanceAttenuation ? 1 : 0, fresnel ? factor : 1);
        ((THREE.Vector2)uniforms["imageSize"].rawValue!).set(resolution.x, resolution.y);
    }

    private static THREE.ShaderMaterial GroundMaterial(THREE.WebGLRenderTarget target)
    {
        var uniforms = new THREE.Uniforms
        {
            ["textureMatrix"] = new(new THREE.Matrix4()),
            ["tint"] = new(new THREE.Color(0xffffff)),
            ["mirrorMap"] = new(target.texture)
        };
        string depth = "", alpha = "float alpha = 1.0;";
        if (target.depthTexture is { } z)
        {
            uniforms.Add("groundDepth", new(z));
            uniforms.Add("groundInverse", new(new THREE.Matrix4()));
            uniforms.Add("response", new(new THREE.Vector4()));
            uniforms.Add("imageSize", new(new THREE.Vector2()));
            depth = """
                uniform sampler2D groundDepth;
                uniform mat4 groundInverse;
                uniform vec4 response;
                uniform vec2 imageSize;
                """;
            alpha = """
                float z = texture2D(groundDepth, coord).x;
                vec2 center = coord + vec2(0.5,-0.5)/max(imageSize,vec2(1.0));
                vec4 world = groundInverse*vec4(vec3(center,z)*2.0-1.0,1.0);
                float height = world.y/world.w;
                if (height>response.x || z>=1.0) discard;
                float ratio = 1.0-height/max(response.x,1e-8);
                float alpha = response.y*response.w*mix(1.0,ratio*ratio,response.z);
                """;
        }
        return new(new()
        {
            uniforms = uniforms,
            transparent = target.depthTexture is not null,
            vertexShader = """
                uniform mat4 textureMatrix;
                varying vec4 mirrorPosition;
                void main() {
                    vec4 world = modelMatrix * vec4(position,1.0);
                    mirrorPosition = textureMatrix * world;
                    gl_Position = projectionMatrix * viewMatrix * world;
                }
                """,
            fragmentShader = $$"""
                uniform sampler2D mirrorMap;
                uniform vec3 tint;
                varying vec4 mirrorPosition;
                {{depth}}
                void main() {
                    vec2 coord = mirrorPosition.xy/mirrorPosition.w;
                    vec3 light = texture2D(mirrorMap,coord).rgb;
                    vec3 overlay = mix(2.0*light*tint,1.0-2.0*(1.0-light)*(1.0-tint),step(vec3(0.5),light));
                    {{alpha}}
                    gl_FragColor = vec4(overlay,alpha);
                }
                """
        });
    }
}
