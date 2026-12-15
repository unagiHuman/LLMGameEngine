using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public enum TextureType { UnsignedByte = 1009, UnsignedInt = 1014, Float = 1015, HalfFloat = 1016 }
    public enum Filter { Nearest = 1003, NearestMipmapNearest = 1004, NearestMipmapLinear = 1005,
        Linear = 1006, LinearMipmapNearest = 1007, LinearMipmapLinear = 1008 }
    public enum Wrapping { Repeat = 1000, ClampToEdge = 1001, MirroredRepeat = 1002 }
    public enum Format { Rgba = 1023, Depth = 1026, Red = 1028 }

    public const TextureType UnsignedByteType = TextureType.UnsignedByte;
    public const TextureType UnsignedIntType = TextureType.UnsignedInt;
    public const TextureType FloatType = TextureType.Float;
    public const TextureType HalfFloatType = TextureType.HalfFloat;
    public const Filter LinearFilter = Filter.Linear;
    public const Filter NearestFilter = Filter.Nearest;
    public const Filter NearestMipmapNearestFilter = Filter.NearestMipmapNearest;
    public const Filter NearestMipmapLinearFilter = Filter.NearestMipmapLinear;
    public const Filter LinearMipmapNearestFilter = Filter.LinearMipmapNearest;
    public const Filter LinearMipmapLinearFilter = Filter.LinearMipmapLinear;
    public const Wrapping RepeatWrapping = Wrapping.Repeat;
    public const Wrapping ClampToEdgeWrapping = Wrapping.ClampToEdge;
    public const Wrapping MirroredRepeatWrapping = Wrapping.MirroredRepeat;
    public const Format RGBAFormat = Format.Rgba;
    public const Format DepthFormat = Format.Depth;
    public const Format RedFormat = Format.Red;

    public class Texture
    {
        internal Texture() { }
        public Mapping mapping { get; set; } = UVMapping;
        public Filter minFilter { get; set; } = LinearFilter;
        public Filter magFilter { get; set; } = LinearFilter;
        public Wrapping wrapS { get; set; } = ClampToEdgeWrapping;
        public Wrapping wrapT { get; set; } = ClampToEdgeWrapping;
        public bool generateMipmaps { get; set; }
        public string colorSpace { get; set; } = NoColorSpace;
        public Vector2 repeat { get; } = new(1, 1);
        public Vector2 offset { get; } = new();
        public Vector2 center { get; } = new();
        public double rotation { get; set; }
        public double anisotropy { get; set; } = 1;
        public bool flipY { get; set; }
        public bool needsUpdate { set { if (value) version++; } }
        public int version { get; private set; }

        public TextureFilter SamplingFilter => magFilter == NearestFilter ? TextureFilter.Nearest : TextureFilter.Linear;
        public TextureAddress SamplingAddress => wrapS == RepeatWrapping ? TextureAddress.Repeat : TextureAddress.Clamp;
        internal bool HasMipmaps => generateMipmaps || this is DataTexture { mipmaps.Length: > 0 };
        public TextureMipFilter SamplingMip => !HasMipmaps ? TextureMipFilter.None
            : this is RenderTargetTexture or DataTexture && minFilter is LinearMipmapNearestFilter or NearestMipmapNearestFilter
                ? TextureMipFilter.Nearest : TextureMipFilter.Linear;
        internal TextureLayout Layout => new(minFilter, magFilter, wrapS, wrapT, HasMipmaps,
            this is RenderTargetTexture ? anisotropy : 1);

        internal bool Disposed { get; private set; }

        /// <summary>Marks the texture unusable. The cooked GPU image stays owned by the scene until the renderer is replaced.</summary>
        public void dispose() => Disposed = true;

        internal void CheckAlive(string owner)
        {
            if (Disposed)
                throw new RenderContractException("THREE_TEXTURE_DISPOSED",
                    $"{owner} uses a disposed Texture. Assign another cooked texture before rendering.");
        }

        internal void CheckSampler(string owner)
        {
            CheckAlive(owner);
            if (this is RenderTargetTexture)
            {
                bool usesMips = minFilter is NearestMipmapNearestFilter or NearestMipmapLinearFilter
                    or LinearMipmapNearestFilter or LinearMipmapLinearFilter;
                if (generateMipmaps != usesMips)
                    throw ThreeContract.Unsupported(owner + " sampler",
                        "Use a mip minification filter exactly when generateMipmaps is enabled.");
                _ = ThreeImageSampler.For(this);
                return;
            }
            bool validFilter = !generateMipmaps ? minFilter == magFilter :
                minFilter == LinearMipmapLinearFilter && magFilter == LinearFilter;
            if (wrapS != wrapT || wrapS is not (ClampToEdgeWrapping or RepeatWrapping) ||
                magFilter is not (LinearFilter or NearestFilter) || !validFilter)
                throw ThreeContract.Unsupported(owner + " sampler",
                    "Use matching minification and magnification within a level, and matching clamp or repeat wrapping. " +
                    "For mipmaps use LinearMipmapLinearFilter and LinearFilter. Render targets also support nearest level selection and nearest texel filtering.");
        }
    }

    internal readonly record struct TextureLayout(Filter Min, Filter Mag, Wrapping S, Wrapping T, bool Mip, double Anisotropy = 1);

    public sealed class DataTexture : Texture
    {
        private readonly byte[]? bytes;
        private readonly float[]? floats;
        private readonly ushort[]? halves;
        public Format format { get; }
        public TextureType type { get; }
        internal bool IsHalf => type == HalfFloatType;
        public int width { get; }
        public int height { get; }
        public Array data => (Array?)bytes ?? (Array?)floats ?? halves!;
        internal int Version => version;

        public DataTexture(byte[] data, double width, double height, Format format = RGBAFormat, TextureType type = UnsignedByteType)
            : this(data, null, null, FloorToInt(width), FloorToInt(height), format, type) { }

        public DataTexture(float[] data, double width, double height, Format format = RGBAFormat, TextureType type = FloatType)
            : this(null, data, null, FloorToInt(width), FloorToInt(height), format, type) { }

        public DataTexture(Float32Array data, double width, double height, Format format = RGBAFormat, TextureType type = FloatType)
            : this((data ?? throw new ArgumentNullException(nameof(data))).Storage, width, height, format, type) { }

        public DataTexture(ushort[] data, double width, double height, Format format = RedFormat, TextureType type = HalfFloatType)
            : this(null, null, data, FloorToInt(width), FloorToInt(height), format, type) { }

        internal DataTexture(byte[]? bytes, float[]? floats, ushort[]? halves, int width, int height, Format format, TextureType type, bool layered = false)
        {
            var storageType = halves is not null ? HalfFloatType : floats is not null ? FloatType : UnsignedByteType;
            if (format is not (RGBAFormat or RedFormat) ||
                format == RGBAFormat && type == HalfFloatType || type != storageType)
                throw ThreeContract.Unsupported("DataTexture.format/type",
                    "Use RGBAFormat or RedFormat with UnsignedByteType (byte[]) or FloatType (float[]). RedFormat also supports HalfFloatType (ushort[] IEEE binary16 bits).");
            int components = format == RedFormat ? 1 : 4;
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4 ||
                (bytes?.Length ?? floats?.Length ?? halves?.Length) != (long)components * width * height)
                throw new RenderContractException("THREE_DATA_TEXTURE_SIZE", $"DataTexture needs width × height × {components} components.");
            long uploadBytes = checked((long)width * height * 16);
            if (!layered && CurrentLimits is { } limits && (width > limits.Texture || height > limits.Texture))
                throw new RenderContractException("THREE_TEXTURE_BUDGET",
                    $"DataTexture {width}x{height} needs {uploadBytes} bytes, maxImageDimension2D={limits.Texture}, GPU available={CurrentDataBudget?.NativeBytes} bytes.");
            if (CurrentDataBudget is { } budget && resourceRegistration is { } resources)
            {
                long total = checked(resources.DataTextureBytes + uploadBytes);
                if (total > budget.InputBytes)
                    throw new RenderContractException("DEVICE_BUDGET_INPUT",
                        $"DataTexture {width}x{height} needs {uploadBytes} bytes, total {total}, input limit {budget.InputBytes}, GPU available at Cook {budget.NativeBytes} bytes. {DataBudgetHint}")
                        { Hint = DataBudgetHint };
                resources.DataTextureBytes = total;
            }
            else RenderDeclarationBudget.Check(uploadBytes, InputLimit);
            (this.bytes, this.floats, this.halves, this.width, this.height, this.format, this.type) =
                (bytes, floats, halves, width, height, format, type);
            minFilter = magFilter = NearestFilter;
            resourceRegistration?.Textures.Add(this);
        }

        /// <summary>Complete mip chain in descending order, including level zero. Set needsUpdate on the owner after replacing pixels.</summary>
        public DataTexture[] mipmaps { get; set; } = [];

        internal float[] UploadPixels()
        {
            if (mipmaps.Length == 0) return CopyPixels();
            int w = width, h = height;
            if (generateMipmaps || minFilter is LinearFilter or NearestFilter ||
                mipmaps.Length != 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(w, h)))
                throw new RenderContractException("THREE_MANUAL_MIPS", "Supply every level from base to 1x1, disable generation and select a mip filter.");
            int length = 0;
            for (int i = 0; i < mipmaps.Length; i++)
            {
                var level = mipmaps[i];
                if (level is null || level.width != w || level.height != h || level.type != type || level.format != format)
                    throw new RenderContractException("THREE_MANUAL_MIPS", $"Level {i} must be {w}x{h} with {type}/{format}.");
                level.CheckAlive("DataTexture.mipmaps");
                length = checked(length + w * h * 4);
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            var values = new float[length];
            int offset = 0;
            foreach (var level in mipmaps)
            {
                var pixels = level.CopyPixels();
                pixels.CopyTo(values, offset);
                offset += pixels.Length;
            }
            return values;
        }

        public float[] CopyPixels()
        {
            // The numerical sampler reads row zero at v=0. DataTexture's default
            // flipY=false already puts its first supplied row at that coordinate.
            if (format == RedFormat)
            {
                var rgba = new float[checked(width * height * 4)];
                for (int i = 0; i < rgba.Length / 4; i++)
                {
                    rgba[4 * i] = floats is not null ? floats[i] : halves is not null
                        ? (float)BitConverter.UInt16BitsToHalf(halves[i]) : bytes![i] / 255f;
                    rgba[4 * i + 3] = 1;
                }
                return rgba;
            }
            if (floats is not null) return (float[])floats.Clone();
            var result = new float[bytes!.Length];
            for (int i = 0; i < result.Length; i++) result[i] = bytes[i] / 255f;
            return result;
        }
    }

    public sealed class DepthTexture : Texture
    {
        private TextureType depthType;
        private DepthCompareFunction? comparison;
        private bool frozen;
        public TextureType type
        {
            get => depthType;
            set
            {
                if (value is not (UnsignedIntType or FloatType))
                    throw new RenderContractException("THREE_DEPTH_TYPE", "DepthTexture.type requires UnsignedIntType or FloatType.");
                if (frozen && value != depthType)
                    throw new RenderContractException("THREE_DEPTH_LAYOUT_CHANGED", "Choose DepthTexture.type before the first render.");
                depthType = value;
            }
        }

        public DepthCompareFunction? compareFunction
        {
            get => comparison;
            set
            {
                if (value is not (null or LessEqualCompare))
                    throw new RenderContractException("THREE_DEPTH_COMPARE", "DepthTexture.compareFunction requires null or LessEqualCompare.");
                if (frozen && value != comparison)
                    throw new RenderContractException("THREE_DEPTH_LAYOUT_CHANGED", "Choose DepthTexture.compareFunction before the first render.");
                comparison = value;
            }
        }

        internal TextureLayout CookSampler()
        {
            frozen = true;
            return Layout;
        }

        internal bool UsesLinearComparison => compareFunction == LessEqualCompare && magFilter == LinearFilter;

        internal void CheckSceneSampler(string label, bool offscreen)
        {
            const string nearest = "Set minFilter and magFilter to NearestFilter, both wraps to ClampToEdgeWrapping, and generateMipmaps to false.";
            if (wrapS != ClampToEdgeWrapping || wrapT != ClampToEdgeWrapping || generateMipmaps ||
                minFilter != magFilter || magFilter is not (NearestFilter or LinearFilter))
                throw new RenderContractException("THREE_DEPTH_SAMPLER", $"{label}: depthTexture requires matching filters, clamp and no mipmaps.")
                    { Hint = nearest };
            if (magFilter == LinearFilter && (!offscreen || !UsesLinearComparison))
                throw new RenderContractException("THREE_DEPTH_SAMPLER", $"{label}: linear depth filtering requires a comparison sampler on an offscreen scene target.")
                    { Hint = nearest + " For a filtered shadow, use an offscreen DepthTexture with LessEqualCompare and sample it as sampler2DShadow." };
        }
        public int width { get; private set; }
        public int height { get; private set; }
        internal WebGLRenderTarget? Owner { get; set; }

        public DepthTexture(double width, double height) : this(width, height, UnsignedIntType) { }

        public DepthTexture(double width, double height, TextureType type)
        {
            this.type = type;
            Resize(FloorToInt(width), FloorToInt(height));
            minFilter = magFilter = NearestFilter;
        }

        internal void Resize(int width, int height)
        {
            RenderViewExtent.Fixed(width, height);
            (this.width, this.height) = (width, height);
        }
    }

    public sealed class WebGLRenderTargetOptions
    {
        public DepthTexture? depthTexture { get; init; }
        public TextureType type { get; init; } = UnsignedByteType;
        public Format format { get; init; } = RGBAFormat;
        public bool depthBuffer { get; init; } = true;
        /// <summary>Engine extension for an offscreen orthographic camera that only publishes depthTexture.</summary>
        public bool depthOnly { get; init; }
        public bool generateMipmaps { get; init; }
        public Filter minFilter { get; init; } = LinearFilter;
        public Filter magFilter { get; init; } = LinearFilter;
        public Wrapping wrapS { get; init; } = ClampToEdgeWrapping;
        public Wrapping wrapT { get; init; } = ClampToEdgeWrapping;
        /// <summary>Number of simultaneous GLSL color outputs (1 to 4, subject to device limits).</summary>
        public int count { get; init; } = 1;
        /// <summary>Vulkan scene samples (0, 2, 4 or 8). Each scene target resolves before subsequent reads.</summary>
        public int samples { get; init; }
    }

    public sealed class RenderTargetTexture : Texture
    {
        public WebGLRenderTarget Target { get; }

        // Ordinary view descriptors have one filter and clamp addressing. Route
        // the remaining layouts through the same resolved image as mip views.
        internal bool NeedsResolvedImage => generateMipmaps || minFilter != magFilter || anisotropy != 1 ||
            wrapS != ClampToEdgeWrapping || wrapT != ClampToEdgeWrapping;
        internal int Location { get; }
        internal RenderTargetTexture(WebGLRenderTarget target, int location = 0) => (Target, Location) = (target, location);
    }

    public sealed class WebGLRenderTarget
    {
        private DepthTexture? depth;
        public int width { get; private set; }
        public int height { get; private set; }
        public TextureType type { get; }
        public Format format { get; }
        public bool depthBuffer { get; }
        public int samples { get; }
        internal bool DepthOnly { get; }
        public RenderTargetTexture texture => textures[0];
        /// <summary>The owned color attachments, indexed by GLSL layout location.</summary>
        public IReadOnlyList<RenderTargetTexture> textures { get; }
        public DepthTexture? depthTexture
        {
            get => depth;
            set
            {
                if (DepthOnly && value is null)
                    throw new RenderContractException("THREE_TARGET_DEPTH_ONLY", "A depth-only target requires depthTexture.");
                if (value is not null && (!depthBuffer || value.Owner is not null && value.Owner != this))
                    throw new RenderContractException("THREE_TARGET_DEPTH_OWNER", "DepthTexture must belong to one target with depthBuffer enabled.");
                if (depth is not null) depth.Owner = null;
                depth = value;
                if (depth is not null)
                {
                    depth.Owner = this;
                    depth.Resize(width, height);
                }
            }
        }

        public WebGLRenderTarget(double width, double height, WebGLRenderTargetOptions? options = null)
        {
            options ??= new();
            if (options.count is < 1 or > 4 || options.count > 1 && options.depthOnly)
                throw new RenderContractException("THREE_TARGET_COUNT",
                    $"WebGLRenderTarget count = {options.count}: declare 1–4 color attachments (depthOnly requires count = 1). Split larger sets into separate passes.");
            if (options.format is not (RGBAFormat or RedFormat) || options.type is not (UnsignedByteType or FloatType or HalfFloatType))
                throw new RenderContractException("THREE_TARGET_FORMAT",
                    "WebGLRenderTarget requires RGBAFormat or RedFormat with UnsignedByteType, FloatType or HalfFloatType on Windows Forward.");
            if (options.samples is not (0 or 2 or 4 or 8))
                throw new RenderContractException("THREE_TARGET_SAMPLES",
                    $"WebGLRenderTarget samples = {options.samples}, count = {options.count}, depthTexture = {options.depthTexture is not null}. " +
                    "Use 0, 2, 4 or 8 samples.");
            samples = options.samples;
            DepthOnly = options.depthOnly;
            (type, format, depthBuffer) = (options.type, options.format, options.depthBuffer);
            var attachments = new RenderTargetTexture[options.count];
            for (int i = 0; i < attachments.Length; i++) attachments[i] = new(this, i)
            {
                generateMipmaps = options.generateMipmaps,
                minFilter = options.minFilter, magFilter = options.magFilter,
                wrapS = options.wrapS, wrapT = options.wrapT
            };
            textures = Array.AsReadOnly(attachments);
            setSize(width, height);
            depthTexture = options.depthTexture;
            resourceRegistration?.Targets.Add(this);
        }

        internal bool Disposed { get; private set; }

        /// <summary>Marks the target unusable. Its cooked GPU slot stays owned by the scene until the renderer is replaced.</summary>
        public void dispose()
        {
            Disposed = true;
            foreach (var attachment in textures) attachment.dispose();
        }

        public void setSize(double width, double height)
        {
            int w = FloorToInt(width), h = FloorToInt(height);
            RenderViewExtent.Fixed(w, h);
            (this.width, this.height) = (w, h);
            depth?.Resize(w, h);
        }
    }
}
