using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public enum CameraRigMode { Follow, FirstPerson, ThirdPerson, Orbit, TopDown }

/// <summary>A current pose, not a retained Entity/SceneGraph handle. Change identity/lifetime when its owner is replaced.</summary>
public sealed record CameraTargetPose(Vector3 Position, float HeadingRadians = 0, string Identity = "target", long Lifetime = 0)
{
    public static CameraTargetPose FromWorld(Matrix4x4 world, string identity = "target", long lifetime = 0)
    {
        if (!CameraRigMath.Finite(world)) throw new GameException("CAMERA_TARGET");
        var forward = Vector3.TransformNormal(-Vector3.UnitZ, world); float length = new Vector2(forward.X, forward.Z).Length();
        if (!float.IsFinite(length) || length < 1e-8f) throw new GameException("CAMERA_TARGET_HEADING");
        var result = new CameraTargetPose(world.Translation, MathF.Atan2(forward.X, -forward.Z), identity, lifetime); result.Validate(); return result;
    }
    internal void Validate()
    {
        if (!CameraRigMath.Finite(Position) || !float.IsFinite(HeadingRadians) || string.IsNullOrWhiteSpace(Identity)
            || Identity.Length > 128 || Identity.Any(char.IsControl) || Lifetime < 0) throw new GameException("CAMERA_TARGET");
        try { _ = new UTF8Encoding(false, true).GetByteCount(Identity); }
        catch (EncoderFallbackException) { throw new GameException("CAMERA_TARGET"); }
    }
}

public sealed record CameraRigSettings
{
    public Vector3 TargetOffset { get; init; } = new(0, 1.25f, 0);
    public Vector3 FollowOffset { get; init; } = new(0, 2, 6);
    public float Distance { get; init; } = 6;
    public float TopDownDistance { get; init; } = 12;
    public float MinimumDistance { get; init; } = .25f;
    public float MaximumDistance { get; init; } = 64;
    public float InitialYaw { get; init; }
    public float InitialPitch { get; init; } = -.25f;
    public float MinimumPitch { get; init; } = -1.5f;
    public float MaximumPitch { get; init; } = 1.5f;
    public float PositionHalfLife { get; init; } = .12f;
    public float HeadingHalfLife { get; init; } = .12f;
    public float ShoulderOffset { get; init; } = .5f;
    public float RadiansPerPixel { get; init; } = .004f;
    public float ZoomExponentPerNotch { get; init; } = .12f;
    public float WheelUnitsPerNotch { get; init; } = 120;
    public float CollisionRadius { get; init; } = .2f;
    public float CollisionSkin { get; init; } = .02f;
    public string LookAction { get; init; } = "camera.look";
    public string LookXAction { get; init; } = "camera.look-x";
    public string LookYAction { get; init; } = "camera.look-y";
    public string ZoomAction { get; init; } = "camera.zoom";
    internal void Validate()
    {
        float[] numbers = [Distance, TopDownDistance, MinimumDistance, MaximumDistance, InitialYaw, InitialPitch, MinimumPitch, MaximumPitch,
            PositionHalfLife, HeadingHalfLife, ShoulderOffset, RadiansPerPixel, ZoomExponentPerNotch, WheelUnitsPerNotch, CollisionRadius, CollisionSkin];
        if (numbers.Any(x => !float.IsFinite(x)) || !CameraRigMath.Finite(TargetOffset) || !CameraRigMath.Finite(FollowOffset)
            || !float.IsFinite(FollowOffset.Length()) || FollowOffset.Length() < .001f || MinimumDistance <= 0 || MaximumDistance < MinimumDistance
            || Distance < MinimumDistance || Distance > MaximumDistance || TopDownDistance < MinimumDistance || TopDownDistance > MaximumDistance
            || MinimumPitch <= -MathF.PI / 2 || MaximumPitch >= MathF.PI / 2 || MinimumPitch > 0 || MaximumPitch < 0 || InitialPitch < MinimumPitch || InitialPitch > MaximumPitch
            || PositionHalfLife < 0 || HeadingHalfLife < 0 || RadiansPerPixel <= 0 || RadiansPerPixel > 1 || ZoomExponentPerNotch < 0 || ZoomExponentPerNotch > 4
            || WheelUnitsPerNotch <= 0 || CollisionRadius <= 0 || CollisionSkin < 0
            || new[] { LookAction, LookXAction, LookYAction, ZoomAction }.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 128 || x.Any(char.IsControl))
            || new[] { LookAction, LookXAction, LookYAction, ZoomAction }.Distinct(StringComparer.Ordinal).Count() != 4)
            throw new GameException("CAMERA_RIG_SETTINGS");
        try { foreach (string name in new[] { LookAction, LookXAction, LookYAction, ZoomAction }) _ = new UTF8Encoding(false, true).GetByteCount(name); }
        catch (EncoderFallbackException) { throw new GameException("CAMERA_RIG_SETTINGS"); }
    }
    internal byte[] Signature()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        foreach (float n in new[] { TargetOffset.X, TargetOffset.Y, TargetOffset.Z, FollowOffset.X, FollowOffset.Y, FollowOffset.Z,
            Distance, TopDownDistance, MinimumDistance, MaximumDistance, InitialYaw, InitialPitch, MinimumPitch, MaximumPitch,
            PositionHalfLife, HeadingHalfLife, ShoulderOffset, RadiansPerPixel, ZoomExponentPerNotch, WheelUnitsPerNotch, CollisionRadius, CollisionSkin }) writer.Write(n);
        foreach (string name in new[] { LookAction, LookXAction, LookYAction, ZoomAction }) writer.Write(name);
        writer.Flush(); return SHA256.HashData(stream.ToArray());
    }
}

public readonly record struct CameraObstructionProbe(Vector3 Pivot, Vector3 Eye, float Radius, float Skin);
public readonly record struct CameraObstruction(float Distance, bool StartedInside = false);

public sealed record CameraRigFrame(Vector3 Eye, Vector3 Forward, Vector3 Up, CameraRigMode Mode, bool HasTarget, bool Cut,
    float DesiredDistance, float ActualDistance, float ZoomScale, bool Obstructed, bool StartedInside)
{
    internal void Validate()
    {
        if (!CameraRigMath.Finite(Eye) || !CameraRigMath.Finite(Forward) || !CameraRigMath.Finite(Up) || !Enum.IsDefined(Mode)
            || MathF.Abs(Forward.LengthSquared() - 1) > .001f || MathF.Abs(Up.LengthSquared() - 1) > .001f || MathF.Abs(Vector3.Dot(Forward, Up)) > .001f
            || !float.IsFinite(DesiredDistance) || !float.IsFinite(ActualDistance) || DesiredDistance < 0 || ActualDistance < 0 || ActualDistance > DesiredDistance + .001f
            || !float.IsFinite(ZoomScale) || ZoomScale <= 0 || StartedInside && !Obstructed) throw new GameException("CAMERA_RIG_POSE");
    }
}

/// <summary>Projection is explicit and independent of authored lighting. Orthographic zoom follows the rig's requested zoom, not collision shortening.</summary>
public sealed record CameraLens(bool Orthographic = false, float VerticalFieldOfView = MathF.PI / 3, float OrthographicHeight = 10, float Near = .1f, float Far = 1000)
{
    public ForwardCamera Apply(ForwardCamera authored, CameraRigFrame pose, float aspect)
    {
        ArgumentNullException.ThrowIfNull(authored); ArgumentNullException.ThrowIfNull(pose); authored.Validate(); pose.Validate();
        if (!float.IsFinite(aspect) || aspect <= 0 || !float.IsFinite(Near) || !float.IsFinite(Far) || Near <= 0 || Far <= Near
            || !float.IsFinite(VerticalFieldOfView) || VerticalFieldOfView <= 0 || VerticalFieldOfView >= MathF.PI || !float.IsFinite(OrthographicHeight) || OrthographicHeight <= 0)
            throw new GameException("CAMERA_LENS");
        float height = OrthographicHeight * pose.ZoomScale;
        var projection = Orthographic ? Matrix4x4.CreateOrthographic(height * aspect, height, Near, Far)
            : Matrix4x4.CreatePerspectiveFieldOfView(VerticalFieldOfView, aspect, Near, Far);
        projection.M22 = -projection.M22;
        var result = authored with { Eye = pose.Eye, ViewDirection = -pose.Forward, Orthographic = Orthographic,
            ViewProjection = Matrix4x4.CreateLookAt(pose.Eye, pose.Eye + pose.Forward, pose.Up) * projection, JitterPixels = Vector2.Zero };
        if (!CameraRigMath.Finite(result.ViewProjection) || !Matrix4x4.Invert(result.ViewProjection, out var inverse) || !CameraRigMath.Finite(inverse)) throw new GameException("CAMERA_LENS");
        result.Validate(); return result;
    }
}

/// <summary>Presentation camera. Position/heading smoothing tracks the target; mouse deltas are independent of dt. Failed updates do not publish partial state.</summary>
public sealed partial class CameraRigController
{
    private readonly CameraRigSettings settings;
    private readonly byte[] signature;
    private Vector3 pivot;
    private float heading, yaw, pitch, distance;
    private string identity = "";
    private long lifetime;
    private bool initialized, available, pendingCut;
    private bool updating;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private CameraRigMode mode;
    private CameraRigFrame? frame;
    public CameraRigFrame? Frame => Volatile.Read(ref frame);
    public CameraRigController(CameraRigSettings? settings = null)
    { this.settings = settings ?? new(); this.settings.Validate(); signature = this.settings.Signature(); }
    public void Cut() { Outside(); pendingCut = true; }
    public CameraRigFrame? Update(CameraRigMode nextMode, CameraTargetPose? target, InputActionSnapshot input, float deltaSeconds,
        Func<CameraObstructionProbe, CameraObstruction>? obstruction = null)
    {
        Outside(); updating = true;
        try { return UpdateCore(nextMode, target, input, deltaSeconds, obstruction); }
        finally { updating = false; }
    }
    private CameraRigFrame? UpdateCore(CameraRigMode nextMode, CameraTargetPose? target, InputActionSnapshot input, float deltaSeconds,
        Func<CameraObstructionProbe, CameraObstruction>? obstruction)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!Enum.IsDefined(nextMode)) throw new GameException("CAMERA_RIG_MODE");
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > .25f) throw new GameException("CAMERA_DELTA_TIME");
        if (target is null) { available = false; Volatile.Write(ref frame, Frame is null ? null : Frame with { HasTarget = false, Cut = false }); return Frame; }
        target.Validate();
        bool cut = !initialized || !available || pendingCut || mode != nextMode || identity != target.Identity || lifetime != target.Lifetime;
        var desiredPivot = target.Position + Vector3.Transform(settings.TargetOffset, Matrix4x4.CreateRotationY(-CameraRigMath.Wrap(target.HeadingRadians)));
        // Heading zero faces -Z; positive heading faces +X, matching FreeCameraController.
        float nextHeading = cut || nextMode == CameraRigMode.FirstPerson ? CameraRigMath.Wrap(target.HeadingRadians)
            : CameraRigMath.Wrap(heading + CameraRigMath.Wrap(target.HeadingRadians - heading) * Alpha(deltaSeconds, settings.HeadingHalfLife));
        var nextPivot = cut || nextMode == CameraRigMode.FirstPerson ? desiredPivot : Vector3.Lerp(pivot, desiredPivot, Alpha(deltaSeconds, settings.PositionHalfLife));
        float nextYaw = CameraRigMath.Wrap(cut ? settings.InitialYaw : yaw);
        float nextPitch = cut ? (nextMode == CameraRigMode.FirstPerson ? 0 : settings.InitialPitch) : pitch;
        float nextDistance = cut ? (nextMode == CameraRigMode.TopDown ? settings.TopDownDistance : settings.Distance) : distance;
        if (nextMode != CameraRigMode.Follow)
        {
            var look = input[settings.LookAction];
            if (look.Active || look.Released && !look.Cancelled)
            {
                nextYaw = CameraRigMath.Wrap(nextYaw + input[settings.LookXAction].Value * settings.RadiansPerPixel);
                if (nextMode != CameraRigMode.TopDown) nextPitch = Math.Clamp(nextPitch - input[settings.LookYAction].Value * settings.RadiansPerPixel, settings.MinimumPitch, settings.MaximumPitch);
            }
            if (nextMode != CameraRigMode.FirstPerson)
            {
                float exponent = Math.Clamp(-input[settings.ZoomAction].Value / settings.WheelUnitsPerNotch * settings.ZoomExponentPerNotch, -80, 80);
                nextDistance = (float)Math.Clamp((double)nextDistance * Math.Exp(exponent), settings.MinimumDistance, settings.MaximumDistance);
            }
        }
        float effectiveYaw = CameraRigMath.Wrap(nextYaw + (nextMode is CameraRigMode.FirstPerson or CameraRigMode.ThirdPerson ? nextHeading : 0));
        var forward = CameraRigMath.Direction(effectiveYaw, nextPitch); var up = Vector3.UnitY; Vector3 eye;
        float zoom = 1;
        if (nextMode == CameraRigMode.Follow) { eye = nextPivot + settings.FollowOffset; forward = Vector3.Normalize(-settings.FollowOffset); }
        else if (nextMode == CameraRigMode.FirstPerson) eye = nextPivot;
        else if (nextMode == CameraRigMode.TopDown)
        { eye = nextPivot + Vector3.UnitY * nextDistance; forward = -Vector3.UnitY; up = new(-MathF.Sin(effectiveYaw), 0, -MathF.Cos(effectiveYaw)); zoom = nextDistance / settings.TopDownDistance; }
        else
        {
            eye = nextPivot - forward * nextDistance;
            if (nextMode == CameraRigMode.ThirdPerson) eye += new Vector3(MathF.Cos(effectiveYaw), 0, MathF.Sin(effectiveYaw)) * settings.ShoulderOffset;
            forward = Vector3.Normalize(nextPivot - eye); zoom = nextDistance / settings.Distance;
        }
        // Build an orthonormal up even for a steep follow offset.
        var preferred = MathF.Abs(Vector3.Dot(forward, up)) > .9999f ? Vector3.UnitZ : up;
        up = Vector3.Normalize(preferred - forward * Vector3.Dot(preferred, forward));
        float desired = Vector3.Distance(nextPivot, eye), actual = desired; bool blocked = false, startedInside = false;
        var candidate = new CameraRigFrame(eye, forward, up, nextMode, true, cut, desired, actual, zoom, false, false); candidate.Validate();
        if (obstruction is not null && nextMode != CameraRigMode.FirstPerson)
        {
            var hit = obstruction(new(nextPivot, eye, settings.CollisionRadius, settings.CollisionSkin));
            if (!float.IsFinite(hit.Distance) || hit.Distance < 0 || hit.Distance > desired) throw new GameException("CAMERA_OBSTRUCTION_RESULT");
            actual = hit.Distance; startedInside = hit.StartedInside; blocked = startedInside || actual < desired;
            var shortened = desired > 0 ? nextPivot + (eye - nextPivot) * (actual / desired) : eye;
            candidate = candidate with { Eye = shortened, ActualDistance = actual, Obstructed = blocked, StartedInside = startedInside }; candidate.Validate();
        }
        pivot = nextPivot; heading = nextHeading; yaw = nextYaw; pitch = nextPitch; distance = nextDistance;
        identity = target.Identity; lifetime = target.Lifetime; mode = nextMode; initialized = available = true; pendingCut = false; Volatile.Write(ref frame, candidate); return candidate;
    }
    private void Outside()
    {
        if (Environment.CurrentManagedThreadId != thread) throw new GameException("CAMERA_RIG_THREAD");
        if (updating) throw new GameException("CAMERA_RIG_REENTRANT");
    }
    private static float Alpha(float dt, float halfLife) => halfLife == 0 ? 1 : 1 - MathF.Pow(.5f, dt / halfLife);
    public static InputActionBinding[] DefaultBindings => [..FreeCameraController.DefaultBindings.Where(b => b.Action is "camera.look" or "camera.look-x" or "camera.look-y"),
        new("camera.zoom", InputSource.Mouse, "wheel", InputActionMode.Delta, -1000000, 1000000)];
}

internal static class CameraRigMath
{
    internal static float Wrap(float value) => MathF.IEEERemainder(value, 2 * MathF.PI);
    internal static Vector3 Direction(float yaw, float pitch) => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    internal static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    internal static bool Finite(Matrix4x4 m) => new[] { m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44 }.All(float.IsFinite);
}
