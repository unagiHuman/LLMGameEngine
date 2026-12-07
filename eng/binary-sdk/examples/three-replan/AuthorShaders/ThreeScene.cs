using THREE = Engine.Three.THREE;
using static Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    public static THREE.WebGLRenderer Create()
    {
        var renderer = new WebGLRenderer(new() { antialias = false });
        var scene = new Scene { background = new Color(0x071524) };
        var camera = new PerspectiveCamera(53.13f, 16f / 9, .1f, 20);
        camera.position.z = 5;
        var textureCamera = new PerspectiveCamera(90, 1, .1f, 10);
        textureCamera.position.z = 1;

        var mirror = new WebGLRenderTarget(320, 180);
        var targetA = new WebGLRenderTarget(256, 256);
        var targetB = new WebGLRenderTarget(256, 256);
        var main = new WebGLRenderTarget(1280, 720);
        var grade = new WebGLRenderTarget(1280, 720, new() { type = FloatType, depthBuffer = false });

        var landscape = new Scene();
        landscape.add(new Mesh(new PlaneGeometry(2, 2), new ShaderMaterial(new()
        {
            vertexShader = UvVertex,
            fragmentShader = """
                varying vec2 vUv;
                void main() {
                    vec2 uv = vUv;
                    vec3 sky = mix(vec3(0.60, 0.21, 0.11), vec3(0.04, 0.19, 0.35), uv.y);
                    float ridge = 0.34 + 0.12*sin(uv.x*11.0) + 0.08*cos(uv.x*23.0);
                    float sun = 1.0 - smoothstep(0.10, 0.11, length(uv - vec2(0.69, 0.65)));
                    vec3 hills = vec3(0.025, 0.041, 0.075) + 0.025*uv.y;
                    gl_FragColor = vec4(mix(hills, sky + sun*vec3(0.9,0.49,0.13), smoothstep(ridge,ridge+0.01,uv.y)),1.0);
                }
                """
        })));

        var waterMaterial = new ShaderMaterial(new()
        {
            uniforms = new() { ["tMirror"] = new(mirror.texture) }, vertexShader = UvVertex,
            fragmentShader = """
                uniform sampler2D tMirror;
                varying vec2 vUv;
                void main() {
                    vec2 uv = vec2(vUv.x + 0.024*sin(vUv.y*65.0), 1.0-vUv.y);
                    vec3 reflection = texture(tMirror,uv).rgb;
                    vec3 water = vec3(0.014,0.13,0.19) * (0.8 + 0.2*cos(vUv.y*85.0));
                    gl_FragColor = vec4(water + 0.78*reflection,1.0);
                }
                """
        });
        var water = new Mesh(new PlaneGeometry(3.8f, 3.7f), waterMaterial);
        water.position.x = -2;
        scene.add(water);

        var trail = new Scene();
        var brush = new ShaderMaterial(new()
        {
            uniforms = new() { ["tPrev"] = new(targetA.texture), ["uTime"] = new(0f) }, vertexShader = UvVertex,
            fragmentShader = """
                uniform sampler2D tPrev;
                uniform float uTime;
                varying vec2 vUv;
                void main() {
                    vec2 point = vec2(0.5) + 0.30*vec2(cos(uTime*4.1),sin(uTime*6.3));
                    float mark = 1.0-smoothstep(0.018,0.06,length(vUv-point));
                    vec3 previous = texture(tPrev,vUv).rgb * 0.961;
                    gl_FragColor = vec4(max(previous, mark*vec3(0.16,0.83,0.44)),1.0);
                }
                """
        });
        trail.add(new Mesh(new PlaneGeometry(2, 2), brush));
        var screenMaterial = new ShaderMaterial(new()
        {
            uniforms = new() { ["tTrail"] = new(targetB.texture) }, vertexShader = UvVertex,
            fragmentShader = """
                uniform sampler2D tTrail;
                varying vec2 vUv;
                void main() {
                    vec3 trail = texture(tTrail,vUv).rgb;
                    vec3 grid = vec3(0.015,0.038,0.048) * (1.0 + 0.26*cos(vUv.x*130.0)*cos(vUv.y*130.0));
                    gl_FragColor = vec4(grid + trail,1.0);
                }
                """
        });
        var trailScreen = new Mesh(new PlaneGeometry(3.8f, 3.7f), screenMaterial);
        trailScreen.position.x = 2;
        scene.add(trailScreen);

        // This quad is created now, but first drawn during the animation.
        var gradeQuad = new FullScreenQuad(new ShaderMaterial(new()
        {
            uniforms = new() { ["tInput"] = new(main.texture) },
            fragmentShader = """
                uniform sampler2D tInput;
                void main() {
                    vec3 color = texture(tInput,vUv).rgb;
                    gl_FragColor = vec4(color * vec3(1.06, 0.92, 1.16),1.0);
                }
                """
        }));
        var display = new ShaderMaterial(new()
        {
            uniforms = new() { ["tInput"] = new(main.texture) },
            fragmentShader = """
                uniform sampler2D tInput;
                void main() {
                    gl_FragColor = texture(tInput,vUv);
                    #include <colorspace_fragment>
                }
                """
        });
        var screenQuad = new FullScreenQuad(display);

        void Resize()
        {
            var (width, height) = THREE.window;
            main.setSize(width, height);
            grade.setSize(width, height);
            camera.aspect = (float)width / height;
            camera.updateProjectionMatrix();
        }
        THREE.window.addEventListener("resize", Resize);
        Resize();

        string? test = Environment.GetEnvironmentVariable("THREE_REPLAN_CHECK");
        ShaderMaterial? lateMaterial = null;
        bool writeToA = false;
        renderer.setAnimationLoop(time =>
        {
            int tick = (int)Math.Round(time * .064);
            bool active = tick >= 100 && test != "steady";
            bool resize = tick >= 320 && test != "ping-pong";
            int half = resize ? 2 : 4;
            mirror.setSize(Math.Max(1, THREE.window.innerWidth / half), Math.Max(1, THREE.window.innerHeight / half));
            if (test == "budget" && tick >= 340) mirror.setSize(16384, 16384);
            water.material = test == "material" && tick >= 340
                ? lateMaterial ??= new ShaderMaterial() : waterMaterial;

            if (active)
            {
                // Alternate the producer and the sampler. The inactive target keeps its last completed image.
                var (write, read) = writeToA ? (targetA, targetB) : (targetB, targetA);
                writeToA = !writeToA;
                brush.uniforms["tPrev"].value = read.texture;
                brush.uniforms["uTime"].value = (float)(time / 1000);
                screenMaterial.uniforms["tTrail"].value = write.texture;
                renderer.setRenderTarget(write);
                renderer.render(trail, textureCamera);
                renderer.setRenderTarget(mirror);
                renderer.render(landscape, textureCamera);
            }
            renderer.setRenderTarget(main);
            renderer.render(scene, camera);
            bool graded = active && (tick < 320 || test == "ping-pong");
            if (graded)
            {
                renderer.setRenderTarget(grade);
                gradeQuad.render(renderer);
            }
            display.uniforms["tInput"].value = graded ? grade.texture : main.texture;
            renderer.setRenderTarget(null);
            screenQuad.render(renderer);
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
}
