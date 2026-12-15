using System.Buffers.Binary;
using System.Text.Json;

namespace Engine.Assets;

internal sealed partial class GltfReader
{
    private sealed record AccessorValues(double[] Values, int Count, int ComponentType, bool Normalized);
    private AccessorValues Accessor(int index, int components, int maximumCount = 65536)
    {
        if (index < 0 || index >= accessors.Length) throw new AssetImportException("GLTF_ACCESSOR_INDEX", "accessors");
        var accessor = accessors[index]; string path = $"accessors[{index}]";
        string expected = components == 1 ? "SCALAR" : components == 16 ? "MAT4" : "VEC" + components;
        if (Text(accessor, "type") != expected) Fail("GLTF_ACCESSOR_TYPE", path, "Expected " + expected);
        int count = Integer(accessor, "count", 1, Capacity(maximumCount, components * sizeof(double))), type = Integer(accessor, "componentType", 5120, 5126), bytes = ComponentBytes(type);
        bool normalized = accessor.TryGetProperty("normalized", out var normalizedJson) && normalizedJson.GetBoolean();
        if (normalized && type is 5125 or 5126) Fail("GLTF_ACCESSOR_NORMALIZED", path);
        if (count > System.Array.MaxLength / components) Fail("GLTF_ACCESSOR_COUNT", path);
        double[] values;
        int offset = OptionalInt(accessor, "byteOffset", 0);
        if (accessor.TryGetProperty("bufferView", out var viewIndex))
        {
            var view = View(viewIndex.GetInt32()); int stride = view.Stride == 0 ? components * bytes : view.Stride;
            Bounds(view, offset, count, components * bytes, stride, bytes, path);
            values = new double[count * components];
            for (int i = 0; i < count; i++) for (int c = 0; c < components; c++)
                values[i * components + c] = Scalar(view.Buffer.AsSpan(view.Offset + offset + i * stride + c * bytes, bytes), type, normalized);
        }
        else
        {
            if (offset != 0) Fail("GLTF_ACCESSOR_OFFSET", path);
            values = new double[count * components];
        }
        if (accessor.TryGetProperty("sparse", out var sparse))
        {
            int sparseCount = Integer(sparse, "count", 1, count); var indices = sparse.GetProperty("indices"); var replacements = sparse.GetProperty("values");
            int indexType = indices.GetProperty("componentType").GetInt32();
            if (indexType is not (5121 or 5123 or 5125)) Fail("GLTF_SPARSE_INDEX_TYPE", path);
            int indexBytes = ComponentBytes(indexType), indicesOffset = OptionalInt(indices, "byteOffset", 0), valuesOffset = OptionalInt(replacements, "byteOffset", 0);
            var iv = View(indices.GetProperty("bufferView").GetInt32()); var vv = View(replacements.GetProperty("bufferView").GetInt32());
            if (iv.Stride != 0 || vv.Stride != 0) Fail("GLTF_SPARSE_STRIDE", path);
            Bounds(iv, indicesOffset, sparseCount, indexBytes, indexBytes, indexBytes, path);
            Bounds(vv, valuesOffset, sparseCount, components * bytes, components * bytes, bytes, path);
            int previous = -1;
            for (int i = 0; i < sparseCount; i++)
            {
                double raw = Scalar(iv.Buffer.AsSpan(iv.Offset + indicesOffset + i * indexBytes, indexBytes), indexType, false);
                if (raw <= previous || raw >= count) Fail("GLTF_SPARSE_INDEX_ORDER", path);
                int destination = (int)raw; previous = destination;
                for (int c = 0; c < components; c++) values[destination * components + c] = Scalar(vv.Buffer.AsSpan(vv.Offset + valuesOffset + (i * components + c) * bytes, bytes), type, normalized);
            }
        }
        if (values.Any(v => !double.IsFinite(v))) Fail("GLTF_ACCESSOR_NONFINITE", path);
        return new(values, count, type, normalized);
    }
    private static int ComponentBytes(int type) => type switch
    {
        5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4,
        _ => throw new AssetImportException("GLTF_COMPONENT_TYPE", "accessor.componentType")
    };
    private static void Bounds((byte[] Buffer, int Offset, int Length, int Stride) view, int offset,
        int count, int elementBytes, int stride, int alignment, string path)
    {
        if (offset < 0 || offset % alignment != 0 || (view.Offset + (long)offset) % alignment != 0 || stride < elementBytes
            || (long)offset + (long)(count - 1) * stride + elementBytes > view.Length) Fail("GLTF_ACCESSOR_BOUNDS", path);
    }
    private static double Scalar(ReadOnlySpan<byte> data, int type, bool normalized) => type switch
    {
        5120 => normalized ? Math.Max(-1, (sbyte)data[0] / 127d) : (sbyte)data[0],
        5121 => normalized ? data[0] / 255d : data[0],
        5122 => normalized ? Math.Max(-1, BinaryPrimitives.ReadInt16LittleEndian(data) / 32767d) : BinaryPrimitives.ReadInt16LittleEndian(data),
        5123 => normalized ? BinaryPrimitives.ReadUInt16LittleEndian(data) / 65535d : BinaryPrimitives.ReadUInt16LittleEndian(data),
        5125 => BinaryPrimitives.ReadUInt32LittleEndian(data),
        5126 => BinaryPrimitives.ReadSingleLittleEndian(data),
        _ => throw new AssetImportException("GLTF_COMPONENT_TYPE", "accessor.componentType")
    };
}
