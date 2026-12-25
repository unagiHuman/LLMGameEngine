#nullable disable
using Engine.Rendering.AudioGraph;

namespace Engine.Assets.WebAudio;

/// <summary>The playback of one &lt;audio&gt; or &lt;video&gt;. A thread of its own reads ahead: three pictures and half a second of sound. The page asks once
/// a frame (<see cref="Tick"/>) for the time and the picture that belongs to it; with sound, the time is what the audio thread has played.
/// In a fixed-step run Tick waits for the reader, so that a run gives the same pictures each time.</summary>
internal sealed class MediaPlayer(bool stepped) : IDisposable
{
    public readonly MediaTrack Track = new();
    private readonly bool stepped = stepped;
    private Session session;
    public static int Live;

    /// <summary>What <see cref="Tick"/> tells: stage 0 opening, 1 ready, 2 failed; the buffer of the picture shown (-1: none).</summary>
    public struct State { public int Stage, Width, Height, Buffer; public bool Video, Audio, Seeking, Ended, Waiting; public double Duration, Position, PictureTime; public long Pictures; }

    public void Load(string path, byte[] bytes, string mime) { Unload(); session = new Session(this, path, bytes, mime); }
    public void Unload() { session?.Stop(); session = null; Track.Playing = false; Track.Ring = null; }
    public string Error => session?.Error;
    public string Notice => session?.Notice;
    public byte[] Pixels(int buffer) => session.Buffers[buffer];
    public void Seek(double seconds) => session?.Seek(seconds);
    public void Play(bool on) => session?.Play(on);
    public State Tick(double milliseconds) => session?.Tick(milliseconds) ?? new State { Buffer = -1 };
    public void Dispose() => Unload();

    private sealed class Session
    {
        private const int Count = 5; // one shown, three ahead, one being made
        private readonly MediaPlayer owner; private readonly MediaTrack track; private readonly object gate = new();
        private readonly string path, mime; private byte[] bytes;
        public readonly byte[][] Buffers = new byte[Count][];
        private readonly Stack<int> free = new(); private readonly Queue<(int Buffer, double Time)> ahead = new();
        private State state = new() { Buffer = -1, Duration = double.PositiveInfinity };
        private bool stop, playing, videoDone, audioDone, heard; private int asked, done; private double target, last = double.NaN, lastPicture, soundEnd, step, lastSound = -1, still;
        private double wanted;
        public volatile string Error, Notice;

        // The reader's own.
        private MediaFile video, audio; private MediaRing ring; private float[] sound = []; private int soundAt, soundCount; private bool held, trim; private float[][] whole; private double wholeRate; private int wholeAt;

        public Session(MediaPlayer owner, string path, byte[] bytes, string mime)
        {
            this.owner = owner; track = owner.Track; this.path = path; this.bytes = bytes; this.mime = mime;
            new Thread(Run, 512 * 1024) { IsBackground = true, Name = "Engine.Js media" }.Start();
        }

        public void Stop() { lock (gate) { stop = true; Monitor.PulseAll(gate); } }
        public void Play(bool on) { lock (gate) { playing = on; Sound(); Monitor.PulseAll(gate); } }
        public void Seek(double seconds)
        {
            lock (gate)
            {
                target = Math.Max(0, double.IsFinite(state.Duration) ? Math.Min(seconds, state.Duration) : seconds); asked++; state.Seeking = true; state.Ended = false; state.Position = target; Volatile.Write(ref wanted, 0);
                Sound(); Monitor.PulseAll(gate);
            }
        }
        private void Sound() => track.Playing = playing && !stop && state.Stage == 1 && !state.Seeking && !state.Ended;

        public State Tick(double now)
        {
            lock (gate)
            {
                double dt = double.IsNaN(last) ? 0 : Math.Max(0, now - last) / 1000; last = now;
                if (owner.stepped) while (state.Stage == 0 || state.Stage == 1 && asked != done) if (!Monitor.Wait(gate, 10000)) break;
                if (state.Stage != 1 || state.Seeking) return state;
                state.Waiting = false;
                if (playing && !state.Ended)
                {
                    double at = state.Position, next = at + Math.Min(dt, 0.25) * track.Rate; var r = track.Ring;
                    if (r != null && heard && track.Reader != null)
                    {
                        // The sound's place moves in steps of the device's; the time goes on evenly beside it.
                        double a = r.Time; state.Waiting = !r.Ended && r.Ahead < 8;
                        if (a != lastSound) { lastSound = a; still = 0; } else still += dt;
                        next = owner.stepped ? a : still > 0.1 ? at : Math.Abs(a - next) > 0.08 ? a : next + (a - next) * 0.1;
                        if (next < at && at - next < 0.08) next = at;
                    }
                    else if (state.Video && !videoDone && ahead.Count == 0 && !owner.stepped) { next = at; state.Waiting = true; }
                    bool all = (!state.Video || videoDone) && (!state.Audio || audioDone);
                    // Some files say too short a time (made in pieces), some none: what has been read tells.
                    if (all) { double end = Math.Max(state.Video ? lastPicture + step : 0, state.Audio ? soundEnd : 0); if (!double.IsFinite(state.Duration) || end > state.Duration + 0.1) state.Duration = end; }
                    else if (next > state.Duration) state.Duration = next;
                    if (all && next >= state.Duration) { next = state.Duration; state.Ended = true; Sound(); }
                    state.Position = next; Volatile.Write(ref wanted, next); if (r != null && track.Reader == null) r.MoveTo(next);
                }
                Show();
                if (owner.stepped)
                {
                    while (state.Video && !videoDone && ahead.Count == 0) { if (!Monitor.Wait(gate, 10000)) break; Show(); }
                    while (state.Audio && !audioDone && track.Ring is { } q && q.Ahead < q.SampleRate * 0.1 * track.Rate) if (!Monitor.Wait(gate, 10000)) break;
                }
                return state;
            }
        }

        private void Show()
        {
            bool taken = false;
            while (ahead.Count > 0 && ahead.Peek().Time <= state.Position + 1e-4) { Present(ahead.Dequeue()); taken = true; }
            if (taken) Monitor.PulseAll(gate);
        }
        private void Present((int Buffer, double Time) f) { if (state.Buffer >= 0) free.Push(state.Buffer); state.Buffer = f.Buffer; state.PictureTime = f.Time; state.Pictures++; }

        // ---------- the reader's thread ----------
        private void Run()
        {
            Interlocked.Increment(ref Live); int init = -1; bool entered = false;
            try
            {
                if (!OperatingSystem.IsWindows()) throw new MediaException("JS_MEDIA_UNSUPPORTED: <video> and <audio> play on Windows only so far");
                init = MediaFile.Enter(); entered = true; Open();
                while (true)
                {
                    int goal; double to;
                    lock (gate) { if (stop) return; goal = asked; to = target; }
                    if (goal != done) { Find(to); lock (gate) { done = goal; if (asked == done) { state.Seeking = false; Sound(); } Monitor.PulseAll(gate); } continue; }
                    bool more = false;
                    if (ring != null && !audioDone && ring.Ahead < ring.SampleRate * 0.5 * Math.Max(1, track.Rate)) { Feed(); more = true; }
                    if (video != null && !videoDone && Buffer(out int b)) { Picture(b); more = true; }
                    lock (gate)
                    {
                        if (more) Monitor.PulseAll(gate);
                        else if (!stop && asked == done) { if (playing && ring != null && !audioDone) Monitor.Wait(gate, 20); else if (video == null || videoDone || ahead.Count >= 3 || free.Count == 0) Monitor.Wait(gate); }
                    }
                }
            }
            catch (Exception e) when (e is MediaException or AudioDecodeException or DllNotFoundException or EntryPointNotFoundException)
            {
                lock (gate) { Error = e.Message; state.Stage = 2; state.Seeking = false; track.Playing = false; Monitor.PulseAll(gate); }
            }
            finally { video?.Dispose(); audio?.Dispose(); if (entered) MediaFile.Leave(init); Interlocked.Decrement(ref Live); }
        }

        private void Open()
        {
            bool ogg = false; string missing = null;
            if (bytes != null) ogg = bytes.AsSpan().StartsWith("OggS"u8);
            else { using var f = File.OpenRead(path); Span<byte> head = stackalloc byte[4]; ogg = f.ReadAtLeast(head, 4, false) == 4 && head.SequenceEqual("OggS"u8); }
            if (ogg) { (whole, wholeRate) = OggVorbis.Decode(bytes ?? File.ReadAllBytes(path)); }
            else
            {
                MediaException pictures = null;
                try { video = MediaFile.Open(path, bytes, mime, true); } catch (MediaException e) { pictures = e; }
                try { audio = MediaFile.Open(path, bytes, mime, false); } catch (MediaException e) { missing = e.Message; }
                if (video == null && audio == null) throw pictures ?? new MediaException(missing ?? "no pictures and no sound in the file");
                if (pictures != null) Notice = "the pictures are left out: " + pictures.Message; else if (missing != null) Notice = "the sound is left out: " + missing;
            }
            bytes = null;
            if (video != null) for (int k = 0; k < Count; k++) { Buffers[k] = new byte[video.Width * video.Height * 4]; free.Push(k); }
            Find(0);
            lock (gate)
            {
                state.Video = video != null; state.Audio = audio != null || whole != null; heard = state.Audio; state.Width = video?.Width ?? 0; state.Height = video?.Height ?? 0;
                state.Duration = whole != null ? whole[0].Length / wholeRate : Math.Min(video?.Duration ?? double.PositiveInfinity, audio?.Duration ?? double.PositiveInfinity);
                state.Stage = 1; Sound(); Monitor.PulseAll(gate);
            }
        }

        private bool Buffer(out int b) { lock (gate) return ahead.Count >= 3 || free.Count == 0 ? (b = -1) >= 0 : (b = free.Pop()) >= 0; }

        // The picture at the time, and the sound from there on.
        private void Find(double to)
        {
            lock (gate) { while (ahead.Count > 0) free.Push(ahead.Dequeue().Buffer); videoDone = audioDone = false; }
            if (video != null)
            {
                video.Seek(to); held = false; (nint Sample, double Time) best = default;
                while (video.Next())
                {
                    if (best.Sample != 0 && video.Time > to + 1e-4) { held = true; break; }
                    MediaFile.Free(best); best = video.Take(); if (best.Time > to + 1e-4) break;
                }
                if (best.Sample == 0) { if (state.Stage == 0) throw new MediaException("no picture in the file"); lock (gate) videoDone = true; }
                else
                {
                    var after = held ? video.Take() : default; video.Hold(best); int b; lock (gate) b = free.Pop();
                    video.Picture(Buffers[b]); lock (gate) { Present((b, best.Time)); lastPicture = best.Time; }
                    if (held) video.Hold(after);
                }
            }
            if (audio == null && whole == null) return;
            soundCount = soundAt = 0; trim = true; double rate = whole != null ? wholeRate : audio.SampleRate; int channels = Math.Min(2, whole?.Length ?? audio.Channels);
            ring = new MediaRing(to, rate, channels, (int)(rate * 4)); if (whole != null) wholeAt = (int)(to * rate); else audio.Seek(to);
            while (!audioDone && ring.Ahead < rate * 0.1) Feed();
            track.Ring = ring;
        }

        private void Picture(int b)
        {
            while (true)
            {
                if (!held && !video.Next()) { lock (gate) { free.Push(b); videoDone = true; } return; }
                held = false;
                if (video.Time < Volatile.Read(ref wanted) - 0.1 && !owner.stepped) continue; // too late to be seen
                double time = video.Time; video.Picture(Buffers[b]);
                lock (gate) { step = Math.Max(0, time - lastPicture); lastPicture = time; ahead.Enqueue((b, time)); }
                return;
            }
        }

        private void Feed()
        {
            if (whole != null)
            {
                int n = Math.Min(Math.Min(4096, ring.Room), whole[0].Length - wholeAt), c = ring.Channels;
                if (n <= 0) { if (wholeAt >= whole[0].Length) SoundDone(); return; }
                if (sound.Length < n * c) sound = new float[4096 * c];
                for (int i = 0; i < n; i++) for (int k = 0; k < c; k++) sound[i * c + k] = whole[k][wholeAt + i];
                ring.Write(sound.AsSpan(0, n * c)); wholeAt += n; return;
            }
            int channels = ring.Channels;
            if (soundAt == soundCount)
            {
                if (!audio.Next()) { SoundDone(); return; }
                int n = audio.Sound(ref sound), from = audio.Channels; soundAt = 0;
                if (from > 2) { for (int i = 0, k = 0; i + from <= n; i += from, k += 2) { float side = from >= 6 ? 0.7071f : 0, mid = from >= 3 ? 0.7071f * sound[i + 2] : 0; (sound[k], sound[k + 1]) = (sound[i] + mid + (from >= 6 ? side * sound[i + 4] : 0), sound[i + 1] + mid + (from >= 6 ? side * sound[i + 5] : 0)); } n = n / from * 2; }
                soundCount = n;
                if (trim)
                {
                    long skip = (long)Math.Round((ring.Start - audio.Time) * ring.SampleRate);
                    if (skip > 0) { soundAt = (int)Math.Min(n, skip * channels); if (soundAt == n) return; }
                    else if (skip < 0) { var none = new float[(int)Math.Min(-skip, ring.Capacity / 2) * channels]; ring.Write(none); }
                    trim = false;
                }
            }
            int put = Math.Min(soundCount - soundAt, ring.Room * channels); if (put > 0) { ring.Write(sound.AsSpan(soundAt, put)); soundAt += put; }
        }
        private void SoundDone() { ring.Ended = true; lock (gate) { audioDone = true; soundEnd = ring.Start + ring.Written / ring.SampleRate; } }
    }
}
