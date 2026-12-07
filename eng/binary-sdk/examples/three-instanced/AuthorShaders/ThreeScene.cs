using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false });
        renderer.shadowMap.enabled = true;
        renderer.shadowMap.type = THREE.PCFShadowMap;

        var scene = new THREE.Scene { background = 0xd0e1ed };
        var camera = new THREE.PerspectiveCamera(42, THREE.window.innerWidth / THREE.window.innerHeight, .1, 80);
        camera.position.set(19, 17, 23);
        camera.lookAt(0, .7, 0);
        THREE.window.addEventListener("resize", () =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
        });

        var floor = new THREE.Mesh(new THREE.PlaneGeometry(54, 54), new THREE.MeshStandardMaterial(new()
        {
            color = 0x9c9b88, roughness = .95
        })) { receiveShadow = true };
        floor.rotation.x = -Math.PI / 2;
        var sun = new THREE.DirectionalLight(0xfff0dd, 2.55) { castShadow = true };
        sun.position.set(-12, 20, 9);
        sun.shadow.mapSize.set(1024, 1024);
        sun.shadow.camera.left = sun.shadow.camera.bottom = -16;
        sun.shadow.camera.right = sun.shadow.camera.top = 16;
        sun.shadow.camera.far = 55;
        sun.shadow.bias = -.00012;
        sun.shadow.normalBias = .015;
        scene.add(floor, new THREE.HemisphereLight(0xd5e7ff, 0x9a8066, 1.15), sun, sun.target);

        const int side = 20;
        var geometry = new THREE.BoxGeometry(.72, 1, .72);
        var material = new THREE.MeshStandardMaterial(new() { color = 0xd9edff, roughness = .75 });
        var boxes = new THREE.InstancedMesh(geometry, material, side * side) { castShadow = true, receiveShadow = true };
        var transforms = new (double X, double Z, double Height, double Angle)[side * side];
        var transform = new THREE.Object3D();
        var color = new THREE.Color();
        uint random = 20261207;
        double Next()
        {
            random = unchecked(random * 1664525u + 1013904223u);
            return random / 4294967296.0;
        }

        for (int i = 0; i < transforms.Length; i++)
        {
            double x = (i % side - 9.5) * 1.12;
            double z = (i / side - 9.5) * 1.12;
            transforms[i] = (x, z, .42 + 1.15 * Next(), Math.Tau * Next());
            color.setHSL(.43 + .19 * Next(), .48, .31 + .32 * Next());
            boxes.setColorAt(i, color);
        }
        boxes.instanceColor.needsUpdate = true;
        scene.add(boxes);

        renderer.setAnimationLoop(milliseconds =>
        {
            for (int i = 0; i < boxes.count; i++)
            {
                var row = transforms[i];
                transform.position.set(row.X, row.Height / 2, row.Z);
                transform.scale.set(1, row.Height, 1);
                transform.rotation.y = row.Angle + milliseconds * .0007;
                transform.updateMatrix();
                boxes.setMatrixAt(i, transform.matrix);
            }
            boxes.instanceMatrix.needsUpdate = true;
            renderer.render(scene, camera);
        });
        return renderer;
    }
}
