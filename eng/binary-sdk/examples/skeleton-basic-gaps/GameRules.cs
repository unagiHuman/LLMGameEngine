using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;

// Three.js basic rendering features in the standard game skeleton: clipping planes, decals, a stencil portal and ShadowMaterial.
public sealed class GameRules
{
    public sealed class StateData { public int Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) => fields.Add("basicGapsTick", State.Tick);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-3, 6, 4));
    private static readonly PrimitiveAsset Ground = PrimitiveFactory.Plane("ground-mesh", Fix64.Parse("12"), Fix64.Parse("12"));
    private static readonly PrimitiveAsset Ball = PrimitiveFactory.Sphere("ball-mesh", Fix64.Parse("1"));
    private static readonly PrimitiveAsset Crate = PrimitiveFactory.Box("crate-mesh", Fix64.Parse("1.6"), Fix64.Parse("1.6"), Fix64.Parse("1.6"));
    private static readonly ForwardMaterial GroundMaterial = Material("ground", new(.42f, .40f, .36f, 1), .9f);

    public void Describe(SceneDraw draw)
    {
        string view = draw.CaptureView;
        float seconds = view.Length == 0 ? State.Tick / 64f : 1.2f;
        bool near = view == "near", portal = view == "portal", shelf = view == "shelf";
        Vector3 eye = near ? new(-.6f, 2.1f, 3.4f) : portal ? new(.6f, 1.6f, 1.6f) : shelf ? new(-1.6f, 2.6f, 3.2f) : new(-4.5f, 4.2f, 7.5f);
        Vector3 target = near ? new(-.9f, 1, 0) : portal ? new(-.2f, 1.3f, -2.4f) : shelf ? new(-3.1f, 1.1f, .4f) : new(0, .8f, 0);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.8f, draw.Aspect, .1f, 60);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 8, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            LightIntensity = 0,
            Ambient = 0
        };
        draw.DirectionalLight("sun", Sun, new(1, .95f, .88f),
            ForwardLightShadow.Directional(Sun, new(0, .5f, 0), 6, mapSize: 2048, normalBias: .02f, filterRadius: 1), intensity: 2.6f);
        draw.HemisphereLight(new(.55f, .65f, .85f), new(.35f, .30f, .25f), .7f);
        draw.Mesh("ground", Ground, GroundMaterial, Matrix4x4.Identity, castShadow: false);
        DescribeClipping(draw, seconds);
        DescribeDecals(draw);
        // The stencil needs GameShell.Stencil => true (Three.js new WebGLRenderer({ stencil: true })). It also selects the
        // HDR Forward renderer, which the transparent shadow-only material needs.
        if (GameShell.Stencil)
        {
            DescribePortal(draw, seconds);
            DescribeShadowCatcher(draw, seconds);
        }
    }

    // A portal: an invisible window writes stencil 1 (colorWrite: false, depthWrite: false, stencilZPass: ReplaceStencilOp),
    // and the objects behind it draw only where the stencil equals 1 (stencilFunc: EqualStencilFunc).
    private static readonly PrimitiveAsset Window = PrimitiveFactory.Plane("window-mesh", Fix64.Parse("1.6"), Fix64.Parse("1.6"));
    private static readonly PrimitiveAsset Gem = PrimitiveFactory.Icosahedron("gem-mesh", Fix64.Parse("0.6"), 1);
    private static readonly PrimitiveAsset Bar = PrimitiveFactory.Box("bar-mesh", Fix64.Parse("1"), Fix64.Parse("1"), Fix64.Parse("1"));
    private static readonly PrimitiveAsset Backdrop = PrimitiveFactory.Plane("backdrop-mesh", Fix64.Parse("3"), Fix64.Parse("3"));

    private static void DescribePortal(SceneDraw draw, float seconds)
    {
        var centre = new Vector3(-.2f, 1.3f, -2.4f);
        var mask = Material("portal-mask", Vector4.One, 1) with
        {
            RasterState = new() { ColorWrite = false, DepthWrite = false, StencilWrite = true, StencilRef = 1, StencilZPass = ForwardStencilOp.Replace }
        };
        // The window plane stands upright, facing the camera (+Z). renderOrder draws it before the stencil-tested objects.
        draw.Mesh("portal-mask", Window, mask, Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(centre), castShadow: false, renderOrder: -1);
        var inside = new StencilInside(1);
        draw.Mesh("portal-gem", Gem, inside.Apply(Material("portal-gem", new(.85f, .25f, .7f, 1), .3f)),
            Matrix4x4.CreateRotationY(seconds * .7f) * Matrix4x4.CreateTranslation(centre + new Vector3(0, 0, -1.2f)), castShadow: false);
        draw.Mesh("portal-back", Backdrop, inside.Apply(Material("portal-back", new(.12f, .18f, .35f, 1), .8f)),
            Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(centre + new Vector3(0, 0, -2.2f)), castShadow: false);
        // One mesh and material, four instances: register them once on the builder.
        draw.Builder.AddMesh(Bar.Mesh).AddMaterial(Material("portal-frame", new(.35f, .27f, .2f, 1), .7f));
        var bars = new[] { (new Vector3(0, .85f, 0), new Vector3(1.9f, .1f, .1f)), (new Vector3(0, -.85f, 0), new Vector3(1.9f, .1f, .1f)),
            (new Vector3(.85f, 0, 0), new Vector3(.1f, 1.8f, .1f)), (new Vector3(-.85f, 0, 0), new Vector3(.1f, 1.8f, .1f)) };
        for (int i = 0; i < bars.Length; i++)
            draw.Builder.AddInstance("portal-frame-" + i, Bar.Id, "portal-frame",
                Matrix4x4.CreateScale(bars[i].Item2) * Matrix4x4.CreateTranslation(centre + bars[i].Item1), 900u + (uint)i, castShadow: true);
    }

    // ShadowMaterial: an invisible shelf shows only the shadow of the sphere floating above it.
    private static readonly PrimitiveAsset Shelf = PrimitiveFactory.Plane("shelf-mesh", Fix64.Parse("1.6"), Fix64.Parse("1.6"));
    private static readonly PrimitiveAsset Float = PrimitiveFactory.Sphere("float-mesh", Fix64.Parse("0.3"));

    private static void DescribeShadowCatcher(SceneDraw draw, float seconds)
    {
        var shelf = new Vector3(-3.1f, 1.1f, .4f);
        draw.Mesh("shadow-shelf", Shelf, ForwardMaterial.Shadow("shadow-shelf", new(.02f, .02f, .05f), .75f),
            Matrix4x4.CreateTranslation(shelf), castShadow: false);
        draw.Mesh("shadow-float", Float, Material("shadow-float", new(.9f, .8f, .2f, 1), .35f),
            Matrix4x4.CreateTranslation(shelf + new Vector3(.25f * MathF.Sin(seconds), .7f, 0)));
    }

    private readonly record struct StencilInside(byte Reference)
    {
        public ForwardMaterial Apply(ForwardMaterial material) => material with
        {
            RasterState = new() { StencilWrite = true, StencilRef = Reference, StencilFunc = ForwardStencilFunc.Equal }
        };
    }

    // material.clippingPlanes with clipShadows and side: DoubleSide; the plane sweeps up and down.
    // A point is kept where dot(normal, p) + constant >= 0, as with THREE.Plane.
    private static void DescribeClipping(SceneDraw draw, float seconds)
    {
        float height = 1.15f + .45f * MathF.Sin(seconds * .8f);
        var cut = Material("cut-ball", new(.85f, .35f, .18f, 1), .45f) with
        {
            ClippingPlanes = [new Plane(new Vector3(0, -1, 0), height)],
            ClipShadows = true,
            RasterState = new() { Side = ForwardSide.Double }
        };
        draw.Mesh("cut-ball", Ball, cut, Matrix4x4.CreateTranslation(-1.4f, 1, 0));

        // clipIntersection: only the octant outside all three planes (above, right of and in front of the centre) is removed.
        Vector3 corner = new(1.6f, .8f, 0);
        var notch = Material("notched-crate", new(.25f, .45f, .75f, 1), .55f) with
        {
            ClippingPlanes = [new Plane(-Vector3.UnitX, corner.X), new Plane(-Vector3.UnitY, corner.Y), new Plane(-Vector3.UnitZ, corner.Z)],
            ClipIntersection = true,
            ClipShadows = true,
            RasterState = new() { Side = ForwardSide.Double }
        };
        draw.Mesh("notched-crate", Crate, notch, Matrix4x4.CreateTranslation(1.6f, .8f, 0));
    }

    // DecalGeometry: project a box onto a mesh. The mesh is in world space, so it is drawn with Matrix4x4.Identity.
    // alphaTest (AlphaCutoff) cuts out the ring; polygonOffset keeps it in front of the surface it was cut from.
    private static readonly Texture2DAsset Scorch = RingTexture(64);
    private static readonly ForwardMaterial DecalMaterial = Material("decal", new(.1f, .08f, .06f, 1), .9f) with
    {
        AlphaCutoff = .5f,
        PbrMaps = new(),
        BaseTexture = Scorch,
        RasterState = new() { PolygonOffset = new(-1, -4) }
    };

    private static void DescribeDecals(SceneDraw draw)
    {
        // Around the left edge of the box: the projection bends over both faces.
        var onCrate = ForwardGeometry.Decal("decal-crate", Crate.Mesh, Matrix4x4.CreateTranslation(1.6f, .8f, 0),
            new(.85f, .45f, .8f), Quaternion.Identity, new(.7f, .7f, .7f));
        var onGround = ForwardGeometry.Decal("decal-ground", Ground.Mesh, Matrix4x4.Identity,
            new(-.2f, 0, 1.6f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), new(1.2f, 1.2f, .4f));
        if (onCrate is not null) draw.Mesh("decal-crate", onCrate, DecalMaterial, Matrix4x4.Identity, castShadow: false);
        if (onGround is not null) draw.Mesh("decal-ground", onGround, DecalMaterial with { Id = "decal-2" }, Matrix4x4.Identity, castShadow: false);
    }

    private static Texture2DAsset RingTexture(int size)
    {
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2 - 1, v = (y + .5f) / size * 2 - 1, r = MathF.Sqrt(u * u + v * v);
                float alpha = Math.Clamp((1 - r) * 4, 0, 1) * (.55f + .45f * MathF.Cos(r * 18));
                int i = (y * size + x) * 4;
                pixels[i] = 255; pixels[i + 1] = 255; pixels[i + 2] = 255; pixels[i + 3] = (byte)MathF.Round(Math.Clamp(alpha, 0, 1) * 255);
            }
        return new Texture2DAsset(size, size, pixels);
    }

    private static ForwardMaterial Material(string id, Vector4 color, float roughness)
        => new(id, color, 0, roughness, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
}
