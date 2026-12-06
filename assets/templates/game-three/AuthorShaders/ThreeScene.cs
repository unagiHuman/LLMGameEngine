using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    private static THREE.Window window => THREE.window;

    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = true });
        var scene = new THREE.Scene { background = new THREE.Color(0xbbd7e9) };
        var camera = new THREE.PerspectiveCamera(48, (float)window.innerWidth / window.innerHeight, .1f, 100);
        camera.position.set(4, 3, 6);
        camera.lookAt(0, .6f, 0);

        THREE.ShaderMaterial material(int color) => new(new()
        {
            uniforms = new() { ["uColor"] = new(new THREE.Color(color)) },
            vertexShader = """
                varying vec3 vNormal;
                void main() {
                    vNormal = mat3(modelMatrix) * normal;
                    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                }
                """,
            fragmentShader = """
                uniform vec3 uColor;
                varying vec3 vNormal;
                void main() {
                    float light = max(dot(normalize(vNormal), normalize(vec3(1.0, 2.0, 0.6))), 0.0);
                    gl_FragColor = vec4(uColor * (0.35 + 0.65 * light), 1.0);
                }
                """
        });

        var ground = new THREE.Mesh(new THREE.PlaneGeometry(22, 22), material(0x668956));
        ground.rotation.x = -MathF.PI / 2;
        var box = new THREE.Mesh(new THREE.BoxGeometry(1.5f, 1.5f, 1.5f), material(0xd87942));
        box.position.y = .75f;
        scene.add(ground, box);

        window.addEventListener("resize", () =>
        {
            camera.aspect = (float)window.innerWidth / window.innerHeight;
            camera.updateProjectionMatrix();
        });
        renderer.setAnimationLoop(ms =>
        {
            box.rotation.y = (float)(ms * .0006);
            renderer.render(scene, camera);
        });
        return renderer;
    }
}
