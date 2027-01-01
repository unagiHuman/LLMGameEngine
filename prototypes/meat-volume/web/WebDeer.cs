using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// deer.ts knows what the deer looks like. Here its outlines become the grid that is cut, and its plain faces
/// what a finger or a board can touch. The page draws every part itself and is only told how far the hide is down.
/// </summary>
internal sealed unsafe partial class MeatKitchen
{
    // Match DeerPart and DeerRules.outline in deer.ts.
    private static readonly string[] remote = ["deer-body", "deer-legs", "deer-loop", "deer-loop-far", "deer-leg-coat", "deer-far-legs", "deer-head", "deer-horn", "deer-eye", "deer-horn-far", "deer-eye-far", "deer-ear", "deer-ear-far"];
    private const int RemoteTag = 5, RemoteLeg = 13;
    private enum Outline { Trunk, Thigh, Shoulder, LegBones, ShoulderBones, Anchors, Shank, Leg }

    [DllImport("__Internal", EntryPoint = "web_deer_outline")] private static extern int ReadOutline(Outline which, double* into, int capacity);
    [DllImport("__Internal", EntryPoint = "web_deer_faces")] private static extern void ReadFaces(int part, float x, float y, float z, int* counts, float* places, uint* faces);
    [DllImport("__Internal", EntryPoint = "web_deer_pigment")] private static extern int ReadPigment(float x, float y, float z);
    [DllImport("__Internal", EntryPoint = "web_deer_nap")] private static extern float ReadNap(float x, float y, float z);

    private static double[] Numbers(Outline which)
    {
        int count = ReadOutline(which, null, 0); var all = new double[count];
        fixed (double* p = all) if (ReadOutline(which, p, count) != count) throw new InvalidOperationException("The outline of the deer changed");
        return all;
    }
    internal static (double Out, double Round, double Off)[] TrunkAlong() { var d = Numbers(Outline.Trunk); return [.. Enumerable.Range(0, Rows).Select(n => (d[n * 3], d[n * 3 + 1], d[n * 3 + 2]))]; }
    internal static (double Out, double Round, double Y, double Z)[] ThighAlong() => Limb(Outline.Thigh);
    internal static (double Out, double Round, double Y, double Z)[] ShoulderAlong() => Limb(Outline.Shoulder);
    private static (double, double, double, double)[] Limb(Outline which) { var d = Numbers(which); return [.. Enumerable.Range(0, Rows).Select(n => (d[n * 4], d[n * 4 + 1], d[n * 4 + 2], d[n * 4 + 3]))]; }
    internal static (P3 A, P3 B, double Ra, double Rb)[] LegBones() => legBones ??= Rods(Outline.LegBones);
    internal static (P3 A, P3 B, double Ra, double Rb)[] ShoulderBones() => shoulderBones ??= Rods(Outline.ShoulderBones);
    private static (P3, P3, double, double)[]? legBones, shoulderBones;
    private static (P3, P3, double, double)[] Rods(Outline which) { var d = Numbers(which); return [.. Enumerable.Range(0, d.Length / 8).Select(n => (new P3(d[n * 8], d[n * 8 + 1], d[n * 8 + 2]), new P3(d[n * 8 + 3], d[n * 8 + 4], d[n * 8 + 5]), d[n * 8 + 6], d[n * 8 + 7]))]; }

    private static double[]? anchors;
    private static Vector3 Anchor(int n) { var d = anchors ??= Numbers(Outline.Anchors); return new((float)d[n * 3], (float)d[n * 3 + 1], (float)d[n * 3 + 2]); }
    internal static Vector3 HornAt(int side) => Anchor(side > 0 ? 0 : 1);
    internal static Vector3 EarAt(int side) => Anchor(side > 0 ? 2 : 3);
    internal static Vector3 EyeAt(int side) => Anchor(side > 0 ? 4 : 5);

    internal static (float Tone, float Pale) SummerHide(Vector3 rest) { uint both = (uint)ReadPigment(rest.X, rest.Y, rest.Z); return ((both >> 16) * (1f / 65535), (both & 0xffff) * (1f / 65535)); }
    internal static float NapAt(Vector3 rest) => !MeatFlank.Head || rest.X > -.45f ? 1 : ReadNap(rest.X, rest.Y, rest.Z);

    /// <summary>The drawn end of the near leg as it hangs, as balls from the real meat to the hoof: it lies on things like the rest of the leg.</summary>
    internal (Vector3 At, float Wide)[] ShankBalls()
    {
        var d = Numbers(Outline.Shank); var world = DeerWorld;
        return [.. Enumerable.Range(0, d.Length / 4).Select(n => (Vector3.Transform(new Vector3((float)d[n * 4], (float)d[n * 4 + 1], (float)d[n * 4 + 2]), world), (float)d[n * 4 + 3])), (ShankOf(1).B, .010f)];
    }

    // ---- the lower legs ----------------------------------------------------------------------------------------------
    private static LegHide Made(bool fore, int side)
    {
        var d = Numbers(Outline.Leg + (fore ? 2 : 0) + (side > 0 ? 0 : 1)); int many = (d.Length - 2) / 5;
        return new() { Fore = fore, Side = side, Y0 = (float)d[0], Y1 = (float)d[1], Ovals = [.. Enumerable.Range(0, many).Select(n => (new Vector3((float)d[2 + n * 5], (float)d[3 + n * 5], (float)d[4 + n * 5]), new Vector2((float)d[5 + n * 5], (float)d[6 + n * 5])))] };
    }
    private static (Vector3 Middle, Vector2 Half) Oval(LegHide l, float s) { float t = Math.Clamp(s, 0, 1) * (l.Ovals.Length - 1); int i = Math.Min(l.Ovals.Length - 2, (int)t); var (a, b) = (l.Ovals[i], l.Ovals[i + 1]); return (Vector3.Lerp(a.Middle, b.Middle, t - i), Vector2.Lerp(a.Half, b.Half, t - i)); }
    private static Vector3 Core(LegHide l, float s) => Oval(l, s).Middle;
    private static Vector3 Arm(LegHide l, float u, float s) { var (sn, cs) = MathF.SinCos(u * MathF.Tau); var half = Oval(l, s).Half; return new(cs * half.X, 0, sn * half.Y); }

    /// <summary>A leg as it is now: always the same plain faces, and for the page how far its hide is down.</summary>
    internal ForwardMesh LegMesh(int n, string hash)
    {
        var l = Legs[n]; var state = (l.Upper, l.Lower, l.Cut, l.Falls?.Age ?? -1); if (l.Drawn == state && l.Now is { } same) return same; l.Drawn = state;
        l.Coat ??= Remote(RemoteLeg + n, $"hunt-leg-{n}", hash);
        return l.Now = l.Coat with { Guides = [.. l.Coat.Guides!, l.Upper, l.Lower, l.Cut, l.Going ? 1 : 0, l.GoingLow ? 1 : 0, l.Falls?.Age ?? -1, l.Falls?.Turn ?? 0, 0, 0, 0] };
    }
    internal static ForwardMesh Roasted(ForwardMesh leg, int shade, int glaze, bool flesh) { var told = leg.Guides!.ToArray(); (told[^3], told[^2], told[^1]) = (shade, glaze, flesh ? 1 : 0); return leg with { Guides = told }; }

    private ForwardMesh Remote(int part, string id, string hash)
    {
        var foot = HuntFoot; var counts = stackalloc int[2]; ReadFaces(part, foot.X, foot.Y, foot.Z, counts, null, null);
        var places = new float[counts[0] * 3]; var faces = new uint[counts[1]];
        fixed (float* p = places) fixed (uint* i = faces) ReadFaces(part, foot.X, foot.Y, foot.Z, counts, p, i);
        var vertices = new ForwardVertex[counts[0]]; for (int n = 0; n < vertices.Length; n++) vertices[n] = new(new(places[n * 3], places[n * 3 + 1], places[n * 3 + 2]), default, default);
        return new(id, vertices, faces, hash, "deer.ts") { Remote = true, Guides = [RemoteTag, foot.X, foot.Y, foot.Z, part] };
    }
}
