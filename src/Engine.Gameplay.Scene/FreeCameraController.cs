using System.Numerics;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public sealed record FreeCameraSettings(float MoveSpeed = 4, float BoostMultiplier = 4, float RadiansPerPixel = .004f,
    string ForwardAction = "camera.forward", string StrafeAction = "camera.strafe", string VerticalAction = "camera.vertical",
    string LookAction = "camera.look", string LookXAction = "camera.look-x", string LookYAction = "camera.look-y", string BoostAction = "camera.boost");

/// <summary>Host-independent flying camera. Pixel look deltas are independent of frame duration;
/// movement is bounded by delta time. No cursor polling, warping, or global input state.</summary>
public sealed class FreeCameraController
{
    private readonly FreeCameraSettings settings;
    private float yaw, pitch;
    public FreeCameraController(Vector3 position, Vector3 target, FreeCameraSettings? settings = null)
    {
        this.settings = settings ?? new();
        if (!float.IsFinite(this.settings.MoveSpeed) || this.settings.MoveSpeed < 0 || !float.IsFinite(this.settings.BoostMultiplier)
            || this.settings.BoostMultiplier < 1 || !float.IsFinite(this.settings.RadiansPerPixel) || this.settings.RadiansPerPixel <= 0)
            throw new GameException("CAMERA_SETTINGS");
        Reset(position, target);
    }
    public Vector3 Position { get; private set; }
    public Vector3 Direction => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    public void Reset(Vector3 position, Vector3 target)
    {
        Vector3 delta = target - position;
        if (!Finite(position) || !Finite(target) || !Finite(delta) || delta.LengthSquared() < 1e-10f || !float.IsFinite(delta.LengthSquared()))
            throw new GameException("CAMERA_POSE");
        var direction = Vector3.Normalize(delta);
        float nextPitch = Math.Clamp(MathF.Asin(Math.Clamp(direction.Y, -1, 1)), -1.553343f, 1.553343f);
        float nextYaw = MathF.Atan2(direction.X, -direction.Z);
        Position = position; pitch = nextPitch; yaw = nextYaw;
    }
    public void Update(InputActionSnapshot input, float deltaSeconds)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > .25f) throw new GameException("CAMERA_DELTA_TIME");
        var look = input[settings.LookAction];
        if (look.Active || look.Released && !look.Cancelled)
        {
            yaw = MathF.IEEERemainder(yaw + input[settings.LookXAction].Value * settings.RadiansPerPixel, 2 * MathF.PI);
            pitch = Math.Clamp(pitch - input[settings.LookYAction].Value * settings.RadiansPerPixel, -1.553343f, 1.553343f);
        }
        var movement = Direction * input[settings.ForwardAction].Value
            + new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw)) * input[settings.StrafeAction].Value
            + Vector3.UnitY * input[settings.VerticalAction].Value;
        float length = movement.Length(); if (length > 1) movement /= length;
        Position += movement * (deltaSeconds * settings.MoveSpeed * (input[settings.BoostAction].Active ? settings.BoostMultiplier : 1));
    }
    public ForwardCamera Apply(ForwardCamera authored)
    {
        ArgumentNullException.ThrowIfNull(authored); authored.Validate();
        if (authored.Orthographic) throw new GameException("CAMERA_PERSPECTIVE_REQUIRED");
        var forward = -Vector3.Normalize(authored.ViewDirection);
        var up = MathF.Abs(Vector3.Dot(forward, Vector3.UnitY)) > .9999f ? Vector3.UnitZ : Vector3.UnitY;
        if (!Matrix4x4.Invert(Matrix4x4.CreateLookAt(authored.Eye, authored.Eye + forward, up), out var inverseView))
            throw new GameException("CAMERA_PROJECTION");
        var projection = inverseView * authored.ViewProjection;
        var result = authored with { ViewProjection = Matrix4x4.CreateLookAt(Position, Position + Direction, Vector3.UnitY) * projection,
            Eye = Position, ViewDirection = -Direction };
        result.Validate(); return result;
    }
    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    public static InputActionBinding[] DefaultBindings => [
        new("camera.forward", InputSource.Keyboard, "w"), new("camera.forward", InputSource.Keyboard, "s", Polarity: -1),
        new("camera.strafe", InputSource.Keyboard, "d"), new("camera.strafe", InputSource.Keyboard, "a", Polarity: -1),
        new("camera.vertical", InputSource.Keyboard, "e"), new("camera.vertical", InputSource.Keyboard, "q", Polarity: -1),
        new("camera.boost", InputSource.Keyboard, "shift"), new("camera.look", InputSource.Mouse, "right"),
        new("camera.look-x", InputSource.Mouse, "delta-x", InputActionMode.Delta, -1_000_000, 1_000_000),
        new("camera.look-y", InputSource.Mouse, "delta-y", InputActionMode.Delta, -1_000_000, 1_000_000)
    ];
}
