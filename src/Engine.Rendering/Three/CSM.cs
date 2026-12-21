using Engine.Rendering;
using N = System.Numerics;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

public sealed class CSMParameters
{
    public required THREE.Object3D camera { get; init; }
    public required THREE.Object3D parent { get; init; }
    public int cascades { get; init; } = 3;
    public double maxFar { get; init; } = 100000;
    public string mode { get; init; } = "practical";
    public int shadowMapSize { get; init; } = 2048;
    public double shadowBias { get; init; } = .000001;
    public double shadowNormalBias { get; init; }
    public THREE.Vector3 lightDirection { get; init; } = new THREE.Vector3(1, -1, 1).normalize();
    public double lightIntensity { get; init; } = 3;
    public THREE.Color lightColor { get; init; } = new(0xffffff);
    public double lightNear { get; init; } = 1;
    public double lightFar { get; init; } = 2000;
    public double lightMargin { get; init; } = 200;
    public bool fade { get; init; }
    public Action<int, double, double, List<double>>? customSplitsCallback { get; init; }
}

/// <summary>View-space cascade splits and one texel-aligned orthographic sun per interval.</summary>
public sealed class CSM
{
    public THREE.Object3D camera { get; }
    public THREE.Object3D parent { get; }
    public int cascades { get; }
    public double maxFar { get; set; }
    public string mode { get; set; }
    public int shadowMapSize { get; }
    public double shadowBias { get; }
    public double shadowNormalBias { get; }
    public THREE.Vector3 lightDirection { get; set; }
    public double lightIntensity { get; }
    public THREE.Color lightColor { get; }
    public double lightNear { get; }
    public double lightFar { get; }
    public double lightMargin { get; set; }
    public bool fade { get; set; }
    public Action<int, double, double, List<double>>? customSplitsCallback { get; set; }
    public IReadOnlyList<THREE.DirectionalLight> lights { get; }
    public IReadOnlyList<double> breaks { get; }
    private readonly List<double> splits = [];
    private readonly List<double> pendingSplits = [];
    private readonly HashSet<THREE.Material> receivers = [];
    internal readonly N.Vector3[] Corners;
    private float depthRange;

    public CSM(CSMParameters data)
    {
        ArgumentNullException.ThrowIfNull(data);
        camera = data.camera ?? throw new ArgumentNullException(nameof(data.camera));
        parent = data.parent ?? throw new ArgumentNullException(nameof(data.parent));
        cascades = data.cascades;
        var limit = Math.Min(THREE.CurrentLimits?.Layers ?? uint.MaxValue, new THREE.WebGLCapabilities().maxTextures);
        if (cascades < 1 || cascades > limit)
            throw new RenderContractException("THREE_CSM_CASCADES",
                $"Requested {cascades} cascades. Use 1..{limit} within the device's texture units and array layers.");
        maxFar = data.maxFar;
        mode = data.mode;
        shadowMapSize = data.shadowMapSize;
        shadowBias = data.shadowBias;
        shadowNormalBias = data.shadowNormalBias;
        lightDirection = data.lightDirection;
        lightIntensity = data.lightIntensity;
        lightColor = data.lightColor;
        lightNear = data.lightNear;
        lightFar = data.lightFar;
        lightMargin = data.lightMargin;
        fade = data.fade;
        customSplitsCallback = data.customSplitsCallback;
        breaks = splits.AsReadOnly();
        Corners = new N.Vector3[checked(4 * (cascades + 1))];
        var suns = new THREE.DirectionalLight[cascades];
        lights = Array.AsReadOnly(suns);
        for (int i = 0; i < cascades; i++)
        {
            var sun = suns[i] = new(lightColor, lightIntensity) { castShadow = true, CascadeOwner = this, CascadeIndex = i };
            sun.shadow.mapSize.set(shadowMapSize, shadowMapSize);
            sun.shadow.bias = shadowBias;
            sun.shadow.normalBias = shadowNormalBias;
            sun.shadow.camera.near = lightNear;
            sun.shadow.camera.far = lightFar;
        }
        updateFrustums();
        foreach (var sun in suns) parent.add(sun, sun.target);
    }

    public void setupMaterial(THREE.Material material)
    {
        ArgumentNullException.ThrowIfNull(material);
        receivers.Add(material);
        material.CascadeOwner = this;
    }

    public void remove()
    {
        foreach (var sun in lights)
        {
            parent.remove(sun.target);
            parent.remove(sun);
        }
    }

    public void dispose()
    {
        foreach (var material in receivers)
            if (material.CascadeOwner == this) material.CascadeOwner = null;
        receivers.Clear();
    }

    private void Split(double near, double far)
    {
        pendingSplits.Clear();
        if (mode == "custom")
        {
            if (customSplitsCallback is null)
                throw new RenderContractException("THREE_CSM_SPLITS", "Supply customSplitsCallback for mode = custom, or use practical.");
            customSplitsCallback(cascades, near, far, pendingSplits);
        }
        else
        {
            if (mode is not ("uniform" or "logarithmic" or "practical"))
                throw new RenderContractException("THREE_CSM_MODE", "Use uniform, logarithmic, practical or custom.");
            for (int i = 1; i < cascades; ++i)
            {
                double fraction = (double)i / cascades;
                double linear = near / far + (1 - near / far) * fraction;
                double log = Math.Pow(near / far, 1 - fraction);
                pendingSplits.Add(mode == "uniform" ? linear : mode == "logarithmic" ? log : (linear + log) / 2);
            }
            pendingSplits.Add(1);
        }
        double previous = 0;
        for (int i = 0; i < cascades; ++i)
        {
            if (pendingSplits.Count != cascades || !(pendingSplits[i] > previous && pendingSplits[i] <= 1) || pendingSplits[^1] != 1)
                throw new RenderContractException("THREE_CSM_SPLITS",
                    $"Append {cascades} increasing normalized split distances in (0, 1] ending at 1.");
            previous = pendingSplits[i];
        }
        splits.Clear();
        splits.AddRange(pendingSplits);
    }

    public void updateFrustums()
    {
        double near, far;
        N.Matrix4x4 lens;
        bool perspective = camera is THREE.PerspectiveCamera;
        if (camera is THREE.PerspectiveCamera p)
        {
            p.updateProjectionMatrix();
            (near, far, lens) = (p.near, p.far, p.projectionMatrix.toNumerics());
        }
        else if (camera is THREE.OrthographicCamera o)
        {
            o.updateProjectionMatrix();
            (near, far, lens) = (o.near, o.far, o.projectionMatrix.toNumerics());
        }
        else throw new RenderContractException("THREE_CSM_CAMERA", "Use a PerspectiveCamera or OrthographicCamera.");
        double end = Math.Min(far, maxFar);
        float range = (float)(end - near);
        if (!(range > 0) || !float.IsFinite(range) || shadowMapSize <= 0)
            throw new RenderContractException("THREE_CSM_RANGE", "Use maxFar > camera.near and a positive shadowMapSize.");
        Split(near, end);
        depthRange = range;

        // Solve the x/y projection at the two clipped depths. Avoid inverting
        // the far plane of an infinite or very long perspective projection.
        for (int j = 0; j < 4; ++j)
        {
            float x = j < 2 ? 1 : -1, y = j is 1 or 2 ? -1 : 1;
            N.Vector3 a = perspective
                ? new((x + lens.M31) / lens.M11 * (float)near, (y + lens.M32) / lens.M22 * (float)near, -(float)near)
                : new((x - lens.M41) / lens.M11, (y - lens.M42) / lens.M22, -(float)near);
            N.Vector3 b = perspective ? a * (float)(end / near) : a with { Z = -(float)end };
            Corners[j] = a;
            for (int i = 0; i < cascades; ++i)
                Corners[(i + 1) * 4 + j] = N.Vector3.Lerp(a, b, (float)splits[i]);
        }
        for (int i = 0; i < cascades; ++i)
        {
            int k = i * 4;
            var corner = Corners[k + 4];
            double diameter = Math.Max(N.Vector3.Distance(corner, Corners[k + 2]),
                N.Vector3.Distance(corner, Corners[k + 6]));
            if (fade) diameter += .25 * corner.Z * corner.Z / (Math.Max(far, maxFar) - near);
            var ortho = lights[i].shadow.camera;
            ortho.top = ortho.right = diameter * .5;
            ortho.bottom = ortho.left = -ortho.top;
            ortho.updateProjectionMatrix();
        }
    }

    internal N.Vector3 Interval(int index) => new(index == 0 ? 0 : (float)splits[index - 1],
        (float)splits[index], fade ? -depthRange : depthRange);

    public void update()
    {
        camera.RefreshAncestors();
        var direction = lightDirection.toNumerics();
        if (!RenderMath.Finite(direction) || !(direction.LengthSquared() > 0) || !float.IsFinite((float)lightMargin))
            throw new RenderContractException("THREE_CSM_DIRECTION", "Use a finite nonzero lightDirection and finite lightMargin.");
        var up = N.Vector3.Cross(N.Vector3.Normalize(direction), N.Vector3.UnitY).LengthSquared() > 1e-8f
            ? N.Vector3.UnitY : N.Vector3.UnitZ;
        var basis = N.Matrix4x4.CreateLookTo(default, direction, up);
        var transform = camera.World * basis;
        var inverse = N.Matrix4x4.Transpose(basis);
        for (int i = 0; i < cascades; ++i)
        {
            var min = new N.Vector3(float.PositiveInfinity);
            var max = new N.Vector3(float.NegativeInfinity);
            foreach (var corner in Corners.AsSpan(i * 4, 8))
            {
                var p = N.Vector3.Transform(corner, transform);
                min = N.Vector3.Min(min, p);
                max = N.Vector3.Max(max, p);
            }
            var sun = lights[i];
            var ortho = sun.shadow.camera;
            double dx = (ortho.right - ortho.left) / shadowMapSize;
            double dy = (ortho.top - ortho.bottom) / shadowMapSize;
            var snapped = new N.Vector3((float)(Math.Floor((min.X + max.X) * .5 / dx) * dx),
                (float)(Math.Floor((min.Y + max.Y) * .5 / dy) * dy), max.Z + (float)lightMargin);
            var position = N.Vector3.Transform(snapped, inverse);
            sun.position.set(position);
            sun.target.position.set(position + direction);
        }
    }
}
