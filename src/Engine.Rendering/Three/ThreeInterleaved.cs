using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>
    /// Float32 vertex data shared by several attributes, as in Three.js. Each vertex occupies stride floats.
    /// The buffer keeps the caller's array: write to it, then set needsUpdate so its attributes read the new values.
    /// </summary>
    public sealed class InterleavedBuffer
    {
        private readonly List<WeakReference<InterleavedBufferAttribute>> attributes = [];
        public float[] array { get; }
        public int stride { get; }
        public int count => array.Length / stride;
        public BufferUsage usage { get; private set; } = StaticDrawUsage;
        public int version { get; private set; }
        public bool isInterleavedBuffer => true;

        public InterleavedBuffer(float[] array, int stride)
        {
            ArgumentNullException.ThrowIfNull(array);
            if (stride <= 0 || array.Length % stride != 0)
                throw new RenderContractException("THREE_ATTRIBUTE_SIZE",
                    $"InterleavedBuffer needs stride > 0 and an array length that is a multiple of stride (length {array.Length}, stride {stride}).");
            (this.array, this.stride) = (array, stride);
        }

        public InterleavedBuffer(Float32Array array, int stride)
            : this((array ?? throw new ArgumentNullException(nameof(array))).Storage, stride) { }

        public InterleavedBuffer setUsage(BufferUsage value)
        {
            if (value is not (StaticDrawUsage or DynamicDrawUsage))
                throw new RenderContractException("THREE_ATTRIBUTE_USAGE", "Use StaticDrawUsage or DynamicDrawUsage.");
            usage = value;
            foreach (var attribute in Live()) attribute.setUsage(value);
            return this;
        }

        public bool needsUpdate
        {
            set
            {
                if (!value) return;
                version++;
                foreach (var attribute in Live()) attribute.Refresh();
            }
        }

        internal void Track(InterleavedBufferAttribute attribute) => attributes.Add(new(attribute));

        private IEnumerable<InterleavedBufferAttribute> Live()
        {
            attributes.RemoveAll(reference => !reference.TryGetTarget(out _));
            foreach (var reference in attributes.ToArray())
                if (reference.TryGetTarget(out var attribute)) yield return attribute;
        }
    }

    /// <summary>
    /// itemSize floats at offset within each stride of an InterleavedBuffer, as in Three.js. It is a BufferAttribute,
    /// so setAttribute accepts it. The engine reads its own per-attribute copy, refreshed by InterleavedBuffer.needsUpdate.
    /// </summary>
    public sealed class InterleavedBufferAttribute : BufferAttribute
    {
        public InterleavedBuffer data { get; }
        public int offset { get; }
        public bool isInterleavedBufferAttribute => true;
        /// <summary>The shared interleaved array (Three.js returns data.array).</summary>
        public new float[] array => data.array;

        public InterleavedBufferAttribute(InterleavedBuffer interleavedBuffer, int itemSize, int offset, bool normalized = false)
            : base(Gather(interleavedBuffer, itemSize, offset), itemSize, normalized)
        {
            (data, this.offset) = (interleavedBuffer, offset);
            setUsage(interleavedBuffer.usage);
            interleavedBuffer.Track(this);
        }

        private static float[] Gather(InterleavedBuffer buffer, int itemSize, int offset)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (itemSize <= 0 || offset < 0 || offset + itemSize > buffer.stride)
                throw new RenderContractException("THREE_ATTRIBUTE_SIZE",
                    $"InterleavedBufferAttribute needs itemSize > 0 and offset + itemSize <= stride (itemSize {itemSize}, offset {offset}, stride {buffer.stride}).");
            var values = new float[buffer.count * itemSize];
            Copy(buffer, itemSize, offset, values);
            return values;
        }

        private static void Copy(InterleavedBuffer buffer, int itemSize, int offset, float[] values)
        {
            var source = buffer.array;
            for (int vertex = 0, i = 0; vertex < buffer.count; vertex++)
            {
                int start = vertex * buffer.stride + offset;
                for (int k = 0; k < itemSize; k++) values[i++] = source[start + k];
            }
        }

        internal void Refresh()
        {
            Copy(data, itemSize, offset, base.array);
            needsUpdate = true;
        }
    }
}
