using System.Security.Cryptography;

namespace Engine.Simulation;

/// <summary>Explicit larger ECS test capacities. A null profile retains the original contract.</summary>
public enum EcsScaleProfile : uint
{
    Test2048 = 1,
    Test8192 = 2
}

public readonly record struct EcsScaleLimits(int EntityCapacity, int PendingCapacity, int SnapshotByteCapacity);

public sealed partial class EcsWorld
{
    public const string ScaleContractId = "ecs-schema16-field16-profile2048-8192-fifo-minfree-lcg64-hi32-fullsave-v2";
    private const int ScaleSnapshotHeaderBytes = 48;
    private readonly EcsScaleProfile? _scaleProfile;
    private readonly EcsScaleLimits _scaleLimits;
    private readonly byte[]? _scaleFingerprint;

    public EcsScaleProfile? ScaleProfile => _scaleProfile;
    public int EntityCapacity => _scaleLimits.EntityCapacity;
    public int PendingCapacity => _scaleLimits.PendingCapacity;
    public int SnapshotByteCapacity => _scaleLimits.SnapshotByteCapacity;

    /// <summary>Returns exact declared limits without constructing or loading a world.</summary>
    public static EcsScaleLimits GetScaleLimits(EcsScaleProfile? profile) => profile switch
    {
        null => new(MaximumEntities, MaximumPendingCommands, MaximumSnapshotBytes),
        EcsScaleProfile.Test2048 => new(2048, 2048, 8 * 1024 * 1024),
        EcsScaleProfile.Test8192 => new(8192, 8192, 16 * 1024 * 1024),
        _ => throw new EcsException("ECS_SCALE_PROFILE")
    };

    private static byte[] ComputeScaleFingerprint(EcsScaleProfile profile, EcsScaleLimits limits,
        ReadOnlySpan<byte> registryFingerprint)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, EcsValidation.Utf8, true);
        WriteString(writer, ScaleContractId); writer.Write((uint)profile);
        writer.Write(limits.EntityCapacity); writer.Write(limits.PendingCapacity); writer.Write(limits.SnapshotByteCapacity);
        writer.Write(registryFingerprint); writer.Flush();
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }
}
