using static Engine.Three.THREE;

public sealed class ThreeScene : IScene
{
    public static WebGLRenderer Create()
    {
        var renderer = new WebGLRenderer();
        var read = new WebGLRenderTarget(16, 16, new() { type = FloatType });
        var write = new WebGLRenderTarget(16, 16, new() { type = FloatType });
        var previous = new Uniform(read.texture);
        var time = new Uniform(0.0);
        var step = new FullScreenQuad(new ShaderMaterial(new()
        {
            uniforms = new() { ["previous"] = previous, ["uTime"] = time },
            fragmentShader = """
                uniform sampler2D previous;
                uniform float uTime;
                void main() {
                    float sum = texture(previous, vUv).r + 1.0 + uTime;
                    gl_FragColor = vec4(sum, uTime, 0.0, 1.0);
                }
                """
        }));

        var current = new Uniform(write.texture);
        var scene = new Scene();
        var camera = new PerspectiveCamera(50, 16.0 / 9, 0.1, 10);
        camera.position.z = 2;
        scene.add(new Mesh(new PlaneGeometry(2, 1), new ShaderMaterial(new()
        {
            uniforms = new() { ["current"] = current },
            fragmentShader = """
                uniform sampler2D current;
                void main() {
                    float level = fract(texture(current, vec2(0.5)).r / 64.0);
                    gl_FragColor = vec4(0.05, level, 1.0 - level, 1.0);
                }
                """
        })));

        renderer.setAnimationLoop(milliseconds =>
        {
            time.value = milliseconds / 1000.0;
            previous.value = read.texture;
            renderer.setRenderTarget(write);
            step.render(renderer);
            (read, write) = (write, read);
            current.value = read.texture;
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        return renderer;
    }
}
