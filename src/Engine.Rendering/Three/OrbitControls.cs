using Engine.Rendering;
using N = System.Numerics;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>Perspective orbit, dolly and screen-space pan on the render owner's mouse surface.</summary>
public sealed class OrbitControls : IDisposable
{
    private readonly THREE.PerspectiveCamera camera;
    private readonly THREE.DomElement surface;
    private THREE.MouseButton? dragButton;
    private double lastX, lastY, yawDelta, polarDelta, scale = 1;
    private N.Vector3 panDelta;
    private N.Vector3 lastPosition, lastTarget;
    private N.Quaternion lastOrientation;

    public THREE.Vector3 target { get; } = new();
    public bool enabled { get; set; } = true;
    public bool enableDamping { get; set; }
    public double dampingFactor { get; set; } = .05;
    public double minDistance { get; set; }
    public double maxDistance { get; set; } = double.PositiveInfinity;
    public double maxPolarAngle { get; set; } = Math.PI;
    public bool enablePan { get; set; } = true;
    public bool autoRotate { get; set; }
    public double autoRotateSpeed { get; set; } = 2;

    public OrbitControls(THREE.PerspectiveCamera camera, THREE.DomElement domElement)
    {
        this.camera = camera ?? throw new ArgumentNullException(nameof(camera));
        surface = domElement ?? throw new ArgumentNullException(nameof(domElement));
        update();
        surface.Pointer += Pointer;
        surface.Wheel += Wheel;
    }

    public bool update(double? deltaTime = null)
    {
        var up = camera.up.value;
        double seconds = deltaTime ?? 1.0 / 60;
        if (camera.parent is not null || !RenderMath.Finite(up) || up.LengthSquared() < 1e-12f ||
            !RenderMath.Finite(camera.position.value) || !RenderMath.Finite(target.value) ||
            !double.IsFinite(seconds) || seconds < 0 || !(dampingFactor >= 0 && dampingFactor <= 1) || !double.IsFinite(autoRotateSpeed) ||
            !double.IsFinite(minDistance) || minDistance is < 0 or > float.MaxValue ||
            !(maxDistance >= minDistance) || !(maxPolarAngle >= 0 && maxPolarAngle <= Math.PI))
            throw new RenderContractException("THREE_ORBIT_VALUE", "OrbitControls requires a detached perspective camera, finite input and ordered distance/polar bounds.");

        // Express the offset in a Y-up frame, even for cameras with a custom up.
        up = N.Vector3.Normalize(up);
        var axis = N.Vector3.Cross(up, N.Vector3.UnitY);
        float dot = up.Y;
        var yUp = dot < -.999999f ? N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitX, MathF.PI)
            : N.Quaternion.Normalize(new(axis, 1 + dot));
        var offset = N.Vector3.Transform(camera.position.value - target.value, yUp);
        double radius = Math.Sqrt((double)offset.X * offset.X + (double)offset.Y * offset.Y + (double)offset.Z * offset.Z);
        double theta = Math.Atan2(offset.X, offset.Z);
        double polar = radius == 0 ? 0 : Math.Acos(Math.Clamp(offset.Y / radius, -1, 1));
        if (autoRotate && dragButton is null)
            yawDelta -= Math.Tau * autoRotateSpeed * seconds / 60;
        double fraction = enableDamping ? dampingFactor : 1;
        theta += yawDelta * fraction;
        polar = Math.Clamp(Math.Min(maxPolarAngle, polar + polarDelta * fraction), 1e-6, Math.PI - 1e-6);
        radius = Math.Clamp(radius * scale, minDistance, maxDistance);
        var nextTarget = target.value + panDelta * (float)fraction;
        double horizontal = radius * Math.Sin(polar);
        var nextPosition = nextTarget + N.Vector3.Transform(new(
            (float)(horizontal * Math.Sin(theta)), (float)(radius * Math.Cos(polar)),
            (float)(horizontal * Math.Cos(theta))), N.Quaternion.Conjugate(yUp));
        if (!RenderMath.Finite(nextPosition) || !RenderMath.Finite(nextTarget))
            throw new RenderContractException("THREE_ORBIT_VALUE", "OrbitControls produced a nonfinite camera transform.");

        target.set(nextTarget);
        camera.position.set(nextPosition);
        camera.lookAt(target);
        double decay = 1 - fraction;
        yawDelta *= decay;
        polarDelta *= decay;
        panDelta *= (float)decay;
        scale = 1;

        var orientation = camera.quaternion.value;
        if (N.Vector3.DistanceSquared(lastPosition, nextPosition) <= 1e-6f &&
            N.Vector3.DistanceSquared(lastTarget, nextTarget) <= 1e-6f &&
            8 * (1 - Math.Abs(N.Quaternion.Dot(lastOrientation, orientation))) <= 1e-6) return false;
        (lastPosition, lastTarget, lastOrientation) = (nextPosition, nextTarget, orientation);
        return true;
    }

    private void Pointer(THREE.PointerEvent input)
    {
        if (input.Action == THREE.PointerAction.Cancel || input.Action == THREE.PointerAction.Up && input.Button == dragButton)
        {
            dragButton = null;
            return;
        }
        if (!enabled) return;
        if (!double.IsFinite(input.X) || !double.IsFinite(input.Y) || !double.IsFinite(input.Height) || input.Height <= 0)
            throw new RenderContractException("THREE_ORBIT_INPUT", "Pointer coordinates require a positive client height.");
        if (input.Action == THREE.PointerAction.Down)
        {
            if (dragButton is null && (input.Button == THREE.MouseButton.Left || input.Button == THREE.MouseButton.Right && enablePan))
                (dragButton, lastX, lastY) = (input.Button, input.X, input.Y);
            return;
        }
        if (input.Action != THREE.PointerAction.Move || dragButton is null) return;
        double dx = input.X - lastX, dy = input.Y - lastY;
        (lastX, lastY) = (input.X, input.Y);
        if (dragButton == THREE.MouseButton.Left)
        {
            yawDelta -= Math.Tau * dx / input.Height;
            polarDelta -= Math.Tau * dy / input.Height;
        }
        else if (enablePan)
        {
            double height = 2 * camera.position.distanceTo(target) * Math.Tan(camera.fov * (Math.PI / 360));
            var right = N.Vector3.Transform(N.Vector3.UnitX, camera.quaternion.value);
            var up = N.Vector3.Transform(N.Vector3.UnitY, camera.quaternion.value);
            panDelta += (right * (float)-dx + up * (float)dy) * (float)(height / input.Height);
        }
        update();
    }

    private void Wheel(double steps)
    {
        if (!enabled || dragButton is not null || steps == 0) return;
        if (!double.IsFinite(steps))
            throw new RenderContractException("THREE_ORBIT_INPUT", "Scroll steps must be finite.");
        scale *= Math.Pow(.95, -steps);
        update();
    }

    public void dispose() => Dispose();
    public void Dispose()
    {
        surface.Pointer -= Pointer;
        surface.Wheel -= Wheel;
        dragButton = null;
    }
}
