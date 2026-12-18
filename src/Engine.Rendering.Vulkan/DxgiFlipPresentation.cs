using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>J7 F2: a DXGI flip-model swapchain on a D3D11 device of the renderer's adapter (same LUID). The renderer's
/// three output slots are D3D11 shared textures (NT handles) imported into Vulkan. A frame is shown by copying its slot
/// into the back buffer on the D3D11 context and presenting it (Immediate: DXGI_PRESENT_ALLOW_TEARING). COM is called
/// through its vtables (no package; NativeAOT compatible). Owner thread only.</summary>
internal sealed unsafe partial class DxgiFlipSwapchain : IDisposable
{
    private const int DXGI_FORMAT_R8G8B8A8_UNORM = 28;
    private const uint DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING = 0x800, DXGI_PRESENT_ALLOW_TEARING = 0x200;
    private const int DXGI_STATUS_OCCLUDED = 0x087A0001;
    private static readonly Guid IidFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    private static readonly Guid IidFactory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    private static readonly Guid IidFactory5 = new("7632e1f5-ee65-4dca-87fd-84cd75f8838d");
    private static readonly Guid IidAdapter = new("2411e7e1-12ac-4ccf-bd14-9798e8534dc0");
    private static readonly Guid IidResource1 = new("30961379-4609-4a41-998e-54fe567ee0c1");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid IidSwapChainMedia = new("dd95b90b-f05f-4f6a-bd65-25bfb264bd84");
    private const int DXGI_ERROR_FRAME_STATISTICS_DISJOINT = unchecked((int)0x887A000B);

    [StructLayout(LayoutKind.Sequential)] private struct SwapChainDesc1 { public uint Width, Height; public int Format; public int Stereo; public uint SampleCount, SampleQuality, BufferUsage, BufferCount; public int Scaling, SwapEffect, AlphaMode; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Texture2DDesc { public uint Width, Height, MipLevels, ArraySize; public int Format; public uint SampleCount, SampleQuality; public int Usage; public uint BindFlags, CpuAccessFlags, MiscFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct QueryDesc { public int Query; public uint MiscFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct FrameStatisticsMedia { public uint PresentCount, PresentRefreshCount, SyncRefreshCount; public long SyncQpcTime, SyncGpuTime; public int CompositionMode; public uint ApprovedPresentDuration; }

    [LibraryImport("dxgi.dll")] private static partial int CreateDXGIFactory2(uint flags, Guid* riid, nint* factory);
    [LibraryImport("d3d11.dll")] private static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, int* levels, uint count, uint sdk, nint* device, int* level, nint* context);

    private nint _factory, _adapter, _device, _context, _swapchain, _backBuffer, _media;
    // Presentation mode of each present the statistics reported (IDXGISwapChainMedia::GetFrameStatisticsMedia):
    // [0] composed by DWM, [1] hardware overlay, [2] independent flip (none), [3] composition failure; plus disjoint
    // samples (no statistics yet or the swapchain changed) and failed calls. Diagnostics only.
    private readonly long[] _modes = new long[4];
    private long _mediaDisjoint, _mediaFailed;
    private uint _lastStatisticsPresent, _firstSyncRefresh, _lastSyncRefresh, _firstStatisticsPresent;
    private readonly nint[] _textures = new nint[3], _queries = new nint[3];
    private readonly bool[] _copyPending = new bool[3];
    private bool _disposed;
    internal bool TearingSupported { get; }
    internal uint Width { get; private set; }
    internal uint Height { get; private set; }
    private uint _swapchainFlags;
    internal long Presents { get; private set; }
    internal long Occluded { get; private set; }
    internal long Created { get; private set; }
    internal long Released { get; private set; }

    private static uint ComRelease(nint obj) => obj == 0 ? 0u : ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)obj)[2])(obj);
    private static nint QueryInterface(nint obj, Guid iid, string what)
    {
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)obj)[0])(obj, &iid, &result);
        Hr(hr, what);
        return result;
    }
    private static void Hr(int hr, string what)
    {
        if (hr < 0) throw new RenderContractException("GPU_PRESENT_DXGI_CALL", $"{what} failed: HRESULT 0x{hr:X8}.");
    }

    // luid: the Vulkan device's LUID (VkPhysicalDeviceIDProperties.deviceLUID).
    internal DxgiFlipSwapchain(nint hwnd, long luid, uint width, uint height, bool requireTearing)
    {
        if (!OperatingSystem.IsWindows()) throw new RenderContractException("GPU_PRESENT_DXGI_UNSUPPORTED", "DXGI presentation is available on Windows only.");
        Width = width; Height = height;
        try
        {
            nint factory2 = 0; var iid = IidFactory2;
            Hr(CreateDXGIFactory2(0, &iid, &factory2), "CreateDXGIFactory2"); _factory = factory2; Created++;
            nint factory4 = QueryInterface(_factory, IidFactory4, "IDXGIFactory4");
            try
            {
                // IDXGIFactory4::EnumAdapterByLuid (26)
                nint adapter = 0; var adapterIid = IidAdapter;
                int hr = ((delegate* unmanaged[Stdcall]<nint, long, Guid*, nint*, int>)(*(nint**)factory4)[26])(factory4, luid, &adapterIid, &adapter);
                if (hr < 0) throw new RenderContractException("GPU_PRESENT_DXGI_ADAPTER", $"No DXGI adapter has the Vulkan device's LUID {luid:X16} (HRESULT 0x{hr:X8}).");
                _adapter = adapter; Created++;
            }
            finally { ComRelease(factory4); }
            bool tearing = false;
            try
            {
                nint factory5 = QueryInterface(_factory, IidFactory5, "IDXGIFactory5");
                try
                {
                    int allow = 0;  // IDXGIFactory5::CheckFeatureSupport (28), DXGI_FEATURE_PRESENT_ALLOW_TEARING = 0
                    int hr = ((delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)(*(nint**)factory5)[28])(factory5, 0, &allow, 4);
                    tearing = hr >= 0 && allow != 0;
                }
                finally { ComRelease(factory5); }
            }
            catch (RenderContractException) { tearing = false; }
            TearingSupported = tearing;
            if (requireTearing && !tearing)
                throw new RenderContractException("GPU_PRESENT_DXGI_TEARING_UNSUPPORTED", "Immediate needs DXGI_FEATURE_PRESENT_ALLOW_TEARING, which this system does not report. Use Fifo or Mailbox.");
            int* levels = stackalloc int[2] { 0xb100, 0xb000 };
            nint device = 0, context = 0; int level = 0;
            Hr(D3D11CreateDevice(_adapter, 0, 0, 0, levels, 2, 7, &device, &level, &context), "D3D11CreateDevice");
            _device = device; _context = context; Created += 2;
            var desc = new SwapChainDesc1
            {
                Width = width, Height = height, Format = DXGI_FORMAT_R8G8B8A8_UNORM, SampleCount = 1, BufferUsage = 0x20, BufferCount = 3,
                Scaling = 0 /* STRETCH */, SwapEffect = 4 /* FLIP_DISCARD */, AlphaMode = 3 /* IGNORE */, Flags = tearing ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0
            };
            nint swapchain = 0; // IDXGIFactory2::CreateSwapChainForHwnd (15)
            Hr(((delegate* unmanaged[Stdcall]<nint, nint, nint, SwapChainDesc1*, void*, nint, nint*, int>)(*(nint**)_factory)[15])(_factory, _device, hwnd, &desc, null, 0, &swapchain), "CreateSwapChainForHwnd");
            _swapchain = swapchain; Created++; _swapchainFlags = desc.Flags;
            try { _media = QueryInterface(_swapchain, IidSwapChainMedia, "IDXGISwapChainMedia"); } // not counted in Created/Released (diagnostics only)
            catch (RenderContractException) { _media = 0; } // diagnostics only: absent on old systems
            // IDXGIFactory::MakeWindowAssociation (8): DXGI_MWA_NO_ALT_ENTER
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)(*(nint**)_factory)[8])(_factory, hwnd, 2);
            CreateTargets(width, height);
        }
        catch { Dispose(); throw; }
    }

    // The back buffer reference and the three shared slot textures (with their copy queries).
    private void CreateTargets(uint width, uint height)
    {
            nint back = 0; var texIid = IidTexture2D; // IDXGISwapChain::GetBuffer (9)
            Hr(((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)(*(nint**)_swapchain)[9])(_swapchain, 0, &texIid, &back), "GetBuffer");
            _backBuffer = back; Created++;
            for (int i = 0; i < 3; i++)
            {
                var texture = new Texture2DDesc
                {
                    Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT_R8G8B8A8_UNORM, SampleCount = 1,
                    BindFlags = 0x8 | 0x20 /* SHADER_RESOURCE | RENDER_TARGET */, MiscFlags = 0x2 | 0x800 /* SHARED | SHARED_NTHANDLE */
                };
                nint created = 0; // ID3D11Device::CreateTexture2D (5)
                Hr(((delegate* unmanaged[Stdcall]<nint, Texture2DDesc*, void*, nint*, int>)(*(nint**)_device)[5])(_device, &texture, null, &created), "CreateTexture2D");
                _textures[i] = created; Created++;
                var query = new QueryDesc { Query = 0 /* EVENT */ };
                nint q = 0; // ID3D11Device::CreateQuery (24)
                Hr(((delegate* unmanaged[Stdcall]<nint, QueryDesc*, nint*, int>)(*(nint**)_device)[24])(_device, &query, &q), "CreateQuery");
                _queries[i] = q; Created++;
            }
    }
    private void ReleaseTargets()
    {
        for (int i = 0; i < 3; i++)
        {
            if (_queries[i] != 0) { ComRelease(_queries[i]); _queries[i] = 0; Released++; }
            if (_textures[i] != 0) { ComRelease(_textures[i]); _textures[i] = 0; Released++; }
            _copyPending[i] = false;
        }
        if (_backBuffer != 0) { ComRelease(_backBuffer); _backBuffer = 0; Released++; }
    }

    /// <summary>J7 step 3: new buffer size (IDXGISwapChain::ResizeBuffers) and new shared slot textures. The caller has
    /// released the Vulkan imports of the old textures.</summary>
    internal void Resize(uint width, uint height)
    {
        Drain();
        ReleaseTargets();
        ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)_context)[110])(_context); // ClearState
        ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)_context)[111])(_context); // Flush
        // IDXGISwapChain::ResizeBuffers (13)
        Hr(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, int, uint, int>)(*(nint**)_swapchain)[13])(_swapchain, 3, width, height, DXGI_FORMAT_R8G8B8A8_UNORM, _swapchainFlags), "ResizeBuffers");
        Width = width; Height = height;
        CreateTargets(width, height);
    }

    /// <summary>A new NT handle to slot texture <paramref name="index"/> (the caller closes it after the Vulkan import).</summary>
    internal nint CreateSharedHandle(int index)
    {
        nint resource = QueryInterface(_textures[index], IidResource1, "IDXGIResource1");
        try
        {
            nint handle = 0; // IDXGIResource1::CreateSharedHandle (13): DXGI_SHARED_RESOURCE_READ | WRITE
            Hr(((delegate* unmanaged[Stdcall]<nint, void*, uint, char*, nint*, int>)(*(nint**)resource)[13])(resource, null, 0x80000001u, null, &handle), "CreateSharedHandle");
            return handle;
        }
        finally { ComRelease(resource); }
    }

    /// <summary>True when the D3D11 copy of <paramref name="index"/>'s last presentation has finished (wait: block until it has).</summary>
    internal bool CopyFinished(int index, bool wait)
    {
        if (!_copyPending[index]) return true;
        var getData = (delegate* unmanaged[Stdcall]<nint, nint, void*, uint, uint, int>)(*(nint**)_context)[29];
        for (int spin = 0; ; spin++)
        {
            int hr = getData(_context, _queries[index], null, 0, 0);
            if (hr == 0) { _copyPending[index] = false; return true; }
            Hr(hr, "ID3D11DeviceContext::GetData");
            if (!wait) return false;
            if (spin == 0) ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)_context)[111])(_context); // Flush
            else Thread.SpinWait(64);
        }
    }

    /// <summary>Copy slot <paramref name="index"/> (finished on the GPU) into the back buffer and present it.</summary>
    internal void Present(int index, RenderPresentMode mode)
    {
        if (mode == RenderPresentMode.Immediate && !TearingSupported)
            throw new RenderContractException("GPU_PRESENT_DXGI_TEARING_UNSUPPORTED", "Immediate needs DXGI_FEATURE_PRESENT_ALLOW_TEARING.");
        // ID3D11DeviceContext::CopyResource (47), End (28)
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)(*(nint**)_context)[47])(_context, _backBuffer, _textures[index]);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)(*(nint**)_context)[28])(_context, _queries[index]);
        _copyPending[index] = true;
        uint sync = mode == RenderPresentMode.Fifo ? 1u : 0u, flags = mode == RenderPresentMode.Immediate ? DXGI_PRESENT_ALLOW_TEARING : 0u;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)(*(nint**)_swapchain)[8])(_swapchain, sync, flags); // IDXGISwapChain::Present (8)
        if (hr == DXGI_STATUS_OCCLUDED) { Occluded++; return; }
        Hr(hr, "IDXGISwapChain::Present");
        Presents++;
        SampleMedia();
    }

    private void SampleMedia()
    {
        if (_media == 0) return;
        FrameStatisticsMedia stats; // IDXGISwapChainMedia::GetFrameStatisticsMedia (3)
        int hr = ((delegate* unmanaged[Stdcall]<nint, FrameStatisticsMedia*, int>)(*(nint**)_media)[3])(_media, &stats);
        if (hr == DXGI_ERROR_FRAME_STATISTICS_DISJOINT) { _mediaDisjoint++; return; }
        if (hr < 0) { _mediaFailed++; return; }
        if (stats.PresentCount == _lastStatisticsPresent) return; // the same present seen again
        if (_firstStatisticsPresent == 0) { _firstStatisticsPresent = stats.PresentCount; _firstSyncRefresh = stats.SyncRefreshCount; }
        _lastStatisticsPresent = stats.PresentCount; _lastSyncRefresh = stats.SyncRefreshCount;
        if ((uint)stats.CompositionMode < 4) _modes[stats.CompositionMode]++;
    }

    /// <summary>Diagnostics: the presentation mode counts so far and the refreshes per present between the first and
    /// last statistics (1.0 = every present shown on its own vblank at FIFO).</summary>
    internal DxgiPresentationStatistics Statistics()
    {
        uint presents = _lastStatisticsPresent - _firstStatisticsPresent, refreshes = _lastSyncRefresh - _firstSyncRefresh;
        return new(_media != 0, _modes[0], _modes[1], _modes[2], _modes[3], _mediaDisjoint, _mediaFailed, Occluded,
            presents > 0 ? Math.Round((double)refreshes / presents, 3) : 0);
    }

    /// <summary>Waits for every outstanding D3D11 copy.</summary>
    internal void Drain() { for (int i = 0; i < 3; i++) CopyFinished(i, true); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_context != 0) { try { Drain(); } catch (RenderContractException) { } ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)_context)[110])(_context); } // ClearState
        ReleaseTargets();
        if (_media != 0) { ComRelease(_media); _media = 0; }
        if (_swapchain != 0) { ComRelease(_swapchain); Released++; }
        if (_context != 0) { ComRelease(_context); Released++; }
        if (_device != 0) { ComRelease(_device); Released++; }
        if (_adapter != 0) { ComRelease(_adapter); Released++; }
        if (_factory != 0) { ComRelease(_factory); Released++; }
    }
}

/// <summary>Diagnostics of a DXGI flip presenter (WindowPresentPath.DxgiFlip): how many of the presents the frame
/// statistics saw were composed by DWM, shown through a hardware overlay or by independent flip (no composition), or
/// failed composition; disjoint and failed statistics calls; occluded presents; and the refreshes per present over the
/// span (1.0 at FIFO when every present is shown on its own vblank). Available is false when the system has no
/// IDXGISwapChainMedia.</summary>
public sealed record DxgiPresentationStatistics(bool Available, long Composed, long Overlay, long IndependentFlip,
    long CompositionFailure, long Disjoint, long Failed, long Occluded, double RefreshesPerPresent);
