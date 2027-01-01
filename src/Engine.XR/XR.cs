namespace Engine.XR;

using System.Numerics;

public readonly record struct XRPose(Vector3 Position, Quaternion Rotation);
public sealed record XRController(XRPose Aim, XRPose Grip, float Trigger, float Squeeze,
    Vector2 Stick, bool Primary, bool Secondary, bool StickPressed);

public readonly record struct XRCamera(XRPose Pose, float Left, float Right, float Down, float Up,
    int Width, int Height)
{
    public Matrix4x4 View => Matrix4x4.CreateTranslation(-Pose.Position) *
        Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(Pose.Rotation));

    // Right-handed, -Z forward. Vulkan uses depth 0..1 and a downward viewport Y axis.
    public Matrix4x4 Projection(float near, float far, bool vulkan = true)
    {
        var matrix = Matrix4x4.CreatePerspectiveOffCenter(near * MathF.Tan(Left), near * MathF.Tan(Right),
            near * MathF.Tan(Down), near * MathF.Tan(Up), near, far);
        if (vulkan) { matrix.M22 *= -1; matrix.M32 *= -1; }
        else { matrix.M33 = -(far + near) / (far - near); matrix.M43 = -2 * far * near / (far - near); }
        return matrix;
    }
}

public sealed record XRFrame(long DisplayTimeNs, bool Focused, XRCamera Left, XRCamera Right,
    XRController? LeftController, XRController? RightController)
{
    // Consumed after Update, once per frame, never per eye.
    public (float Amplitude, int Milliseconds) LeftPulse { get; private set; }
    public (float Amplitude, int Milliseconds) RightPulse { get; private set; }
    public void Vibrate(bool left, float amplitude, int milliseconds)
    {
        if (!Focused || (left ? LeftController : RightController) is null ||
            !float.IsFinite(amplitude) || amplitude <= 0 || milliseconds <= 0) return;
        var request = (Math.Min(amplitude, 1f), Math.Min(milliseconds, 250));
        if (left) LeftPulse = request;
        else RightPulse = request;
    }
    public XRPose? TrackedHead { get; init; }
    public XRPose Head => TrackedHead ?? new XRPose((Left.Pose.Position + Right.Pose.Position) * .5f,
        Quaternion.Slerp(Left.Pose.Rotation, Right.Pose.Rotation, .5f));
}

public interface IXRGame
{
    void Update(XRFrame frame);
    void RenderEye(int eye, XRCamera camera);
    void Blur();
}
