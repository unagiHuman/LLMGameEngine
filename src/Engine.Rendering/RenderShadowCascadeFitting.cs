using System.Numerics;

namespace Engine.Rendering;

/// <summary>Optional standard C# recipe. Callers may instead author each independent orthographic projection themselves.</summary>
public static class RenderShadowCascadeFitting
{
    /// <summary>Fit 1–4 contiguous ViewDepth slices of the captured Camera. A sphere extent and texel-snapped light-space center stabilize XY projection.
    /// CasterDepthPadding extends the fitted receiver depth in both light directions; it is an explicit authoring coverage budget.</summary>
    public static RenderDirectionalShadow Fit(string id,string sceneId,RenderLight light,ForwardCamera camera,float nearDepth,IReadOnlyList<float> farDepths,IReadOnlyList<int> sizes,float casterDepthPadding=10,float blendFraction=.1f,float depthBias=.001f,int pcfRadius=1)
    {
        ArgumentNullException.ThrowIfNull(camera);ArgumentNullException.ThrowIfNull(light);
        if(farDepths is null||sizes is null||farDepths.Count is <1 or >RenderDirectionalShadow.MaximumCascades||sizes.Count!=farDepths.Count||!float.IsFinite(nearDepth)||nearDepth<0||farDepths.Any(v=>!float.IsFinite(v))||!float.IsFinite(casterDepthPadding)||casterDepthPadding<=0||!float.IsFinite(blendFraction)||blendFraction is <0 or >.5f)throw new RenderContractException("RENDER_SHADOW_CASCADE_FIT_ARGUMENT");
        if(!RenderMath.Finite(camera.ViewProjection)||!Matrix4x4.Invert(camera.ViewProjection,out var inverse)||!RenderMath.Finite(inverse)||!RenderMath.Finite(camera.Eye)||!RenderMath.Finite(camera.ViewDirection)||camera.ViewDirection.LengthSquared()<1e-8f)throw new RenderContractException("RENDER_SHADOW_CASCADE_FIT_CAMERA");
        var forward=-Vector3.Normalize(camera.ViewDirection);var view=RenderDirectionalShadow.SelectionViewFor(camera);
        var splits=new float[farDepths.Count+1];splits[0]=nearDepth;for(int i=0;i<farDepths.Count;i++)
        {
            splits[i+1]=farDepths[i];
            if(splits[i+1]<=splits[i]||sizes[i] is <RenderDirectionalShadow.MinimumSize or >RenderDirectionalShadow.MaximumSize)
                throw new RenderContractException("RENDER_SHADOW_CASCADE_SPLITS",
                    $"Cascade {i}: near {splits[i]}, far {splits[i+1]}, size {sizes[i]}. Use ascending depths and a map size from {RenderDirectionalShadow.MinimumSize} to {RenderDirectionalShadow.MaximumSize}.");
        }
        var lightDirection=light.DirectionToLight;var lightZ=-lightDirection;var lightUp=MathF.Abs(lightZ.Y)<.95f?Vector3.UnitY:Vector3.UnitX;var lightX=Vector3.Normalize(Vector3.Cross(lightUp,lightZ));var lightY=Vector3.Cross(lightZ,lightX);
        Vector3 Corner(float x,float y,float depth)
        {
            var a=Vector4.Transform(new Vector4(x,y,0,1),inverse);var b=Vector4.Transform(new Vector4(x,y,1,1),inverse);
            if(!RenderMath.Finite(a)||!RenderMath.Finite(b)||MathF.Abs(a.W)<1e-8f||MathF.Abs(b.W)<1e-8f||a.W*b.W<=0)throw new RenderContractException("RENDER_SHADOW_CASCADE_FIT_PROJECTION");
            var p=new Vector3(a.X,a.Y,a.Z)/a.W;var q=new Vector3(b.X,b.Y,b.Z)/b.W;float first=Vector3.Dot(p-camera.Eye,forward),last=Vector3.Dot(q-camera.Eye,forward);
            if(!float.IsFinite(first)||!float.IsFinite(last)||last-first<=1e-8f)throw new RenderContractException("RENDER_SHADOW_CASCADE_FIT_PROJECTION");
            var result=p+(q-p)*((depth-first)/(last-first));if(!RenderMath.Finite(result))throw new RenderContractException("RENDER_SHADOW_CASCADE_FIT_PROJECTION");return result;
        }
        var maps=new RenderShadowCascade[farDepths.Count];
        for(int i=0;i<maps.Length;i++)
        {
            float start=splits[i],end=splits[i+1];
            if(i>0)start-=blendFraction*MathF.Min(splits[i]-splits[i-1],splits[i+1]-splits[i])*.5f;
            if(i<maps.Length-1)end+=blendFraction*MathF.Min(splits[i+1]-splits[i],splits[i+2]-splits[i+1])*.5f;
            var points=new List<Vector3>(8);foreach(float d in new[]{start,end})foreach(float y in new[]{-1f,1f})foreach(float x in new[]{-1f,1f})points.Add(Corner(x,y,d));
            var center=points.Aggregate(Vector3.Zero,(sum,p)=>sum+p)/8;float radius=points.Max(p=>Vector3.Distance(p,center));
            radius=MathF.Ceiling(radius*16)/16;if(!float.IsFinite(radius)||radius<=0)throw new RenderContractException("RENDER_SHADOW_CASCADE_FIT_PROJECTION");
            // One texel of guard also contains the half-texel snapping displacement.
            float extent=radius/(1-2f/sizes[i]),texel=2*extent/sizes[i];float cx=MathF.Round(Vector3.Dot(center,lightX)/texel)*texel,cy=MathF.Round(Vector3.Dot(center,lightY)/texel)*texel;
            float zmin=points.Min(p=>Vector3.Dot(p,lightZ))-casterDepthPadding,zmax=points.Max(p=>Vector3.Dot(p,lightZ))+casterDepthPadding,range=zmax-zmin;
            var projection=new Matrix4x4(lightX.X/extent,lightY.X/extent,lightZ.X/range,0,lightX.Y/extent,lightY.Y/extent,lightZ.Y/range,0,lightX.Z/extent,lightY.Z/extent,lightZ.Z/range,0,-cx/extent,-cy/extent,-zmin/range,1);
            maps[i]=new(id+"-c"+i,projection,sizes[i],splits[i],splits[i+1],depthBias,pcfRadius);
        }
        return new(id,sceneId,light,view,maps,blendFraction);
    }
}
