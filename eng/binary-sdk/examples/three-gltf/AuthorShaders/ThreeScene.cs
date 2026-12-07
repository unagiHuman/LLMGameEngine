using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false });
        renderer.toneMapping = THREE.ACESFilmicToneMapping;
        renderer.shadowMap.enabled = true;
        renderer.shadowMap.type = THREE.PCFShadowMap;
        var scene = new THREE.Scene { background = new THREE.Color(0xaab9ca) };

        var camera = new THREE.PerspectiveCamera(42, 16.0 / 9, .1, 60);
        camera.position.set(5.1, 2.8, 6.7);
        var controls = new OrbitControls(camera, renderer.domElement);
        controls.target.set(0, .85, 0);
        controls.enableDamping = true;
        controls.minDistance = 2.6;
        controls.maxDistance = 16;
        controls.maxPolarAngle = Math.PI * .49;
        controls.update();
        THREE.window.addEventListener("resize", () =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
        });

        new GLTFLoader().load("assets/Fox.glb", gltf =>
        {
            gltf.scene.name = "Fox model";
            gltf.scene.scale.setScalar(.022);
            gltf.scene.rotation.y = -.42;
            gltf.scene.traverse(node =>
            {
                if (node is THREE.Mesh mesh)
                {
                    mesh.castShadow = true;
                    mesh.receiveShadow = true;
                }
            });
            scene.add(gltf.scene);
        });

        new HDRLoader().load("assets/studio.hdr", texture =>
        {
            texture.mapping = THREE.EquirectangularReflectionMapping;
            scene.environment = texture;
            scene.background = texture;
            scene.environmentIntensity = .8;
        });

        var floor = new THREE.Mesh(new THREE.PlaneGeometry(12, 12), new THREE.MeshStandardMaterial(new()
        {
            color = 0x767d88, roughness = .58, metalness = .08
        })) { receiveShadow = true };
        floor.rotation.x = -Math.PI / 2;
        var sun = new THREE.DirectionalLight(0xffedd9, 2.5) { castShadow = true };
        sun.position.set(-3.5, 6, 3);
        sun.shadow.mapSize.set(1024, 1024);
        sun.shadow.camera.left = sun.shadow.camera.bottom = -5;
        sun.shadow.camera.right = sun.shadow.camera.top = 5;
        sun.shadow.camera.far = 20;
        sun.shadow.bias = -.0002;
        sun.shadow.normalBias = .01;
        scene.add(floor, sun, sun.target, new THREE.HemisphereLight(0xc4ddff, 0x9a826e, .55));

        renderer.setAnimationLoop(_ =>
        {
            controls.update();
            renderer.render(scene, camera);
        });
        return renderer;
    }
}
