using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    private const int FoamCount = 3000;

    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false });
        var scene = new THREE.Scene { background = new THREE.Color(0x152824) };
        var camera = new THREE.PerspectiveCamera(44, 16.0 / 9, .1, 35);
        camera.position.z = 8;

        scene.add(new THREE.Mesh(new THREE.PlaneGeometry(14, 8), new THREE.ShaderMaterial(new()
        {
            fragmentShader = RiverFragment,
            vertexShader = """
                varying vec2 vUv;
                void main() {
                    vUv = uv;
                    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                }
                """
        })));

        uint random = 23129;
        var foam = FoamGeometry(FoamCount, false, ref random, out var rows);
        var wisps = FoamGeometry(70, true, ref random, out _);
        var additive = new THREE.Mesh(foam, FoamMaterial(THREE.AdditiveBlending, false)) { frustumCulled = false };
        var custom = new THREE.Mesh(wisps, FoamMaterial(THREE.CustomBlending, true)) { frustumCulled = false };
        additive.position.z = .12;
        custom.position.z = .18;
        scene.add(additive, custom);

        var accents = new THREE.InstancedMesh(new THREE.PlaneGeometry(.24, .12), new THREE.ShaderMaterial(new()
        {
            transparent = true,
            depthWrite = false,
            blending = THREE.AdditiveBlending,
            vertexShader = """
                varying vec2 vUv;
                void main() {
                    vUv = uv;
                    gl_Position = projectionMatrix * modelViewMatrix * instanceMatrix * vec4(position, 1.0);
                }
                """,
            fragmentShader = """
                varying vec2 vUv;
                void main() {
                    float a = 0.42 * (1.0 - smoothstep(0.1, 0.5, length(vUv - vec2(0.5))));
                    gl_FragColor = vec4(0.65, 0.88, 0.93, a);
                }
                """
        }), 5);
        accents.position.z = .25;
        for (int i = 0; i < accents.count; i++)
        {
            double x = -3.7 + 1.65 * i;
            accents.setMatrixAt(i, Translate(x, Channel(x) - .56));
        }
        accents.instanceMatrix.needsUpdate = true;
        scene.add(accents);

        var stones = new THREE.InstancedMesh(new THREE.SphereGeometry(.17, 12, 8), new THREE.MeshStandardMaterial(new()
        {
            color = new(0xd8e8df), transparent = true, opacity = .58, depthWrite = false, roughness = .82
        }), 5);
        stones.position.z = .3;
        for (int i = 0; i < stones.count; i++)
        {
            double x = -4.5 + i * 2.02;
            stones.setMatrixAt(i, Translate(x, Channel(x) - 1.31 + i % 2 * .17));
            stones.setColorAt(i, new THREE.Color(i % 2 == 0 ? 0x96aaa3 : 0x767e8a));
        }
        stones.instanceMatrix.needsUpdate = true;
        stones.instanceColor.needsUpdate = true;
        scene.add(stones, new THREE.AmbientLight(new THREE.Color(0xffffff), 1.5));

        float firstX = rows.array[0];
        renderer.setAnimationLoop(milliseconds =>
        {
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
            string view = THREE.window.location.search;
            foam.instanceCount = view == "?view=2" ? 0 : view == "?view=3" ? 1750 : FoamCount;
            if (view == "?view=3")
            {
                rows.array[0] = firstX + .3f * (float)Math.Sin(milliseconds * .003);
                rows.needsUpdate = true;
            }
            renderer.render(scene, camera);
        });
        return renderer;
    }

    private static THREE.InstancedBufferGeometry FoamGeometry(int count, bool edge, ref uint random,
        out THREE.InstancedBufferAttribute rows)
    {
        var card = new THREE.PlaneGeometry(1, 1);
        var geometry = new THREE.InstancedBufferGeometry { index = card.index, instanceCount = count };
        geometry.attributes.position = card.attributes.position;
        geometry.attributes.normal = card.attributes.normal;
        geometry.attributes.uv = card.attributes.uv;
        var data = new float[count * 4];
        for (int i = 0; i < count; i++)
        {
            double x = -5.9 + 11.8 * Next(ref random);
            double spread = 2 * Next(ref random) - 1;
            double y = Channel(x) + (edge ? Math.CopySign(.91 + Math.Abs(spread) * .3, spread) : .97 * spread);
            double size = (edge ? .18 : .035) + (edge ? .17 : .1) * Next(ref random);
            double angle = .42 * Math.Cos(.62 * x) + .55 * (Next(ref random) - .5);
            (data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) =
                ((float)x, (float)y, (float)size, (float)angle);
        }
        rows = new THREE.InstancedBufferAttribute(data, 4).setUsage(THREE.DynamicDrawUsage);
        geometry.setAttribute("aFoam", rows);
        return geometry;
    }

    private static double Next(ref uint random)
    {
        random = unchecked(1664525u * random + 1013904223u);
        return (random >> 8) / 16777216.0;
    }

    private static double Channel(double x) => .6 * Math.Sin(x * .62) + .28 * Math.Sin(x * 1.3);

    private static THREE.Matrix4 Translate(double x, double y)
        => new THREE.Matrix4().compose(new(x, y, 0), new(), new(1, 1, 1));

    private static THREE.ShaderMaterial FoamMaterial(THREE.Blending blending, bool custom) => new(new()
    {
        transparent = true,
        depthWrite = false,
        blending = blending,
        blendSrc = THREE.OneFactor,
        blendDst = THREE.OneMinusSrcAlphaFactor,
        uniforms = new() { ["uCustom"] = new(custom ? 1.0 : 0.0) },
        vertexShader = """
            attribute vec4 aFoam;
            varying vec2 vUv;
            void main() {
                vUv = uv;
                vec2 p = position.xy * vec2(1.9, 0.68) * aFoam.z;
                float c = cos(aFoam.w);
                float s = sin(aFoam.w);
                vec2 offset = vec2(c * p.x - s * p.y, s * p.x + c * p.y);
                gl_Position = projectionMatrix * modelViewMatrix * vec4(vec3(aFoam.xy + offset, 0.0), 1.0);
            }
            """,
        fragmentShader = """
            uniform float uCustom;
            varying vec2 vUv;
            void main() {
                vec2 p = vUv * 2.0 - 1.0;
                float rim = length(vec2(p.x, p.y + p.x * p.x * 0.35));
                float foam = (1.0 - smoothstep(0.48, 0.98, rim)) * smoothstep(0.05, 0.68, rim);
                float alpha = foam * mix(0.57, 0.45, uCustom);
                vec3 tint = mix(vec3(0.46, 0.78, 0.87), vec3(0.66, 0.84, 0.81), uCustom);
                gl_FragColor = vec4(tint * mix(1.0, alpha, uCustom), alpha);
            }
            """
    });

    private const string RiverFragment = """
        varying vec2 vUv;
        void main() {
            vec2 p = (vUv - vec2(0.5)) * vec2(14.0, 8.0);
            float channel = 0.6 * sin(p.x * 0.62) + 0.28 * sin(p.x * 1.3);
            float d = abs(p.y - channel);
            float wave = sin(12.0 * p.y + 3.5 * sin(2.2 * p.x)) * sin(1.5 * p.x + 1.9 * p.y);
            float gravel = sin(59.0 * p.x) * sin(41.0 * p.y) + sin(20.2 * p.x + 33.1 * p.y);
            float width = 1.32 + 0.09 * sin(3.3 * p.x) + 0.045 * sin(10.5 * p.x);
            vec3 water = mix(vec3(0.037, 0.155, 0.206), vec3(0.16, 0.31, 0.29), smoothstep(0.4, width, d));
            water += vec3(0.018, 0.054, 0.069) * wave;
            vec3 bank = mix(vec3(0.33, 0.37, 0.27), vec3(0.105, 0.18, 0.145), smoothstep(width, 2.5, d));
            bank += vec3(0.022, 0.027, 0.022) * gravel;
            gl_FragColor = vec4(mix(water, bank, smoothstep(width - 0.08, width + 0.2, d)), 1.0);
        }
        """;
}
