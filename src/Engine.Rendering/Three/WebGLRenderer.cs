using System.Globalization;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

/// <summary>Records one main scene render and submits retained values through the Windows game skeleton.</summary>
public sealed class WebGLRenderer
{
    private readonly Dictionary<ShaderMaterial, ThreeMaterialRecipe> recipes = new();
    private readonly List<ThreeMaterialRecipe> recipeOrder = [];
    private Dictionary<BufferGeometry, GeometryRegistration> geometries = new();
    private Dictionary<Mesh, InstanceRegistration> instances = new();
    private readonly List<(Object3D Object, int Parent)> nodes = [];
    private readonly List<(InstanceRegistration Entry, N.Matrix4x4 World, float Order)> poseUpdates = [];
    private bool[] changed = [];
    private Action<double>? animation;
    private (Scene Scene, PerspectiveCamera Camera)? submission;
    private (Scene Scene, PerspectiveCamera Camera)? lastRender;
    private bool animating;
    private bool frozen;
    private bool initialized;
    private int revision;
    private uint nextObjectId = 1;
    private uint nextGeometryId;
    private RenderBudgetPolicy budget = RenderBudgetPolicy.Compatibility;

    public int declarationRebuilds { get; private set; }
    public int topologyEdits { get; private set; }
    public string? lastDiagnostic { get; private set; }

    private sealed record GeometryRegistration(string Id, int Revision, int Position, int Normal, int Uv)
    {
        internal static GeometryRegistration From(string id, BufferGeometry g)
            => new(id, g.Revision, g.PositionVersion, g.NormalVersion, g.UvVersion);

        internal bool Changed(BufferGeometry g)
            => Revision != g.Revision || Position != g.PositionVersion || Normal != g.NormalVersion || Uv != g.UvVersion;
    }

    private sealed record InstanceRegistration(string Id, Mesh Mesh, BufferGeometry Geometry, ShaderMaterial Material)
    {
        internal N.Matrix4x4 World { get; set; }
        internal float Order { get; set; }
        internal bool Matches(Mesh mesh) => ReferenceEquals(Geometry, mesh.geometry) && ReferenceEquals(Material, mesh.material);
    }

    public void setAnimationLoop(Action<double>? callback) => animation = callback;

    public void render(Scene scene, PerspectiveCamera camera)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        if (animating && submission is not null)
            throw ThreeContract.Unsupported("WebGLRenderer.render called more than once in the animation frame", "P0 records one main render.");
        submission = (scene, camera);
    }

    private (Scene Scene, PerspectiveCamera Camera) Advance(double milliseconds)
    {
        if (animation is not null)
        {
            submission = null;
            animating = true;
            double? oldTime = Clock.FrameMilliseconds;
            Clock.FrameMilliseconds = milliseconds;
            try { animation(milliseconds); }
            finally { Clock.FrameMilliseconds = oldTime; animating = false; }
        }
        return submission ?? throw ThreeContract.Unsupported("WebGLRenderer has no render(scene, camera) in this frame");
    }

    /// <summary>Record the initial main pass at time zero and enumerate its shader recipes on the CPU.</summary>
    public IReadOnlyList<ThreeMaterialRecipe> CapturePrograms()
    {
        if (!frozen)
        {
            var initial = Advance(0);
            Collect(initial.Scene);
            foreach (var (node, _) in nodes)
            {
                if (node is not Mesh mesh || recipes.ContainsKey(mesh.material)) continue;
                var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipes.Count), mesh.material);
                recipes.Add(mesh.material, recipe);
                recipeOrder.Add(recipe);
            }
            frozen = true;
        }
        return recipeOrder.AsReadOnly();
    }

    /// <summary>Register the first retained scene on a new skeleton scene owner.</summary>
    public ForwardCamera Setup(RenderSceneBuilder builder, RenderBudgetPolicy? renderBudget = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        CapturePrograms();
        var frame = submission!.Value;
        var newBudget = renderBudget ?? RenderBudgetPolicy.Compatibility;
        var view = frame.Camera.View();
        var camera = frame.Camera.Forward(view, frame.Camera.projectionMatrix.value);
        budget = newBudget;
        Collect(frame.Scene);
        RefreshWorld(force: true);

        var oldGeometry = geometries;
        var oldInstances = instances;
        geometries = new();
        instances = new();
        try
        {
            ApplyEdit(builder, candidate =>
            {
                foreach (var recipe in recipeOrder) candidate.AddMaterial(recipe.Material.Forward(recipe.Id));
                ApplyTopology(candidate, view, out geometries, out instances);
            });
        }
        catch
        {
            geometries = oldGeometry;
            instances = oldInstances;
            throw;
        }
        if (initialized) RecordRebuild("the skeleton created another scene owner");
        initialized = true;
        lastRender = frame;
        revision = frame.Scene.TreeRevision;
        return camera;
    }

    /// <summary>Advance the animation and edit the owned scene. A host supplies its named uniform setter.</summary>
    public ForwardCamera Update(RenderSceneBuilder builder, double milliseconds, Action<string, string, ThreeUniformValue> setUniform)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(setUniform);
        if (!initialized) throw new InvalidOperationException("THREE_RENDERER_SETUP: Call WebGLRenderer.Setup before Update.");

        var frame = Advance(milliseconds);
        bool commandChanged = lastRender != frame;
        bool treeChanged = lastRender?.Scene != frame.Scene || revision != frame.Scene.TreeRevision;
        if (treeChanged) Collect(frame.Scene);
        RefreshWorld(force: treeChanged);
        var view = frame.Camera.View();
        var projection = frame.Camera.projectionMatrix.value;
        var camera = frame.Camera.Forward(view, projection);

        bool topologyChanged = treeChanged;
        poseUpdates.Clear();
        foreach (var entry in instances.Values)
        {
            var mesh = entry.Mesh;
            if (!entry.Matches(mesh)) { topologyChanged = true; continue; }
            var world = mesh.World;
            float order = Order(mesh, view);
            if (entry.World != world || entry.Order != order)
                poseUpdates.Add((entry, world, order));
        }
        bool geometryChanged = geometries.Any(static pair => pair.Value.Changed(pair.Key));
        if (topologyChanged)
        {
            Dictionary<BufferGeometry, GeometryRegistration>? nextGeometry = null;
            Dictionary<Mesh, InstanceRegistration>? nextInstances = null;
            ApplyEdit(builder, candidate => ApplyTopology(candidate, view, out nextGeometry, out nextInstances));
            (geometries, instances) = (nextGeometry!, nextInstances!);
            topologyEdits++;
        }
        else if (geometryChanged || poseUpdates.Count != 0)
        {
            Dictionary<BufferGeometry, GeometryRegistration>? nextGeometry = null;
            ApplyEdit(builder, candidate =>
            {
                if (geometryChanged)
                {
                    nextGeometry = new(geometries);
                    foreach (var (g, registration) in geometries)
                        if (registration.Changed(g))
                        {
                            candidate.SetGeometry(registration.Id, g.ToForward(registration.Id, budget).Mesh);
                            nextGeometry[g] = GeometryRegistration.From(registration.Id, g);
                        }
                }
                foreach (var (entry, world, order) in poseUpdates) ApplyPose(candidate, entry, world, order);
            });
            if (nextGeometry is not null) geometries = nextGeometry;
            foreach (var (entry, world, order) in poseUpdates) (entry.World, entry.Order) = (world, order);
        }
        foreach (var recipe in recipeOrder)
        {
            if (recipe.Material.uniforms.Count != recipe.Material.UniformLayout.Length)
                throw ThreeContract.Unsupported("ShaderMaterial.uniforms layout changed", "Cook the new layout before rendering.");
            foreach (var (name, type) in recipe.Material.UniformLayout)
                setUniform(recipe.Id, name, recipe.Material.Read(name, type));
            foreach (var (name, value) in ThreeMaterialRecipe.CameraValues(view, projection, camera.Eye))
                setUniform(recipe.Id, name, value);
        }
        if (commandChanged) RecordRebuild("render(scene, camera) changed its scene or camera");
        lastRender = frame;
        revision = frame.Scene.TreeRevision;
        return camera;
    }

    private void RecordRebuild(string reason)
    {
        declarationRebuilds++;
        lastDiagnostic = "THREE_DECLARATION_REBUILT: WebGLRenderer " + reason;
    }

    private void Collect(Scene scene)
    {
        nodes.Clear();
        var pending = new Stack<(Object3D Object, int Parent)>();
        pending.Push((scene, -1));
        while (pending.TryPop(out var next))
        {
            int index = nodes.Count;
            nodes.Add(next);
            for (int i = next.Object.children.Count - 1; i >= 0; i--)
                pending.Push((next.Object.children[i], index));
        }
        if (changed.Length < nodes.Count) changed = new bool[nodes.Count];
    }

    private void RefreshWorld(bool force)
    {
        if (nodes[0].Object.parent is { } parent) parent.RefreshAncestors();
        for (int i = 0; i < nodes.Count; i++)
        {
            var (node, parentIndex) = nodes[i];
            changed[i] = node.RefreshWorld(force || (parentIndex < 0 ? node.parent is not null : changed[parentIndex]));
        }
    }

    private void ApplyTopology(RenderSceneBuilder candidate, N.Matrix4x4 view,
        out Dictionary<BufferGeometry, GeometryRegistration> nextGeometry,
        out Dictionary<Mesh, InstanceRegistration> nextInstances)
    {
        nextGeometry = new();
        nextInstances = new();
        foreach (var (node, _) in nodes)
        {
            if (node is not Mesh mesh) continue;
            if (!recipes.TryGetValue(mesh.material, out var recipe))
                throw ThreeContract.Unsupported("Mesh.material refers to a ShaderMaterial outside the initial Cook",
                    "Register the material in the first render. Additional Mesh objects can share a cooked material.");
            if (!nextGeometry.TryGetValue(mesh.geometry, out var geometry))
            {
                if (!geometries.TryGetValue(mesh.geometry, out var previousGeometry))
                {
                    string id = Name("threeGeometry", nextGeometryId++);
                    candidate.AddRetainedMesh(mesh.geometry.ToForward(id, budget));
                    geometry = GeometryRegistration.From(id, mesh.geometry);
                }
                else
                {
                    geometry = previousGeometry;
                    if (geometry.Changed(mesh.geometry))
                    {
                        candidate.SetGeometry(geometry.Id, mesh.geometry.ToForward(geometry.Id, budget).Mesh);
                        geometry = GeometryRegistration.From(geometry.Id, mesh.geometry);
                    }
                }
                nextGeometry.Add(mesh.geometry, geometry);
            }
            float order = Order(mesh, view);
            if (instances.TryGetValue(mesh, out var previous))
            {
                var entry = previous with { Geometry = mesh.geometry, Material = mesh.material, World = mesh.World, Order = order };
                if (!ReferenceEquals(previous.Geometry, mesh.geometry)) candidate.SetInstanceGeometry(entry.Id, geometry.Id);
                if (!ReferenceEquals(previous.Material, mesh.material)) candidate.SetInstanceMaterial(entry.Id, recipe.Id);
                ApplyPose(candidate, previous, entry.World, entry.Order);
                nextInstances.Add(mesh, entry);
            }
            else
            {
                uint objectId = nextObjectId++;
                string id = Name("threeMesh", objectId);
                candidate.AddInstance(id, geometry.Id, recipe.Id, mesh.World, objectId, castShadow: false, renderOrder: order, receiveShadow: false);
                nextInstances.Add(mesh, new(id, mesh, mesh.geometry, mesh.material) { World = mesh.World, Order = order });
            }
        }
        foreach (var (mesh, prior) in instances)
            if (!nextInstances.ContainsKey(mesh)) candidate.RemoveInstance(prior.Id);
        foreach (var (geometry, prior) in geometries)
            if (!nextGeometry.ContainsKey(geometry)) candidate.RemoveGeometry(prior.Id);
    }

    private static float Order(Mesh mesh, N.Matrix4x4 view)
        => mesh.material.transparent ? N.Vector3.Transform(mesh.World.Translation, view).Z : 0;

    private static void ApplyPose(RenderSceneBuilder candidate, InstanceRegistration entry, N.Matrix4x4 world, float order)
    {
        if (world != entry.World) candidate.SetTransform(entry.Id, world);
        if (order != entry.Order) candidate.SetThreeRenderOrder(entry.Id, order);
    }

    private static void ApplyEdit(RenderSceneBuilder builder, Action<RenderSceneBuilder> edit)
    {
        var result = builder.TryEdit(builder.Revision, edit);
        if (!result.Applied)
        {
            var d = result.Diagnostics[0];
            throw new RenderContractException(d.Code, d.Message) { Hint = d.Hint };
        }
    }

    private static string Name(string prefix, uint id) => prefix + id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Animation callbacks use presentation time. Outside a callback this clock uses a monotonic timer.</summary>
public sealed class Clock(bool autoStart = true)
{
    [ThreadStatic] internal static double? FrameMilliseconds;
    private double previous, elapsed;
    public bool autoStart { get; set; } = autoStart;
    public bool running { get; private set; }

    private static double Now() => FrameMilliseconds ??
        System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency);

    public void start()
    {
        previous = Now();
        elapsed = 0;
        running = true;
    }

    public void stop()
    {
        getElapsedTime();
        running = false;
        autoStart = false;
    }

    public double getDelta()
    {
        if (autoStart && !running) { start(); return 0; }
        if (!running) return 0;
        double now = Now(), delta = (now - previous) / 1000;
        previous = now;
        elapsed += delta;
        return delta;
    }

    public double getElapsedTime()
    {
        getDelta();
        return elapsed;
    }
}
