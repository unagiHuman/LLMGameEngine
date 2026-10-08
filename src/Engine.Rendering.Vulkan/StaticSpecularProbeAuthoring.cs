using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>World-aligned room bounds for optional box-projected reflection. This is an approximation, without visibility or geometry intersection.</summary>
public sealed record StaticProbeParallaxBox(Vector3 Minimum,Vector3 Maximum)
{
    internal void Validate(Vector3 capturePosition)
    {
        if(!StaticDiffuseProbe.Finite(Minimum)||!StaticDiffuseProbe.Finite(Maximum)
            ||MathF.Abs(Minimum.X)>1_000_000||MathF.Abs(Minimum.Y)>1_000_000||MathF.Abs(Minimum.Z)>1_000_000
            ||MathF.Abs(Maximum.X)>1_000_000||MathF.Abs(Maximum.Y)>1_000_000||MathF.Abs(Maximum.Z)>1_000_000
            ||Maximum.X-Minimum.X<.0001f||Maximum.Y-Minimum.Y<.0001f||Maximum.Z-Minimum.Z<.0001f
            ||capturePosition.X<=Minimum.X||capturePosition.Y<=Minimum.Y||capturePosition.Z<=Minimum.Z
            ||capturePosition.X>=Maximum.X||capturePosition.Y>=Maximum.Y||capturePosition.Z>=Maximum.Z)
            throw new RenderContractException("PROBE_PARALLAX_BOX");
    }
}

/// <summary>Explicit static capture and GGX-prefilter job options. Influence radius is independent of capture far plane and optional parallax bounds.</summary>
public sealed record StaticSpecularProbeCaptureOptions(string Id,Vector3 Position,float InfluenceRadius,int CaptureSize,StaticDiffuseProbeSource Source)
{
    public int DiffuseSize{get;init;}=4;
    public int SpecularSize{get;init;}=16;
    public int Samples{get;init;}=64;
    public float NearPlane{get;init;}=.05f;
    public float FarPlane{get;init;}=64f;
    public Vector3 BackgroundRadiance{get;init;}=Vector3.Zero;
    /// <summary>Use the source's owned typed directional shadow maps during the shared six-face capture.</summary>
    public bool IncludeDeclaredShadows{get;init;}
    public StaticProbeParallaxBox? ParallaxBox{get;init;}
    internal StaticDiffuseProbeCaptureOptions CaptureOptions()
    {
        var capture=new StaticDiffuseProbeCaptureOptions(Id,Position,InfluenceRadius,CaptureSize,Source)
        {DiffuseSize=DiffuseSize,Samples=Samples,NearPlane=NearPlane,FarPlane=FarPlane,BackgroundRadiance=BackgroundRadiance,IncludeDeclaredShadows=IncludeDeclaredShadows};
        capture.Validate();
        if(SpecularSize is <1 or >TextureCubeAsset.MaximumSize)throw new RenderContractException("PROBE_SPECULAR_BOUNDS");
        ParallaxBox?.Validate(Position);return capture;
    }
}

/// <summary>Immutable creation provenance. Direct/emission intent and optional declared Shadow capture remain explicit author choices.</summary>
public sealed record StaticSpecularProbeProvenance(StaticDiffuseProbeProvenance Capture,string SourceInputSha256,
    int SpecularSize,string SpecularCubeSha256,string EnvironmentSha256);

/// <summary>Owned static scene reflection Cube with optional box projection. Raw GPU capture is a creation job, never a normal frame operation.</summary>
public sealed class StaticSpecularProbe
{
    public string Id=>DiffuseProbe.Id;
    public Vector3 Position=>DiffuseProbe.Position;
    public float InfluenceRadius=>DiffuseProbe.InfluenceRadius;
    public StaticDiffuseProbe DiffuseProbe{get;}
    public EnvironmentLighting Environment{get;}
    public TextureCubeAsset SpecularCube=>Environment.SpecularCube;
    public StaticProbeParallaxBox? ParallaxBox{get;}
    public StaticSpecularProbeProvenance Provenance{get;}
    public string ContentSha256{get;}
    internal StaticSpecularProbe(StaticDiffuseProbe diffuse,EnvironmentLighting environment,StaticProbeParallaxBox? box,StaticSpecularProbeProvenance provenance)
    {
        ArgumentNullException.ThrowIfNull(diffuse);ArgumentNullException.ThrowIfNull(environment);ArgumentNullException.ThrowIfNull(provenance);
        box?.Validate(diffuse.Position);
        if(environment.SpecularCube.MipCount!=TextureCubeAsset.FullMipCount(environment.SpecularCube.Size)
            ||environment.DiffuseCube.ContentSha256!=diffuse.DiffuseCube.ContentSha256
            ||provenance.Capture!=diffuse.Provenance||provenance.SpecularCubeSha256!=environment.SpecularCube.ContentSha256
            ||provenance.EnvironmentSha256!=environment.ContentSha256)throw new RenderContractException("PROBE_SPECULAR_ASSET");
        DiffuseProbe=diffuse;Environment=environment;ParallaxBox=box;Provenance=provenance;
        using var stream=new MemoryStream();using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
        {writer.Write("static-specular-probe-v1");writer.Write(diffuse.ContentSha256);writer.Write(environment.ContentSha256);writer.Write(provenance.SourceInputSha256);WriteBox(writer,box);}
        ContentSha256=StaticDiffuseProbe.Hash(stream);
    }
    internal static string SourceHash(StaticDiffuseProbeProvenance capture,StaticSpecularProbeCaptureOptions options)
    {
        using var stream=new MemoryStream();using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
        {writer.Write("static-specular-probe-source-v1");writer.Write(capture.SourceInputSha256);writer.Write(options.SpecularSize);WriteBox(writer,options.ParallaxBox);}
        return StaticDiffuseProbe.Hash(stream);
    }
    private static void WriteBox(BinaryWriter writer,StaticProbeParallaxBox? box)
    {writer.Write(box is not null);if(box is not null){StaticDiffuseProbe.Vector(writer,box.Minimum);StaticDiffuseProbe.Vector(writer,box.Maximum);}}
}

public sealed record StaticSpecularProbeBakeResult(StaticSpecularProbe Probe,TextureCubeAsset CapturedRadiance,
    int CapturedFaces,long ExplicitLinearTensorReadbackBytes,ForwardNativeResources Teardown);

/// <summary>Six existing real linear-HDR capture faces, then bounded CPU GGX prefilter. No additional GPU capture is used for each roughness mip.</summary>
public sealed class StaticSpecularProbeBakeJob
{
    private readonly int owner=System.Environment.CurrentManagedThreadId;
    public StaticSpecularProbeBakeResult Bake(DevelopmentPipelinePackage capturePackage,ForwardFrameInput source,
        StaticSpecularProbeCaptureOptions options,CancellationToken cancellation=default)
    {
        if(System.Environment.CurrentManagedThreadId!=owner)throw new RenderContractException("AUTHORING_THREAD");
        ArgumentNullException.ThrowIfNull(capturePackage);ArgumentNullException.ThrowIfNull(options);var capture=options.CaptureOptions();
        if(capturePackage.Deferred is not null)throw new RenderContractException("PROBE_CAPTURE_PIPELINE");
        var prepared=StaticProbeCapture.Prepare(capturePackage,source,capture,cancellation);
        var captured=StaticProbeCapture.Run(prepared,radiance:true,depth:false,cancellation);
        var probe=FromCapture(captured,options,cancellation);
        return new(probe,captured.Radiance!,6,checked(6L*capture.CaptureSize*capture.CaptureSize*16),captured.Teardown);
    }

    internal static StaticSpecularProbe FromCapture(StaticProbeCaptureResult captured,StaticSpecularProbeCaptureOptions options,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        // One unchanged EnvironmentLighting integral provides both Cubes. The former diffuse-only integral and unused six direct samples are unnecessary.
        var environment=EnvironmentLighting.Bake(captured.Radiance!,options.DiffuseSize,options.SpecularSize,options.Samples);
        cancellation.ThrowIfCancellationRequested();
        var diffuse=StaticDiffuseProbeBakeJob.FromCapture(captured,environment.DiffuseCube);
        var provenance=new StaticSpecularProbeProvenance(diffuse.Provenance,StaticSpecularProbe.SourceHash(diffuse.Provenance,options),
            options.SpecularSize,environment.SpecularCube.ContentSha256,environment.ContentSha256);
        var probe=new StaticSpecularProbe(diffuse,environment,options.ParallaxBox,provenance);
        cancellation.ThrowIfCancellationRequested();return probe;
    }
    /// <summary>Explicit edit invalidation. Geometry, lighting, capture, prefilter and box changes require a new creation job; no implicit rebake occurs.</summary>
    public static void RequireCurrentSource(StaticSpecularProbe probe,DevelopmentPipelinePackage capturePackage,
        ForwardFrameInput source,StaticSpecularProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(probe);ArgumentNullException.ThrowIfNull(options);
        var capture=options.CaptureOptions();StaticDiffuseProbeBakeJob.RequireCurrentSource(probe.DiffuseProbe,capturePackage,source,capture);
        if(StaticSpecularProbe.SourceHash(probe.Provenance.Capture,options)!=probe.Provenance.SourceInputSha256)
            throw new RenderContractException("PROBE_CAPTURE_SOURCE_STALE");
    }
}
