using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false });
        renderer.toneMapping = THREE.ACESFilmicToneMapping;
        renderer.toneMappingExposure = 1.3;
        renderer.shadowMap.enabled = true;
        renderer.shadowMap.type = THREE.PCFShadowMap;

        var scene = new THREE.Scene { background = new THREE.Color(0xbecde1), fog = new THREE.Fog(0xbecde1, 8, 22) };
        var camera = new THREE.PerspectiveCamera(45, 16.0 / 9, .1, 50);
        camera.position.set(5.3, 3.6, 8.9);
        camera.lookAt(0, .7, 0);
        THREE.window.addEventListener("resize", () =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
        });

        var tiles = new THREE.TextureLoader().load("assets/checker.png", texture =>
        {
            texture.colorSpace = THREE.SRGBColorSpace;
            texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
            texture.repeat.set(8, 8);
        });
        var floor = new THREE.Mesh(new THREE.PlaneGeometry(38, 38), new THREE.MeshStandardMaterial(new()
        {
            map = tiles, roughness = .92
        })) { receiveShadow = true };
        floor.rotation.x = -Math.PI / 2;

        var box = new THREE.Mesh(new THREE.BoxGeometry(1.65, 1.65, 1.65), new THREE.MeshStandardMaterial(new()
        {
            color = 0xce6742, roughness = .72
        })) { castShadow = true, receiveShadow = true };
        box.position.set(-1.25, .825, 0);
        box.rotation.y = .3;

        var sphere = new THREE.Mesh(new THREE.SphereGeometry(.95, 48, 32), new THREE.MeshStandardMaterial(new()
        {
            color = 0x457aa8, metalness = .12, roughness = .34
        })) { castShadow = true, receiveShadow = true };
        sphere.position.set(1.2, .95, -.55);

        var sun = new THREE.DirectionalLight(0xfff4e5, 2.5) { castShadow = true };
        sun.position.set(-3, 6, 4);
        sun.shadow.mapSize.set(1024, 1024);
        sun.shadow.camera.left = sun.shadow.camera.bottom = -7;
        sun.shadow.camera.right = sun.shadow.camera.top = 7;
        sun.shadow.camera.far = 24;
        sun.shadow.bias = -.00015;
        sun.shadow.normalBias = .015;
        scene.add(floor, box, sphere, new THREE.HemisphereLight(0xc4ddff, 0xa68b69, 1.15), sun, sun.target);

        renderer.setAnimationLoop(_ => renderer.render(scene, camera));
        return renderer;
    }
}
