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
    public double minPolarAngle { get; set; }
    public double maxPolarAngle { get; set; } = Math.PI;
    /// <summary>Azimuth bounds in radians; the default ±Infinity leaves the azimuth free.</summary>
    public double minAzimuthAngle { get; set; } = double.NegativeInfinity;
    public double maxAzimuthAngle { get; set; } = double.PositiveInfinity;
    public bool enablePan { get; set; } = true;
    public bool enableZoom { get; set; } = true;
    public bool enableRotate { get; set; } = true;
    public double zoomSpeed { get; set; } = 1;
    public double rotateSpeed { get; set; } = 1;
    public double panSpeed { get; set; } = 1;
    public bool autoRotate { get; set; }
    public double autoRotateSpeed { get; set; } = 2;
    /// <summary>The action of each mouse button: <c>mouseButtons.LEFT = THREE.MOUSE.ROTATE</c>. null disables a button.</summary>
    public THREE.MouseButtons mouseButtons { get; set; } = new();
    private readonly THREE.ControlEvents events = new();
    private THREE.MOUSE? dragAction;

    /// <summary>Events: "change" (after update moved the camera), "start" and "end" (a drag or wheel interaction).</summary>
    public void addEventListener(string type, Action callback) => events.Add(type, callback, "change, start or end", "change", "start", "end");
    public void addEventListener(string type, Action<object?> callback) => events.Add(type, callback, "change, start or end", "change", "start", "end");
    public void removeEventListener(string type, Action callback) => events.Remove(type, callback);
    public void removeEventListener(string type, Action<object?> callback) => events.Remove(type, callback);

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
            !(maxDistance >= minDistance) || !(minPolarAngle >= 0 && minPolarAngle <= maxPolarAngle && maxPolarAngle <= Math.PI) ||
            double.IsNaN(minAzimuthAngle) || double.IsNaN(maxAzimuthAngle) || !(minAzimuthAngle <= maxAzimuthAngle) ||
            !double.IsFinite(zoomSpeed) || !double.IsFinite(rotateSpeed) || !double.IsFinite(panSpeed) || mouseButtons is null)
            throw new RenderContractException("THREE_ORBIT_VALUE", "OrbitControls requires a detached perspective camera, finite input and ordered distance/polar/azimuth bounds.");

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
        if (double.IsFinite(minAzimuthAngle) && double.IsFinite(maxAzimuthAngle))
            theta = ClampAzimuth(theta);
        polar = Math.Clamp(Math.Max(minPolarAngle, Math.Min(maxPolarAngle, polar + polarDelta * fraction)), 1e-6, Math.PI - 1e-6);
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
        events.Dispatch("change");
        return true;
    }

    // Wrap theta into the window around [min, max] and clamp to the nearer bound.
    private double ClampAzimuth(double theta)
    {
        double min = minAzimuthAngle, max = maxAzimuthAngle;
        if (min < -Math.PI) min += Math.Tau; else if (min > Math.PI) min -= Math.Tau;
        if (max < -Math.PI) max += Math.Tau; else if (max > Math.PI) max -= Math.Tau;
        if (min <= max) return Math.Max(min, Math.Min(max, theta));
        return theta > (min + max) / 2 ? Math.Max(min, theta) : Math.Min(max, theta);
    }

    private void Pointer(THREE.PointerEvent input)
    {
        if (input.Action == THREE.PointerAction.Cancel || input.Action == THREE.PointerAction.Up && input.Button == dragButton)
        {
            if (dragButton is not null) events.Dispatch("end");
            (dragButton, dragAction) = (null, null);
            return;
        }
        if (!enabled) return;
        if (!double.IsFinite(input.X) || !double.IsFinite(input.Y) || !double.IsFinite(input.Height) || input.Height <= 0)
            throw new RenderContractException("THREE_ORBIT_INPUT", "Pointer coordinates require a positive client height.");
        if (input.Action == THREE.PointerAction.Down)
        {
            if (dragButton is not null) return;
            THREE.MOUSE? action = input.Button switch
            {
                THREE.MouseButton.Left => mouseButtons.LEFT,
                THREE.MouseButton.Middle => mouseButtons.MIDDLE,
                _ => mouseButtons.RIGHT
            };
            if (action == THREE.MOUSE.ROTATE && !enableRotate || action == THREE.MOUSE.PAN && !enablePan ||
                action == THREE.MOUSE.DOLLY && !enableZoom) action = null;
            if (action is null) return;
            (dragButton, dragAction, lastX, lastY) = (input.Button, action, input.X, input.Y);
            events.Dispatch("start");
            return;
        }
        if (input.Action != THREE.PointerAction.Move || dragButton is null) return;
        double dx = input.X - lastX, dy = input.Y - lastY;
        (lastX, lastY) = (input.X, input.Y);
        if (dragAction == THREE.MOUSE.ROTATE)
        {
            yawDelta -= Math.Tau * dx / input.Height * rotateSpeed;
            polarDelta -= Math.Tau * dy / input.Height * rotateSpeed;
        }
        else if (dragAction == THREE.MOUSE.DOLLY)
        {
            if (dy != 0) scale *= Math.Pow(.95, -dy / 4 * zoomSpeed);
        }
        else
        {
            double height = 2 * camera.position.distanceTo(target) * Math.Tan(camera.fov * (Math.PI / 360));
            var right = N.Vector3.Transform(N.Vector3.UnitX, camera.quaternion.value);
            var up = N.Vector3.Transform(N.Vector3.UnitY, camera.quaternion.value);
            panDelta += (right * (float)-dx + up * (float)dy) * (float)(height / input.Height * panSpeed);
        }
        update();
    }

    private void Wheel(double steps)
    {
        if (!enabled || !enableZoom || dragButton is not null || steps == 0) return;
        if (!double.IsFinite(steps))
            throw new RenderContractException("THREE_ORBIT_INPUT", "Scroll steps must be finite.");
        events.Dispatch("start");
        scale *= Math.Pow(.95, -steps * zoomSpeed);
        update();
        events.Dispatch("end");
    }

    public void dispose() => Dispose();
    public void Dispose()
    {
        surface.Pointer -= Pointer;
        surface.Wheel -= Wheel;
        (dragButton, dragAction) = (null, null);
        events.Clear();
    }
}
