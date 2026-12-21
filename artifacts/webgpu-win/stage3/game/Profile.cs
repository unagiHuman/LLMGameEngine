using static Engine.Numerics.Deterministic.SoftMath;

namespace GuineaHerd;

// Fractions of nose-to-rump length. Cross sections shared by the page and the giant.
readonly record struct Section(float U, float Belly, float Back, float Radius);

static class Profile
{
    static readonly Section[] Stations = [
        new(0,    .265f,.265f,0),
        new(.004f,.237f,.289f,.041f),
        new(.014f,.218f,.312f,.075f),
        new(.035f,.195f,.343f,.106f),
        new(.070f,.172f,.382f,.136f),
        new(.114f,.152f,.422f,.166f),
        new(.165f,.142f,.449f,.191f),
        new(.218f,.13f,.462f,.198f),
        new(.285f,.102f,.446f,.185f),
        new(.362f,.074f,.456f,.219f),
        new(.455f,.078f,.465f,.237f),
        new(.555f,.085f,.48f,.253f),
        new(.660f,.079f,.501f,.267f),
        new(.755f,.073f,.508f,.275f),
        new(.837f,.077f,.491f,.267f),
        new(.905f,.095f,.456f,.228f),
        new(.959f,.132f,.398f,.164f),
        new(.990f,.184f,.328f,.090f),
        new(1,    .251f,.251f,0)
    ];

    public static ReadOnlySpan<Section> Outline => Stations;

    public static string Encode() => string.Join("|", Array.ConvertAll(Stations, s =>
        FormattableString.Invariant($"{s.U},{s.Belly},{s.Back},{s.Radius}")));

    public static Section At(float u)
    {
        int i = 1;
        while (i < Stations.Length-1 && Stations[i].U < u) i++;
        var a = Stations[i-1]; var b = Stations[i];
        float t = Clamp((u-a.U)/(b.U-a.U),0,1);
        return new(u, a.Belly+t*(b.Belly-a.Belly), a.Back+t*(b.Back-a.Back), a.Radius+t*(b.Radius-a.Radius));
    }
}
