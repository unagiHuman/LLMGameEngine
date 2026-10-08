using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>
/// CPU reference and explicit sky creation job for a spherical Rayleigh + Henyey-Greenstein Mie atmosphere.
/// Local rays use a +Y radial observer, opaque ground occultation, RGB absorption, and double-precision accumulators.
/// The sky Cube and direct sun use the same validated source. No integration is scheduled by Draw or Tick.
/// </summary>
public sealed class AtmosphereModel
{
    public AtmosphereParameters Parameters { get; }
    public AtmosphereIntegrationSettings Settings { get; }
    public string SourceHash { get; }
    /// <summary>Creation-time local isotropic higher-order approximation per unit solar irradiance; null when its scale is zero.</summary>
    public AtmosphereMultipleScatteringLut? MultipleScattering { get; }
    private readonly AtmosphereGroundIrradianceTable? groundIrradiance;
    private readonly AtmosphereGroundIrradianceTable? groundMultipleIrradiance;
    /// <summary>Attenuated beam-normal irradiance at the authored observer. Apply the surface cosine separately.</summary>
    public Vector3 DirectSunIrradiance { get; }

    public AtmosphereModel(AtmosphereParameters? parameters = null, AtmosphereIntegrationSettings? settings = null)
    {
        Parameters = parameters ?? new(); Settings = settings ?? new();
        Parameters.Validate(); Settings.Validate();
        SourceHash = HashSource();
        DirectSunIrradiance = DirectSunIrradianceAtAltitude(Parameters.ObserverAltitudeMetres);
        if (Parameters.GroundAlbedo != Vector3.Zero) groundIrradiance = new(this);
        if (Parameters.MultipleScatteringScale > 0f) MultipleScattering = new(this);
        if (groundIrradiance is not null && MultipleScattering is not null) groundMultipleIrradiance = new(this, multipleOnly: true);
    }

    /// <summary>
    /// Sample from the authored observer toward a finite nonzero direction. Null distance integrates to atmosphere exit or ground;
    /// an explicit distance is finite, nonnegative and at most 1,000,000 world units. No solar disc is added.
    /// Authored ground albedo adds a Lambert terminal; authored multiple scattering adds the local isotropic LUT source.
    /// </summary>
    public AtmosphereRaySample SampleRay(Vector3 direction, float? maxDistanceWorldUnits = null)
        => SampleRayFromAltitude(Parameters.ObserverAltitudeMetres, direction, maxDistanceWorldUnits);

    /// <summary>Use another valid radial observer altitude with the same sun, coefficients and deterministic integration settings.</summary>
    public AtmosphereRaySample SampleRayFromAltitude(float altitudeMetres, Vector3 direction, float? maxDistanceWorldUnits = null)
    {
        Parameters.ValidateAltitude(altitudeMetres);
        D3 ray = Unit(direction);
        if (maxDistanceWorldUnits.HasValue && (!float.IsFinite(maxDistanceWorldUnits.Value)
            || maxDistanceWorldUnits.Value is < 0f or > 1_000_000f))
            throw new RenderContractException("ATMOSPHERE_RAY_DISTANCE");
        D3 origin = new(0d, (double)Parameters.PlanetRadiusMetres + altitudeMetres, 0d);
        double distance = AtmosphereExit(origin, ray);
        bool ground = GroundDistance(origin, ray, out double groundDistance) && groundDistance <= distance;
        if (ground) distance = groundDistance;
        if (maxDistanceWorldUnits.HasValue)
        {
            double maximum = (double)maxDistanceWorldUnits.Value * Parameters.MetresPerWorldUnit;
            if (maximum < distance) { distance = maximum; ground = false; }
        }
        if (distance == 0d) return new(Vector3.Zero, Vector3.One, 0f, ground);

        D3 sun = Unit(Parameters.SunDirection), irradiance = new(Parameters.SolarIrradiance);
        double cosine = D3.Dot(ray, sun), phaseR = RayleighPhaseValue(cosine), phaseM = MiePhaseValue(cosine, Parameters.MieAnisotropy);
        D3 betaR = new(Parameters.RayleighScatteringPerMetre), betaM = new(Parameters.MieScatteringPerMetre);
        D3 radiance = D3.Zero, transmittance = D3.One;
        var quadrature = new RayQuadrature(origin, ray, distance, Settings.ViewSamples);
        for (int i = 0; i < Settings.ViewSamples; i++)
        {
            var segment = quadrature.Segment(i);
            double step = segment.Length;
            D3 point = origin + ray * segment.Midpoint;
            D3 density = Density(point.Length - Parameters.PlanetRadiusMetres);
            D3 extinction = Extinction(density);
            D3 source = (betaR * (density.X * phaseR) + betaM * (density.Y * phaseM))
                * irradiance * SunTransmittance(point, sun);
            if (MultipleScattering is not null)
            {
                float altitude = (float)(point.Length - Parameters.PlanetRadiusMetres);
                float sunCosine = (float)Math.Clamp(D3.Dot(point, sun) / point.Length, -1d, 1d);
                source += (betaR * density.X + betaM * density.Y) * irradiance
                    * new D3(MultipleScattering.SampleIsotropicRadiance(altitude, sunCosine)) * Parameters.MultipleScatteringScale;
            }
            // Constant midpoint medium is integrated analytically within each segment, including RGB absorption.
            radiance += transmittance * source * SegmentIntegral(extinction, step);
            transmittance *= Attenuation(extinction * step);
        }
        if (ground && Parameters.GroundAlbedo != Vector3.Zero)
        {
            D3 terminal = origin + ray * distance;
            float sunCosine = (float)Math.Clamp(D3.Dot(terminal, sun) / terminal.Length, -1d, 1d);
            radiance += transmittance * new D3(GroundRadianceAtSunZenith(sunCosine));
        }
        return new(ToVector(radiance), ToVector(transmittance), Finite(distance / Parameters.MetresPerWorldUnit), ground);
    }

    /// <summary>Beam-normal direct solar irradiance; exact ground occultation makes it zero below the spherical horizon.</summary>
    public Vector3 DirectSunIrradianceAtAltitude(float altitudeMetres)
    {
        Parameters.ValidateAltitude(altitudeMetres);
        D3 origin = new(0d, (double)Parameters.PlanetRadiusMetres + altitudeMetres, 0d);
        return ToVector(new D3(Parameters.SolarIrradiance) * SunTransmittance(origin, Unit(Parameters.SunDirection)));
    }

    /// <summary>Beam-normal irradiance for a local radial sun cosine, independent of the authored world sun direction.</summary>
    public Vector3 DirectSunIrradianceAtAltitude(float altitudeMetres, float sunZenithCosine)
    {
        Parameters.ValidateAltitude(altitudeMetres); ValidateCosine(sunZenithCosine);
        D3 origin = new(0d, (double)Parameters.PlanetRadiusMetres + altitudeMetres, 0d);
        return ToVector(new D3(Parameters.SolarIrradiance) * SunTransmittance(origin, SunAtCosine(sunZenithCosine)));
    }

    /// <summary>Lambert ground radiance divided channelwise by solar irradiance. Includes direct and single-scattered sky illumination,
    /// plus a finite outward-hemisphere integral of the explicitly scaled higher-order sky when enabled.
    /// It does not reflect a local 4pi mean back onto itself; vacuum ground cannot illuminate itself. The solar disk is not part of sky illumination.</summary>
    public Vector3 GroundRadiancePerUnitAtSunZenith(float sunZenithCosine)
    {
        ValidateCosine(sunZenithCosine);
        Vector3 radiance = GroundBaseRadiancePerUnit(sunZenithCosine);
        if (groundMultipleIrradiance is not null) radiance += Parameters.GroundAlbedo
            * groundMultipleIrradiance.Sample(sunZenithCosine) * (Parameters.MultipleScatteringScale / MathF.PI);
        return radiance;
    }

    /// <summary>Lambert ground radiance in the same linear units as SampleRay, with the model's solar irradiance applied once.</summary>
    public Vector3 GroundRadianceAtSunZenith(float sunZenithCosine)
        => GroundRadiancePerUnitAtSunZenith(sunZenithCosine) * Parameters.SolarIrradiance;

    internal Vector3 GroundBaseRadiancePerUnit(float sunZenithCosine)
    {
        if (groundIrradiance is null) return Vector3.Zero;
        D3 origin = new(0d, Parameters.PlanetRadiusMetres, 0d);
        Vector3 direct = ToVector(SunTransmittance(origin, SunAtCosine(sunZenithCosine))) * MathF.Max(0f, sunZenithCosine);
        return Parameters.GroundAlbedo * (direct + groundIrradiance.Sample(sunZenithCosine)) / MathF.PI;
    }

    // Creation-only unit-solar ray. The seed branch never samples the higher-order LUT or a reflected ground terminal.
    // The explicit higher-only branch is used after LUT completion to integrate outward-hemisphere ground irradiance without self-reflection.
    internal AtmosphereMultipleScatteringRay IntegrateMultipleScatteringSeed(float altitudeMetres, float sunZenithCosine,
        Vector3 direction, bool isotropicPhase, bool multipleOnly = false)
    {
        D3 origin = new(0d, (double)Parameters.PlanetRadiusMetres + altitudeMetres, 0d), ray = Unit(direction), sun = SunAtCosine(sunZenithCosine);
        double distance = AtmosphereExit(origin, ray);
        bool ground = GroundDistance(origin, ray, out double groundDistance) && groundDistance <= distance;
        if (ground) distance = groundDistance;
        double cosine = D3.Dot(ray, sun);
        double phaseR = isotropicPhase ? 1d / (4d * Math.PI) : RayleighPhaseValue(cosine);
        double phaseM = isotropicPhase ? phaseR : MiePhaseValue(cosine, Parameters.MieAnisotropy);
        D3 betaR = new(Parameters.RayleighScatteringPerMetre), betaM = new(Parameters.MieScatteringPerMetre);
        D3 radiance = D3.Zero, feedback = D3.Zero, transmittance = D3.One;
        var quadrature = new RayQuadrature(origin, ray, distance, Settings.ViewSamples);
        for (int i = 0; i < Settings.ViewSamples; i++)
        {
            var segment = quadrature.Segment(i); D3 point = origin + ray * segment.Midpoint;
            D3 density = Density(point.Length - Parameters.PlanetRadiusMetres), extinction = Extinction(density);
            D3 integral = transmittance * SegmentIntegral(extinction, segment.Length);
            if (multipleOnly)
            {
                float height = (float)(point.Length - Parameters.PlanetRadiusMetres);
                float localSunCosine = (float)Math.Clamp(D3.Dot(point, sun) / point.Length, -1d, 1d);
                radiance += integral * (betaR * density.X + betaM * density.Y)
                    * new D3(MultipleScattering!.SampleIsotropicRadiance(height, localSunCosine));
            }
            else radiance += integral * (betaR * (density.X * phaseR) + betaM * (density.Y * phaseM)) * SunTransmittance(point, sun);
            feedback += integral * (betaR * density.X + betaM * density.Y);
            transmittance *= Attenuation(extinction * segment.Length);
        }
        D3 terminal = origin + ray * distance;
        float groundSunCosine = (float)Math.Clamp(D3.Dot(terminal, sun) / terminal.Length, -1d, 1d);
        return new(ToVector(radiance), ToVector(feedback), ToVector(transmittance), ground, groundSunCosine);
    }

    private static D3 SunAtCosine(float cosine) => new(Math.Sqrt(Math.Max(0d, 1d - (double)cosine * cosine)), cosine, 0d);

    /// <summary>
    /// Owned single-mip linear HDR RGBA32F sky Cube, with exactly the TextureCubeAsset/Vulkan face convention.
    /// Includes explicitly authored ground/multiple scattering, but no solar disk: use DirectSunIrradiance independently and draw the solar disc separately.
    /// Run once at creation or explicit source replacement; the result is reusable by the existing EnvironmentLighting.Bake API.
    /// </summary>
    public TextureCubeAsset BakeSkyRadiance(int faceSize = 16)
    {
        if (faceSize is < 1 or > TextureCubeAsset.MaximumSize) throw new RenderContractException("ATMOSPHERE_SKY_CUBE_SIZE");
        var faces = new float[6][];
        for (int face = 0; face < 6; face++)
        {
            var data = new float[faceSize * faceSize * 4]; faces[face] = data;
            for (int y = 0; y < faceSize; y++) for (int x = 0; x < faceSize; x++)
            {
                Vector3 direction = Cube.Direction((CubeFace)face, (x + .5f) * 2f / faceSize - 1f, (y + .5f) * 2f / faceSize - 1f);
                Vector3 radiance = SampleRay(direction).Radiance; int index = (y * faceSize + x) * 4;
                data[index] = radiance.X; data[index + 1] = radiance.Y; data[index + 2] = radiance.Z; data[index + 3] = 1f;
            }
        }
        return new TextureCubeAsset(faceSize, faces);
    }

    /// <summary>Relative Rayleigh, Mie and triangular ozone density. Outside the layer all three are zero.</summary>
    public Vector3 DensityAtAltitude(float altitudeMetres)
    {
        if (!float.IsFinite(altitudeMetres)) throw new RenderContractException("ATMOSPHERE_DENSITY_ALTITUDE");
        return ToVector(Density(altitudeMetres));
    }

    /// <summary>Normalized Rayleigh phase in inverse steradians. Cosine must be finite and within [-1,1].</summary>
    public static float RayleighPhase(float cosine)
    {
        ValidateCosine(cosine); return Finite(RayleighPhaseValue(cosine));
    }
    /// <summary>Normalized Henyey-Greenstein phase in inverse steradians. The supported asymmetry is [-.95,.95].</summary>
    public static float MiePhase(float cosine, float anisotropy)
    {
        ValidateCosine(cosine);
        if (!float.IsFinite(anisotropy) || anisotropy is < -.95f or > .95f) throw new RenderContractException("ATMOSPHERE_MIE_PHASE");
        return Finite(MiePhaseValue(cosine, anisotropy));
    }

    private D3 SunTransmittance(D3 point, D3 sun)
    {
        if (GroundDistance(point, sun, out _)) return D3.Zero;
        double distance = AtmosphereExit(point, sun);
        var quadrature = new RayQuadrature(point, sun, distance, Settings.SunSamples);
        D3 opticalDepth = D3.Zero;
        for (int i = 0; i < Settings.SunSamples; i++)
        {
            var segment = quadrature.Segment(i);
            opticalDepth += Extinction(Density((point + sun * segment.Midpoint).Length - Parameters.PlanetRadiusMetres)) * segment.Length;
        }
        return Attenuation(opticalDepth);
    }

    private D3 Density(double altitude)
    {
        if (altitude < 0d || altitude > (double)Parameters.AtmosphereRadiusMetres - Parameters.PlanetRadiusMetres) return D3.Zero;
        return new(Math.Exp(-altitude / Parameters.RayleighScaleHeightMetres), Math.Exp(-altitude / Parameters.MieScaleHeightMetres),
            Math.Max(0d, 1d - Math.Abs(altitude - Parameters.OzoneCentreAltitudeMetres) / Parameters.OzoneHalfWidthMetres));
    }
    private D3 Extinction(D3 density) => new D3(Parameters.RayleighScatteringPerMetre) * density.X
        + (new D3(Parameters.MieScatteringPerMetre) + new D3(Parameters.MieAbsorptionPerMetre)) * density.Y
        + new D3(Parameters.OzoneAbsorptionPerMetre) * density.Z;

    private double AtmosphereExit(D3 origin, D3 direction)
    {
        double b = D3.Dot(origin, direction), r = origin.Length, radius = Parameters.AtmosphereRadiusMetres;
        double discriminant = b * b - (r - radius) * (r + radius);
        if (discriminant < 0d) throw new RenderContractException("ATMOSPHERE_RAY_GEOMETRY");
        // Positive root; using c/q avoids cancellation for an observer approaching the outer boundary.
        double root = Math.Sqrt(discriminant), distance = b > 0d ? (radius - r) * (radius + r) / (b + root) : -b + root;
        if (!double.IsFinite(distance) || distance < 0d) throw new RenderContractException("ATMOSPHERE_RAY_GEOMETRY");
        return distance;
    }
    private bool GroundDistance(D3 origin, D3 direction, out double distance)
    {
        double b = D3.Dot(origin, direction), r = origin.Length, radius = Parameters.PlanetRadiusMetres;
        double discriminant = b * b - (r - radius) * (r + radius);
        distance = 0d;
        if (b >= 0d || discriminant < 0d) return false;
        // Smaller nonnegative root, including an immediate downward ray at altitude zero.
        distance = (r - radius) * (r + radius) / (-b + Math.Sqrt(discriminant));
        return distance >= 0d;
    }
    private static D3 Attenuation(D3 tau) => new(Math.Exp(-tau.X), Math.Exp(-tau.Y), Math.Exp(-tau.Z));
    private static D3 SegmentIntegral(D3 extinction, double distance)
    {
        static double Component(double coefficient, double length)
        {
            double tau = coefficient * length;
            return tau < .001d ? length * (1d + tau * (-.5d + tau * (1d / 6d - tau / 24d))) : (1d - Math.Exp(-tau)) / coefficient;
        }
        return new(Component(extinction.X, distance), Component(extinction.Y, distance), Component(extinction.Z, distance));
    }
    private static double RayleighPhaseValue(double cosine) => 3d * (1d + cosine * cosine) / (16d * Math.PI);
    private static double MiePhaseValue(double cosine, double anisotropy)
        => (1d - anisotropy * anisotropy) / (4d * Math.PI * Math.Pow(1d + anisotropy * anisotropy - 2d * anisotropy * cosine, 1.5d));
    private static void ValidateCosine(float cosine)
    {
        if (!float.IsFinite(cosine) || cosine is < -1f or > 1f) throw new RenderContractException("ATMOSPHERE_PHASE_COSINE");
    }
    private static D3 Unit(Vector3 value)
    {
        if (!RenderMath.Finite(value)) throw new RenderContractException("ATMOSPHERE_RAY_DIRECTION");
        D3 direction = new(value); double length = direction.Length;
        if (!(length > 0d)) throw new RenderContractException("ATMOSPHERE_RAY_DIRECTION");
        return direction * (1d / length);
    }
    private static float Finite(double value)
    {
        float result = (float)value;
        if (!float.IsFinite(result) || result < 0f) throw new RenderContractException("ATMOSPHERE_NUMERIC_RESULT");
        return result;
    }
    private static Vector3 ToVector(D3 value) => new(Finite(value.X), Finite(value.Y), Finite(value.Z));

    private string HashSource()
    {
        var values = new List<float>();
        void Scalar(float value) => values.Add(value);
        void Vector(Vector3 value) { Scalar(value.X); Scalar(value.Y); Scalar(value.Z); }
        Scalar(Parameters.MetresPerWorldUnit); Scalar(Parameters.PlanetRadiusMetres); Scalar(Parameters.AtmosphereRadiusMetres);
        Scalar(Parameters.ObserverAltitudeMetres); Vector(Parameters.SunDirection); Vector(Parameters.SolarIrradiance);
        Scalar(Parameters.SolarAngularRadiusRadians); Vector(Parameters.RayleighScatteringPerMetre); Scalar(Parameters.RayleighScaleHeightMetres);
        Vector(Parameters.MieScatteringPerMetre); Vector(Parameters.MieAbsorptionPerMetre); Scalar(Parameters.MieScaleHeightMetres);
        Scalar(Parameters.MieAnisotropy); Vector(Parameters.OzoneAbsorptionPerMetre); Scalar(Parameters.OzoneCentreAltitudeMetres);
        Scalar(Parameters.OzoneHalfWidthMetres); Scalar(Settings.ViewSamples); Scalar(Settings.SunSamples);
        bool extended = Parameters.GroundAlbedo != Vector3.Zero || Parameters.MultipleScatteringScale > 0f;
        if (extended)
        {
            Vector(Parameters.GroundAlbedo); Scalar(Parameters.MultipleScatteringScale);
            Scalar(Settings.MultipleScattering.AltitudeSamples); Scalar(Settings.MultipleScattering.SunZenithSamples);
            Scalar(Settings.MultipleScattering.DirectionSamples); Scalar(Settings.MultipleScattering.GroundHemisphereSamples);
        }
        byte[] payload = new byte[8 + values.Count * sizeof(float)];
        if (extended) "ATMOS2\0\0"u8.CopyTo(payload); else "ATMOS1\0\0"u8.CopyTo(payload);
        for (int i = 0; i < values.Count; i++)
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8 + i * 4, 4), BitConverter.SingleToInt32Bits(values[i]));
        return Convert.ToHexStringLower(SHA256.HashData(payload));
    }

    private readonly record struct D3(double X, double Y, double Z)
    {
        public D3(Vector3 value) : this(value.X, value.Y, value.Z) { }
        public static D3 Zero => new(0d, 0d, 0d);
        public static D3 One => new(1d, 1d, 1d);
        public double Length => Math.Sqrt(Dot(this, this));
        public static double Dot(D3 a, D3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static D3 operator *(D3 a, D3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public static D3 operator *(D3 a, double b) => new(a.X * b, a.Y * b, a.Z * b);
    }

    // Quadratic interval boundaries concentrate samples toward the minimum-altitude point on the finite ray.
    // A uniform 100 km / 16 solar march would largely skip the thin near-ground Mie layer even at zenith.
    private readonly struct RayQuadrature
    {
        private readonly double distance, closest;
        private readonly int samples, leftSamples;
        public RayQuadrature(D3 origin, D3 direction, double distance, int samples)
        {
            this.distance = distance; this.samples = samples;
            closest = Math.Clamp(-D3.Dot(origin, direction), 0d, distance);
            leftSamples = closest == 0d ? 0 : closest == distance ? samples
                : Math.Clamp((int)Math.Round(samples * closest / distance), 1, samples - 1);
        }
        public (double Midpoint, double Length) Segment(int index)
        {
            double start = Boundary(index), end = Boundary(index + 1);
            return ((start + end) * .5d, end - start);
        }
        private double Boundary(int index)
        {
            if (index == 0) return 0d;
            if (index == samples) return distance;
            if (index <= leftSamples)
            {
                double fraction = 1d - (double)index / leftSamples;
                return closest * (1d - fraction * fraction);
            }
            double outward = (double)(index - leftSamples) / (samples - leftSamples);
            return closest + (distance - closest) * outward * outward;
        }
    }
}
