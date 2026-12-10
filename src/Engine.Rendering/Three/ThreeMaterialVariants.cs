using Engine.Rendering;

namespace Engine.Three;

// Unlit diagnostic materials written as named ShaderMaterial programs, and the toon
// material on the Forward classic lighting path (quantized N·L through a gradient row).
public static partial class THREE
{
    public sealed class MeshNormalMaterialParameters : MaterialBlendingParameters
    {
        public Side side { get; init; } = FrontSide;
        public bool visible { get; init; } = true;
        public bool depthTest { get; init; } = true;
        public bool depthWrite { get; init; } = true;
    }

    public sealed class MeshDepthMaterialParameters : MaterialBlendingParameters
    {
        public Side side { get; init; } = FrontSide;
        public bool visible { get; init; } = true;
        public bool depthTest { get; init; } = true;
        public bool depthWrite { get; init; } = true;
    }

    public sealed class MeshMatcapMaterialParameters : MaterialBlendingParameters
    {
        public Color color { get; init; } = new(0xffffff);
        public Texture? matcap { get; init; }
        public Side side { get; init; } = FrontSide;
        public bool visible { get; init; } = true;
        public bool depthTest { get; init; } = true;
        public bool depthWrite { get; init; } = true;
    }

    /// <summary>Colors each surface by its camera-space normal: rgb = normal * 0.5 + 0.5.</summary>
    public sealed class MeshNormalMaterial(MeshNormalMaterialParameters? parameters = null) : ShaderMaterial(new()
    {
        vertexShader = """
            varying vec3 vViewNormal;
            void main() {
                vViewNormal = normalMatrix * normal;
                gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
            }
            """,
        fragmentShader = """
            varying vec3 vViewNormal;
            void main() {
                gl_FragColor = vec4(normalize(vViewNormal) * 0.5 + 0.5, 1.0);
            }
            """,
        side = (parameters ??= new()).side,
        visible = parameters.visible,
        depthTest = parameters.depthTest,
        depthWrite = parameters.depthWrite
    }, register: true)
    {
        public bool isMeshNormalMaterial => true;
    }

    /// <summary>White near the camera and black at the far plane: rgb = 1 - window depth (BasicDepthPacking).</summary>
    public sealed class MeshDepthMaterial(MeshDepthMaterialParameters? parameters = null) : ShaderMaterial(new()
    {
        vertexShader = """
            varying vec2 vClipDepth;
            void main() {
                vec4 clip = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                vClipDepth = clip.zw;
                gl_Position = clip;
            }
            """,
        fragmentShader = """
            varying vec2 vClipDepth;
            void main() {
                float depth = 0.5 * vClipDepth.x / vClipDepth.y + 0.5;
                gl_FragColor = vec4(vec3(1.0 - depth), 1.0);
            }
            """,
        side = (parameters ??= new()).side,
        visible = parameters.visible,
        depthTest = parameters.depthTest,
        depthWrite = parameters.depthWrite
    }, register: true)
    {
        public bool isMeshDepthMaterial => true;
        /// <summary>Only THREE.BasicDepthPacking (0) is drawn.</summary>
        public int depthPacking { get => 0; set { if (value != 0) throw ThreeContract.Unsupported("MeshDepthMaterial.depthPacking " + value, "Use BasicDepthPacking."); } }
    }

    /// <summary>Looks up the color in a lit-sphere texture by the camera-space normal (uv = n.xy * 0.5 + 0.5).</summary>
    public sealed class MeshMatcapMaterial : ShaderMaterial
    {
        public MeshMatcapMaterial(MeshMatcapMaterialParameters? parameters = null) : base(Parameters(parameters ??= new()), register: true)
            => color = (Color)uniforms["matcapColor"].rawValue!;

        public bool isMeshMatcapMaterial => true;
        public Color color { get; }
        public Texture? matcap => uniforms.TryGetValue("matcap", out var value) ? value.rawValue as Texture : null;

        private static ShaderMaterialParameters Parameters(MeshMatcapMaterialParameters p)
        {
            var uniforms = new Uniforms { ["matcapColor"] = new(p.color.clone()) };
            if (p.matcap is not null) uniforms.Add("matcap", new(p.matcap));
            string lookup = p.matcap is not null ? "texture2D(matcap, matcapUv).rgb" : "vec3(mix(0.2, 0.8, matcapUv.y))";
            return new()
            {
                uniforms = uniforms,
                vertexShader = """
                    varying vec3 vViewNormal;
                    void main() {
                        vViewNormal = normalMatrix * normal;
                        gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                    }
                    """,
                fragmentShader = (p.matcap is not null ? "uniform sampler2D matcap;\n" : "") + """
                    uniform vec3 matcapColor;
                    varying vec3 vViewNormal;
                    void main() {
                        vec2 matcapUv = normalize(vViewNormal).xy * 0.5 + 0.5;
                    """ + $"    gl_FragColor = vec4(matcapColor * {lookup}, 1.0);\n}}\n",
                side = p.side,
                visible = p.visible,
                depthTest = p.depthTest,
                depthWrite = p.depthWrite
            };
        }
    }

    public sealed class MeshToonMaterialParameters : MeshLitMaterialParameters
    {
        /// <summary>A one-row DataTexture (nearest or linear, no mipmaps). N·L in [-1, 1] maps to u in [0, 1].</summary>
        public Texture? gradientMap { get; init; }
    }

    /// <summary>Forward lights with the diffuse term read from gradientMap (two tones without one).</summary>
    public sealed class MeshToonMaterial : MeshLitMaterial
    {
        public MeshToonMaterial(MeshToonMaterialParameters? parameters = null) : base(parameters ??= new())
            => gradientMap = parameters.gradientMap;

        public bool isMeshToonMaterial => true;
        public Texture? gradientMap { get; set; }
    }

    public sealed class ShadowMaterialParameters : MaterialBlendingParameters
    {
        public Color color { get; init; } = new(0x000000);
        public double opacity { get; init; } = 1;
        public bool transparent { get; init; } = true;
    }

    /// <summary>Not drawn yet: the Forward shadow term is not exposed as a material output.</summary>
    public sealed class ShadowMaterial : Material
    {
        public ShadowMaterial(ShadowMaterialParameters? parameters = null)
            => throw ThreeContract.Unsupported("ShadowMaterial (shadow-only surface)",
                "Use a MeshLambertMaterial floor whose color matches the background, or MeshStandardMaterial with receiveShadow.");
    }
}
