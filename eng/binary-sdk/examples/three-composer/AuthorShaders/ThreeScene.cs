using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer { toneMapping = THREE.ACESFilmicToneMapping };
        var scene = new THREE.Scene { background = 0x223342 };
        var camera = new THREE.PerspectiveCamera(45, 16.0 / 9, .1, 50);
        camera.position.set(5.3, 3.6, 8.9);
        camera.lookAt(0, .7, 0);

        var floor = new THREE.Mesh(new THREE.PlaneGeometry(38, 38), new THREE.MeshStandardMaterial(new()
        { color = 0x65745c, roughness = .92 }));
        floor.rotation.x = -Math.PI / 2;
        var box = new THREE.Mesh(new THREE.BoxGeometry(1.65, 1.65, 1.65), new THREE.MeshStandardMaterial(new()
        { color = 0xce6742, roughness = .72 }));
        box.position.set(-1.25, .825, 0);
        box.rotation.y = .3;
        var sphere = new THREE.Mesh(new THREE.SphereGeometry(.95, 48, 32), new THREE.MeshStandardMaterial(new()
        { color = 0x457aa8, metalness = .12, roughness = .34 }));
        sphere.position.set(1.2, .95, -.55);
        var lamp = new THREE.Mesh(new THREE.SphereGeometry(.34, 32, 16), new THREE.MeshStandardMaterial(new()
        { color = 0x000000, emissive = 0xff8e32, emissiveIntensity = 7 }));
        lamp.position.set(-.4, 2.25, .35);
        var sun = new THREE.DirectionalLight(0xfff4e5, 2.5);
        sun.position.set(-3, 6, 4);
        scene.add(floor, box, sphere, lamp, new THREE.HemisphereLight(0xc4ddff, 0xa68b69, 1.15), sun, sun.target);

        var composer = new EffectComposer(renderer);
        composer.addPass(new RenderPass(scene, camera));
        var bloom = new UnrealBloomPass(new THREE.Vector2(1280, 720), .85, .45, 1);
        composer.addPass(bloom);
        var vignette = new ShaderPass(new ShaderPassParameters
        {
            uniforms = new() { ["tDiffuse"] = new(null), ["amount"] = new(.42) },
            fragmentShader = """
                uniform sampler2D tDiffuse;
                uniform float amount;
                varying vec2 vUv;
                void main() {
                    vec4 c = texture(tDiffuse, vUv);
                    vec2 offset = vUv - vec2(0.5);
                    float shade = 1.0 - amount * smoothstep(0.12, 0.47, dot(offset, offset));
                    gl_FragColor = vec4(c.rgb * shade, c.a);
                }
                """
        });
        composer.addPass(vignette);
        composer.addPass(new OutputPass());

        THREE.window.addEventListener("resize", () =>
        {
            var (width, height) = THREE.window;
            camera.aspect = width / height;
            camera.updateProjectionMatrix();
            composer.setPixelRatio(THREE.window.devicePixelRatio);
            composer.setSize(width, height);
        });
        renderer.setAnimationLoop(() => composer.render());
        return renderer;
    }
}
