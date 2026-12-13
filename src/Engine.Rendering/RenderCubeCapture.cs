using System.Numerics;

namespace Engine.Rendering;

/// <summary>Convolution settings for GPU-produced scene environment lighting. Specular size equals the capture face size.</summary>
public sealed record RenderCubePrefilter(int DiffuseSize = 16, int Samples = 128);

/// <summary>Six linear HDR camera views captured at one position and retained by the renderer until replaced.</summary>
public sealed record RenderCubeCapture(string Id, Vector3 Origin, int FaceSize, bool Update = true, float Near = .1f,
    float Far = 100f, uint Layers = uint.MaxValue, uint? ExcludeObjectId = null, RenderCubePrefilter? Prefilter = null)
{
    public const int DefaultMaximumFaceSize = 128;
    public const int DeviceBudgetMaximumFaceSize = 512;

    /// <summary>When Update is false, capture once on a renderer without this completed cube and otherwise retain it.</summary>
    public bool CaptureIfMissing { get; init; }
    public bool GenerateMipmaps { get; init; }
    public RenderViewColorFormat? SampleColorFormat { get; init; }
    public Vector4? ClearColor { get; init; }

    // Ordered capture counts 2D views, the main view and output cameras, in that order.
    // Null retains the original ForCube contract (first, excluding target readers).
    internal int? AfterViews { get; init; }

    internal void Validate()
    {
        RenderLight.ValidateId(Id);
        if (!RenderMath.Finite(Origin) || !float.IsFinite(Near) || !float.IsFinite(Far) || Near <= 0 || Far <= Near
            || ExcludeObjectId == 0 || (ClearColor is { } clear && !RenderMath.Finite(clear)))
            throw new RenderContractException("RENDER_CUBE_CAMERA", Id);
        if (FaceSize < 1 || FaceSize > DeviceBudgetMaximumFaceSize || !BitOperations.IsPow2(FaceSize))
            throw new RenderContractException("RENDER_CUBE_FACE_SIZE", Id);
        if (SampleColorFormat is { } format && !Enum.IsDefined(format))
            throw new RenderContractException("RENDER_CUBE_FORMAT", Id);
        if (Prefilter is { } options && (options.DiffuseSize is < 1 or > 16 || !BitOperations.IsPow2(options.DiffuseSize)
            || options.Samples is < 1 or > EnvironmentLighting.MaximumSamples))
            throw new RenderContractException("RENDER_CUBE_PREFILTER", Id);
    }

    internal int SourceMips => Prefilter is null ? SampleMips : 1 + BitOperations.Log2((uint)FaceSize);
    internal int SampleMips => GenerateMipmaps ? 1 + BitOperations.Log2((uint)FaceSize) : 1;
    internal bool SeparateSampleImage => Prefilter is not null && SampleColorFormat is { } format &&
        (format != RenderViewColorFormat.Rgba32Float || SampleMips != SourceMips);
    internal int SpecularMips => FaceSize == 1 ? 1 : 1 + Math.Max(1, BitOperations.Log2((uint)FaceSize) - 3);

    internal long AttachmentBytes()
    {
        static long Bytes(int size, int mips)
        {
            long total = 0;
            for (int mip = 0; mip < mips; mip++)
            {
                int extent = Math.Max(1, size >> mip);
                total += 6L * extent * extent * 16;
            }
            return total;
        }
        long total = 6L * FaceSize * FaceSize * 24 + Bytes(FaceSize, SourceMips);
        if (Prefilter is { } options)
            total += Bytes(FaceSize, SpecularMips) + Bytes(options.DiffuseSize, 1);
        if (SeparateSampleImage) total += Bytes(FaceSize, SampleMips);
        return total;
    }

    internal ForwardCamera Camera(ForwardCamera lighting, CubeFace face)
    {
        var direction = Cube.RawDirection(face, 0, 0);
        var up = -Vector3.Normalize(Cube.RawDirection(face, 0, 1) - direction);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, Near, Far);
        projection.M11 = -projection.M11;
        projection.M22 = -projection.M22;
        var view = Matrix4x4.CreateLookAt(Origin, Origin + direction, up);
        var openGl = new Vector4(projection.M11, -projection.M22, 2 * projection.M33 + 1, 2 * projection.M43);
        return lighting with { Eye = Origin, ViewDirection = -direction, Orthographic = false,
            ViewProjection = view * projection, ClearColor = ClearColor ?? lighting.ClearColor,
            ThreeDisplay = false,
            ThreeCamera = lighting.ThreeCamera is null ? null : new(view, openGl) };
    }
}

/// <summary>Connects an authored linear-color samplerCube to the captured image.</summary>
public sealed record RenderCubeMaterialInput(string MaterialId, string SampleName);
