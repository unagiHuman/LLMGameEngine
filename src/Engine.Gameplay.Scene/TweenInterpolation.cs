using System.Numerics;

namespace Engine.Gameplay.Scene;

public sealed record TweenTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public Matrix4x4 ToMatrix() => SceneTransform.Trs(Position, Rotation, Scale);
    /// <summary>Rejects shear/projective input instead of silently dropping it during TRS decomposition.</summary>
    public static TweenTransform FromMatrix(Matrix4x4 matrix)
    {
        if (!CameraRigMath.Finite(matrix) || matrix.M14 != 0 || matrix.M24 != 0 || matrix.M34 != 0 || matrix.M44 != 1
            || !Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var position)) throw new GameException("TWEEN_TRANSFORM");
        var value = new TweenTransform(position, rotation, scale); var reconstructed = value.ToMatrix();
        float[] a = [matrix.M11,matrix.M12,matrix.M13,matrix.M21,matrix.M22,matrix.M23,matrix.M31,matrix.M32,matrix.M33];
        float[] b = [reconstructed.M11,reconstructed.M12,reconstructed.M13,reconstructed.M21,reconstructed.M22,reconstructed.M23,reconstructed.M31,reconstructed.M32,reconstructed.M33];
        for (int row = 0; row < 3; row++)
        {
            float maximum = 1, error = 0;
            for (int i = row * 3; i < row * 3 + 3; i++) { maximum = Math.Max(maximum, Math.Abs(a[i])); error = Math.Max(error, Math.Abs(a[i] - b[i])); }
            if (error > .00001f * maximum) throw new GameException("TWEEN_TRANSFORM_SHEAR");
        }
        return value;
    }
}

public static class TweenInterpolation
{
    /// <summary>Amount is deliberately unclamped so Back/Elastic and authored curve overshoot survive.</summary>
    public static float Scalar(float from, float to, float amount)
    {
        if (!float.IsFinite(from) || !float.IsFinite(to) || !float.IsFinite(amount)) throw new GameException("TWEEN_VALUE");
        float value = (float)((1d - amount) * from + (double)amount * to);
        if (!float.IsFinite(value)) throw new GameException("TWEEN_VALUE"); return value;
    }
    public static Vector2 Vector(Vector2 from, Vector2 to, float amount) => new(Scalar(from.X,to.X,amount),Scalar(from.Y,to.Y,amount));
    public static Vector3 Vector(Vector3 from, Vector3 to, float amount) => new(Scalar(from.X,to.X,amount),Scalar(from.Y,to.Y,amount),Scalar(from.Z,to.Z,amount));
    public static Vector4 Vector(Vector4 from, Vector4 to, float amount) => new(Scalar(from.X,to.X,amount),Scalar(from.Y,to.Y,amount),Scalar(from.Z,to.Z,amount),Scalar(from.W,to.W,amount));
    public static Quaternion Rotation(Quaternion from, Quaternion to, float amount)
    {
        if (!float.IsFinite(amount) || !float.IsFinite(from.LengthSquared()) || from.LengthSquared() < 1e-12f
            || !float.IsFinite(to.LengthSquared()) || to.LengthSquared() < 1e-12f) throw new GameException("TWEEN_ROTATION");
        from = Quaternion.Normalize(from); to = Quaternion.Normalize(to);
        var value = Quaternion.Slerp(from, to, amount);
        if (!float.IsFinite(value.LengthSquared()) || value.LengthSquared() < 1e-12f) throw new GameException("TWEEN_ROTATION");
        return Quaternion.Normalize(value);
    }
    public static TweenTransform Transform(TweenTransform from, TweenTransform to, float amount)
    {
        ArgumentNullException.ThrowIfNull(from); ArgumentNullException.ThrowIfNull(to);
        return new(Vector(from.Position,to.Position,amount),Rotation(from.Rotation,to.Rotation,amount),Vector(from.Scale,to.Scale,amount));
    }
    /// <summary>Resolve a current node id each call. SceneGraph validates the complete candidate before publication.</summary>
    public static void ApplyLocal(SceneGraph graph, string nodeId, TweenTransform from, TweenTransform to, float amount)
    { ArgumentNullException.ThrowIfNull(graph); graph.SetLocalTransform(nodeId, Transform(from,to,amount).ToMatrix()); }
    public static void ApplyWorld(SceneGraph graph, string nodeId, TweenTransform from, TweenTransform to, float amount)
    { ArgumentNullException.ThrowIfNull(graph); graph.SetWorldTransform(nodeId, Transform(from,to,amount).ToMatrix()); }
}
