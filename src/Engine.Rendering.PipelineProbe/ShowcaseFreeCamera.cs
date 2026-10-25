using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

// A consumer snapshot owns held keys; MouseX/Y are drag pixel deltas consumed once by the host.
internal sealed record ShowcaseCameraInput(bool Enabled, bool Focused, bool Looking,
    int Keys, int MouseX, int MouseY);

/// <summary>Host-only inspection camera. It changes no module time, light, or rendering identity.</summary>
internal sealed class ShowcaseFreeCamera
{
    private const int ValidKeys = 1 | 2 | 4 | 8 | 16 | 32 | 64;
    private const double MouseRadians = .0025;
    private const double MaximumPitch = 89 * Math.PI / 180;
    private Vector3 eye, viewDirection;
    private Matrix4x4 projection, viewProjection;
    private double yaw, pitch;

    internal bool Enabled { get; private set; }
    /// <summary>Frames on which focused input changed the retained free-camera pose.</summary>
    internal long ChangedFrames { get; private set; }

    internal ForwardCamera Apply(ForwardCamera authored, ShowcaseCameraInput? input, float deltaSeconds)
    {
        ArgumentNullException.ThrowIfNull(authored);
        authored.Validate();
        if (!float.IsFinite(deltaSeconds)) throw new RenderContractException("SHOWCASE_CAMERA_DELTA");
        if (input is not null && (input.Keys & ~ValidKeys) != 0)
            throw new RenderContractException("SHOWCASE_CAMERA_KEYS");
        if (!Matrix4x4.Invert(authored.ViewProjection, out var authoredInverse)
            || !RenderMath.Finite(authoredInverse))
            throw new RenderContractException("SHOWCASE_CAMERA_PROJECTION");

        if (input is not null && input.Enabled != Enabled)
        {
            if (input.Enabled) Seed(authored);
            Enabled = input.Enabled;
        }
        if (!Enabled) return authored;
        if (input is null || !input.Focused) return Pose(authored);

        double nextYaw = yaw, nextPitch = pitch;
        bool look = input.Looking && (input.MouseX != 0 || input.MouseY != 0);
        if (look)
        {
            nextYaw = Math.IEEERemainder(yaw + input.MouseX * MouseRadians, Math.Tau);
            nextPitch = Math.Clamp(pitch - input.MouseY * MouseRadians, -MaximumPitch, MaximumPitch);
        }
        var forward = Direction(nextYaw, nextPitch);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var movement = forward * (Bit(input.Keys, 1) - Bit(input.Keys, 2))
            + right * (Bit(input.Keys, 8) - Bit(input.Keys, 4))
            + Vector3.UnitY * (Bit(input.Keys, 32) - Bit(input.Keys, 16));
        float seconds = Math.Clamp(deltaSeconds, 0, .1f);
        var nextEye = eye;
        if (seconds > 0 && movement.LengthSquared() > 0)
            nextEye += Vector3.Normalize(movement) * (5 * (Bit(input.Keys, 64) == 1 ? 3 : 1) * seconds);
        // Keep the exact authored VP and direction while idle, including on first enable.
        if (!look && nextEye == eye) return Pose(authored);

        var nextViewProjection = Matrix4x4.CreateLookAt(nextEye, nextEye + forward, Vector3.UnitY) * projection;
        if (!RenderMath.Finite(nextEye) || !RenderMath.Finite(nextViewProjection)
            || !Matrix4x4.Invert(nextViewProjection, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("SHOWCASE_CAMERA_POSE");
        if (nextEye != eye || nextViewProjection != viewProjection || -forward != viewDirection)
            ChangedFrames++;
        eye = nextEye; yaw = nextYaw; pitch = nextPitch;
        viewDirection = -forward; viewProjection = nextViewProjection;
        return Pose(authored);
    }

    private void Seed(ForwardCamera authored)
    {
        var forward = -Vector3.Normalize(authored.ViewDirection);
        var up = MathF.Abs(Vector3.Dot(forward, Vector3.UnitY)) > .9999f ? Vector3.UnitZ : Vector3.UnitY;
        var view = Matrix4x4.CreateLookAt(authored.Eye, authored.Eye + forward, up);
        if (!Matrix4x4.Invert(view, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("SHOWCASE_CAMERA_VIEW");
        var nextProjection = inverse * authored.ViewProjection;
        if (!RenderMath.Finite(nextProjection) || !Matrix4x4.Invert(nextProjection, out var projectionInverse)
            || !RenderMath.Finite(projectionInverse))
            throw new RenderContractException("SHOWCASE_CAMERA_PROJECTION");
        eye = authored.Eye; viewDirection = authored.ViewDirection; viewProjection = authored.ViewProjection;
        projection = nextProjection;
        yaw = Math.Atan2(forward.X, -forward.Z);
        pitch = Math.Clamp(Math.Asin(Math.Clamp((double)forward.Y, -1, 1)), -MaximumPitch, MaximumPitch);
    }

    private ForwardCamera Pose(ForwardCamera authored) => authored with
    { Eye = eye, ViewDirection = viewDirection, ViewProjection = viewProjection };
    private static int Bit(int keys, int bit) => (keys & bit) != 0 ? 1 : 0;
    private static Vector3 Direction(double yaw, double pitch) => new(
        (float)(Math.Sin(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch),
        (float)(-Math.Cos(yaw) * Math.Cos(pitch)));
}

/// <summary>Focused CPU math checks only; no window, compilation, Cook or GPU.</summary>
internal static class ShowcaseFreeCameraChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(string name, bool passed)
        {
            if (!passed) throw new RenderContractException("SHOWCASE_CAMERA_VERIFY_" + name);
            checks++;
        }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (RenderContractException error) { Check(name, error.Code == code); return; }
            Check(name, false);
        }
        try
        {
            var authored = Camera(new(2, 3, 4));
            var idle = new ShowcaseCameraInput(true, true, false, 0, 0, 0);
            var controller = new ShowcaseFreeCamera();
            Check("disabled-exact-authored", ReferenceEquals(controller.Apply(authored, null, .1f), authored) && !controller.Enabled);
            Check("enable-exact-pose", controller.Apply(authored, idle, .1f) == authored && controller.Enabled && controller.ChangedFrames == 0);
            Check("idle-retained-pose", controller.Apply(Camera(new(8, 9, 10)), null, .1f).Eye == authored.Eye && controller.ChangedFrames == 0);

            var moved = controller.Apply(authored, idle with { Keys = 1 }, .1f);
            Check("forward-is-negative-view-direction", Near(moved.Eye, authored.Eye - Vector3.UnitZ * .5f) && controller.ChangedFrames == 1);
            var right = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 8 }, .1f);
            Check("right-handed-strafe", Near(right.Eye, authored.Eye + Vector3.UnitX * .5f));
            var diagonal = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 1 | 8 }, .1f);
            Check("diagonal-normalized", Near(Vector3.Distance(diagonal.Eye, authored.Eye), .5f));
            var vertical = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 32 }, .1f);
            Check("world-up", Near(vertical.Eye, authored.Eye + Vector3.UnitY * .5f));
            var down = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 16 | 64 }, .1f);
            Check("world-down-and-shift", Near(down.Eye, authored.Eye - Vector3.UnitY * 1.5f));
            var opposed = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 1 | 2 | 4 | 8 | 16 | 32 }, .1f);
            Check("opposed-keys-cancel", opposed == authored);

            var turned = new ShowcaseFreeCamera().Apply(authored, idle with { Looking = true, MouseX = 400 }, 0);
            Check("mouse-right-yaw", Near(-turned.ViewDirection, new(MathF.Sin(1), 0, -MathF.Cos(1))));
            var turnedAtStep = new ShowcaseFreeCamera().Apply(authored, idle with { Looking = true, MouseX = 400 }, .1f);
            Check("mouse-counts-independent-of-delta", turnedAtStep == turned);
            var lower = new ShowcaseFreeCamera().Apply(authored, idle with { Looking = true, MouseY = 100 }, 0);
            Check("mouse-down-pitch", Near(-lower.ViewDirection, new(0, MathF.Sin(-.25f), -MathF.Cos(.25f))));
            var upperLimit = new ShowcaseFreeCamera().Apply(authored, idle with { Looking = true, MouseY = int.MinValue }, 0);
            var lowerLimit = new ShowcaseFreeCamera().Apply(authored, idle with { Looking = true, MouseY = int.MaxValue }, 0);
            Check("pitch-clamp-finite", Near(-upperLimit.ViewDirection.Y, MathF.Sin(89 * MathF.PI / 180))
                && Near(-lowerLimit.ViewDirection.Y, -MathF.Sin(89 * MathF.PI / 180)) && RenderMath.Finite(upperLimit.ViewProjection));
            var uncaptured = new ShowcaseFreeCamera().Apply(authored, idle with { MouseX = 400, MouseY = 100 }, .1f);
            Check("look-requires-capture", uncaptured == authored);

            var capped = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 1 }, 30);
            Check("delta-upper-clamp", Near(Vector3.Distance(capped.Eye, authored.Eye), .5f));
            var negative = new ShowcaseFreeCamera().Apply(authored, idle with { Keys = 1 }, -1);
            Check("delta-lower-clamp", negative == authored);
            var lostFocus = controller.Apply(authored, idle with { Focused = false, Looking = true, Keys = 1, MouseX = 400 }, .1f);
            Check("focus-loss-stops-input", lostFocus == moved && controller.ChangedFrames == 1);
            Check("null-input-holds-pose", controller.Apply(authored, null, .1f) == moved && controller.ChangedFrames == 1);
            Check("disable-restores-authored", ReferenceEquals(controller.Apply(authored, idle with { Enabled = false }, .1f), authored) && !controller.Enabled);
            var reseed = Camera(new(-8, 2, 1));
            Check("reenable-reseeds", controller.Apply(reseed, idle, .1f) == reseed && controller.Enabled);

            var preservedProjection = Projection();
            var actualView = Matrix4x4.CreateLookAt(moved.Eye, moved.Eye - moved.ViewDirection, Vector3.UnitY);
            Check("authored-projection-preserved", Near(moved.ViewProjection, actualView * preservedProjection));
            var orthographicProjection = Matrix4x4.CreateOrthographic(12, 7, .1f, 80);
            orthographicProjection.M22 = -orthographicProjection.M22;
            var orthographic = authored with { Orthographic = true,
                ViewProjection = Matrix4x4.CreateLookAt(authored.Eye, authored.Eye - Vector3.UnitZ, Vector3.UnitY) * orthographicProjection };
            var orthoMoved = new ShowcaseFreeCamera().Apply(orthographic, idle with { Keys = 8 }, .1f);
            var orthoView = Matrix4x4.CreateLookAt(orthoMoved.Eye, orthoMoved.Eye - orthoMoved.ViewDirection, Vector3.UnitY);
            Check("orthographic-projection-preserved", orthoMoved.Orthographic && Near(orthoMoved.ViewProjection, orthoView * orthographicProjection));
            var relit = authored with { LightIntensity = 7, Ambient = .6f, Exposure = 2, LightColor = new(.4f, .6f, .8f),
                DirectionToLight = Vector3.UnitX, LightViewProjection = Matrix4x4.CreateScale(.7f), JitterPixels = new(.1f, -.2f) };
            var lit = controller.Apply(relit, null, .1f);
            Check("latest-authored-light-fields", lit.LightIntensity == relit.LightIntensity && lit.Ambient == relit.Ambient
                && lit.Exposure == relit.Exposure && lit.LightColor == relit.LightColor && lit.DirectionToLight == relit.DirectionToLight
                && lit.LightViewProjection == relit.LightViewProjection && lit.JitterPixels == relit.JitterPixels && lit.Orthographic == relit.Orthographic);

            Reject("reject-nan-delta", "SHOWCASE_CAMERA_DELTA", () => controller.Apply(authored, idle, float.NaN));
            Reject("reject-infinite-delta", "SHOWCASE_CAMERA_DELTA", () => controller.Apply(authored, idle, float.PositiveInfinity));
            Reject("reject-unknown-key", "SHOWCASE_CAMERA_KEYS", () => controller.Apply(authored, idle with { Keys = 128 }, 0));
            Reject("reject-singular-vp", "SHOWCASE_CAMERA_PROJECTION", () => controller.Apply(authored with { ViewProjection = default }, idle, 0));
            Reject("reject-invalid-camera-direction", "CAMERA_LIGHT_INVALID", () => controller.Apply(authored with { ViewDirection = Vector3.Zero }, idle, 0));
            Console.WriteLine($"Showcase free camera: passed, {checks} CPU checks");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Showcase free camera: failed after {checks} CPU checks: {error}");
            return 1;
        }
    }

    private static ForwardCamera Camera(Vector3 eye) => ForwardCamera.Game with
    { Eye = eye, ViewDirection = Vector3.UnitZ, ViewProjection = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitZ, Vector3.UnitY) * Projection() };
    private static Matrix4x4 Projection()
    {
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.8f, 16f / 9, .07f, 350);
        projection.M22 = -projection.M22;
        return projection;
    }
    private static bool Near(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b) < 1e-8f;
    private static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-5f;
    private static bool Near(Matrix4x4 a, Matrix4x4 b) =>
        Vector4.DistanceSquared(new(a.M11, a.M12, a.M13, a.M14), new(b.M11, b.M12, b.M13, b.M14)) < 1e-8f
        && Vector4.DistanceSquared(new(a.M21, a.M22, a.M23, a.M24), new(b.M21, b.M22, b.M23, b.M24)) < 1e-8f
        && Vector4.DistanceSquared(new(a.M31, a.M32, a.M33, a.M34), new(b.M31, b.M32, b.M33, b.M34)) < 1e-8f
        && Vector4.DistanceSquared(new(a.M41, a.M42, a.M43, a.M44), new(b.M41, b.M42, b.M43, b.M44)) < 1e-8f;
}
