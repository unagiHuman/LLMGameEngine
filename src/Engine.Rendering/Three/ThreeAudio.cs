using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>THREE.AudioContext: the context that listeners share.</summary>
    public static class AudioContext
    {
        public static WebAudio.AudioContext getContext() => WebAudio.CurrentSession.Shared ??= new();
        public static void setContext(WebAudio.AudioContext value) => WebAudio.CurrentSession.Shared = value;
    }

    /// <summary>The ears of the scene: add it to the camera.</summary>
    public class AudioListener : Object3D
    {
        private readonly Vector3 at = new(), size = new(), forward = new();
        private readonly Quaternion turn = new();
        private WebAudio.AudioNode? filter;
        public AudioListener()
        {
            context = AudioContext.getContext();
            gain = context.createGain();
            gain.connect(context.destination);
            WebAudio.CurrentSession.Followers.Add(this);
        }
        public WebAudio.AudioContext context { get; }
        public WebAudio.GainNode gain { get; }
        public double timeDelta { get; private set; }
        public WebAudio.GainNode getInput() => gain;
        public AudioListener removeFilter()
        {
            if (filter is null) return this;
            gain.disconnect(filter); filter.disconnect(context.destination); gain.connect(context.destination);
            filter = null;
            return this;
        }
        public WebAudio.AudioNode? getFilter() => filter;
        public AudioListener setFilter(WebAudio.AudioNode value)
        {
            if (filter is not null) { gain.disconnect(filter); filter.disconnect(context.destination); }
            else gain.disconnect(context.destination);
            filter = value;
            gain.connect(filter); filter.connect(context.destination);
            return this;
        }
        public double getMasterVolume() => gain.gain.value;
        public AudioListener setMasterVolume(double value) { gain.gain.setTargetAtTime(value, context.currentTime, 0.01); return this; }

        internal void Follow(double delta)
        {
            if (context.state == "closed") return;
            timeDelta = delta;
            matrixWorld.decompose(at, turn, size);
            forward.set(0, 0, -1).applyQuaternion(turn);
            var l = context.listener;
            double end = context.currentTime + delta;
            l.positionX.linearRampToValueAtTime(at.x, end); l.positionY.linearRampToValueAtTime(at.y, end); l.positionZ.linearRampToValueAtTime(at.z, end);
            l.forwardX.linearRampToValueAtTime(forward.x, end); l.forwardY.linearRampToValueAtTime(forward.y, end); l.forwardZ.linearRampToValueAtTime(forward.z, end);
            l.upX.linearRampToValueAtTime(up.x, end); l.upY.linearRampToValueAtTime(up.y, end); l.upZ.linearRampToValueAtTime(up.z, end);
        }
    }

    /// <summary>A sound heard the same everywhere (music, wind).</summary>
    public class Audio : Object3D
    {
        private double startedAt, progress;
        private bool connected;
        public Audio(AudioListener listener)
        {
            this.listener = listener ?? throw new ArgumentNullException(nameof(listener));
            context = listener.context;
            gain = context.createGain();
            gain.connect(listener.getInput());
        }
        public AudioListener listener { get; }
        public WebAudio.AudioContext context { get; }
        public WebAudio.GainNode gain { get; }
        public bool autoplay { get; set; }
        public WebAudio.AudioBuffer? buffer { get; set; }
        public double detune { get; set; }
        public bool loop { get; set; }
        public double loopStart { get; set; }
        public double loopEnd { get; set; }
        public double offset { get; set; }
        public double? duration { get; set; }
        public double playbackRate { get; set; } = 1;
        public bool isPlaying { get; set; }
        public bool hasPlaybackControl { get; set; } = true;
        public WebAudio.AudioScheduledSourceNode? source { get; set; }
        public string sourceType { get; set; } = "empty";
        public List<WebAudio.AudioNode> filters { get; private set; } = [];

        public virtual WebAudio.AudioNode getOutput() => gain;
        public Audio setNodeSource(WebAudio.AudioScheduledSourceNode audioNode)
        {
            hasPlaybackControl = false; sourceType = "audioNode"; source = audioNode;
            return connect();
        }
        public Audio setBuffer(WebAudio.AudioBuffer audioBuffer)
        {
            buffer = audioBuffer; sourceType = "buffer";
            if (autoplay) play();
            return this;
        }
        private bool Controlled()
        {
            if (!hasPlaybackControl) Console.Error.WriteLine("THREE.Audio: this Audio has no playback control.");
            return hasPlaybackControl;
        }
        public Audio play(double delay = 0)
        {
            if (isPlaying) { Console.Error.WriteLine("THREE.Audio: Audio is already playing."); return this; }
            if (!Controlled()) return this;
            startedAt = context.currentTime + delay;
            var s = context.createBufferSource();
            s.buffer = buffer; s.loop = loop; s.loopStart = loopStart; s.loopEnd = loopEnd;
            s.onended = onEnded;
            s.start(startedAt, progress + offset, duration);
            isPlaying = true; source = s;
            setDetune(detune); setPlaybackRate(playbackRate);
            return connect();
        }
        public Audio pause()
        {
            if (!Controlled() || !isPlaying) return this;
            progress += Math.Max(context.currentTime - startedAt, 0) * playbackRate;
            if (loop) progress %= duration is { } d and not 0 ? d : buffer!.duration; // not past the end of a looped sound
            source!.stop(); source.onended = null;
            isPlaying = false;
            return this;
        }
        public Audio stop(double delay = 0)
        {
            if (!Controlled()) return this;
            progress = 0;
            if (source is not null) { source.stop(context.currentTime + delay); source.onended = null; }
            isPlaying = false;
            return this;
        }
        public virtual Audio connect()
        {
            Chain((a, b) => a.connect(b));
            connected = true;
            return this;
        }
        public virtual Audio disconnect()
        {
            if (!connected) return this;
            Chain((a, b) => a.disconnect(b));
            connected = false;
            return this;
        }
        private void Chain(Action<WebAudio.AudioNode, WebAudio.AudioNode> link)
        {
            WebAudio.AudioNode last = source ?? throw new RenderContractException("THREE_AUDIO_STATE", "THREE.Audio: play a buffer or set a source first.");
            foreach (var next in filters) { link(last, next); last = next; }
            link(last, getOutput());
        }
        public List<WebAudio.AudioNode> getFilters() => filters;
        public Audio setFilters(List<WebAudio.AudioNode>? value)
        {
            bool relink = connected;
            if (relink) disconnect();
            filters = value is null ? [] : [.. value];
            if (relink) connect();
            return this;
        }
        public WebAudio.AudioNode? getFilter() => filters.Count > 0 ? filters[0] : null;
        public Audio setFilter(WebAudio.AudioNode? filter) => setFilters(filter is null ? [] : [filter]);
        public double getDetune() => detune;
        public Audio setDetune(double value)
        {
            detune = value;
            if (isPlaying && source is WebAudio.AudioBufferSourceNode s) s.detune.setTargetAtTime(value, context.currentTime, 0.01);
            return this;
        }
        public double getPlaybackRate() => playbackRate;
        public Audio setPlaybackRate(double value)
        {
            if (!Controlled()) return this;
            playbackRate = value;
            if (isPlaying && source is WebAudio.AudioBufferSourceNode s) s.playbackRate.setTargetAtTime(value, context.currentTime, 0.01);
            return this;
        }
        public virtual void onEnded() { isPlaying = false; progress = 0; }
        public bool getLoop() => Controlled() && loop;
        public Audio setLoop(bool value)
        {
            if (!Controlled()) return this;
            loop = value;
            if (isPlaying && source is WebAudio.AudioBufferSourceNode s) s.loop = value;
            return this;
        }
        public Audio setLoopStart(double value) { loopStart = value; return this; }
        public Audio setLoopEnd(double value) { loopEnd = value; return this; }
        public double getVolume() => gain.gain.value;
        public Audio setVolume(double value) { gain.gain.setTargetAtTime(value, context.currentTime, 0.01); return this; }
    }

    /// <summary>A sound that comes from its place in the scene.</summary>
    public class PositionalAudio : Audio
    {
        private readonly Vector3 at = new(), size = new(), direction = new();
        private readonly Quaternion turn = new();
        public PositionalAudio(AudioListener listener) : base(listener)
        {
            panner = context.createPanner();
            panner.panningModel = "HRTF";
            panner.connect(gain);
            WebAudio.CurrentSession.Followers.Add(this);
        }
        public WebAudio.PannerNode panner { get; }
        public override WebAudio.AudioNode getOutput() => panner;
        public override Audio connect() { base.connect(); panner.connect(gain); return this; }
        public override Audio disconnect() { base.disconnect(); panner.disconnect(gain); return this; }
        public double getRefDistance() => panner.refDistance;
        public PositionalAudio setRefDistance(double value) { panner.refDistance = value; return this; }
        public double getRolloffFactor() => panner.rolloffFactor;
        public PositionalAudio setRolloffFactor(double value) { panner.rolloffFactor = value; return this; }
        public string getDistanceModel() => panner.distanceModel;
        public PositionalAudio setDistanceModel(string value) { panner.distanceModel = value; return this; }
        public double getMaxDistance() => panner.maxDistance;
        public PositionalAudio setMaxDistance(double value) { panner.maxDistance = value; return this; }
        public PositionalAudio setDirectionalCone(double coneInnerAngle, double coneOuterAngle, double coneOuterGain)
        {
            panner.coneInnerAngle = coneInnerAngle; panner.coneOuterAngle = coneOuterAngle; panner.coneOuterGain = coneOuterGain;
            return this;
        }

        internal void Follow()
        {
            if (hasPlaybackControl && !isPlaying || context.state == "closed") return;
            matrixWorld.decompose(at, turn, size);
            direction.set(0, 0, 1).applyQuaternion(turn);
            double end = context.currentTime + listener.timeDelta;
            panner.positionX.linearRampToValueAtTime(at.x, end); panner.positionY.linearRampToValueAtTime(at.y, end); panner.positionZ.linearRampToValueAtTime(at.z, end);
            panner.orientationX.linearRampToValueAtTime(direction.x, end); panner.orientationY.linearRampToValueAtTime(direction.y, end); panner.orientationZ.linearRampToValueAtTime(direction.z, end);
        }
    }

    public class AudioAnalyser
    {
        public AudioAnalyser(Audio audio, double fftSize = 2048)
        {
            analyser = audio.context.createAnalyser();
            analyser.fftSize = fftSize;
            data = new byte[(int)analyser.frequencyBinCount];
            audio.getOutput().connect(analyser);
        }
        public WebAudio.AnalyserNode analyser { get; }
        public byte[] data { get; }
        public byte[] getFrequencyData() { analyser.getByteFrequencyData(data); return data; }
        public double getAverageFrequency()
        {
            double sum = 0;
            foreach (byte b in getFrequencyData()) sum += b;
            return sum / data.Length;
        }
    }

    /// <summary>Reads a sound file under assets/. The author Cook puts the file in the product; call load inside Create().</summary>
    public class AudioLoader
    {
        internal static readonly string[] Extensions = [".wav", ".mp3", ".m4a", ".aac", ".ogg"];
        public void load(string url, Action<WebAudio.AudioBuffer> onLoad, Action? onProgress = null, Action<Exception>? onError = null)
        {
            WebAudio.AudioBuffer buffer;
            try
            {
                string path = ThreeAssetSnapshot.AssetPath(url, nameof(AudioLoader), Extensions);
                buffer = WebAudio.DecodeSound(LoadAddonAsset<ThreeSoundFile>(path).Bytes, AudioContext.getContext().sampleRate, path);
            }
            catch (RenderContractException error) when (onError is not null) { onError(error); return; }
            onLoad(buffer);
        }
    }
}
