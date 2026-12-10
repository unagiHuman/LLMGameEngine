using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>
/// An analytic daylight sky on the inside of a unit box: <c>sky.scale.setScalar(1000)</c>, then set
/// <c>sky.material.uniforms["sunPosition"].value</c> (a direction toward the sun) and add it to the scene.
/// Uniforms: turbidity (haze, 2 clear to 20 hazy), rayleigh (molecular scattering scale, 1 = sea-level air),
/// mieCoefficient (aerosol scattering scale), mieDirectionalG (aerosol forward scattering, 0..0.99), sunPosition, up.
/// The output is linear radiance for the renderer's tone mapping (use ACESFilmicToneMapping and adjust
/// toneMappingExposure). Keep the box inside the camera far plane.
/// </summary>
public sealed class Sky : THREE.Mesh
{
    public Sky() : base(SkyBox(), CreateMaterial()) => frustumCulled = false;

    // The sky shader ignores normals. Long normals keep their transformed length well above the renderer's degenerate
    // normal check when the box is scaled up (sky.scale.setScalar(10000) shrinks unit normals by 1e-4).
    private static THREE.BoxGeometry SkyBox()
    {
        var box = new THREE.BoxGeometry(1, 1, 1);
        var normals = box.getAttribute("normal")!;
        for (int i = 0; i < normals.count; i++)
            normals.setXYZ(i, normals.getX(i) * 1e6, normals.getY(i) * 1e6, normals.getZ(i) * 1e6);
        return box;
    }

    public new THREE.ShaderMaterial material => (THREE.ShaderMaterial)base.material;

    private static THREE.ShaderMaterial CreateMaterial() => new(new()
    {
        uniforms = new()
        {
            ["turbidity"] = new(2.0),
            ["rayleigh"] = new(1.0),
            ["mieCoefficient"] = new(.005),
            ["mieDirectionalG"] = new(.8),
            ["sunPosition"] = new(new THREE.Vector3(0, 1, 0)),
            ["up"] = new(new THREE.Vector3(0, 1, 0)),
        },
        vertexShader = VertexShader,
        fragmentShader = FragmentShader,
        side = THREE.BackSide,
        depthWrite = false,
    });

    private const string VertexShader = """
        varying vec3 vSkyView;
        void main() {
            vec4 world = modelMatrix * vec4(position, 1.0);
            vSkyView = world.xyz - cameraPosition;
            gl_Position = projectionMatrix * viewMatrix * world;
        }
        """;

    // Single scattering in a plane-parallel atmosphere with exponential density.
    // Rayleigh: beta(lambda) = 8 pi^3 (n^2 - 1)^2 / (3 N lambda^4) * (6 + 3 rho) / (6 - 7 rho),
    //   n = 1.0003, N = 2.545e25 m^-3, rho = 0.035, lambda = 680 / 550 / 440 nm.
    // Mie (aerosols): beta = 0.434 c(T) pi (2 pi / lambda)^2 K(lambda), c(T) = (0.6544 T - 0.6510) 1e-16 (Junge exponent 4).
    // Optical depth along a direction = beta * scale height * relative air mass m(z) = 1 / (cos z + 0.50572 (96.07995 - z)^-1.6364),
    //   z in degrees (Kasten and Young 1989).
    private const string FragmentShader = """
        uniform float turbidity;
        uniform float rayleigh;
        uniform float mieCoefficient;
        uniform float mieDirectionalG;
        uniform vec3 sunPosition;
        uniform vec3 up;
        varying vec3 vSkyView;

        const float PI = 3.141592653589793;
        const vec3 RAYLEIGH_BETA = vec3(5.8045e-6, 1.35629e-5, 3.31126e-5);
        const vec3 MIE_SPECTRAL = vec3(0.0079855, 0.0120643, 0.0185169);
        const float RAYLEIGH_HEIGHT = 8000.0;
        const float MIE_HEIGHT = 1200.0;
        const float SUN_RADIANCE = 20.0;
        const float SUN_DISC = 0.9999;

        void main() {
            vec3 view = normalize(vSkyView);
            vec3 sun = normalize(sunPosition);
            vec3 zenithAxis = normalize(up);
            float sunHeight = dot(sun, zenithAxis);
            float viewHeight = dot(view, zenithAxis);

            vec3 betaR = RAYLEIGH_BETA * rayleigh;
            vec3 betaM = MIE_SPECTRAL * max(0.6544 * turbidity - 0.6510, 0.0) * mieCoefficient;

            // Sunlight reaching the scattering air is attenuated along about half the sun's slant path.
            float sunCos = clamp(sunHeight, 0.0, 1.0);
            float sunMass = 1.0 / (sunCos + 0.50572 * pow(max(96.07995 - acos(sunCos) * 57.29577951, 1e-3), -1.6364));
            vec3 sunTransmittance = exp(-0.5 * (betaR * RAYLEIGH_HEIGHT + betaM * MIE_HEIGHT) * sunMass);
            float sunFade = smoothstep(-0.12, 0.03, sunHeight);
            vec3 sunLight = SUN_RADIANCE * sunFade * sunTransmittance;

            // Extinction along the view ray (below the horizon the ray stays at the horizon's air mass).
            float viewCos = clamp(viewHeight, 0.0, 1.0);
            float viewMass = 1.0 / (viewCos + 0.50572 * pow(max(96.07995 - acos(viewCos) * 57.29577951, 1e-3), -1.6364));
            vec3 opticalDepth = betaR * RAYLEIGH_HEIGHT * viewMass + betaM * MIE_HEIGHT * viewMass;
            vec3 extinction = exp(-opticalDepth);

            float cosTheta = dot(view, sun);
            float rayleighPhase = 3.0 / (16.0 * PI) * (1.0 + cosTheta * cosTheta);
            float g = clamp(mieDirectionalG, 0.0, 0.999);
            float mieDenominator = max(1.0 + g * g - 2.0 * g * cosTheta, 1e-4);
            float miePhase = (1.0 - g * g) / (4.0 * PI * mieDenominator * sqrt(mieDenominator));

            vec3 scatter = (betaR * rayleighPhase + betaM * miePhase) / max(betaR + betaM, vec3(1e-12));
            vec3 radiance = sunLight * scatter * (1.0 - extinction);

            // Faint light after sunset so the sky does not turn black at once.
            radiance += vec3(0.0015, 0.0025, 0.005) * SUN_RADIANCE * smoothstep(-0.3, 0.0, sunHeight);

            // The sun disc, dimmed and reddened by the view-path extinction.
            float disc = smoothstep(SUN_DISC - 0.00004, SUN_DISC, cosTheta);
            radiance += SUN_RADIANCE * 400.0 * sunFade * disc * extinction;

            // Below the horizon: a darker haze toward the ground.
            radiance *= mix(1.0, 0.35, smoothstep(0.0, -0.15, viewHeight));
            gl_FragColor = vec4(radiance, 1.0);
            #include <tonemapping_fragment>
            #include <colorspace_fragment>
        }
        """;
}
