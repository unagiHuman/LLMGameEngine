using System.Numerics;

namespace Engine.Rendering;

public sealed record SkinVertex(Vector3 Position,Vector3 Normal,Vector2 Uv,int[] Joints,float[] Weights);
public sealed record SkinDefinition(SkinVertex[] Vertices,Matrix4x4[] InverseBind);
public sealed record SkinKey(float Time,Matrix4x4[] Pose);
public sealed record SkinClip(float Duration,bool Loop,SkinKey[] Keys);
public static class CpuSkinning
{
    public const int DefaultMaximumJoints = 32;
    public const int BudgetedMaximumJoints = 256;
    public const int MaximumInfluences = 8;

    /// <summary>Affine LBS with the inverse transpose of each vertex's complete blended matrix. Publishes only a complete finite candidate.</summary>
    public static void Apply(ReadOnlySpan<SkinVertex> vertices, ReadOnlySpan<Matrix4x4> inverseBind,
        ReadOnlySpan<Matrix4x4> pose, Span<ForwardVertex> destination)
        => Apply(vertices, inverseBind, pose, destination, default, default);

    /// <summary>Skin tangent directions with the blended linear transform and preserve the transformed frame orientation.</summary>
    public static void Apply(ReadOnlySpan<SkinVertex> vertices, ReadOnlySpan<Matrix4x4> inverseBind,
        ReadOnlySpan<Matrix4x4> pose, Span<ForwardVertex> destination,
        ReadOnlySpan<Vector4> tangents, Span<Vector4> destinationTangents)
        => Apply(vertices, inverseBind, pose, destination, tangents, destinationTangents, null);

    /// <summary>Allow an explicit input budget for eight influences and a larger CPU joint palette.</summary>
    public static void Apply(ReadOnlySpan<SkinVertex> vertices, ReadOnlySpan<Matrix4x4> inverseBind,
        ReadOnlySpan<Matrix4x4> pose, Span<ForwardVertex> destination,
        ReadOnlySpan<Vector4> tangents, Span<Vector4> destinationTangents, RenderBudgetPolicy? deviceBudget)
    {
        int jointLimit = deviceBudget is null ? DefaultMaximumJoints : (int)Math.Min(Array.MaxLength, deviceBudget.InputBytes / 128);
        if (inverseBind.Length < 1 || inverseBind.Length > jointLimit || pose.Length != inverseBind.Length || destination.Length != vertices.Length)
            throw new RenderContractException("SKIN_SHAPE", $"Requires 1..{jointLimit} joints and matching pose and destination lengths.");
        if (tangents.Length != destinationTangents.Length || !tangents.IsEmpty && tangents.Length != vertices.Length)
            throw new RenderContractException("SKIN_TANGENT_SHAPE");
        int influenceLimit = deviceBudget is null ? 4 : MaximumInfluences;
        deviceBudget?.ValidateInput(pose.Length * 192L + vertices.Length * (64L + influenceLimit * 8L) + tangents.Length * 32L);
        Span<Matrix4x4> transforms = pose.Length <= DefaultMaximumJoints
            ? stackalloc Matrix4x4[pose.Length] : new Matrix4x4[pose.Length];
        for (int i = 0; i < pose.Length; i++)
        {
            if (!RenderMath.Finite(pose[i]) || !RenderMath.Finite(inverseBind[i])) throw new RenderContractException("SKIN_NONFINITE");
            transforms[i] = inverseBind[i] * pose[i];
            if (!RenderMath.Finite(transforms[i]) || transforms[i].M14 != 0 || transforms[i].M24 != 0 || transforms[i].M34 != 0 || transforms[i].M44 != 1) throw new RenderContractException("SKIN_POSE");
        }
        var candidate = new ForwardVertex[destination.Length];
        var candidateTangents = tangents.IsEmpty ? [] : new Vector4[tangents.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var vertex = vertices[i];
            if (vertex is null || vertex.Joints is null || vertex.Weights is null ||
                vertex.Joints.Length != vertex.Weights.Length || (vertex.Joints.Length != 4 && vertex.Joints.Length != influenceLimit) ||
                !RenderMath.Finite(vertex.Position) || !RenderMath.Finite(vertex.Normal) || !float.IsFinite(vertex.Uv.X) || !float.IsFinite(vertex.Uv.Y))
                throw new RenderContractException("SKIN_NONFINITE");
            Matrix4x4 matrix = default; float sum = 0;
            for (int j = 0; j < vertex.Joints.Length; j++)
            {
                float weight = vertex.Weights[j]; int joint = vertex.Joints[j];
                if (!float.IsFinite(weight) || weight < 0 || weight > 1) throw new RenderContractException("SKIN_INVALID_WEIGHT");
                if (joint < 0 || joint >= pose.Length) throw new RenderContractException("SKIN_INVALID_INDEX");
                sum += weight; matrix += transforms[joint] * weight;
            }
            if (MathF.Abs(sum - 1) > 1e-5f) throw new RenderContractException("SKIN_INVALID_WEIGHT");
            if (!Matrix4x4.Invert(matrix, out var inverse)) throw new RenderContractException("SKIN_POSE");
            var point = Vector3.Transform(vertex.Position, matrix); var normal = Vector3.TransformNormal(vertex.Normal, Matrix4x4.Transpose(inverse));
            if (!RenderMath.Finite(point) || !RenderMath.Finite(normal) || !float.IsFinite(normal.LengthSquared()) || normal.LengthSquared() < 1e-8f) throw new RenderContractException("SKIN_NONFINITE");
            candidate[i] = new(point, Vector3.Normalize(normal), vertex.Uv);
            if (!tangents.IsEmpty)
            {
                var tangent = tangents[i];
                var t = Vector3.TransformNormal(new(tangent.X, tangent.Y, tangent.Z), matrix);
                float length = t.LengthSquared();
                if (!float.IsFinite(length) || length < 1e-8f || tangent.W is not (-1 or 1))
                    throw new RenderContractException("SKIN_TANGENT_VALUE");
                candidateTangents[i] = new(Vector3.Normalize(t), matrix.GetDeterminant() < 0 ? -tangent.W : tangent.W);
            }
        }
        candidate.AsSpan().CopyTo(destination);
        candidateTangents.AsSpan().CopyTo(destinationTangents);
    }
    public static Matrix4x4[] Sample(SkinClip clip,float time)
    {
        if(!float.IsFinite(time)||!float.IsFinite(clip.Duration)||clip.Duration<=0||clip.Keys is not {Length:>=2 and <=256})throw new RenderContractException("SKIN_CLIP");
        for(int i=0;i<clip.Keys.Length;i++)if(!float.IsFinite(clip.Keys[i].Time)||clip.Keys[i].Time<0||clip.Keys[i].Time>clip.Duration||i>0&&clip.Keys[i].Time<=clip.Keys[i-1].Time)throw new RenderContractException("SKIN_CLIP");
        if(clip.Keys[0].Time!=0||clip.Keys[^1].Time!=clip.Duration)throw new RenderContractException("SKIN_CLIP");
        float t=clip.Loop?((time%clip.Duration)+clip.Duration)%clip.Duration:Math.Clamp(time,0,clip.Duration);
        int key=0;while(key+1<clip.Keys.Length-1&&clip.Keys[key+1].Time<t)key++;return Blend(clip.Keys[key].Pose,clip.Keys[key+1].Pose,(t-clip.Keys[key].Time)/(clip.Keys[key+1].Time-clip.Keys[key].Time));
    }
    public static Matrix4x4[] Blend(Matrix4x4[] first,Matrix4x4[] second,float alpha)
    {
        if(first.Length!=second.Length||first.Length is <2 or >32||!float.IsFinite(alpha)||alpha is <0 or >1)throw new RenderContractException("SKIN_BLEND");var result=new Matrix4x4[first.Length];
        for(int i=0;i<result.Length;i++)
        {
            if(!RenderMath.Finite(first[i])||!RenderMath.Finite(second[i]))throw new RenderContractException("SKIN_NONFINITE");
            if(!Matrix4x4.Decompose(first[i],out var sa,out var qa,out var ta)||!Matrix4x4.Decompose(second[i],out var sb,out var qb,out var tb))throw new RenderContractException("SKIN_POSE");
            result[i]=Matrix4x4.CreateScale(Vector3.Lerp(sa,sb,alpha))*Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(qa,qb,alpha))*Matrix4x4.CreateTranslation(Vector3.Lerp(ta,tb,alpha));
            if(!RenderMath.Finite(result[i]))throw new RenderContractException("SKIN_NONFINITE");
        }
        return result;
    }
    public static void Apply(SkinDefinition skin,Matrix4x4[] pose,ForwardVertex[] destination)
    {
        if(skin.InverseBind.Length is <2 or >32||pose.Length!=skin.InverseBind.Length||destination.Length!=skin.Vertices.Length)throw new RenderContractException("SKIN_SHAPE");
        var transforms=new Matrix4x4[pose.Length];for(int i=0;i<pose.Length;i++){if(!RenderMath.Finite(pose[i])||!RenderMath.Finite(skin.InverseBind[i]))throw new RenderContractException("SKIN_NONFINITE");transforms[i]=skin.InverseBind[i]*pose[i];if(!RenderMath.Finite(transforms[i]))throw new RenderContractException("SKIN_NONFINITE");}
        var candidate=new ForwardVertex[destination.Length];
        for(int i=0;i<skin.Vertices.Length;i++)
        {
            SkinVertex vertex=skin.Vertices[i];if(vertex.Joints.Length!=4||vertex.Weights.Length!=4||!RenderMath.Finite(vertex.Position)||!RenderMath.Finite(vertex.Normal)||!float.IsFinite(vertex.Uv.X)||!float.IsFinite(vertex.Uv.Y))throw new RenderContractException("SKIN_NONFINITE");float sum=0;Vector3 position=default,normal=default;
            for(int j=0;j<4;j++)
            {
                float weight=vertex.Weights[j];if(!float.IsFinite(weight)||weight<0||weight>1)throw new RenderContractException("SKIN_INVALID_WEIGHT");int joint=vertex.Joints[j];if(joint<0||joint>=pose.Length)throw new RenderContractException("SKIN_INVALID_INDEX");sum+=weight;
                position+=weight*Vector3.Transform(vertex.Position,transforms[joint]);if(!Matrix4x4.Invert(transforms[joint],out var inverse))throw new RenderContractException("SKIN_POSE");normal+=weight*Vector3.TransformNormal(vertex.Normal,Matrix4x4.Transpose(inverse));
            }
            if(MathF.Abs(sum-1)>1e-5f)throw new RenderContractException("SKIN_INVALID_WEIGHT");if(!RenderMath.Finite(position)||!RenderMath.Finite(normal)||!float.IsFinite(normal.LengthSquared())||normal.LengthSquared()<1e-8f)throw new RenderContractException("SKIN_NONFINITE");candidate[i]=new(position,Vector3.Normalize(normal),vertex.Uv);
        }
        candidate.CopyTo(destination,0);
    }
}
