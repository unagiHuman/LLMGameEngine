using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer();
        var scene = new THREE.Scene();
        var camera = new THREE.PerspectiveCamera(49, 16.0 / 9, .1, 60);
        camera.position.set(5.2, 3.6, 6.6);
        camera.lookAt(0, .35, 0);

        var uTime = new THREE.Uniform(0);
        var uSunDir = new THREE.Uniform(new THREE.Vector3(-.55, .76, .31).normalize());

        var ground = new THREE.Mesh(new THREE.PlaneGeometry(14, 14, 72, 72), new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["uTime"] = uTime, ["uSunDir"] = uSunDir },
            vertexShader = GroundVertex,
            fragmentShader = GroundFragment
        }));
        ground.frustumCulled = false;
        ground.rotation.x = -Math.PI / 2;
        scene.add(ground);

        var group = new THREE.Group();
        group.position.y = .98;
        scene.add(group);
        var geometry = new THREE.BoxGeometry(.82, .86, .74);
        var material = new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["uTime"] = uTime, ["uSunDir"] = uSunDir },
            vertexShader = BoxVertex,
            fragmentShader = BoxFragment
        });
        for (int i = 0; i < 6; i++)
        {
            var box = new THREE.Mesh(geometry, material);
            var angle = i * Math.PI / 3;
            box.position.set(Math.Cos(angle) * 1.75, (i % 2) * .24, Math.Sin(angle) * 1.75);
            box.rotation.set(.13 * i, -angle, .12);
            group.add(box);
        }

        renderer.setAnimationLoop(time =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
            var seconds = time / 1000;
            uTime.value = seconds;
            group.rotation.y = .80 * seconds;
            renderer.render(scene, camera);
        });
        return renderer;
    }

    private const string GroundVertex = """
        uniform float uTime;
        varying vec3 vNormal;
        varying vec2 vUv;
        varying float vHeight;
        void main() {
            vec3 p = position;
            float a = 1.25 * p.x + 0.6 * uTime;
            float b = 1.5 * p.y - 0.5 * uTime;
            float c = 2.3 * p.y + 0.4 * p.x;
            p.z += 0.33 * sin(a) * cos(b) + 0.11 * sin(c);
            float hx = 0.4125 * cos(a) * cos(b) + 0.044 * cos(c);
            float hy = -0.495 * sin(a) * sin(b) + 0.253 * cos(c);
            vNormal = (modelMatrix * vec4(normalize(vec3(-hx, -hy, 1.0)), 0.0)).xyz;
            vUv = uv;
            vHeight = p.z;
            gl_Position = projectionMatrix * modelViewMatrix * vec4(p, 1.0);
        }
        """;

    private const string GroundFragment = """
        uniform vec3 uSunDir;
        varying vec3 vNormal;
        varying vec2 vUv;
        varying float vHeight;
        void main() {
            float sun = max(dot(normalize(vNormal), uSunDir), 0.0);
            float tide = smoothstep(-0.4, 0.38, vHeight);
            float ripple = 0.90 + 0.10 * cos(105.0 * vUv.x + 12.0 * vHeight);
            vec3 bed = mix(vec3(0.035, 0.12, 0.15), vec3(0.22, 0.43, 0.29), tide);
            gl_FragColor = vec4(bed * (0.38 + 0.73 * sun) * ripple, 1.0);
        }
        """;

    private const string BoxVertex = """
        varying vec3 vNormal;
        varying vec2 vUv;
        void main() {
            vNormal = normalMatrix * normal;
            vUv = uv;
            gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
        }
        """;

    private const string BoxFragment = """
        uniform float uTime;
        uniform vec3 uSunDir;
        varying vec3 vNormal;
        varying vec2 vUv;
        void main() {
            vec3 toSun = (viewMatrix * vec4(uSunDir, 0.0)).xyz;
            float sun = max(dot(normalize(vNormal), normalize(toSun)), 0.0);
            vec2 edge = min(vUv, vec2(1.0) - vUv);
            float line = smoothstep(0.035, 0.075, min(edge.x, edge.y));
            vec3 glaze = mix(vec3(0.87, 0.55, 0.19), vec3(0.75, 0.22, 0.08), line);
            float pulse = 0.93 + 0.07 * sin(2.0 * uTime);
            gl_FragColor = vec4(glaze * (0.35 + 0.72 * sun) * pulse, 1.0);
        }
        """;
}
