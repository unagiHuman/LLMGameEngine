using THREE = Engine.Three.THREE;
using Engine.Three.Addons;
using static Engine.Three.Addons.PostShaders;

public sealed class ThreeScene : THREE.IScene
{
    private static THREE.Window window => THREE.window;

    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = true });
        var scene = new THREE.Scene { background = 0xc7dfeb };
        var camera = new THREE.PerspectiveCamera(46, window.innerWidth / window.innerHeight, .1, 50);

        var ground = new THREE.Mesh(new THREE.PlaneGeometry(14, 14), new THREE.MeshStandardMaterial(new() { color = 0x8c9d81 }));
        ground.rotation.x = -Math.PI / 2;
        var tower = new THREE.Mesh(new THREE.BoxGeometry(1.1, 2.8, 1.1), new THREE.MeshStandardMaterial(new() { color = 0xc85938 }));
        tower.position.set(-1.3, 1.4, 0);
        var marker = new THREE.Mesh(new THREE.BoxGeometry(1.65, .8, .95), new THREE.MeshStandardMaterial(new() { color = 0x337d9e }));
        marker.position.set(1.3, .4, .35);
        var sun = new THREE.DirectionalLight(0xffefd2, 2.2);
        sun.position.set(-3, 7, 5);
        scene.add(ground, tower, marker, sun, new THREE.HemisphereLight(0xe7f2ff, 0xa1856d, 1.1));

        renderer.setAnimationLoop(milliseconds =>
        {
            var view = new URLSearchParams(window.location.search).get("view");
            switch (view)
            {
                case "2":
                    camera.position.set(5.2, 2.4, -3.6);
                    camera.lookAt(1.1, .55, .3);
                    camera.fov = 37;
                    break;
                case "3":
                    camera.position.set(-4.8, 6.6, 1.8);
                    camera.lookAt(-.8, .6, 0);
                    camera.fov = 53;
                    break;
                default:
                    camera.position.set(4.2, 3.5, 6.1);
                    camera.lookAt(0, .9, 0);
                    camera.fov = 46;
                    break;
            }
            camera.aspect = window.innerWidth / window.innerHeight;
            camera.updateProjectionMatrix();
            tower.rotation.y = milliseconds * .001;
            renderer.render(scene, camera);
        });
        return renderer;
    }
}
