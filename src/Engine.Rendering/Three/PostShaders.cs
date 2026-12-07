namespace Engine.Three.Addons;

/// <summary>Stock ShaderPass descriptions. Import this class with using static.</summary>
public static class PostShaders
{
    public static ShaderPassParameters CopyShader => new()
    {
        uniforms = new() { ["tDiffuse"] = new(null), ["opacity"] = new(1.0) },
        fragmentShader = """
            uniform sampler2D tDiffuse;
            uniform float opacity;
            varying vec2 vUv;
            void main() { gl_FragColor = opacity * texture2D(tDiffuse, vUv); }
            """
    };

    public static ShaderPassParameters GammaCorrectionShader => new()
    {
        uniforms = new() { ["tDiffuse"] = new(null) },
        fragmentShader = """
            uniform sampler2D tDiffuse;
            varying vec2 vUv;
            void main() {
                vec4 c = texture2D(tDiffuse, vUv);
                vec3 linear = max(c.rgb, vec3(0.0));
                vec3 encoded = mix(linear * 12.92, 1.055 * pow(linear, vec3(1.0 / 2.4)) - 0.055,
                    step(vec3(0.0031308), linear));
                gl_FragColor = vec4(encoded, c.a);
            }
            """
    };

    // The engine's directional FXAA filter as a ShaderPass, with the addon's inverse-resolution uniform.
    public static ShaderPassParameters FXAAShader => new()
    {
        uniforms = new() { ["tDiffuse"] = new(null), ["resolution"] = new(new THREE.Vector2(1.0 / 1024, 1.0 / 512)) },
        fragmentShader = """
            uniform sampler2D tDiffuse;
            uniform vec2 resolution;
            varying vec2 vUv;
            float luma(vec3 color) { return dot(color, vec3(0.299, 0.587, 0.114)); }
            void main() {
                vec4 center = texture2D(tDiffuse, vUv);
                float topLeft = luma(texture2D(tDiffuse, vUv + resolution * vec2(-1.0, 1.0)).rgb);
                float topRight = luma(texture2D(tDiffuse, vUv + resolution).rgb);
                float bottomLeft = luma(texture2D(tDiffuse, vUv - resolution).rgb);
                float bottomRight = luma(texture2D(tDiffuse, vUv + resolution * vec2(1.0, -1.0)).rgb);
                float minimum = min(luma(center.rgb), min(min(topLeft, topRight), min(bottomLeft, bottomRight)));
                float maximum = max(luma(center.rgb), max(max(topLeft, topRight), max(bottomLeft, bottomRight)));
                vec2 axis = vec2(bottomLeft + bottomRight - topLeft - topRight, topLeft + bottomLeft - topRight - bottomRight);
                float regularize = max((topLeft + topRight + bottomLeft + bottomRight) / 32.0, 1.0 / 128.0);
                vec2 span = clamp(axis / (min(abs(axis.x), abs(axis.y)) + regularize), vec2(-8.0), vec2(8.0)) * resolution;
                vec3 inner = 0.5 * (texture2D(tDiffuse, vUv + span / 6.0).rgb + texture2D(tDiffuse, vUv - span / 6.0).rgb);
                vec3 outer = 0.5 * inner + 0.25 * (texture2D(tDiffuse, vUv + span * 0.5).rgb + texture2D(tDiffuse, vUv - span * 0.5).rgb);
                float outerLuma = luma(outer);
                vec3 filtered = outerLuma < minimum || outerLuma > maximum ? inner : outer;
                gl_FragColor = vec4(maximum - minimum < max(0.0312, maximum * 0.125) ? center.rgb : filtered, center.a);
            }
            """
    };
}
