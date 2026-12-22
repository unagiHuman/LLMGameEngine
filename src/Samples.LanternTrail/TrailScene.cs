using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Simulation.Authoring;

namespace Samples.LanternTrail;

/// <summary>The entire Logic→Scene binding lives in this sample. Any snapshot value can drive ordinary C# calculations.</summary>
public sealed class TrailScene
{
    public RenderSceneBuilder Builder { get; } = new();
    private readonly TrailState state;
    private readonly bool[] visible = [true, true, true];
    private readonly string sourceHash;
    private uint nextId = 1;
    public TrailScene(TrailState state, string sourceHash)
    {
        this.state = state; this.sourceHash = sourceHash;
        Builder.AddMesh(TrailGeometry.Box()).AddMesh(TrailGeometry.Round("round", 16)).AddMesh(TrailGeometry.Round("crystal", 7, true));
        Builder.AddOpaqueMaterial("floor", TrailLook.Day.Floor, roughness: .78f)
            .AddOpaqueMaterial("tile", TrailLook.Day.Stone, roughness: .82f)
            .AddOpaqueMaterial("trim", new(.075f, .13f, .16f, 1), metallic: .5f, roughness: .38f)
            .AddOpaqueMaterial("brass", new(.65f, .37f, .11f, 1), metallic: .65f, roughness: .27f)
            .AddOpaqueMaterial("body", new(.77f, .88f, .81f, 1), metallic: .16f, roughness: .34f)
            .AddOpaqueMaterial("visor", new(.025f, .13f, .19f, 1), metallic: .65f, roughness: .18f)
            .AddOpaqueMaterial("glow", new(1, .52f, .10f, 1), roughness: .3f)
            .AddOpaqueMaterial("gate", new(.12f, .27f, .29f, 1), metallic: .35f, roughness: .35f);
        Builder.BindMaterialProgram("glow", new MaterialProgramBinding("lanternGlow"));
        Add("plinth", "box", "trim", new(8.5f, .65f, 8), new(0, -.52f, .2f));
        Add("earth", "box", "floor", new(8.1f, .27f, 7.7f), new(0, -.17f, .2f));
        for (int x = -3; x <= 3; x++) for (int z = -2; z <= 2; z++)
            Add($"tile-{x + 3}-{z + 2}", "box", "tile", new(.93f, .08f, .93f), new(x * 1.08f, .015f, z * 1.08f));
        for (int side = -1; side <= 1; side += 2)
        {
            Add("edge" + (side + 1), "box", "brass", new(.035f, .06f, 6.6f), new(side * 3.86f, .04f, .15f));
            Add("wall" + (side + 1), "box", "tile", new(2.8f, .42f, .34f), new(side * 2.3f, .19f, 2.95f));
            Add("pillar" + (side + 1), "round", "tile", new(.64f, 2.1f, .64f), new(side * .94f, 1.0f, 2.95f));
            Add("collar" + (side + 1), "round", "brass", new(.72f, .12f, .72f), new(side * .94f, 1.95f, 2.95f));
        }
        Add("lintel", "box", "tile", new(2.65f, .3f, .6f), new(0, 2.2f, 2.95f));
        Add("gate", "box", "gate", new(1.7f, 1.9f, .18f), new(0, .98f, 2.95f));
        Add("gate-mark", "crystal", "glow", new(.25f), new(0, 2.26f, 2.9f));
        for (int i = 0; i < 3; i++)
        {
            var p = TrailGame.ItemPositions[i]; var at = new Vector3(p.X / 1000f, 0, p.Z / 1000f);
            Add("pedestal" + i, "round", "trim", new(.92f, .23f, .92f), at + new Vector3(0, .12f, 0));
            Add("rim" + i, "round", "brass", new(.75f, .08f, .75f), at + new Vector3(0, .28f, 0));
            Add("lantern" + i, "crystal", "glow", new(.74f), at + new Vector3(0, .85f, 0));
            Add("lamp" + i, "crystal", "glow", new(.16f), new(-.4f + i * .4f, 1.88f, 2.78f));
        }
        Add("player", "round", "body", new(.56f, .68f, .56f), new(0, .43f, -2.5f));
        Add("player-head", "round", "brass", new(.43f, .25f, .43f), new(0, .86f, -2.5f));
        Add("player-eye", "box", "visor", new(.28f, .12f, .12f), new(0, .87f, -2.75f));
        Builder.AddCamera("camera", Camera(TrailLook.Day));
    }
    private void Add(string id, string mesh, string material, Vector3 scale, Vector3 at)
        => Builder.AddInstance(id, mesh, material, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(at), nextId++, castShadow: material != "glow");
    // aspect: width over height of a window that is not 16:9; the height of the view stays.
    public static ForwardCamera Camera(TrailLook look, bool close = false, float? aspect = null)
    {
        var eye = close ? new Vector3(4.1f, 5.3f, -6.5f) : new Vector3(8.4f, 10.4f, -13.5f);
        var target = close ? new Vector3(-.5f, .35f, -.8f) : new Vector3(0, .45f, .35f);
        var projection = Matrix4x4.CreateOrthographic(aspect is { } a ? a * (close ? 4.05f : 7.7625f) : close ? 7.2f : 13.8f, close ? 4.05f : 7.7625f, .1f, 70); projection.M22 *= -1;
        var lightProjection = Matrix4x4.CreateOrthographic(13, 13, .1f, 35); lightProjection.M22 *= -1;
        return new(Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, eye, Vector3.Normalize(eye - target), true,
            Matrix4x4.CreateLookAt(look.Sun, Vector3.Zero, Vector3.UnitY) * lightProjection, Vector3.Normalize(look.Sun),
            look.LightColor, look.Intensity, look.Ambient, 1);
    }
    public RenderSceneFrame Bind(LogicSnapshot snapshot, TrailLook look, byte[] authoritativeSave, bool close = false, float? aspect = null)
    {
        var s = state; var player = snapshot.Get("player"); var progress = snapshot.Get("progress");
        float x = player.Read(s.X) / 1000f, z = player.Read(s.Z) / 1000f;
        Builder.SetTransform("player", Matrix4x4.CreateScale(.56f, .68f, .56f) * Matrix4x4.CreateTranslation(x, .43f, z));
        Builder.SetTransform("player-head", Matrix4x4.CreateScale(.43f, .25f, .43f) * Matrix4x4.CreateTranslation(x, .86f, z));
        Builder.SetTransform("player-eye", Matrix4x4.CreateScale(.28f, .12f, .12f) * Matrix4x4.CreateTranslation(x, .87f, z - .25f));
        var gate = Matrix4x4.CreateScale(1.7f, 1.9f, .18f);
        // Swing about the left hinge inside the stage; lifting the whole leaf clipped it out of the overview camera.
        gate = progress.Read(s.Open)
            ? gate * Matrix4x4.CreateTranslation(.85f, 0, 0) * Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(-.85f, .98f, 2.95f)
            : gate * Matrix4x4.CreateTranslation(0, .98f, 2.95f);
        Builder.SetTransform("gate", gate);
        Builder.SetMaterialValues("floor", look.Floor, 0, .78f); Builder.SetMaterialValues("tile", look.Stone, 0, .82f);
        Builder.SetMaterialValues("gate", progress.Read(s.Open) ? new(.12f, .55f, .34f, 1) : new(.12f, .27f, .29f, 1), .35f, .35f);
        for (int i = 0; i < 3; i++)
        {
            bool show = !snapshot.Get("lantern-" + i).Read(s.Collected);
            if (visible[i] && !show) Builder.RemoveInstance("lantern" + i);
            if (!visible[i] && show)
            {
                var p = TrailGame.ItemPositions[i];
                Add("lantern" + i, "crystal", "glow", new(.74f), new(p.X / 1000f, .85f, p.Z / 1000f));
            }
            visible[i] = show;
            Builder.SetInstanceMaterial("lamp" + i, i < progress.Read(s.Count) ? "glow" : "trim");
        }
        Builder.SetCamera("camera", Camera(look, close, aspect));
        string canonical = "{\"saveSha256\":\"" + Convert.ToHexStringLower(SHA256.HashData(authoritativeSave)) + "\"}";
        var binding = new ForwardBinding("lantern-trail", sourceHash, canonical,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), sourceHash, checked((int)snapshot.Tick), 1, 1);
        return Builder.BuildFrame(binding, "camera", shadowEnabled: true, instanced: true);
    }
}
