using System.Numerics;

namespace Samples.ShoreFoamLab;

internal enum ShoreFoamProfile { Legacy, CoastalBody }

/// <summary>An authored whole-shore material network. Fresh foam is deposited
/// along the entire water front; a transported photo-derived guide shapes its
/// draining rear branches and pores. Domain and deposition never depend on a
/// camera or capture rectangle. This does not solve a two-phase fluid.</summary>
internal static class ShoreFoamModel
{
    internal const float DurationSeconds = 10f;
    internal const float MinimumX = -8f, MaximumX = 8f;
    internal const float MinimumZ = -.5f, MaximumZ = 1.7f;
    internal readonly record struct Sample(float SignedDistance, float Thickness, float Density, float Wetness);
    private readonly record struct Field(float Distance, float Height, float Density, float Behind);

    internal static ShoreFoamState Evaluate(float clock, ShoreFoamProfile profile = ShoreFoamProfile.Legacy)
    {
        if (!float.IsFinite(clock) || clock < 0 || clock > 86400) throw new ArgumentOutOfRangeException(nameof(clock));
        float time = MathF.Min(clock, DurationSeconds), travel = MaterialTravel(time);
        return new(time, travel, .10f + .89f * Smooth(time, .7f, 3.8f) - .61f * Smooth(time, 5.4f, 9f),
            1 - Smooth(time, 8.1f, 9.9f)) { Profile = profile };
    }

    internal static float SandHeight(float x, float z)
        => .046f * z - .012f + .0055f * MathF.Sin(.73f * x + .35f * z) + .002f * MathF.Sin(2.6f * x - 1.2f * z);
    internal static float Front(float x, float clock)
    {
        float time = Math.Clamp(clock, 0, DurationSeconds);
        return -.22f + 1.35f * Smooth(time, .4f, 4.1f) - .95f * Smooth(time, 4.7f, 8.9f)
            + .043f * MathF.Sin(3.3f * x + .31f) + .024f * MathF.Sin(8.6f * x - .82f)
            + .009f * MathF.Sin(19.7f * x + 1.4f);
    }
    internal static float WaterHeight(float x, float z, float clock)
    {
        float front = Front(x, clock), ground = SandHeight(x, z);
        float offshore = 1 - Smooth(z, -.35f, .25f);
        float small = .0028f * MathF.Sin(4.7f * x - 5.1f * z - 2.8f * clock)
            + .0015f * MathF.Sin(7.6f * x + 6.8f * z - 3.9f * clock);
        float nose = .009f * MathF.Exp(-MathF.Pow((z - front + .05f) / .10f, 2))
            * Smooth(clock, .25f, 1.1f) * (1 - Smooth(clock, 6.1f, 9f));
        // A capillary-depth nose reaches the sand continuously. The former
        // 3 mm floor followed by a -5 mm step exposed a hard water ledge and
        // left the foam volume visibly sitting above its supporting water.
        float behind = front - z;
        float contact = Smooth(behind, -.018f, .065f);
        float dry = 1 - Smooth(behind, -.018f, 0);
        float depth = MathF.Max(small * offshore + nose - ground, .003f);
        return ground + depth * contact - .005f * dry;
    }
    internal static float FoamSeatHeight(float x, float z, float clock)
        => MathF.Max(SandHeight(x, z) + .0003f, WaterHeight(x, z, clock) + .0003f);

    /// <summary>The continuous mirrored/warped guide chart for rear morphology.
    /// Whole-shore fresh deposition uses world coordinates independently of
    /// the finite photograph. Mesh UV carries optical H/rho, not this chart.</summary>
    internal static Vector2 MaterialUv(ShoreFoamState state, float x, float z)
        => MaterialChart(state, x, z, out _, out _);

    /// <summary>Current water contact plus the last two seconds of wetted sand.
    /// The peak at 4.1 seconds is included explicitly; no simulation History or
    /// mutable last-frame cache is inferred from a paused/replayed clock.</summary>
    internal static float Wetness(float x, float z, float clock)
    {
        float time = Math.Clamp(clock, 0, DurationSeconds);
        float wet = Smooth(Front(x, time) - z, -.025f, .045f);
        for (int i = 1; i <= 8; i++)
        {
            float lag = i * .25f;
            if (time < lag) break;
            float memory = 1 - Smooth(lag, .35f, 2f);
            wet = MathF.Max(wet, memory * Smooth(Front(x, time - lag) - z, -.025f, .045f));
        }
        if (time >= 4.1f && time <= 6.1f)
            wet = MathF.Max(wet, (1 - Smooth(time - 4.1f, .35f, 2f))
                * Smooth(Front(x, 4.1f) - z, -.025f, .045f));
        return Math.Clamp(wet, 0, 1);
    }

    internal static Sample At(ShoreFoamState state, float x, float z)
    {
        Field field = FieldCore(state, x, z, includeHeight: true);
        float wet = Smooth(field.Behind, -.06f, .15f)
            * (1 - Smooth(field.Behind, state.TailDepth, state.TailDepth + .22f));
        return new(field.Distance, field.Height, field.Density, wet);
    }
    internal static float SignedDistance(ShoreFoamState state, float x, float z)
        => FieldCore(state, x, z, includeHeight: false).Distance;
    // A regular mesh column shares its two front values. This overload only
    // reuses identical scalar results; arbitrary contour points keep the normal
    // path and do not approximate their current or retained material chart.
    internal static float SignedDistance(ShoreFoamState state, float x, float z, float currentFront, float birthFront)
        => FieldCore(state, x, z, false, currentFront, birthFront).Distance;
    private static Field FieldCore(ShoreFoamState state, float x, float z, bool includeHeight)
        => FieldCore(state, x, z, includeHeight, Front(x, state.Clock), Front(x, 3f));
    private static Field FieldCore(ShoreFoamState state, float x, float z, bool includeHeight, float currentFront, float birthFront)
    {
        Vector2 uv = MaterialChart(state, x, z, currentFront, birthFront, out float age, out float behind);
        float u = uv.X, v = uv.Y;
        float frontWeight = 1 - Smooth(MathF.Abs(behind), .03f, .17f);
        // A finite photograph cannot decide whether another part of the shore
        // receives foam. Every x has a fresh, uneven low body at the same front
        // as the water. Width and shoulders vary continuously in world metres;
        // the older guide remains free to open pores and break behind it.
        float sourceWidth = .035f + .040f * Noise(x * 4.3f + .7f, state.MaterialTravel * 1.4f, 103);
        float sourceCentre = .028f + .020f * Noise(x * 2.9f - .4f, state.MaterialTravel * 1.1f, 107);
        float freshDistance = sourceWidth - MathF.Abs(behind - sourceCentre);
        float outline = MathF.Min(MathF.Min(x - MinimumX, MaximumX - x),
            MathF.Min(behind + .055f, MathF.Max(.22f, state.TailDepth + .08f) - behind));
        // Young material is continually deposited at the moving nose. Older
        // rear material drains by its retained guide birth coordinates.
        float localAge = age * (1 - .72f * frontWeight);
        float drain = Smooth(localAge, .5f, 4f);
        float q = Math.Clamp(FoamReferenceGuide.Sample(u, v), 0, 1);
        if (state.Profile == ShoreFoamProfile.CoastalBody)
            return CoastalBody(state, x, z, uv, q, behind, outline, includeHeight);
        float dx = 1f / (FoamReferenceGuide.Width - 1), dz = 1f / (FoamReferenceGuide.Height - 1);
        float gx = FoamReferenceGuide.Sample(u + dx, v) - FoamReferenceGuide.Sample(u - dx, v);
        float gz = FoamReferenceGuide.Sample(u, v + dz) - FoamReferenceGuide.Sample(u, v - dz);
        float drainageSupport = Math.Clamp((MathF.Abs(gx) + MathF.Abs(gz)) * 2.5f, 0, 1);
        float mx = x, mz = v * .80f;
        // This unequal clock belongs to the retained material, not to the mesh
        // grid. Local constrictions therefore continue to narrow while the same
        // branch stretches; pausing/revisiting a clock does not reseed its cuts.
        float unequal = Noise(mx * 4.7f + 1.1f, mz * 6.9f - .7f, 37);
        float localDrain = Smooth(localAge, .65f + 1.9f * unequal, 3.1f + 2.3f * unequal);
        float neckDrain = localDrain * (1 - .86f * frontWeight)
            * (.35f + .65f * (1 - Smooth(q, .53f, .88f)));
        // Real guide-distance erosion changes the contour, not merely its white
        // colour. Narrow aged necks open first; dense young fronts remain intact.
        float erosion = drain * (.0014f + .0045f * drainageSupport)
            * (.55f + .45f * (1 - q)) + .014f * neckDrain;
        float threshold = .40f + .045f * localDrain * (1 - .45f * q);
        float edge = FoamReferenceGuide.EdgeDistance(u, v);
        // Death retracts the footprint. It does not multiply every body height
        // towards zero, which previously left broad opaque plates at extinction.
        float born = Smooth(state.Clock, .15f, .8f);
        float exhaustion = .035f * (1 - born) + .027f * (1 - state.Life);
        float distance = MathF.Min((q - threshold) * .030f, edge - erosion) - exhaustion;
        // Life only retires old branches. The visible water front keeps
        // depositing foam even at the beginning/end of this authored replay.
        float finalDistance = MathF.Min(MathF.Max(distance, freshDistance), outline);
        // Meshing probes and root searches only need the contour. Computing
        // crown noise and thickness at every rejected grid point is unnecessary.
        if (!includeHeight) return new(finalDistance, 0, 0, behind);
        float radius = .012f + .017f * frontWeight;
        float shapeDistance = MathF.Max(distance, freshDistance);
        float fresh = Smooth(freshDistance, -.008f, .014f);
        float opticalDensity = MathF.Max(q * (1 - .40f * localDrain), .88f * fresh);
        float crown = MathF.Sqrt(Math.Clamp(MathF.Max(0, shapeDistance) / radius, 0, 1));
        float q2 = MathF.Max(q * q, .78f * fresh);
        // Resolve centimetre-scale gas pockets in actual geometry. The broad
        // positive body is broken into unequal crowns and shallow drainage
        // saddles. These are not isolated spheres and cannot hide a pore.
        float broad = Noise(mx * 14.7f + .31f * mz, mz * 27.1f - .19f * mx, 11);
        float small = Noise(mx * 39.3f + .41f, mz * 35.7f - .13f, 23);
        // Broad crowns retain contact through low saddles. Their unequal rise
        // is not a chain of round caps or one uniform tube along the white nose.
        // Reuse the existing slow material clock field for the large shoulders.
        float shoulders = Smooth(unequal, .24f, .76f);
        float crownVariation = .22f + .80f * Smooth(broad, .22f, .78f) + .22f * small;
        float peak = (.0028f + .0058f * q2
            + frontWeight * q2 * (.0045f + .0105f * shoulders)) * crownVariation;
        float thinning = 1 - (.43f - .26f * frontWeight) * localDrain;
        // A narrow, depleted remnant remains rounded rather than retaining the
        // original wide plateau at a fraction of a millimetre tall.
        float narrowHeight = .0018f + 1.30f * MathF.Max(0, shapeDistance);
        float height = MathF.Min(.024f, .00045f + MathF.Min(peak * thinning, narrowHeight) * crown);
        return new(finalDistance, height, opticalDensity, behind);
    }

    private static Field CoastalBody(ShoreFoamState state, float x, float z, Vector2 uv,
        float q, float behind, float outline, bool includeHeight)
    {
        float age = MathF.Max(0, state.Clock - (.65f + 1.05f * Math.Clamp(uv.Y,0,1)));
        float unequal=Noise(x*4.7f+1.1f,uv.Y*5.52f-.7f,37);
        float drain=Smooth(age,.8f+1.2f*unequal,4.2f+1.3f*unequal);
        float born=Smooth(state.Clock,.15f,.8f);
        float retirement=.030f*(1-born)+.028f*(1-state.Life);
        float guide=MathF.Min((q-(.43f+.025f*drain))*.036f,
            FoamReferenceGuide.EdgeDistance(uv.X,uv.Y)-.0016f-.0032f*drain)-retirement;
        // Depleted low-packing remnants leave the footprint instead of keeping
        // a broad translucent sheet at vanishing mass. Erosion only opens the
        // guide's drainage network; the continuous fresh supply is independent.
        guide-=.0010f+.0030f*drain*(1-Smooth(q,.50f,.80f));
        // A narrow low support is supplied at every x. It joins the photo body
        // without replacing its posterior openings by a broad high-density bar.
        float center=CoastalSupplyBehind(state,x);
        float halfWidth=.011f+.008f*Noise(x*6.3f-.7f,state.MaterialTravel*1.1f,213);
        float spine=halfWidth-MathF.Abs(behind-center);
        const float unionWidth=.0015f;
        float h=MathF.Max(unionWidth-MathF.Abs(guide-spine),0)/unionWidth;
        float joined=MathF.Max(guide,spine)+h*h*unionWidth*.25f;
        float distance=MathF.Min(joined,outline);
        if(!includeHeight)return new(distance,0,0,behind);
        // Packing and thickness are a common material-space field, elongated
        // along transport. No independent opacity mask fills or hides a pore.
        float flow=Noise(x*11.7f+.35f*Noise(x*3.1f,behind*3.7f,217),behind*5.2f+.3f*state.MaterialTravel,223);
        float fine=Noise(x*13.1f+.2f,behind*11.3f-.1f,227);
        float packing=.30f+.70f*flow;
        float guideRho=(.35f+.65f*Smooth(q,.43f,.90f))*(.75f+.25f*packing)*(1-.25f*drain);
        float spineRho=(.60f+.25f*q)*(.90f+.10f*packing);
        float spineWeight=Smooth(spine-guide,-unionWidth,unionWidth);
        float rho=Math.Clamp(guideRho+(spineRho-guideRho)*spineWeight,.12f,.98f);
        float positive=MathF.Max(0,distance),crown=MathF.Sqrt(Math.Clamp(positive/.010f,0,1));
        float qLow=.5f*q+.125f*(FoamReferenceGuide.Sample(uv.X-.0073f,uv.Y)+FoamReferenceGuide.Sample(uv.X+.0073f,uv.Y)
            +FoamReferenceGuide.Sample(uv.X,uv.Y-.020f)+FoamReferenceGuide.Sample(uv.X,uv.Y+.020f));
        float geometryRho=(.35f+.65f*Smooth(qLow,.43f,.90f))*(.75f+.25f*packing)*(1-.25f*drain);
        float guidePeak=(.0012f+.0058f*geometryRho*geometryRho)*(.30f+.90f*flow+.25f*fine);
        float spinePeak=.0017f+.0035f*flow+.0013f*fine+.0025f*Smooth(flow,.70f,.95f);
        float peak=guidePeak+(spinePeak-guidePeak)*spineWeight;
        float height=MathF.Min(.008f,.00025f+MathF.Min(peak,.00045f+.85f*positive)*crown);
        // The material network has finite gas volume at an exposed pore/outer
        // edge. Its unequal cohesion follows this same packing and flow field.
        // It merges into the body within a few mm, not a uniform raised tube.
        float cohesion=Smooth(rho,.30f,.85f);
        float edge=MathF.Min(.00255f,MathF.Min(.65f*peak,(.0008f+.0020f*cohesion)*(.65f+.35f*flow)));
        height=MathF.Min(.008f,height+edge*MathF.Exp(-positive/.005f));
        return new(distance,height,rho,behind);
    }

    internal static float CoastalSupplyBehind(ShoreFoamState state,float x)
        =>.022f+.009f*(Noise(x*5.1f+.4f,state.MaterialTravel*.9f,211)-.5f);

    private static Vector2 MaterialChart(ShoreFoamState state, float x, float z, out float age, out float behind)
        => MaterialChart(state, x, z, Front(x, state.Clock), Front(x, 3f), out age, out behind);
    private static Vector2 MaterialChart(ShoreFoamState state, float x, float z, float front, float birthFront, out float age, out float behind)
    {
        behind = front - z;
        // The complete front and its posterior branches are one artist guide.
        // The guide is CPU density/edge data; it is never a displayed texture.
        // Fresh material follows the water nose. Retained material gradually
        // follows its birth chart and continuous flow instead of translating a
        // whole photograph rigidly with the advancing and retreating front.
        float retained = Smooth(behind, .09f, .46f);
        float materialZ = z - state.MaterialTravel;
        float bornBehind = birthFront - materialZ;
        float guideBehind = behind * (1 - retained) + bornBehind * retained;
        float v = .225f + guideBehind / .80f;
        // The rear guide covers every world x. Mirror it continuously, then
        // vary its chart slowly so this is not a clipped two-metre patch or
        // eight independent copies with hard side seams.
        float rawU = x / 2.2f + .5f + .16f * (Noise(x * .31f, materialZ * .5f, 113) - .5f);
        float mirror = rawU - 2 * MathF.Floor(rawU * .5f);
        float u = mirror <= 1 ? mirror : 2 - mirror;
        v += .08f * (Noise(x * .37f + .5f, materialZ * .7f, 127) - .5f);
        age = MathF.Max(0, state.Clock - (.65f + 1.05f * Math.Clamp(v, 0, 1)));
        float drain = Smooth(age, .7f, 5.1f);
        // A small continuous lateral strain acts on the same material chart. No
        // random field is regenerated, and no uniform front bar is added.
        float strain = retained * drain;
        u += .011f * strain * MathF.Sin(5.7f * v + .4f)
            + .006f * strain * (Noise(u * 6.3f, v * 5.1f, 61) - .5f);
        v += .072f * strain * (v - .37f)
            + .012f * strain * (Noise(u * 7.1f + .3f, v * 6.7f, 79) - .5f);
        return new(u, v);
    }

    // C1 material-space noise with integer seeds. Unlike a moving sine stripe,
    // it has unequal local maxima and is identical at a revisited absolute clock.
    private static float Noise(float x, float z, uint seed)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
        float a = Hash(ix, iz, seed), b = Hash(ix + 1, iz, seed);
        float c = Hash(ix, iz + 1, seed), d = Hash(ix + 1, iz + 1, seed);
        return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fz;
    }
    private static float Hash(int x, int z, uint seed)
    {
        uint v = unchecked((uint)x * 0x8da6b343u ^ (uint)z * 0xd8163841u ^ seed * 0xcb1ab31fu);
        v ^= v >> 16; v *= 0x7feb352du; v ^= v >> 15; v *= 0x846ca68bu; v ^= v >> 16;
        return (v & 0x00ffffffu) / 16777215f;
    }

    internal static float Smooth(float x, float lo, float hi)
    {
        float u = Math.Clamp((x - lo) / (hi - lo), 0, 1); return u * u * (3 - 2 * u);
    }
    private static float MaterialTravel(float time)
        => .23f * Smooth(time, .6f, 3.8f) - .44f * Smooth(time, 4.5f, 9.1f);
}

internal sealed record ShoreFoamState(float Clock, float MaterialTravel, float TailDepth, float Life)
{
    internal ShoreFoamProfile Profile { get; init; } = ShoreFoamProfile.Legacy;
}
