using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>A width × height × depth texture read in ShaderMaterial GLSL as <c>uniform sampler3D</c> with
    /// <c>texture(volume, vec3(u, v, w))</c>, <c>textureLod</c>, <c>texelFetch</c> or <c>textureSize</c>. data is byte[]
    /// (UnsignedByteType, read as value / 255) or float[] (FloatType) in x, then y, then z order, with
    /// RGBAFormat (4 values per texel) or RedFormat (1 value, read as (r, 0, 0, 1)). Set needsUpdate after changing
    /// data or format. min/magFilter: NearestFilter or LinearFilter (trilinear), equal; one mip level; coordinates are
    /// clamped or repeated independently on S, T and R. Device image dimensions and array layer limits apply. Create it in ThreeScene.Create().</summary>
    public sealed class Data3DTexture : Texture
    {
        internal LayeredData Layered { get; }

        public Data3DTexture(Array? data = null, int width = 1, int height = 1, int depth = 1)
        {
            minFilter = magFilter = NearestFilter;
            Layered = new(this, data, width, height, depth, volume: true);
        }

        public Array? data => Layered.Source;
        public int width => Layered.Width;
        public int height => Layered.Height;
        public int depth => Layered.Depth;
        public Format format { get; set; } = RGBAFormat;
        public TextureType type { get; set; } = UnsignedByteType;
        public int unpackAlignment { get; set; } = 4;
        public Wrapping wrapR { get; set; } = ClampToEdgeWrapping;
        public bool isData3DTexture => true;
    }

    /// <summary>depth layers of width × height read in ShaderMaterial GLSL as <c>uniform sampler2DArray</c> with
    /// <c>texture(layers, vec3(u, v, layerIndex))</c>. Data, format, type and filters as <see cref="Data3DTexture"/>;
    /// the layer index is rounded and clamped, and filtering stays inside one layer.</summary>
    public sealed class DataArrayTexture : Texture
    {
        internal LayeredData Layered { get; }

        public DataArrayTexture(Array? data = null, int width = 1, int height = 1, int depth = 1)
        {
            minFilter = magFilter = NearestFilter;
            Layered = new(this, data, width, height, depth, volume: false);
        }

        public Array? data => Layered.Source;
        public int width => Layered.Width;
        public int height => Layered.Height;
        public int depth => Layered.Depth;
        public Format format { get; set; } = RGBAFormat;
        public TextureType type { get; set; } = UnsignedByteType;
        public int unpackAlignment { get; set; } = 4;
        public Wrapping wrapR { get; set; } = ClampToEdgeWrapping;
        public bool isDataArrayTexture => true;
    }

    internal static LayeredData? LayeredOf(Texture? texture)
        => texture switch { Data3DTexture volume => volume.Layered, DataArrayTexture array => array.Layered, _ => null };

    /// <summary>Converts the author's layered data to linear RGBA32F rows (x, y, then slice) in a backing DataTexture whose
    /// height is height × depth. ShaderGlslCompiler lowers sampler3D / sampler2DArray reads to texel loads of that buffer.</summary>
    internal sealed class LayeredData
    {
        private readonly Texture owner;
        private readonly RenderBudgetPolicy? declarationBudget = CurrentDataBudget;
        private readonly bool volume;
        private readonly float[] pixels;
        private int convertedVersion = -1;
        private (TextureFilter Filter, Wrapping S, Wrapping T, Wrapping R)? cooked;
        internal Array? Source { get; }
        internal int Width { get; }
        internal int Height { get; }
        internal int Depth { get; }
        internal DataTexture Backing { get; }
        private string Name => volume ? "Data3DTexture" : "DataArrayTexture";

        internal LayeredData(Texture owner, Array? data, int width, int height, int depth, bool volume)
        {
            (this.owner, this.volume, Source, Width, Height, Depth) = (owner, volume, data, width, height, depth);
            var limits = CurrentLimits;
            uint side = (volume ? limits?.Volume : limits?.Texture) ?? (CurrentDataBudget is null ? 512u : int.MaxValue);
            uint slices = volume ? side : limits?.Layers ?? side;
            decimal bytes = (decimal)width * height * depth * 16;
            if (width < 1 || height < 1 || depth < 1 || width > side || height > side || depth > slices ||
                bytes > InputLimit || bytes / 4 > Array.MaxLength)
                throw new RenderContractException("THREE_DATA_TEXTURE_SIZE",
                    $"{Name} {width}x{height}x{depth} needs {bytes} bytes, extent limit {side}x{side}x{slices}, input {InputLimit}, GPU available at Cook {CurrentDataBudget?.NativeBytes} bytes.");
            pixels = new float[checked(width * height * depth * 4)];
            Backing = new DataTexture(null, pixels, null, width, height * depth, RGBAFormat, FloatType, layered: true);
        }

        /// <summary>The filter and addressing are fixed at the first Cook.</summary>
        internal ShaderGlslVolumeLayout Layout()
        {
            Refresh();
            var sampler = cooked!.Value;
            return new(Width, Height, Depth, volume, [pixels], sampler.Filter, declarationBudget)
            {
                RepeatX = sampler.S == RepeatWrapping,
                RepeatY = sampler.T == RepeatWrapping,
                RepeatZ = sampler.R == RepeatWrapping
            };
        }

        /// <summary>Converts the data again after needsUpdate (owner.version changed).</summary>
        internal void Refresh()
        {
            var r = owner is Data3DTexture t3 ? t3.wrapR : ((DataArrayTexture)owner).wrapR;
            var sampler = (Filter(), owner.wrapS, owner.wrapT, r);
            if (owner.wrapS is not (ClampToEdgeWrapping or RepeatWrapping) ||
                owner.wrapT is not (ClampToEdgeWrapping or RepeatWrapping) ||
                r != ClampToEdgeWrapping && (!volume || r != RepeatWrapping))
                throw new RenderContractException("THREE_DATA_WRAP",
                    $"{Name} wrapS/T/R = {owner.wrapS}/{owner.wrapT}/{r}. Use ClampToEdgeWrapping or RepeatWrapping." +
                    (volume ? "" : " For array layer indices keep wrapR = ClampToEdgeWrapping."));
            if (cooked is { } initial && initial != sampler)
                throw new RenderContractException("THREE_DATA_LAYOUT_CHANGED",
                    $"{Name} filter or wrapping changed after Cook. Set minFilter, magFilter and wrapS/T/R in Create() and rebuild.");
            cooked = sampler;
            if (owner.version == convertedVersion) return;
            var (format, type, alignment) = owner switch
            {
                Data3DTexture t => (t.format, t.type, t.unpackAlignment),
                DataArrayTexture t => (t.format, t.type, t.unpackAlignment),
                _ => throw new InvalidOperationException()
            };
            int components = format switch
            {
                RGBAFormat => 4, RedFormat => 1,
                _ => throw ThreeContract.Unsupported($"{Name}.format {format}", "Use RGBAFormat or RedFormat.")
            };
            float[]? floats = Source as float[];
            byte[]? bytes = Source as byte[];
            if (Source is not null && floats is null && bytes is null || floats is not null && type != FloatType || bytes is not null && type != UnsignedByteType)
                throw ThreeContract.Unsupported($"{Name} data {Source?.GetType().Name} with type {type}",
                    "Use byte[] with UnsignedByteType or float[] with FloatType.");
            int rowBytes = Width * components * (floats is null ? 1 : 4);
            if (alignment is not (1 or 2 or 4 or 8))
                throw ThreeContract.Unsupported($"{Name}.unpackAlignment {alignment}", "Use 1, 2, 4 or 8.");
            if (rowBytes % alignment != 0)
                throw ThreeContract.Unsupported($"{Name} rows of {rowBytes} bytes with unpackAlignment {alignment}",
                    "Supply tightly packed rows and set unpackAlignment = 1.");
            long texels = (long)Width * Height * Depth;
            int length = Source?.Length ?? 0;
            if (Source is not null && length != texels * components)
                throw new RenderContractException("THREE_DATA_TEXTURE_SIZE",
                    $"{Name} {Width}×{Height}×{Depth} with {format} needs {texels * components} values; data has {length}.");
            for (long i = 0; i < texels; i++)
            {
                long o = i * 4, s = i * components;
                for (int c = 0; c < 4; c++)
                {
                    float value = c >= components ? (c == 3 ? 1f : 0f)
                        : bytes is not null ? bytes[s + c] / 255f : floats is not null ? floats[s + c] : 0f;
                    if (!float.IsFinite(value))
                        throw new RenderContractException("THREE_DATA_TEXTURE_VALUE", $"{Name} data has a value that is not finite at texel {i}.");
                    pixels[o + c] = value;
                }
            }
            convertedVersion = owner.version;
            Backing.needsUpdate = true;
        }

        private TextureFilter Filter()
        {
            owner.CheckAlive(Name);
            if (owner.minFilter != owner.magFilter || owner.magFilter is not (NearestFilter or LinearFilter))
                throw ThreeContract.Unsupported($"{Name} minFilter {owner.minFilter} / magFilter {owner.magFilter}",
                    "Use NearestFilter or LinearFilter for both (one mip level).");
            return owner.magFilter == LinearFilter ? TextureFilter.Linear : TextureFilter.Nearest;
        }
    }
}
