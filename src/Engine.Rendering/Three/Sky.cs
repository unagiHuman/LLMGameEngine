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
    //   n = 1.0003, N = 2.545e25 m^-3, rho = 0.035, lambda = 680 / 550 / 450 nm.
    // Mie (aerosols): beta = 0.434 c(T) pi (2 pi / lambda)^2 K(lambda), c(T) = 2e-18 T (Junge exponent 4).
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
        const vec3 RAYLEIGH_BETA = vec3(5.8045e-6, 1.35629e-5, 3.02659e-5);
        const vec3 MIE_SPECTRAL = vec3(1.59711e-4, 2.41287e-4, 3.54061e-4);
        const float RAYLEIGH_HEIGHT = 8400.0;
        const float MIE_HEIGHT = 1250.0;

        void main() {
            vec3 view = normalize(vSkyView);
            vec3 sun = normalize(sunPosition);
            vec3 zenithAxis = normalize(up);
            float sunHeight = dot(sun, zenithAxis);
            float viewHeight = dot(view, zenithAxis);

            vec3 betaR = RAYLEIGH_BETA * max(rayleigh, 0.0);
            vec3 betaM = MIE_SPECTRAL * max(turbidity, 0.0) * max(mieCoefficient, 0.0);

            // Use an elevation response for incident daylight. Attenuating all
            // scattered light by the solar slant path erases blue at low sun.
            float elevation = 0.5 * PI - acos(clamp(sunHeight, -1.0, 1.0));
            float daylight = 1.0 - exp(-max(elevation + 0.04, 0.0) / 1.5);

            // Extinction along the view ray (below the horizon the ray stays at the horizon's air mass).
            float viewCos = clamp(viewHeight, 0.0, 1.0);
            float viewMass = 1.0 / (viewCos + 0.50572 * pow(max(96.07995 - acos(viewCos) * 57.29577951, 1e-3), -1.6364));
            vec3 opticalDepth = betaR * RAYLEIGH_HEIGHT * viewMass + betaM * MIE_HEIGHT * viewMass;
            vec3 extinction = exp(-opticalDepth);

            float cosTheta = clamp(dot(view, sun), -1.0, 1.0);
            float halfAngle2 = 0.5 + 0.5 * cosTheta;
            float rayleighPhase = 3.0 / (16.0 * PI) * (1.0 + halfAngle2 * halfAngle2);
            float g = clamp(mieDirectionalG, 0.0, 0.999);
            float mieDenominator = max(1.0 + g * g - 2.0 * g * cosTheta, 1e-4);
            float miePhase = (1.0 - g * g) / (4.0 * PI * mieDenominator * sqrt(mieDenominator));

            vec3 scatter = (betaR * rayleighPhase + betaM * miePhase) / max(betaR + betaM, vec3(1e-12));
            // Split the forward lobe into transmitted and diffuse contributions.
            // Bias the horizon toward transmitted light, without tinting the zenith.
            vec3 flux = (1000.0 * daylight) * scatter;
            vec3 diffuse = flux * (1.0 - extinction);
            float horizon = pow(1.0 - clamp(sunHeight, 0.0, 1.0), 5.0);
            vec3 gain = mix(vec3(1.0), sqrt(flux * extinction), horizon);
            vec3 energy = diffuse * sqrt(diffuse) * gain;
            float disc = smoothstep(0.9999567, 0.9999767, cosTheta);
            energy += extinction * (0.1 + 19000.0 * daylight * disc);
            // Compress the atmospheric dynamic range before renderer exposure.
            vec3 radiance = pow(energy * 0.04 + vec3(0.0, 0.0003, 0.00075), vec3(1.0 / 2.4));
            gl_FragColor = vec4(radiance, 1.0);
            #include <tonemapping_fragment>
            #include <colorspace_fragment>
        }
        """;
}
