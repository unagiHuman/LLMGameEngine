using System.Numerics;

namespace Engine.Rendering;

/// <summary>A reconstructed surface at the current pixel. Background and unreconstructable positions are zero and invalid.</summary>
public readonly record struct RenderViewSample(Vector3 WorldPosition,float ViewDepth,float CameraDistance,bool SurfaceValid);
public readonly record struct RenderViewProjection(Vector2 Uv,float DeviceDepth,bool Valid);
/// <summary>One world-point projection with positive camera-forward depth in world units. Invalid points have zero outputs.</summary>
public readonly record struct RenderViewDepthProjection(Vector2 Uv,float DeviceDepth,float ViewDepth,bool Valid);

/// <summary>Owned single-view camera data for color shaders. Values use the renderer's row-vector, Vulkan device-depth convention.</summary>
public sealed partial class RenderViewInputs
{
    public const string WorldPositionInput="worldPosition";
    public const string ViewDepthInput="viewDepth";
    public const string CameraDistanceInput="cameraDistance";
    public const string SurfaceValidInput="surfaceValid";
    public const int FloatCount=24;
    public const int UniformFloatCount=FloatCount;
    public const int CoordinateUniformFloatCount=44;
    public const float MinimumHomogeneousW=1e-8f;
    public Matrix4x4 InverseViewProjection { get; }
    public Matrix4x4 ViewProjection { get; }
    public Vector3 Eye { get; }
    /// <summary>Normalized direction from the eye into the view: -ForwardCamera.ViewDirection.</summary>
    public Vector3 Forward { get; }
    public bool Orthographic {get;}
    private RenderViewInputs(Matrix4x4 inverse,Matrix4x4 projection,Vector3 eye,Vector3 forward,bool orthographic)
    {InverseViewProjection=inverse;ViewProjection=projection;Eye=eye;Forward=forward;Orthographic=orthographic;}

    public static bool RequiresView(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return program.Parameters.Any(p=>p.Kind=="input"&&IsViewInput(p.Name))||RenderViewShader.RequiresCoordinates(program);
    }
    public static int RequiredUniformFloatCount(ShaderProgram program)=>RenderViewShader.RequiresCoordinates(program)?CoordinateUniformFloatCount:RequiresView(program)?UniformFloatCount:0;
    /// <summary>Only implicit per-pixel surface inputs read the current scene Depth.
    /// Eye/project/reconstruction from an explicitly supplied depth need Camera data only.</summary>
    public static bool RequiresImplicitDepth(ShaderProgram program)
    {ArgumentNullException.ThrowIfNull(program);return program.Parameters.Any(p=>p.Kind=="input"&&IsViewInput(p.Name));}
    public static bool IsViewInput(string name)=>name is WorldPositionInput or ViewDepthInput or CameraDistanceInput or SurfaceValidInput;

    public static RenderViewInputs Create(ForwardCamera camera)
    {
        if(camera is null||!RenderMath.Finite(camera.ViewProjection)||!RenderMath.Finite(camera.Eye)||!RenderMath.Finite(camera.ViewDirection)||
            !float.IsFinite(RenderViewCoordinateMath.LengthSquared(camera.ViewDirection))||RenderViewCoordinateMath.LengthSquared(camera.ViewDirection)<1e-8f||
            !RenderViewMatrixInverse.TryInvert(camera.ViewProjection,out var inverse)||!RenderMath.Finite(inverse))
            throw new RenderContractException("COLOR_VIEW_CAMERA");
        Vector3 forward=-RenderViewCoordinateMath.Normalize(camera.ViewDirection);
        if(!RenderMath.Finite(forward))throw new RenderContractException("COLOR_VIEW_CAMERA");
        return new(inverse,camera.ViewProjection,camera.Eye,forward,camera.Orthographic);
    }

    /// <summary>Write inverse VP rows, eye xyz+0 and forward xyz+0. Only the first 24 floats are written.</summary>
    public void Write(Span<float> destination)
    {
        if(destination.Length<FloatCount)throw new ArgumentException("View storage requires 24 floats.",nameof(destination));
        var m=InverseViewProjection;
        destination[0]=m.M11;destination[1]=m.M12;destination[2]=m.M13;destination[3]=m.M14;
        destination[4]=m.M21;destination[5]=m.M22;destination[6]=m.M23;destination[7]=m.M24;
        destination[8]=m.M31;destination[9]=m.M32;destination[10]=m.M33;destination[11]=m.M34;
        destination[12]=m.M41;destination[13]=m.M42;destination[14]=m.M43;destination[15]=m.M44;
        destination[16]=Eye.X;destination[17]=Eye.Y;destination[18]=Eye.Z;destination[19]=0;
        destination[20]=Forward.X;destination[21]=Forward.Y;destination[22]=Forward.Z;destination[23]=0;
    }
    public void WriteUniforms(Span<float> destination)=>Write(destination);
    public float[] ExportUniforms(){var result=new float[FloatCount];Write(result);return result;}
    /// <summary>Conservative proof of positive View-depth slope without a homogeneous pole across device depth [0,1] at a fixed UV.</summary>
    public bool DepthIsMonotonic(Vector2 uv)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y))throw new RenderContractException("COLOR_VIEW_UV");
        var a=RenderViewCoordinateMath.Transform(new Vector4(RenderViewCoordinateMath.Ndc(uv.X),RenderViewCoordinateMath.Ndc(uv.Y),0,1),InverseViewProjection);
        var b=RenderViewCoordinateMath.Transform(new Vector4(0,0,1,0),InverseViewProjection);
        float n0=RenderViewCoordinateMath.Dot(new Vector3(a.X,a.Y,a.Z)-RenderViewCoordinateMath.Scale(Eye,a.W),Forward);
        float nd=RenderViewCoordinateMath.Dot(new Vector3(b.X,b.Y,b.Z)-RenderViewCoordinateMath.Scale(Eye,b.W),Forward);
        float end=a.W+b.W,slope=RenderViewCoordinateMath.Product(nd,a.W)-RenderViewCoordinateMath.Product(n0,b.W);
        return RenderMath.Finite(a)&&RenderMath.Finite(b)&&float.IsFinite(slope)&&float.IsFinite(end)&&
            MathF.Abs(a.W)>MinimumHomogeneousW&&MathF.Abs(end)>MinimumHomogeneousW&&
            (a.W>0)==(end>0)&&slope>0;
    }
    /// <summary>New coordinate ABI only: original 24 floats, depth extent in eye.w/forward.w, then original VP rows.</summary>
    public void WriteCoordinates(Span<float> destination,int depthWidth,int depthHeight)
    {
        if(destination.Length<CoordinateUniformFloatCount)throw new ArgumentException("Coordinate View storage requires 44 floats.",nameof(destination));
        if(depthWidth is <1 or >4096||depthHeight is <1 or >4096)throw new RenderContractException("COLOR_VIEW_EXTENT");
        Write(destination);destination[19]=depthWidth;destination[23]=depthHeight;var m=ViewProjection;
        destination[24]=m.M11;destination[25]=m.M12;destination[26]=m.M13;destination[27]=m.M14;
        destination[28]=m.M21;destination[29]=m.M22;destination[30]=m.M23;destination[31]=m.M24;
        destination[32]=m.M31;destination[33]=m.M32;destination[34]=m.M33;destination[35]=m.M34;
        destination[36]=m.M41;destination[37]=m.M42;destination[38]=m.M43;destination[39]=m.M44;
        destination[40]=Orthographic?1:0;destination[41]=destination[42]=destination[43]=0;
    }
    public RenderViewProjection Project(Vector3 worldPosition)
    {
        if(!RenderMath.Finite(worldPosition))throw new RenderContractException("COLOR_VIEW_PROJECT");
        var clip=RenderViewCoordinateMath.Transform(new Vector4(worldPosition,1),ViewProjection);
        float forwardDepth=RenderViewCoordinateMath.Dot(worldPosition-Eye,Forward);
        if(!RenderMath.Finite(clip)||!float.IsFinite(forwardDepth)||forwardDepth<0||clip.W<MinimumHomogeneousW)return default;
        var ndc=RenderViewCoordinateMath.Divide(new Vector3(clip.X,clip.Y,clip.Z),clip.W);var uv=new Vector2(RenderViewCoordinateMath.Uv(ndc.X),RenderViewCoordinateMath.Uv(ndc.Y));
        if(!RenderMath.Finite(ndc)||uv.X<0||uv.X>1||uv.Y<0||uv.Y>1||ndc.Z<0||ndc.Z>=1)return default;
        return new(uv,ndc.Z,true);
    }
    /// <summary>Project a world point and retain its linear camera-forward depth from the same projection.
    /// Depth is dot(worldPosition - Eye, Forward), not device depth or distance along the incident ray.</summary>
    public RenderViewDepthProjection ProjectWithDepth(Vector3 worldPosition)
    {
        if(!RenderMath.Finite(worldPosition))throw new RenderContractException("COLOR_VIEW_PROJECT");
        var clip=RenderViewCoordinateMath.Transform(new Vector4(worldPosition,1),ViewProjection);
        float forwardDepth=RenderViewCoordinateMath.Dot(worldPosition-Eye,Forward);
        if(!RenderMath.Finite(clip)||!float.IsFinite(forwardDepth)||forwardDepth<0||clip.W<MinimumHomogeneousW)return default;
        var ndc=RenderViewCoordinateMath.Divide(new Vector3(clip.X,clip.Y,clip.Z),clip.W);var uv=new Vector2(RenderViewCoordinateMath.Uv(ndc.X),RenderViewCoordinateMath.Uv(ndc.Y));
        if(!RenderMath.Finite(ndc)||uv.X<0||uv.X>1||uv.Y<0||uv.Y>1||ndc.Z<0||ndc.Z>=1)return default;
        return new(uv,ndc.Z,forwardDepth,true);
    }
    public Vector3 IncidentDirection(Vector3 worldPosition)
    {
        if(!RenderMath.Finite(worldPosition))throw new RenderContractException("COLOR_VIEW_PROJECT");
        if(Orthographic)return Forward;
        var delta=worldPosition-Eye;float squared=RenderViewCoordinateMath.LengthSquared(delta);
        if(!RenderMath.Finite(delta)||!float.IsFinite(squared)||squared<1e-16f)return Vector3.Zero;
        var direction=RenderViewCoordinateMath.Divide(delta,MathF.Sqrt(squared));return RenderMath.Finite(direction)?direction:Vector3.Zero;
    }
    public static Vector2 TexelUv(Vector2 uv,int depthWidth,int depthHeight)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y))throw new RenderContractException("COLOR_VIEW_SAMPLE");
        if(depthWidth is <1 or >4096||depthHeight is <1 or >4096)throw new RenderContractException("COLOR_VIEW_EXTENT");
        int x=Math.Min((int)(Math.Clamp(uv.X,0,1)*depthWidth),depthWidth-1),y=Math.Min((int)(Math.Clamp(uv.Y,0,1)*depthHeight),depthHeight-1);
        return new((x+.5f)/depthWidth,(y+.5f)/depthHeight);
    }

    /// <summary>Unproject normalized pixel UV and device depth, without clamping UV or treating device depth as distance.</summary>
    public RenderViewSample Sample(Vector2 uv,float deviceDepth)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y)||!float.IsFinite(deviceDepth))throw new RenderContractException("COLOR_VIEW_SAMPLE");
        if(deviceDepth is <0 or >=1)return default;
        var clip=RenderViewCoordinateMath.Transform(new Vector4(RenderViewCoordinateMath.Ndc(uv.X),RenderViewCoordinateMath.Ndc(uv.Y),deviceDepth,1),InverseViewProjection);
        if(!RenderMath.Finite(clip)||MathF.Abs(clip.W)<MinimumHomogeneousW)return default;
        Vector3 world=RenderViewCoordinateMath.Divide(new Vector3(clip.X,clip.Y,clip.Z),clip.W),delta=world-Eye;
        float viewDepth=RenderViewCoordinateMath.Dot(delta,Forward),distance=RenderViewCoordinateMath.Length(delta);
        if(!RenderMath.Finite(world)||!RenderMath.Finite(delta)||!float.IsFinite(viewDepth)||!float.IsFinite(distance))return default;
        return new(world,viewDepth,distance,true);
    }
}
