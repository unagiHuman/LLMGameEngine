using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

public sealed class SSRPassParameters
{
    public required THREE.WebGLRenderer renderer { get; init; }
    public required THREE.Scene scene { get; init; }
    public required THREE.PerspectiveCamera camera { get; init; }
    public double width { get; init; } = 512;
    public double height { get; init; } = 512;
    public THREE.Object3D[]? selects { get; init; }
    public bool bouncing { get; init; }
    public THREE.Object3D? groundReflector { get; init; }
}

public sealed class SSRPass : Pass, IScreenEffect
{
    internal const string CompositeProgram = "threeSsrComposite";

    // Decode the same modeInfo that the cooked composite sees, including after plan restore.
    internal readonly record struct Work(bool Trace, bool Blur, bool Bounce, bool Normals)
    {
        internal static Work From(float output, float blur, float bounce, float selection)
        {
            bool reflection = output is OUTPUT.Default or OUTPUT.SSR;
            bool trace = reflection && selection >= 0;
            return new(trace, trace && blur > 0, reflection && bounce > 0,
                trace || output == OUTPUT.Normal || output == OUTPUT.Metalness && selection > 0);
        }
    }

    public static class OUTPUT
    {
        public const int Default = 0, SSR = 1, Beauty = 3, Depth = 4, Normal = 5, Metalness = 7;
    }

    public SSRPass(SSRPassParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        renderer = parameters.renderer ?? throw new ArgumentNullException(nameof(parameters.renderer));
        scene = parameters.scene ?? throw new ArgumentNullException(nameof(parameters.scene));
        camera = parameters.camera ?? throw new ArgumentNullException(nameof(parameters.camera));
        groundReflector = parameters.groundReflector;
        selects = parameters.selects;
        // The r174 constructor initially binds the beauty texture even when writing the bounce target.
        bounce = parameters.bouncing;
        NonReflecting = new THREE.ReflectionNormal(state.Normal, register: true);
        NonReflecting.Select(false);
        setSize(parameters.width, parameters.height);
    }

    public THREE.WebGLRenderer renderer { get; }
    public THREE.Scene scene { get; }
    public THREE.PerspectiveCamera camera { get; }
    public double width => state.Width;
    public double height => state.Height;
    public void setSize(double width, double height) => state.Resize(width, height);
    internal ReflectorForSSRPass? Ground { get; private set; }
    public THREE.Object3D? groundReflector
    {
        get => Ground;
        set
        {
            if (value is not (null or ReflectorForSSRPass) || state.Frozen && value != Ground)
                throw new RenderContractException("THREE_SSR_GROUND_REFLECTOR_UNSUPPORTED",
                    "Choose a ReflectorForSSRPass in Create() or set groundReflector = null and put a floor mesh in selects.");
            Ground = (ReflectorForSSRPass?)value;
        }
    }
    public int output { get; set; }
    public double opacity { get; set; } = .5;
    public double maxDistance { get; set; } = 180;
    public double thickness { get; set; } = .018;
    public bool blur { get; set; } = true;
    public bool distanceAttenuation { get; set; } = true;
    public bool fresnel { get; set; } = true;
    public bool infiniteThick { get; set; }
    public THREE.Object3D[]? selects { get; set; }
    public bool selective => selects is not null;
    private bool bounce, readPrevious;
    public bool bouncing
    {
        get => bounce;
        set { if (bounce != value) readPrevious = bounce = value; }
    }

    private readonly ScreenEffectState state = new();
    ScreenEffectState IScreenEffect.State => state;
    internal readonly THREE.ReflectionNormal NonReflecting;
    internal readonly Dictionary<THREE.Mesh, THREE.ReflectionNormal> Normals = new();

    internal bool Reflects(THREE.Mesh mesh) => selects is null || Array.IndexOf(selects, mesh) >= 0;

    void IScreenEffect.Submit(bool selected, Action<string?, string, THREE.ThreeUniformValue> set)
    {
        state.Camera(camera, state.Trace, set);
        state.Camera(camera, state.Id, set);
        state.Background(scene, ScreenEffectState.Vector(0, 0), set);
        set(state.Trace, "ray", ScreenEffectState.Vector(opacity, maxDistance, thickness, selected ? 1 : 0));
        set(state.Trace, "flags", ScreenEffectState.Vector(distanceAttenuation ? 1 : 0, fresnel ? 1 : 0, infiniteThick ? 1 : 0, readPrevious ? 1 : 0));
        // Null reflects everything. A negative mask means the reflection layer is known transparent.
        var mode = ScreenEffectState.Vector(selected ? output : -1, blur ? 1 : 0, bounce ? 1 : 0,
            selects is null ? 0 : selects.Length == 0 ? -1 : 1);
        set(state.Filter, "kernel", ScreenEffectState.Vector(width, height, selected && blur ? 1 : 0));
        set(state.Blur, "kernel", ScreenEffectState.Vector(width, height, selected && blur ? 1 : 0));
        set(state.History, "modeInfo", mode);
        set(state.Id, "modeInfo", mode);
    }
}
