using Engine.Rendering;
using N = System.Numerics;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>
/// First-person mouse look: while locked, mouse movement turns the camera (yaw about +Y, pitch about its X axis) without a
/// held button, and moveForward/moveRight walk on the horizontal plane.
/// Pass <c>renderer.domElement</c> or <c>THREE.document.body</c> (the same surface). The desktop host does not hide or
/// confine the cursor: lock() starts relative look from the pointer's movements inside the window, and Escape unlocks.
/// </summary>
public sealed class PointerLockControls : IDisposable
{
    private const double RadiansPerPixel = .002;
    private readonly THREE.PerspectiveCamera camera;
    private readonly THREE.DomElement surface;
    private readonly THREE.ControlEvents events = new();
    private readonly THREE.Window? window;
    private readonly Action<THREE.KeyboardEvent> keyDown;
    private double? lastX, lastY;

    public THREE.PerspectiveCamera @object => camera;
    public THREE.DomElement domElement => surface;
    public bool enabled { get; set; } = true;
    public bool isLocked { get; private set; }
    /// <summary>Pitch limits measured from straight up (0) to straight down (π).</summary>
    public double minPolarAngle { get; set; }
    public double maxPolarAngle { get; set; } = Math.PI;
    public double pointerSpeed { get; set; } = 1;

    public PointerLockControls(THREE.PerspectiveCamera camera, THREE.DomElement? domElement = null)
    {
        this.camera = camera ?? throw new ArgumentNullException(nameof(camera));
        surface = domElement ?? THREE.document.body;
        surface.Pointer += Pointer;
        keyDown = key => { if (key.code == "Escape") unlock(); };
        window = THREE.window;
        window.addEventListener("keydown", keyDown);
    }

    /// <summary>Events: "lock", "unlock" and "change" (the camera turned).</summary>
    public void addEventListener(string type, Action callback) => events.Add(type, callback, "lock, unlock or change", "lock", "unlock", "change");
    public void addEventListener(string type, Action<object?> callback) => events.Add(type, callback, "lock, unlock or change", "lock", "unlock", "change");
    public void removeEventListener(string type, Action callback) => events.Remove(type, callback);
    public void removeEventListener(string type, Action<object?> callback) => events.Remove(type, callback);

    public THREE.PerspectiveCamera getObject() => camera;

    public void @lock(bool unadjustedMovement = false)
    {
        if (isLocked) return;
        isLocked = surface.Locked = true;
        (lastX, lastY) = (null, null);
        events.Dispatch("lock");
    }

    public void unlock()
    {
        if (!isLocked) return;
        isLocked = surface.Locked = false;
        events.Dispatch("unlock");
    }

    /// <summary>The camera's view direction (−Z of the camera) in world space.</summary>
    public THREE.Vector3 getDirection(THREE.Vector3 target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.set(N.Vector3.Transform(-N.Vector3.UnitZ, camera.quaternion.value));
        return target;
    }

    /// <summary>Move along the view direction projected on the horizontal plane.</summary>
    public void moveForward(double distance)
    {
        var right = N.Vector3.Transform(N.Vector3.UnitX, camera.quaternion.value);
        Move(N.Vector3.Cross(N.Vector3.UnitY, right), distance);
    }

    /// <summary>Move along the camera's right axis.</summary>
    public void moveRight(double distance) => Move(N.Vector3.Transform(N.Vector3.UnitX, camera.quaternion.value), distance);

    private void Move(N.Vector3 direction, double distance)
    {
        if (!double.IsFinite(distance))
            throw new RenderContractException("THREE_POINTER_LOCK_VALUE", "PointerLockControls.moveForward/moveRight require a finite distance.");
        if (direction.LengthSquared() < 1e-12f) return;
        camera.position.set(camera.position.value + N.Vector3.Normalize(direction) * (float)distance);
    }

    private void Pointer(THREE.PointerEvent input)
    {
        if (input.pointerType == "touch") return; // only the mouse can be locked
        if (!enabled || !isLocked || input.Action != THREE.PointerAction.Move)
        {
            if (input.Action == THREE.PointerAction.Cancel) (lastX, lastY) = (null, null);
            return;
        }
        if (!double.IsFinite(input.X) || !double.IsFinite(input.Y)) return;
        if (lastX is not { } x || lastY is not { } y)
        {
            (lastX, lastY) = (input.X, input.Y);
            return;
        }
        double movementX = input.X - x, movementY = input.Y - y;
        (lastX, lastY) = (input.X, input.Y);
        if (movementX == 0 && movementY == 0) return;
        if (!(minPolarAngle >= 0 && minPolarAngle <= maxPolarAngle && maxPolarAngle <= Math.PI) || !double.IsFinite(pointerSpeed))
            throw new RenderContractException("THREE_POINTER_LOCK_VALUE", "PointerLockControls requires 0 <= minPolarAngle <= maxPolarAngle <= π and a finite pointerSpeed.");

        // Yaw about world +Y, then pitch about the camera X axis (Euler order YXZ); roll is dropped.
        var forward = N.Vector3.Transform(-N.Vector3.UnitZ, camera.quaternion.value);
        double yaw = Math.Atan2(-forward.X, -forward.Z);
        double pitch = Math.Asin(Math.Clamp(forward.Y, -1, 1));
        yaw -= movementX * RadiansPerPixel * pointerSpeed;
        pitch -= movementY * RadiansPerPixel * pointerSpeed;
        pitch = Math.Clamp(pitch, Math.PI / 2 - maxPolarAngle, Math.PI / 2 - minPolarAngle);
        camera.quaternion.set(N.Quaternion.CreateFromYawPitchRoll((float)yaw, (float)pitch, 0));
        events.Dispatch("change");
    }

    public void disconnect() => Dispose();
    public void dispose() => Dispose();
    public void Dispose()
    {
        surface.Pointer -= Pointer;
        window?.removeEventListener("keydown", keyDown);
        events.Clear();
        isLocked = surface.Locked = false;
    }
}
