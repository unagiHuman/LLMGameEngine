using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

public sealed class ThreeScene : THREE.IScene
{
    private const int GrassCount = 2000;
    private const int Grid = 32;

    public static THREE.WebGLRenderer Create()
    {
        var renderer = new THREE.WebGLRenderer(new() { antialias = false });
        var scene = new THREE.Scene { background = new THREE.Color(0xa7b8a0) };
        var camera = new THREE.PerspectiveCamera(41, 16.0 / 9, .1, 60);
        camera.position.set(8.3, 5.7, 10.4);
        camera.lookAt(0, .32, 0);

        var heights = new byte[Grid * Grid];
        for (int y = 0; y < Grid; y++)
            for (int x = 0; x < Grid; x++)
                heights[y * Grid + x] = (byte)Math.Floor(128 + 50 * Math.Sin(x * .57) + 53 * Math.Cos(y * .43 + x * .13));
        var height = new THREE.DataTexture(heights, Grid, Grid, THREE.RedFormat, THREE.UnsignedByteType);
        var mip = new THREE.WebGLRenderTarget(Grid, Grid, new()
        {
            format = THREE.RedFormat,
            type = THREE.UnsignedByteType,
            depthBuffer = false,
            generateMipmaps = true,
            minFilter = THREE.LinearMipmapLinearFilter,
            wrapS = THREE.RepeatWrapping,
            wrapT = THREE.RepeatWrapping
        });
        var fieldPass = new THREE.FullScreenQuad(new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["tHeight"] = new(height) },
            fragmentShader = """
                uniform sampler2D tHeight;
                varying vec2 vUv;
                void main() { gl_FragColor = vec4(texture2D(tHeight, vUv).r, 0.0, 0.0, 1.0); }
                """
        }));

        var leaf = new THREE.CanvasTexture(DrawLeaf())
        {
            minFilter = THREE.LinearFilter,
            generateMipmaps = false
        };
        var card = new THREE.PlaneGeometry(.22, .78, 1, 3);
        var grass = new THREE.InstancedBufferGeometry
        {
            index = card.index,
            instanceCount = GrassCount
        };
        grass.attributes.position = card.attributes.position;
        grass.attributes.normal = card.attributes.normal;
        grass.attributes.uv = card.attributes.uv;

        var values = new float[GrassCount * 4];
        uint state = 6573;
        for (int i = 0; i < GrassCount; i++)
        {
            double u = Next(), v = Next();
            double x = -7.2 + 14.4 * u, z = -5.6 + 11.2 * v;
            if (x * x + (z - .24) * (z - .24) < 1.72) x += x < 0 ? -1.25 : 1.25;
            double h = heights[(int)(v * Grid) * Grid + (int)(u * Grid)] / 255.0;
            (values[4 * i], values[4 * i + 1], values[4 * i + 2], values[4 * i + 3]) =
                ((float)x, (float)z, (float)(.03 + h * .12), (float)(.48 + .62 * Next()));
        }
        var rows = new THREE.InstancedBufferAttribute(values, 4).setUsage(THREE.DynamicDrawUsage);
        grass.setAttribute("aBlade", rows);
        float firstX = rows.array[0];

        var time = new THREE.Uniform(0);
        var grassMaterial = new THREE.ShaderMaterial(new()
        {
            side = THREE.DoubleSide,
            uniforms = new() { ["uTime"] = time, ["tLeaf"] = new(leaf) },
            vertexShader = """
                attribute vec4 aBlade;
                uniform float uTime;
                varying vec2 vUv;
                varying float vLight;
                void main() {
                    vUv = uv;
                    float y = position.y + 0.39;
                    float phase = aBlade.x * 1.7 + aBlade.y * 0.71;
                    float bend = 0.31 * sin(phase + uTime * 2.0) * uv.y * uv.y;
                    float angle = phase * 2.7;
                    float across = position.x * aBlade.w * mix(0.88, 0.06, uv.y * uv.y);
                    vec3 p = vec3(aBlade.x + across * cos(angle) + bend,
                                  aBlade.z + y * aBlade.w,
                                  aBlade.y + across * sin(angle) - bend * 0.32);
                    vLight = (0.67 + 0.28 * uv.y) * (0.87 + 0.13 * cos(phase));
                    gl_Position = projectionMatrix * modelViewMatrix * vec4(p, 1.0);
                }
                """,
            fragmentShader = """
                uniform sampler2D tLeaf;
                varying vec2 vUv;
                varying float vLight;
                void main() {
                    vec4 leaf = texture2D(tLeaf, vec2(0.32 + 0.35 * vUv.x, 0.02 + 0.96 * vUv.y));
                    vec3 color = mix(vec3(0.028, 0.066, 0.024), leaf.rgb, leaf.a);
                    gl_FragColor = vec4(color * vLight, 1.0);
                    #include <colorspace_fragment>
                }
                """
        });
        scene.add(new THREE.Mesh(grass, grassMaterial) { frustumCulled = false });

        var ground = new THREE.Mesh(new THREE.PlaneGeometry(160, 160), new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["tField"] = new(mip.texture) },
            vertexShader = """
                varying vec2 vField;
                void main() {
                    vField = position.xy;
                    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                }
                """,
            fragmentShader = """
                uniform sampler2D tField;
                varying vec2 vField;
                void main() {
                    float h = textureLod(tField, vField * 0.096, 2.0).r;
                    vec3 earth = mix(vec3(0.068, 0.081, 0.032), vec3(0.18, 0.17, 0.077), h);
                    float haze = smoothstep(12.0, 31.0, length(vField));
                    gl_FragColor = vec4(mix(earth, vec3(0.387, 0.479, 0.352), haze), 1.0);
                    #include <colorspace_fragment>
                }
                """
        }));
        ground.rotation.x = -Math.PI / 2;
        scene.add(ground);

        var rock = BufferGeometryUtils.mergeGeometries([
            Stone(-.26, .22, 1.06, .83, .64), Stone(.62, -.23, .66, .58, .42)
        ]);
        rock = BufferGeometryUtils.mergeVertices(rock);
        rock.computeBoundingSphere();
        scene.add(new THREE.Mesh(rock, new THREE.ShaderMaterial(new()
        {
            vertexShader = """
                varying vec3 vN;
                void main() {
                    vN = normal;
                    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                }
                """,
            fragmentShader = """
                varying vec3 vN;
                void main() {
                    float d = max(dot(normalize(vN), vec3(-0.51, 0.81, 0.28)), 0.0);
                    gl_FragColor = vec4(mix(vec3(0.065, 0.076, 0.061), vec3(0.42, 0.39, 0.30), d), 1.0);
                    #include <colorspace_fragment>
                }
                """
        })));

        renderer.setAnimationLoop(milliseconds =>
        {
            double seconds = milliseconds / 1000;
            camera.aspect = THREE.window.innerWidth / THREE.window.innerHeight;
            camera.updateProjectionMatrix();
            time.value = seconds;
            grass.instanceCount = new URLSearchParams(THREE.window.location.search).get("view") == "2" ? 650 : GrassCount;
            rows.array[0] = firstX + (float)(.22 * Math.Sin(seconds));
            rows.needsUpdate = true;
            renderer.setRenderTarget(mip);
            fieldPass.render(renderer);
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        return renderer;

        double Next()
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (state >> 8) / 16777216.0;
        }
    }

    public static THREE.CanvasElement DrawLeaf()
    {
        var canvas = THREE.document.createElement("canvas");
        canvas.width = 48;
        canvas.height = 96;
        var ctx = canvas.getContext("2d");
        ctx.beginPath();
        ctx.moveTo(15, 96);
        ctx.bezierCurveTo(6, 62, 13, 24, 30, 2);
        ctx.quadraticCurveTo(27, 28, 37, 53);
        ctx.quadraticCurveTo(42, 76, 31, 96);
        ctx.closePath();
        var gradient = ctx.createLinearGradient(0, 95, 0, 9);
        gradient.addColorStop(0, "#264427");
        gradient.addColorStop(.56, "hsl(91, 43%, 35%)");
        gradient.addColorStop(1, "#c3cf62");
        ctx.fillStyle = gradient;
        ctx.fill();
        ctx.save();
        ctx.clip();
        ctx.strokeStyle = "rgba(220, 222, 129, 0.68)";
        ctx.lineWidth = 1.4;
        ctx.lineCap = "round";
        ctx.beginPath();
        ctx.moveTo(23, 95);
        ctx.quadraticCurveTo(28, 50, 29, 9);
        ctx.stroke();
        ctx.restore();
        return canvas;
    }

    private static THREE.BufferGeometry Stone(double x, double z, double w, double depth, double height)
    {
        double[][] vertices = [
            [x - w, 0, z - .48 * depth], [x - .72 * w, 0, z + depth],
            [x + .53 * w, 0, z + .88 * depth], [x + w, 0, z + .13 * depth],
            [x + .65 * w, 0, z - .8 * depth], [x - .41 * w, 0, z - depth],
            [x - .45 * w, height * .89, z + .28 * depth], [x + .19 * w, height, z + .17 * depth],
            [x + .35 * w, height * .75, z - .26 * depth], [x - .22 * w, height * .8, z - .51 * depth]
        ];
        int[] triangles = [0,1,6, 1,2,7, 1,7,6, 2,3,7, 3,4,8, 3,8,7, 4,5,9, 4,9,8, 5,0,6, 5,6,9, 6,7,8, 6,8,9];
        var geometry = new THREE.BufferGeometry();
        geometry.attributes.position = new(triangles.SelectMany(index => vertices[index]).ToArray(), 3);
        geometry.computeVertexNormals();
        return geometry;
    }
}
