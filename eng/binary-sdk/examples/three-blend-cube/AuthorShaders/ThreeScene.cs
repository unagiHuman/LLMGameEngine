using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false });
        var scene = new THREE.Scene { background = new THREE.Color(0x293950) };
        var captureScene = new THREE.Scene { background = scene.background };
        var casters = new THREE.Scene();
        var camera = new THREE.PerspectiveCamera(46, 16.0 / 9, .1, 60);
        camera.position.set(5.4, 3.7, 8.7);
        camera.lookAt(0, .65, 0);

        var light = new THREE.OrthographicCamera(-4.2, 4.8, 4, -3.6, .1, 16);
        light.position.set(3.2, 4.5, -5.5);
        light.lookAt(.2, 0, 0);
        light.updateMatrixWorld();
        var lightMatrix = light.projectionMatrix.clone().multiply(light.matrixWorldInverse);
        const int shadowSize = 256;
        var shadowDepth = new THREE.DepthTexture(shadowSize, shadowSize, THREE.FloatType)
        {
            compareFunction = THREE.LessEqualCompare
        };
        var shadow = new THREE.WebGLRenderTarget(shadowSize, shadowSize, new() { depthTexture = shadowDepth, depthBuffer = true });

        var floor = new THREE.Mesh(new THREE.PlaneGeometry(15, 12), new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["lightMatrix"] = new(lightMatrix), ["lightDepth"] = new(shadowDepth) },
            vertexShader = FloorVertex,
            fragmentShader = FloorFragment
        }));
        floor.rotation.x = -Math.PI / 2;
        scene.add(floor);

        var box = new THREE.BoxGeometry(1.35, 1.7, 1.3);
        var boxMaterial = new THREE.MeshBasicMaterial(new() { color = new(0xc96539) });
        foreach (var root in new[] { scene, casters, captureScene })
        {
            var block = Add(root, box, boxMaterial, -1.45, .85, -.4);
            block.rotation.y = .28;
        }

        var panel = new THREE.BoxGeometry(1, 1, 1);
        (double X, double Y, double Z, double Width, double Height, int Color)[] panels =
        [
            (-3.2, 1.55, -3.5, 2.2, 3.1, 0x246e85),
            (-.3, 1.1, -4.2, 2.8, 2.2, 0xd8893e),
            (2.7, 1.85, -3.6, 2.25, 3.7, 0x994867),
            (-4.2, 1.05, 1.2, 1.4, 2.1, 0x46795b),
            (4.7, 1.7, .4, 1.2, 3.4, 0x668cbd)
        ];
        foreach (var entry in panels)
        {
            var material = new THREE.MeshBasicMaterial(new() { color = new(entry.Color) });
            foreach (var root in new[] { scene, captureScene })
                Add(root, panel, material, entry.X, entry.Y, entry.Z).scale.set(entry.Width, entry.Height, .34);
        }

        var target = new THREE.WebGLCubeRenderTarget(64, new()
        {
            type = THREE.HalfFloatType, generateMipmaps = true, minFilter = THREE.LinearMipmapLinearFilter
        });
        var cube = new THREE.CubeCamera(.15, 30, target);
        cube.position.set(1.05, 1.06, .05);
        scene.environment = target.texture;
        var sphere = new THREE.SphereGeometry(1, 32, 20);
        var mirror = new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["reflectionCube"] = new(target.texture) },
            vertexShader = MirrorVertex,
            fragmentShader = MirrorFragment
        });
        Add(scene, sphere, mirror, 1.05, 1.06, .05);
        Add(scene, sphere, new THREE.MeshStandardMaterial(new()
        {
            color = new(0xd1bb9c), roughness = .29, metalness = 1, envMap = target.texture
        }), 2.55, .54, 1.08).scale.set(.54, .54, .54);
        Add(scene, sphere, new THREE.MeshStandardMaterial(new()
        {
            color = new(0xadc4d4), roughness = .42, metalness = 1
        }), .64, .45, 1.86).scale.set(.45, .45, .45);

        var sparkGeometry = new THREE.PlaneGeometry(.72, .72);
        var gold = Spark(THREE.AdditiveBlending, new(0xff9e41));
        var blue = Spark(THREE.CustomBlending, new(0x72c5ff));
        (double X, double Y, double Z, double Scale)[] sparks =
        [
            (-2.25, 1.14, 1.02, .79), (-1.83, 1.41, 1.08, .62),
            (-1.55, .97, 1.30, 1.15), (-1.43, 1.26, 1.46, .80),
            (-1.28, 1.59, 1.31, .57), (-1.05, 1.09, 1.57, .90),
            (-.92, 1.41, 1.22, .56), (-.75, .78, 1.29, .72)
        ];
        for (int i = 0; i < sparks.Length; i++)
        {
            var s = sparks[i];
            var spark = Add(scene, sparkGeometry, i % 2 == 0 ? gold : blue, s.X, s.Y, s.Z);
            spark.scale.set(s.Scale, s.Scale, 1);
            spark.lookAt(camera.position);
        }

        bool first = true;
        renderer.setAnimationLoop(_ =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
            if (first || THREE.window.location.search == "?view=2") cube.update(renderer, captureScene);
            first = false;
            renderer.setRenderTarget(shadow);
            renderer.render(casters, light);
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        return renderer;
    }

    private static THREE.Mesh Add(THREE.Scene scene, THREE.BufferGeometry geometry, THREE.Material material,
        double x, double y, double z)
    {
        var mesh = new THREE.Mesh(geometry, material);
        mesh.position.set(x, y, z);
        scene.add(mesh);
        return mesh;
    }

    private static THREE.ShaderMaterial Spark(THREE.Blending blend, THREE.Color tint) => new(new()
    {
        blending = blend, blendSrc = THREE.OneFactor, blendDst = THREE.OneMinusSrcAlphaFactor,
        transparent = true, depthWrite = false, depthTest = true,
        uniforms = new() { ["tint"] = new(tint), ["customWeight"] = new(blend == THREE.CustomBlending ? 1.0 : 0.0) },
        vertexShader = """
            varying vec2 vUv;
            void main() { vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }
            """,
        fragmentShader = """
            uniform vec3 tint;
            uniform float customWeight;
            varying vec2 vUv;
            void main() {
                float falloff = max(0.0, 1.0 - length(vUv - vec2(0.5)) * 2.0);
                float a = falloff * falloff * 0.87;
                gl_FragColor = vec4(tint, a);
                #include <colorspace_fragment>
                gl_FragColor.rgb *= mix(1.0, a, customWeight);
            }
            """
    });

    private const string FloorVertex = """
        varying vec3 vWorld;
        void main() {
            vWorld = (modelMatrix * vec4(position, 1.0)).xyz;
            gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
        }
        """;

    private const string FloorFragment = """
        varying vec3 vWorld;
        uniform mat4 lightMatrix;
        uniform sampler2DShadow lightDepth;
        void main() {
            vec3 light = (lightMatrix * vec4(vWorld, 1.0)).xyz * 0.5 + 0.5;
            float lit = texture(lightDepth, vec3(light.xy, light.z - 0.003));
            float accent = 0.94 + 0.06 * cos(3.0 * vWorld.x) * cos(3.0 * vWorld.z);
            gl_FragColor = vec4(vec3(0.105, 0.147, 0.155) * accent * mix(0.33, 1.0, lit), 1.0);
            #include <colorspace_fragment>
        }
        """;

    private const string MirrorVertex = """
        varying vec3 vWorld;
        varying vec3 vNormal;
        void main() {
            vWorld = (modelMatrix * vec4(position, 1.0)).xyz;
            vNormal = (modelMatrix * vec4(normal, 0.0)).xyz;
            gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
        }
        """;

    private const string MirrorFragment = """
        varying vec3 vWorld;
        varying vec3 vNormal;
        uniform samplerCube reflectionCube;
        void main() {
            vec3 direction = reflect(normalize(vWorld - cameraPosition), normalize(vNormal));
            gl_FragColor = vec4(textureCube(reflectionCube, direction).rgb * 0.88 + 0.02, 1.0);
            #include <colorspace_fragment>
        }
        """;
}
