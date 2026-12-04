using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Loaded bytes are acceleration hints; this does not claim a driver cache hit for any particular pipeline.</summary>
public sealed record DriverPipelineCacheObservation(bool Enabled, string? Path, long LoadedBytes, long SavedBytes,
    bool Rejected, string? Diagnostic);

public sealed unsafe partial class ForwardRenderer
{
    private int MaximumDriverCacheBytes=>_driverCacheBudget?.EntryBytes??64*1024*1024;
    private DriverPipelineCacheBudget? _driverCacheBudget;
    private PipelineCache _driverPipelineCache;
    private readonly object _driverPipelineCacheAccess = new();
    private string? _driverCachePath;
    private byte[] _driverCacheHeader = [];
    private byte[] _driverCacheIdentity = [];
    private byte[]? _driverCacheLoadedDigest;
    private long _driverCacheLoaded, _driverCacheSaved;
    private bool _driverCacheRejected;
    private string? _driverCacheDiagnostic;
    public DriverPipelineCacheObservation DriverPipelineCacheObservation()
    { Own(); return new(_driverPipelineCache.Handle != 0, _driverCachePath, _driverCacheLoaded, _driverCacheSaved, _driverCacheRejected, _driverCacheDiagnostic); }

    private Result CreateDriverCachedComputePipeline(in ComputePipelineCreateInfo create, out Pipeline pipeline)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.ComputePipeline);
#endif
        if (_driverPipelineCache.Handle == 0)
            return _vk.CreateComputePipelines(_device, default, 1, in create, null, out pipeline);
        lock (_driverPipelineCacheAccess)
            return _vk.CreateComputePipelines(_device, _driverPipelineCache, 1, in create, null, out pipeline);
    }
    private static bool DriverCacheFailure(Exception e) => e is IOException or UnauthorizedAccessException or RenderContractException or ArgumentException or OverflowException;
    private static void DriverCachePath(string path)
    {
        for (string? part = System.IO.Path.GetFullPath(path); part is not null; part = System.IO.Path.GetDirectoryName(part))
        {
            try { if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) throw new RenderContractException("DRIVER_CACHE_PATH"); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
    private void CreateDriverPipelineCache(string? directory,DriverPipelineCacheBudget? budget,string productProfile)
    {
        _driverCacheBudget=budget;if (directory is null) return;
        byte[] payload = [];
        try
        {
            string root = System.IO.Path.GetFullPath(directory); DriverCachePath(root); Directory.CreateDirectory(root);
            _vk.GetPhysicalDeviceProperties(_physical, out var properties);
            _driverCacheHeader = new byte[32];
            BinaryPrimitives.WriteUInt32LittleEndian(_driverCacheHeader, 32);
            BinaryPrimitives.WriteUInt32LittleEndian(_driverCacheHeader.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(_driverCacheHeader.AsSpan(8), properties.VendorID);
            BinaryPrimitives.WriteUInt32LittleEndian(_driverCacheHeader.AsSpan(12), properties.DeviceID);
            new ReadOnlySpan<byte>(properties.PipelineCacheUuid, 16).CopyTo(_driverCacheHeader.AsSpan(16));
            var identity = SharedGpuNative.Uuids(_vk, _physical);
            string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",
                "engine-driver-pipeline-cache-v2",PostShaderPackage.CompilerBinarySha256,"shader-abi-v1",productProfile,ActiveDeviceBudget is {} policy?"DeviceBudget:"+policy.InputBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+policy.NativeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture):"Compatibility", RuntimeInformation.ProcessArchitecture, properties.DriverVersion,
                properties.ApiVersion, Convert.ToHexStringLower(_driverCacheHeader), identity.Device, identity.Driver,budget is null?"Compatibility":string.Join(":",budget.EntryBytes,budget.RetainedBytes,budget.Entries)))));
            _driverCacheIdentity = Convert.FromHexString(key);
            _driverCachePath = System.IO.Path.Combine(root, key + ".vpc"); DriverCachePath(_driverCachePath);
            if (File.Exists(_driverCachePath))
            {
                using var stream = new FileStream(_driverCachePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length<104||stream.Length>MaximumDriverCacheBytes+72L) throw new RenderContractException("DRIVER_CACHE_SIZE");
                byte[] envelope = new byte[checked((int)stream.Length)]; stream.ReadExactly(envelope);
                int bytes = BinaryPrimitives.ReadInt32LittleEndian(envelope.AsSpan(4));
                if (!envelope.AsSpan(0, 4).SequenceEqual("VPC2"u8) || !CryptographicOperations.FixedTimeEquals(envelope.AsSpan(40,32),_driverCacheIdentity))
                    throw new RenderContractException("DRIVER_CACHE_IDENTITY");
                if (bytes != envelope.Length - 72 || !envelope.AsSpan(72, 32).SequenceEqual(_driverCacheHeader) ||
                    !CryptographicOperations.FixedTimeEquals(envelope.AsSpan(8, 32), SHA256.HashData(envelope.AsSpan(72))))
                    throw new RenderContractException("DRIVER_CACHE_DATA");
                payload = envelope.AsSpan(72).ToArray();
                _driverCacheLoadedDigest = envelope.AsSpan(8, 32).ToArray();
            }
            else if (Directory.EnumerateFiles(root,"*.vpc").Any()) _driverCacheDiagnostic = "DRIVER_CACHE_KEY_MISS: no cache matches this device, driver and package";
        }
        catch (Exception e) when (DriverCacheFailure(e))
        { _driverCacheRejected = true; _driverCacheDiagnostic = e is RenderContractException ? e.Message : "DRIVER_CACHE_READ"; payload = []; }
        fixed (byte* initial = payload)
        {
            var create = new PipelineCacheCreateInfo { SType = StructureType.PipelineCacheCreateInfo, InitialDataSize = (nuint)payload.Length, PInitialData = initial };
            Result result = _vk.CreatePipelineCache(_device, in create, null, out _driverPipelineCache);
            if (result != Result.Success && payload.Length > 0)
            {
                // Creation error outputs are undefined; only successful handles may be destroyed.
                _driverPipelineCache = default;
                _driverCacheRejected = true; _driverCacheDiagnostic = "DRIVER_CACHE_CREATE_RETRY: " + result;
                _driverCacheLoadedDigest = null;
                payload = []; create.InitialDataSize = 0; create.PInitialData = null;
                result = _vk.CreatePipelineCache(_device, in create, null, out _driverPipelineCache);
            }
            if (result != Result.Success)
            {
                _driverPipelineCache = default;
                _driverCacheDiagnostic = "DRIVER_CACHE_CREATE: " + result; return; // Ordinary pipeline creation remains available.
            }
            Created(); _driverCacheLoaded = payload.Length;
        }
    }
    private void SaveDriverPipelineCache()
    {
        if (_driverPipelineCache.Handle == 0 || _driverCachePath is null || _driverCacheHeader.Length != 32 || _driverCacheIdentity.Length != 32) return;
        string? temporary = null;
        try
        {
            nuint bytes = 0;
            byte[] envelope;
            lock (_driverPipelineCacheAccess)
            {
                if (_vk.GetPipelineCacheData(_device, _driverPipelineCache, &bytes, null) != Result.Success || bytes<32||bytes>(nuint)MaximumDriverCacheBytes)
                    throw new RenderContractException("DRIVER_CACHE_SIZE");
                envelope = new byte[checked((int)bytes + 72)];
                fixed (byte* destination = envelope)
                {
                    if (_vk.GetPipelineCacheData(_device, _driverPipelineCache, &bytes, destination + 72) != Result.Success || bytes != (nuint)(envelope.Length - 72))
                        throw new RenderContractException("DRIVER_CACHE_QUERY");
                }
            }
            if (!envelope.AsSpan(72, 32).SequenceEqual(_driverCacheHeader)) throw new RenderContractException("DRIVER_CACHE_HEADER");
            "VPC2"u8.CopyTo(envelope); BinaryPrimitives.WriteInt32LittleEndian(envelope.AsSpan(4), (int)bytes);
            _driverCacheIdentity.CopyTo(envelope.AsSpan(40,32));
            byte[] digest = SHA256.HashData(envelope.AsSpan(72));
            if (_driverCacheLoadedDigest is { } previous && CryptographicOperations.FixedTimeEquals(digest, previous)) return;
            digest.CopyTo(envelope.AsSpan(8, 32));
            string root = System.IO.Path.GetDirectoryName(_driverCachePath)!; DriverCachePath(root); DriverCachePath(_driverCachePath);
            string lockPath = System.IO.Path.Combine(root, "cache.lock"); DriverCachePath(lockPath);
            using var gate = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if(_driverCacheBudget is {} policy)
            {
                var entries=Directory.EnumerateFiles(root,"*.vpc").Take(policy.Entries+1).Select(p=>new FileInfo(p)).ToArray();
                if(entries.Length>policy.Entries)throw new RenderContractException("DRIVER_CACHE_CAPACITY");
                foreach(var entry in entries)DriverCachePath(entry.FullName);
                long retained=entries.Sum(f=>f.Length);int count=entries.Length;
                var existing=entries.SingleOrDefault(f=>f.FullName==_driverCachePath);
                bool Exceeds()=>count+(existing is null?1:0)>policy.Entries||checked(retained-(existing?.Length??0)+envelope.Length)>policy.RetainedBytes;
                foreach(var entry in entries.Where(f=>f.FullName!=_driverCachePath).OrderBy(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,StringComparer.Ordinal))
                {if(!Exceeds())break;long size=entry.Length;File.Delete(entry.FullName);retained-=size;count--;}
                if(Exceeds())throw new RenderContractException("DRIVER_CACHE_CAPACITY");
            }
            else if (!File.Exists(_driverCachePath) && Directory.EnumerateFiles(root, "*.vpc").Take(9).Count() >= 8)
                throw new RenderContractException("DRIVER_CACHE_CAPACITY");
            temporary = _driverCachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(envelope); stream.Flush(flushToDisk: true); }
            File.Move(temporary, _driverCachePath, overwrite: true); _driverCacheSaved = (long)bytes;
            _driverCacheLoadedDigest = digest;
        }
        catch (Exception e) when (DriverCacheFailure(e))
        { _driverCacheDiagnostic = e is RenderContractException ? e.Message : "DRIVER_CACHE_WRITE"; }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch (Exception e) when (DriverCacheFailure(e)) { _driverCacheDiagnostic = "DRIVER_CACHE_TEMP_CLEANUP"; }
        }
    }
    private void DestroyDriverPipelineCache()
    {
        if (_driverPipelineCache.Handle == 0) return;
        _vk.DestroyPipelineCache(_device, _driverPipelineCache, null); Destroyed(); _driverPipelineCache = default;
    }
}
