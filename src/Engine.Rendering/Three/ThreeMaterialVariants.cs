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
        alphaToCoverage = parameters.alphaToCoverage,
        visible = parameters.visible,
        depthTest = parameters.depthTest,
        depthWrite = parameters.depthWrite
    }, register: true)
    {
        public bool isMeshNormalMaterial => true;

        internal override string? InstancedVertexShader => """
            varying vec3 vViewNormal;
            void main() {
                vViewNormal = normalMatrix * (mat3(instanceMatrix) * normal);
                gl_Position = projectionMatrix * modelViewMatrix * instanceMatrix * vec4(position, 1.0);
            }
            """;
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
        alphaToCoverage = parameters.alphaToCoverage,
        visible = parameters.visible,
        depthTest = parameters.depthTest,
        depthWrite = parameters.depthWrite
    }, register: true)
    {
        public bool isMeshDepthMaterial => true;

        internal override string? InstancedVertexShader => """
            varying vec2 vClipDepth;
            void main() {
                vec4 clip = projectionMatrix * modelViewMatrix * instanceMatrix * vec4(position, 1.0);
                vClipDepth = clip.zw;
                gl_Position = clip;
            }
            """;
        /// <summary>Only THREE.BasicDepthPacking (0) is drawn.</summary>
        public int depthPacking { get => 0; set { if (value != 0) throw ThreeContract.Unsupported("MeshDepthMaterial.depthPacking " + value, "Use BasicDepthPacking."); } }
    }

    /// <summary>Looks up the color in a lit-sphere texture by the camera-space normal (uv = n.xy * 0.5 + 0.5).</summary>
    public sealed class MeshMatcapMaterial : ShaderMaterial
    {
        public MeshMatcapMaterial(MeshMatcapMaterialParameters? parameters = null) : base(Parameters(parameters ??= new()), register: true)
            => color = (Color)uniforms["matcapColor"].rawValue!;

        public bool isMeshMatcapMaterial => true;

        internal override string? InstancedVertexShader => """
            varying vec3 vViewNormal;
            void main() {
                vViewNormal = normalMatrix * (mat3(instanceMatrix) * normal);
                gl_Position = projectionMatrix * modelViewMatrix * instanceMatrix * vec4(position, 1.0);
            }
            """;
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
                alphaToCoverage = p.alphaToCoverage,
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
        /// <summary>Must stay true: the surface is drawn with alpha = opacity * shadow.</summary>
        public bool transparent { get; init; } = true;
        public Side side { get; init; } = FrontSide;
        public bool visible { get; init; } = true;
        public bool fog { get; init; } = true;
        public bool depthWrite { get; init; } = true;
        public bool depthTest { get; init; } = true;
    }

    /// <summary>A transparent surface that shows only the shadows it receives (set mesh.receiveShadow = true), for
    /// example a floor under a model over any background. Drawn by the Forward shadow-only surface
    /// (ForwardMaterial.Shadow): alpha = opacity * (amount of shadow), color = color. color and opacity may change
    /// every frame. The class derives from MeshStandardMaterial only to share that native Forward surface; its map,
    /// emissive and PBR inputs are not used (setting a map is rejected).</summary>
    public sealed class ShadowMaterial : MeshStandardMaterial
    {
        public ShadowMaterial(ShadowMaterialParameters? parameters = null) : base(Surface(parameters ??= new()), "ShadowMaterial")
        {
            color = parameters.color.clone();
            opacity = parameters.opacity;
            side = parameters.side;
            visible = parameters.visible;
            fog = parameters.fog;
            depthWrite = parameters.depthWrite;
            depthTest = parameters.depthTest;
            InitializeBlend(parameters);
        }

        public bool isShadowMaterial => true;

        private static ForwardMaterial Surface(ShadowMaterialParameters parameters)
        {
            if (!parameters.transparent)
                throw UnsupportedProperty("ShadowMaterial with transparent: false",
                    "Keep transparent: true (the default); the surface only darkens what is behind it.");
            return ForwardMaterial.Shadow("threeShadowMaterial", parameters.color.value, (float)parameters.opacity);
        }
    }
}
