using THREE = Engine.Three.THREE;
using static Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer();
        var scene = new THREE.Scene();
        var camera = new THREE.PerspectiveCamera(49, 1, .1f, 50);
        var reflectionCamera = new THREE.PerspectiveCamera(54, 16f / 9, .1f, 50);
        reflectionCamera.position.set(3.7f, 2.8f, 6.8f);
        reflectionCamera.lookAt(0, .1f, -2.3f);

        var reflection = new THREE.WebGLRenderTarget(640, 360, new() { type = THREE.HalfFloatType });
        reflection.depthTexture = new THREE.DepthTexture(640, 360);
        var main = new THREE.WebGLRenderTarget(1280, 720, new() { type = THREE.HalfFloatType });
        var grade = new THREE.WebGLRenderTarget(1280, 720, new() { type = THREE.FloatType, depthBuffer = false });

        var random = new Random(185);
        var pixels = new float[32 * 32 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (random.NextSingle(), random.NextSingle(), 0, 1);
        var noise = new THREE.DataTexture(pixels, 32, 32, THREE.RGBAFormat, THREE.FloatType)
        {
            wrapS = THREE.RepeatWrapping, wrapT = THREE.RepeatWrapping,
            minFilter = THREE.LinearFilter, magFilter = THREE.LinearFilter
        };
        noise.needsUpdate = true;

        var ground = new THREE.Mesh(new THREE.PlaneGeometry(22, 22), new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["tNoise"] = new(noise) },
            vertexShader = UvVertex,
            fragmentShader = GroundFragment
        }));
        ground.rotation.x = -MathF.PI / 2;
        scene.add(ground);

        var uTime = new THREE.Uniform(0f);
        var water = new THREE.Mesh(new THREE.PlaneGeometry(3.2f, 13.8f), new THREE.ShaderMaterial(new()
        {
            uniforms = new()
            {
                ["tReflection"] = new(reflection.texture), ["tDepth"] = new(reflection.depthTexture!),
                ["uTime"] = uTime
            },
            vertexShader = UvVertex,
            fragmentShader = WaterFragment
        }));
        water.rotation.x = -MathF.PI / 2;
        water.position.set(0, .035f, -1.2f);
        scene.add(water);

        const int stoneCount = 5000;
        var shapes = new THREE.BoxGeometry(1, .5f, .77f);
        var grain = new float[stoneCount];
        var stones = new THREE.InstancedMesh(shapes, new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["uTime"] = uTime },
            vertexShader = StoneVertex,
            fragmentShader = StoneFragment
        }), stoneCount);
        var transform = new THREE.Matrix4();
        var translation = new THREE.Vector3();
        var scale = new THREE.Vector3();
        var rotation = new THREE.Quaternion();
        var up = new THREE.Vector3(0, 1, 0);
        var tint = new THREE.Color();
        for (int i = 0; i < stones.count; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            float x = side * (1.67f + 6.1f * MathF.Pow(random.NextSingle(), 1.9f));
            float z = -9 + 17 * random.NextSingle();
            float size = .027f + .15f * MathF.Pow(random.NextSingle(), 3);
            transform.compose(translation.set(x, size * .25f, z), rotation.setFromAxisAngle(up, 6.28f * random.NextSingle()),
                scale.set(size, size * (.65f + random.NextSingle()), size * .85f));
            stones.setMatrixAt(i, transform);
            stones.setColorAt(i, tint.set((i % 5) switch
            {
                0 => 0xd58f57, 1 => 0x805c47, 2 => 0xacb5a6, 3 => 0x627c6e, _ => 0xccb289
            }));
            grain[i] = random.NextSingle();
        }
        stones.instanceMatrix.needsUpdate = true;
        stones.instanceColor!.needsUpdate = true;
        shapes.setAttribute("aGrain", new THREE.InstancedBufferAttribute(grain, 1));
        scene.add(stones);

        var gradeMaterial = new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["tInput"] = new(main.texture) }, fragmentShader = GradeFragment
        });
        var finalMaterial = new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["tInput"] = new(grade.texture) }, fragmentShader = FinalFragment
        });
        var quad = new FullScreenQuad(gradeMaterial);

        renderer.autoClear = false;
        renderer.setAnimationLoop(time =>
        {
            float t = (float)(time / 1000);
            uTime.value = t;
            int width = THREE.window.innerWidth, height = THREE.window.innerHeight;
            main.setSize(width, height);
            grade.setSize(width, height);
            camera.aspect = (float)width / height;
            camera.updateProjectionMatrix();
            camera.position.set(6.1f + .21f * MathF.Sin(t), 4.2f, 6.4f);
            camera.lookAt(.12f, 0, -1.9f);

            for (int i = 0; i < pixels.Length; i += 4)
                pixels[i] = .5f + .42f * MathF.Sin(5.2f * pixels[i + 1] + t * 2.1f);
            noise.needsUpdate = true;

            renderer.setRenderTarget(reflection);
            renderer.setClearColor(0x4c6c7c);
            renderer.clear();
            renderer.render(scene, reflectionCamera);
            renderer.setRenderTarget(main);
            renderer.setClearColor(0x3f5963);
            renderer.clear();
            renderer.render(scene, camera);
            renderer.setRenderTarget(grade);
            renderer.clear();
            quad.material = gradeMaterial;
            quad.render(renderer);
            renderer.setRenderTarget(null);
            renderer.clear();
            quad.material = finalMaterial;
            quad.render(renderer);
        });
        return renderer;
    }

    private const string UvVertex = """
        varying vec2 vUv;
        void main() {
            vUv = uv;
            gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
        }
        """;

    private const string GroundFragment = """
        uniform sampler2D tNoise;
        varying vec2 vUv;
        void main() {
            vec2 uv = vUv * 18.0;
            vec2 grit = texture(tNoise, uv).rg;
            float patches = texture(tNoise, uv / 8.0).r;
            vec3 soil = mix(vec3(0.085, 0.109, 0.077), vec3(0.30, 0.25, 0.15), patches);
            gl_FragColor = vec4(soil * (0.60 + 0.48 * grit.x + 0.12 * grit.y), 1.0);
        }
        """;

    private const string WaterFragment = """
        uniform sampler2D tReflection;
        uniform sampler2D tDepth;
        uniform float uTime;
        varying vec2 vUv;
        void main() {
            float wave = sin(62.0 * vUv.y + 17.0 * vUv.x + 2.4 * uTime);
            vec2 uv = vec2(1.0 - vUv.x, 1.0 - vUv.y) + vec2(0.014 * wave, 0.006 * wave);
            vec3 mirror = texture(tReflection, uv).rgb;
            float skyline = smoothstep(0.96, 1.0, texture(tDepth, uv).r);
            float edge = smoothstep(0.33, 0.5, abs(vUv.x - 0.5));
            float ripple = pow(0.5 + 0.5 * wave, 16.0);
            vec3 teal = mix(vec3(0.012, 0.14, 0.17), vec3(0.065, 0.24, 0.19), edge);
            gl_FragColor = vec4(teal + (0.56 + 0.35 * skyline) * mirror +
                ripple * vec3(0.06, 0.16, 0.18), 1.0);
        }
        """;

    private const string StoneVertex = """
        attribute float aGrain;
        varying vec3 vTint;
        varying float vGrain;
        varying vec3 vFace;
        void main() {
            vTint = instanceColor;
            vGrain = aGrain;
            vFace = normal;
            gl_Position = projectionMatrix * modelViewMatrix * instanceMatrix * vec4(position, 1.0);
        }
        """;

    private const string StoneFragment = """
        uniform float uTime;
        varying vec3 vTint;
        varying float vGrain;
        varying vec3 vFace;
        void main() {
            float sun = max(dot(normalize(vFace), vec3(0.35, 0.82, 0.44)), 0.0);
            float shimmer = 0.97 + 0.03 * sin(uTime * 2.1 + vGrain * 9.0);
            gl_FragColor = vec4(vTint * (0.35 + 0.84 * sun) * (0.65 + 0.45 * vGrain) * shimmer, 1.0);
        }
        """;

    private const string GradeFragment = """
        uniform sampler2D tInput;
        void main() {
            vec3 c = texture(tInput, vUv).rgb;
            gl_FragColor = vec4(c * vec3(1.18, 1.12, 1.04), 1.0);
        }
        """;

    private const string FinalFragment = """
        uniform sampler2D tInput;
        void main() {
            vec3 c = texture(tInput, vUv).rgb;
            vec2 centered = vUv * 2.0 - 1.0;
            float vignette = 1.0 - 0.30 * smoothstep(0.24, 1.6, dot(centered, centered));
            c = c * vignette / (1.0 + c * vignette);
            gl_FragColor = vec4(pow(c, vec3(0.454545)), 1.0);
        }
        """;
}
