using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owner-thread, silent playback of a local video through Windows Media Foundation.</summary>
/// <remarks>Supply elapsed game time to <see cref="Advance"/>. Decode and seek are synchronous.</remarks>
public sealed unsafe class MediaFoundationVideo : IDisposable
{
    private readonly int _owner = Environment.CurrentManagedThreadId;
    private readonly byte[] _rgba;
    private MediaFoundationInterop.FrameLayout _layout;
    private nint _reader, _nextSample;
    private long _nextTimestamp;
    private bool _comInitialized, _started, _ended, _failed, _disposed, _loop;

    public int Width { get; }
    public int Height { get; }
    public TimeSpan Duration { get; }
    public TimeSpan Position { get; private set; }
    public TimeSpan FrameTimestamp { get; private set; }
    public long FrameRevision { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool Loop { get { CheckOwner(); return _loop; } set { CheckOwner(); _loop = value; } }

    /// <summary>Top row first, tightly packed sRGB RGBA8 with alpha 255. Borrow until the next playback operation.</summary>
    public ReadOnlySpan<byte> Pixels { get { CheckOwner(); return _rgba; } }

    /// <summary>Open a seekable video and decode its first frame. The size uses the Texture2DAsset budget.</summary>
    public MediaFoundationVideo(string path, RenderBudgetPolicy? deviceBudget = null)
    {
        if (!OperatingSystem.IsWindows()) throw new RenderContractException("VIDEO_WINDOWS_REQUIRED");
        var filename = Path.GetFullPath(path);
        if (!File.Exists(filename)) throw new RenderContractException("VIDEO_FILE", filename);
        try
        {
            int com = MediaFoundationInterop.CoInitializeEx(0, 0);
            // An existing STA already has COM initialized by its owner.
            if (com != unchecked((int)0x80010106)) MediaFoundationInterop.Check(com, "CoInitializeEx");
            _comInitialized = com >= 0;
            MediaFoundationInterop.Check(MediaFoundationInterop.MFStartup(0x00020070, 0), "MFStartup");
            _started = true;
            _reader = MediaFoundationInterop.OpenRgb32(filename);
            if (!ReadNext()) throw new RenderContractException("VIDEO_FRAME_MISSING");
            _layout = MediaFoundationInterop.GetFrameLayout(_reader);
            Width = _layout.Width;
            Height = _layout.Height;
            long bytes = RenderSceneBudget.TextureBytes(Width, Height, 1, 4, false, deviceBudget, 1024);
            deviceBudget?.ValidateInput(bytes);
            _rgba = new byte[checked((int)bytes)];
            Duration = TimeSpan.FromTicks(MediaFoundationInterop.GetDuration(_reader));
            ReadThrough(0, firstAfterSeek: true);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            Dispose();
            throw new RenderContractException("VIDEO_MEDIA_FOUNDATION_UNAVAILABLE", error.Message);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Play()
    {
        CheckOwner();
        if (Position == Duration) Seek(TimeSpan.Zero);
        IsPlaying = true;
    }

    public void Pause() { CheckOwner(); IsPlaying = false; }

    public void Stop()
    {
        CheckOwner();
        Seek(TimeSpan.Zero);
        IsPlaying = false;
    }

    /// <summary>Seek to a presentation time. The returned frame is the last sample at or before the time when available.</summary>
    public void Seek(TimeSpan position)
    {
        CheckOwner();
        if (position < TimeSpan.Zero || position > Duration) throw new RenderContractException("VIDEO_SEEK_RANGE");
        long target = Math.Min(position.Ticks, Duration.Ticks - 1);
        MediaFoundationInterop.Seek(_reader, target);
        ReleaseNext();
        _ended = false;
        ReadThrough(target, firstAfterSeek: true);
        Position = position;
    }

    /// <summary>Advance the game-owned clock and report whether there is a new frame to upload.</summary>
    public bool Advance(TimeSpan elapsed)
    {
        CheckOwner();
        if (elapsed < TimeSpan.Zero) throw new RenderContractException("VIDEO_ELAPSED_RANGE");
        if (!IsPlaying || elapsed == TimeSpan.Zero) return false;
        long revision = FrameRevision;
        Int128 requested = (Int128)Position.Ticks + elapsed.Ticks;
        if (requested >= Duration.Ticks && Loop)
            Seek(TimeSpan.FromTicks((long)(requested % Duration.Ticks)));
        else
        {
            long position = (long)Int128.Min(requested, Duration.Ticks);
            ReadThrough(Math.Min(position, Duration.Ticks - 1), firstAfterSeek: false);
            Position = TimeSpan.FromTicks(position);
            if (Position == Duration) IsPlaying = false;
        }
        return FrameRevision != revision;
    }

    private void ReadThrough(long target, bool firstAfterSeek)
    {
        nint selected = 0;
        long timestamp = 0;
        MediaFoundationInterop.FrameLayout selectedLayout = default;
        try
        {
            while (ReadNext())
            {
                if (_nextTimestamp > target && (!firstAfterSeek || selected != 0)) break;
                MediaFoundationInterop.Release(selected);
                selected = _nextSample;
                timestamp = _nextTimestamp;
                selectedLayout = _layout;
                _nextSample = 0;
                if (timestamp > target) break;
            }
            if (selected != 0)
            {
                MediaFoundationInterop.CopyPixels(selected, selectedLayout, _rgba);
                FrameTimestamp = TimeSpan.FromTicks(timestamp);
                FrameRevision++;
            }
            else if (firstAfterSeek) throw new RenderContractException("VIDEO_FRAME_MISSING");
        }
        catch
        {
            _failed = true;
            IsPlaying = false;
            throw;
        }
        finally { MediaFoundationInterop.Release(selected); }
    }

    private bool ReadNext()
    {
        if (_nextSample != 0) return true;
        for (int empty = 0; !_ended && empty < 256; empty++)
        {
            uint flags = MediaFoundationInterop.ReadSample(_reader, out _nextTimestamp, out _nextSample);
            if ((flags & 1) != 0) throw new RenderContractException("VIDEO_READ_SAMPLE");
            if ((flags & 0x20) != 0 && Width != 0)
            {
                var layout = MediaFoundationInterop.GetFrameLayout(_reader);
                if (layout.Width != Width || layout.Height != Height)
                    throw new RenderContractException("VIDEO_FORMAT_CHANGED",
                        $"Expected {Width}x{Height}, decoder supplied {layout.Width}x{layout.Height}.");
                _layout = layout;
            }
            _ended = (flags & 2) != 0;
            if (_nextSample != 0) return true;
        }
        if (_ended) return false;
        throw new RenderContractException("VIDEO_NO_SAMPLE_PROGRESS");
    }

    private void ReleaseNext()
    {
        MediaFoundationInterop.Release(_nextSample);
        _nextSample = 0;
    }

    private void CheckOwner()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_owner != Environment.CurrentManagedThreadId) throw new RenderContractException("VIDEO_OWNER_THREAD");
        if (_failed) throw new RenderContractException("VIDEO_REOPEN_REQUIRED");
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_owner != Environment.CurrentManagedThreadId) throw new RenderContractException("VIDEO_OWNER_THREAD");
        _disposed = true;
        IsPlaying = false;
        ReleaseNext();
        MediaFoundationInterop.Release(_reader);
        _reader = 0;
        if (_started) MediaFoundationInterop.MFShutdown();
        if (_comInitialized) MediaFoundationInterop.CoUninitialize();
    }
}
