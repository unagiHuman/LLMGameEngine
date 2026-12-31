using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// A whole fish on the stick. It is stiff, so nothing has to give way: the point goes in at the mouth and comes out beside the tail.
/// By a camp fire such fish are roasted with their heads down, so that the fat runs into the head; standing in the ground, that is how it hangs here.
/// </summary>
public sealed partial class MeatSpit
{
    /// <summary>The fish on the stick, or null.</summary>
    public MeatLarder.Thing? Find { get; private set; }
    private MeatLarder.Thing? next; private float thread; private Vector3 threadFrom, threadWay; private const float Body = .165f, Beyond = .034f;
    /// <summary>The direction of the stick, the way out of the second flank of the fish, and where the fish is.</summary>
    internal Vector3 Along => Vector3.Transform(Vector3.UnitX, stick.Turn); internal Vector3 Flank => Vector3.Transform(Vector3.UnitY, stick.Turn); internal Matrix4x4 Posed => Matrix4x4.CreateFromQuaternion(stick.Turn) * Matrix4x4.CreateTranslation(stick.At);
    /// <summary>Whether that fish can go on this stick now.</summary>
    public bool Takes(MeatLarder.Thing t) => !Loaded && !Busy && Now is Hold.Lying or Hold.Hand or Hold.Press or Hold.Inside && t is { What: MeatLarder.Kind.Yamame, Cuts.Count: 0, Spit: null, Eaten: < 0 };
    /// <summary>The stick goes to the mouth of the fish and through it.</summary>
    public bool Thread(MeatLarder.Thing t)
    {
        if (!Takes(t)) return false; if (Now is Hold.Press or Hold.Inside) { soft.PokeEnd(); soft.Release(); } next = t; thread = 1e-4f; threadFrom = tip; threadWay = dir; Now = Hold.Threading; driving = aimed = 0; return true;
    }
    private void Threaded()
    {
        const float dt = MeatSoft.StepTime; if (next is not { } fish || fish.Held || fish.Eaten >= 0) { next = null; thread = 0; Now = Hold.Back; return; }
        float was = thread; thread += dt; var way = fish.Way; var mid = fish.At + new Vector3(0, fish.High / 2, 0); var mouth = mid - way * (Body / 2 + .012f);
        if (thread < .55f) { float t = Ease(thread / .55f); tip = Vector3.Lerp(threadFrom, mouth, t) + new Vector3(0, .05f * 4 * t * (1 - t), 0); dir = Vector3.Normalize(Vector3.Lerp(threadWay, way, Math.Min(1, t * 1.4f)) + new Vector3(0, 1e-5f, 0)); return; }
        if (was < .55f) Popped = 1; dir = way; float into = Ease((thread - .55f) / .60f); tip = Vector3.Lerp(mouth, mid + way * (Body / 2 + Beyond), into); if (was < .95f && thread >= .95f) Popped = 2; if (thread < 1.2f) return;
        // From here on the fish goes where the stick goes.
        thread = 0; next = null; Find = fish; fish.Spit = this; Through = Body; Depth = Body; ahead = Body / 2 + Beyond; At = mid; Lift = Lead(Quaternion.Identity, dir); Roll = want = fish.Roll = fish.Over ? MathF.PI : 0; Now = Hold.Laid; laidWay = dir; laidAt = At;
        if (MathF.Abs(At.X) > .30f || MathF.Abs(At.Z) > .20f) { laidAt = new(.02f, 0, .13f); laidWay = Vector3.UnitX; } else laidAt = new(Math.Clamp(At.X, -.20f, .19f), 0, Math.Clamp(At.Z, -.19f, .19f)); laidAt.Y = table + fish.High / 2 + .001f;
    }
    /// <summary>Draws the stick out. The fish is where it was, and whoever asked for it lays it down.</summary>
    public MeatLarder.Thing? Free()
    {
        if (Find is not { } fish) return null; Find = null; fish.Spit = null; fish.At = At - new Vector3(0, fish.High / 2, 0); var flat = dir with { Y = 0 }; if (flat.LengthSquared() > 1e-4f) fish.Yaw = MathF.Atan2(-flat.Z, flat.X); float turns = Roll / MathF.PI; fish.Over = ((int)MathF.Round(turns) & 1) != 0; fish.Roll = fish.Over ? MathF.PI : 0; fish.Below = float.NegativeInfinity; tip = At + dir * ahead; side = 0; ToFire = null; Now = Hold.Back; return fish;
    }
}
