using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false })
        {
            toneMapping = THREE.ACESFilmicToneMapping,
            toneMappingExposure = 1.3
        };
        var scene = new THREE.Scene { background = new THREE.Color(0x333f51) };
        var camera = new THREE.PerspectiveCamera(43, THREE.window.innerWidth / THREE.window.innerHeight, .1, 50);
        camera.position.set(0, 3.1, 7.5);
        camera.lookAt(0, .65, 0);

        var checker = new THREE.TextureLoader().load("assets/checker.png", texture =>
        {
            texture.colorSpace = THREE.SRGBColorSpace;
            texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
            texture.repeat.set(8, 8);
        });
        var groundMaterial = new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["uMap"] = new(checker) },
            vertexShader = """
                varying vec2 vUv;
                void main() {
                    vUv = uv;
                    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                }
                """,
            fragmentShader = """
                uniform sampler2D uMap;
                varying vec2 vUv;
                void main() {
                    gl_FragColor = texture2D(uMap, vUv);
                    #include <tonemapping_fragment>
                    #include <colorspace_fragment>
                }
                """
        });
        var ground = new THREE.Mesh(new THREE.PlaneGeometry(12, 12), groundMaterial);
        ground.rotation.x = -Math.PI / 2;
        scene.add(ground);

        var box = new THREE.BoxGeometry(1.15, 1.15, 1.15);
        string[] chunks = ["", "#include <colorspace_fragment>", "#include <tonemapping_fragment>"];
        for (int i = 0; i < chunks.Length; i++)
        {
            var material = new THREE.ShaderMaterial(new()
            {
                fragmentShader = "void main() {\n    gl_FragColor = vec4(0.66, 0.38, 0.21, 1.0);\n    " + chunks[i] + "\n}"
            });
            var swatch = new THREE.Mesh(box, material);
            swatch.position.set((i - 1) * 1.63, .575, 0);
            swatch.rotation.y = .22;
            scene.add(swatch);
        }

        THREE.window.addEventListener("resize", () =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
        });
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        return renderer;
    }
}
