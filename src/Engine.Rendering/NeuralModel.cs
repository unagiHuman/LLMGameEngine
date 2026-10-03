using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Offsets are float elements, not bytes; convolution kernels are HWIO cross-correlations.</summary>
public sealed record FsrcnnLayer(int Index, string Name, int KernelSize, int InputChannels, int OutputChannels,
    int WeightOffset, int BiasOffset, int AlphaOffset)
{
    public int WeightCount => checked(KernelSize * KernelSize * InputChannels * OutputChannels);
}

/// <summary>One pinned learned model. The validated weights are privately owned; GPU uploads receive independent copies.</summary>
public sealed class FsrcnnModel
{
    private const string OriginalHash = "429e4793d049c1ae16ddbbc322fd11c3c08831c0c20137390b4d098976a2b0d9";
    private const string WeightHash = "1da689a636a969ad095c6c467a0b45f3a629f938e2b95c908e0de3e59aec50e8";
    private const string LicenseHash = "c71d239df91726fc519c6eb72d318ec65820627232b2f796219e87dcf35d0ab4";
    private const string CodeHash = "a1c22221ca47e7a6a48a9fddc9d9bb31170f5d155f6189f117f565e5e035caff";
    private const string Commit = "6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d";
    private readonly float[] weights;
    private readonly FsrcnnLayer[] layers;
    public int Scale => 2;
    public int OutputBiasOffset => 1621;
    public string ModelId => "fsrcnn-small-x2";
    public string ModelHash => WeightHash;
    public string WeightSha256 => WeightHash;
    public string OriginalSha256 => OriginalHash;
    public string PackageSha256 { get; }
    public FsrcnnLayer[] Layers => [.. layers];
    public float[] WeightData() => [.. weights];
    internal ReadOnlySpan<float> Weights => weights;
    internal ReadOnlySpan<FsrcnnLayer> LayerData => layers;

    private FsrcnnModel(float[] weights, FsrcnnLayer[] layers, string packageHash)
    { this.weights = weights; this.layers = layers; PackageSha256 = packageHash; }

    public static FsrcnnModel Load(string packagePath)
    {
        try
        {
            string absolute = Path.GetFullPath(packagePath); string directory = Path.GetDirectoryName(absolute)!;
            byte[] packageBytes = Read(absolute, 65536);
            using var document = JsonDocument.Parse(packageBytes, new() { MaxDepth = 32 });
            Unique(document.RootElement);
            var root = document.RootElement;
            Keys(root, "schemaVersion", "modelId", "scale", "tensorLayout", "kernelLayout", "padding", "inputColorSpace", "inputLuma", "outputAdapter", "weights", "upstream", "license", "conversion", "layers", "outputBiasOffset");
            Equal(root, "schemaVersion", 1); Equal(root, "modelId", "fsrcnn-small-x2"); Equal(root, "scale", 2);
            Equal(root, "tensorLayout", "NHWC"); Equal(root, "kernelLayout", "HWIO"); Equal(root, "padding", "SAME-zero");
            Equal(root, "inputColorSpace", "sRGB-encoded SDR"); Equal(root, "outputAdapter", "learned-Y plus bilinear RGB-minus-Y; clamp0..1 alpha1");
            var luma = root.GetProperty("inputLuma");
            Require(luma.ValueKind == JsonValueKind.Array && luma.GetArrayLength() == 3 && luma[0].GetDouble() == .299 && luma[1].GetDouble() == .587 && luma[2].GetDouble() == .114, "NEURAL_INPUT_CONTRACT");
            Equal(root, "outputBiasOffset", 1621);
            var storage = root.GetProperty("weights"); Keys(storage, "file", "dtype", "byteOrder", "floats", "bytes", "sha256");
            Equal(storage, "file", "weights.f32"); Equal(storage, "dtype", "float32"); Equal(storage, "byteOrder", "little");
            Equal(storage, "floats", 1622); Equal(storage, "bytes", 6488); Equal(storage, "sha256", WeightHash);
            var upstream = root.GetProperty("upstream"); Keys(upstream, "repository", "commit", "file", "sha256", "bytes", "frozenGraphNodes", "inputNode", "outputNode", "sourceFile", "sourceSha256");
            Equal(upstream, "repository", "https://github.com/Saafke/FSRCNN_Tensorflow"); Equal(upstream, "commit", Commit);
            Equal(upstream, "file", "original.pb"); Equal(upstream, "sha256", OriginalHash); Equal(upstream, "bytes", 9595);
            Equal(upstream, "frozenGraphNodes", 56); Equal(upstream, "inputNode", "IteratorGetNext"); Equal(upstream, "outputNode", "NHWC_output");
            Equal(upstream, "sourceFile", "upstream-fsrcnn.py.txt"); Equal(upstream, "sourceSha256", CodeHash);
            var license = root.GetProperty("license"); Keys(license, "id", "file", "sha256", "attribution");
            Equal(license, "id", "Apache-2.0"); Equal(license, "file", "LICENSE"); Equal(license, "sha256", LicenseHash);
            Require(license.GetProperty("attribution").GetString() is { Length: > 0 and <= 1024 }, "NEURAL_LICENSE");
            var conversion = root.GetProperty("conversion"); Keys(conversion, "tool", "format", "operations", "note");
            Equal(conversion, "tool", "eng/compile-neural-model.py"); Equal(conversion, "format", "engine-fsrcnn-small-v1");
            string[] operations = ["Abs", "Add", "BiasAdd", "Const", "Conv2D", "DepthToSpace", "Mul", "Placeholder", "Relu", "Sub", "Transpose"];
            var operationNodes = conversion.GetProperty("operations");
            Require(operationNodes.ValueKind == JsonValueKind.Array && operationNodes.GetArrayLength() == operations.Length, "NEURAL_OPERATIONS");
            for (int i = 0; i < operations.Length; i++) Require(operationNodes[i].GetString() == operations[i], "NEURAL_OPERATIONS");
            Require(conversion.GetProperty("note").GetString() is { Length: > 0 and <= 4096 }, "NEURAL_CONVERSION");
            var expected = ExpectedLayers(); var layerNodes = root.GetProperty("layers");
            Require(layerNodes.ValueKind == JsonValueKind.Array && layerNodes.GetArrayLength() == expected.Length, "NEURAL_LAYER_SHAPE");
            for (int i = 0; i < expected.Length; i++)
            {
                var node = layerNodes[i]; var layer = expected[i];
                Keys(node, "index", "name", "kernelSize", "inputChannels", "outputChannels", "weightOffset", "biasOffset", "alphaOffset");
                Equal(node, "index", layer.Index); Equal(node, "name", layer.Name); Equal(node, "kernelSize", layer.KernelSize);
                Equal(node, "inputChannels", layer.InputChannels); Equal(node, "outputChannels", layer.OutputChannels);
                Equal(node, "weightOffset", layer.WeightOffset); Equal(node, "biasOffset", layer.BiasOffset); Equal(node, "alphaOffset", layer.AlphaOffset);
            }
            byte[] packed = Read(Path.Combine(directory, "weights.f32"), 6488); Require(packed.Length == 6488 && Hash(packed) == WeightHash, "NEURAL_WEIGHT_HASH");
            byte[] original = Read(Path.Combine(directory, "original.pb"), 9595); Require(original.Length == 9595 && Hash(original) == OriginalHash, "NEURAL_SOURCE_HASH");
            Require(Hash(Read(Path.Combine(directory, "LICENSE"), 32768)) == LicenseHash, "NEURAL_LICENSE_HASH");
            Require(Hash(Read(Path.Combine(directory, "upstream-fsrcnn.py.txt"), 32768)) == CodeHash, "NEURAL_UPSTREAM_CODE_HASH");
            var values = new float[1622];
            for (int i = 0; i < values.Length; i++)
            { values[i] = BinaryPrimitives.ReadSingleLittleEndian(packed.AsSpan(i * 4)); Require(float.IsFinite(values[i]), "NEURAL_WEIGHT_NONFINITE"); }
            return new(values, expected, Hash(packageBytes));
        }
        catch (RenderContractException) { throw; }
        catch (JsonException) { throw new RenderContractException("NEURAL_PACKAGE_JSON"); }
        catch (Exception error) when (error is InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("NEURAL_PACKAGE_SCHEMA"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new RenderContractException("NEURAL_PACKAGE_IO"); }
    }

    private static FsrcnnLayer[] ExpectedLayers() =>
    [new(0, "conv1", 5, 1, 32, 0, 800, 832), new(1, "conv2", 1, 32, 5, 864, 1024, 1029),
     new(2, "conv3", 3, 5, 5, 1034, 1259, 1264), new(3, "conv4", 1, 5, 32, 1269, 1429, 1461),
     new(4, "conv5", 1, 32, 4, 1493, -1, -1)];
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static byte[] Read(string path, int maximum)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(stream.Length is > 0 && stream.Length <= maximum, "NEURAL_FILE_BOUNDS");
        var bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
        Require(stream.ReadByte() == -1, "NEURAL_FILE_BOUNDS"); return bytes;
    }
    private static void Require(bool condition, string code)
    { if (!condition) throw new RenderContractException(code); }
    private static void Equal(JsonElement node, string property, string value)
    { Require(node.GetProperty(property).GetString() == value, "NEURAL_PACKAGE_CONTRACT"); }
    private static void Equal(JsonElement node, string property, int value)
    { Require(node.GetProperty(property).GetInt32() == value, "NEURAL_PACKAGE_CONTRACT"); }
    private static void Keys(JsonElement node, params string[] names)
    {
        Require(node.ValueKind == JsonValueKind.Object, "NEURAL_PACKAGE_SCHEMA");
        var actual = node.EnumerateObject().Select(property => property.Name).ToArray();
        Require(actual.Length == names.Length && names.All(name => actual.Contains(name, StringComparer.Ordinal)), "NEURAL_PACKAGE_FIELDS");
    }
    private static void Unique(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject()) { Require(seen.Add(property.Name), "NEURAL_PACKAGE_DUPLICATE"); Unique(property.Value); }
        }
        else if (node.ValueKind == JsonValueKind.Array) foreach (var item in node.EnumerateArray()) Unique(item);
    }
}

public sealed record FsrcnnLayerCapture(string Name, int Width, int Height, int Channels, float[] Values);

/// <summary>Actual learned Y inference. Bilinear RGB-minus-Y chroma differs from upstream's bicubic YCrCb adapter.</summary>
public static class FsrcnnReference
{
    public static float[] Upscale(float[] rgba, int width, int height, FsrcnnModel model)
    {
        var inference = Infer(rgba, width, height, model, false);
        var output = RenderPipelineReference.Bilinear(rgba, width, height, width * 2, height * 2);
        for (int y = 0; y < height * 2; y++) for (int x = 0; x < width * 2; x++)
        {
            float oldY = SampleY(inference.InputY, width, height, (x + .5f) / 2 - .5f, (y + .5f) / 2 - .5f);
            float learnedY = inference.OutputY[y * width * 2 + x]; int pixel = (y * width * 2 + x) * 4;
            for (int channel = 0; channel < 3; channel++) output[pixel + channel] = Math.Clamp(learnedY + (output[pixel + channel] - oldY), 0, 1);
            output[pixel + 3] = 1;
        }
        return output;
    }

    public static FsrcnnLayerCapture[] Inspect(float[] rgba, int width, int height, FsrcnnModel model) => Infer(rgba, width, height, model, true).Layers;
    public static float[] InferLuminance(float[] rgba, int width, int height, FsrcnnModel model) => Infer(rgba, width, height, model, false).OutputY;

    private sealed record Inference(float[] InputY, float[] OutputY, FsrcnnLayerCapture[] Layers);
    private static Inference Infer(float[] rgba, int width, int height, FsrcnnModel model, bool inspect)
    {
        if (model is null) throw new RenderContractException("NEURAL_MODEL_NULL");
        if (width is < 1 or > 256 || height is < 1 or > 256 || rgba is null || rgba.Length != checked(width * height * 4))
            throw new RenderContractException("NEURAL_INPUT_SHAPE");
        foreach (float value in rgba) if (!float.IsFinite(value) || value is < 0 or > 1) throw new RenderContractException("NEURAL_INPUT_RANGE");
        var inputY = new float[width * height];
        for (int pixel = 0; pixel < inputY.Length; pixel++) inputY[pixel] = rgba[pixel * 4] * .299f + rgba[pixel * 4 + 1] * .587f + rgba[pixel * 4 + 2] * .114f;
        float[] current = inputY; ReadOnlySpan<float> weights = model.Weights;
        var trace = new List<FsrcnnLayerCapture>();
        foreach (var layer in model.LayerData)
        {
            var output = new float[checked(width * height * layer.OutputChannels)]; int radius = layer.KernelSize / 2;
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) for (int channel = 0; channel < layer.OutputChannels; channel++)
            {
                float value = 0;
                for (int ky = 0; ky < layer.KernelSize; ky++)
                {
                    int sy = y + ky - radius; if (sy < 0 || sy >= height) continue;
                    for (int kx = 0; kx < layer.KernelSize; kx++)
                    {
                        int sx = x + kx - radius; if (sx < 0 || sx >= width) continue;
                        int source = (sy * width + sx) * layer.InputChannels;
                        int kernel = layer.WeightOffset + ((ky * layer.KernelSize + kx) * layer.InputChannels) * layer.OutputChannels + channel;
                        for (int input = 0; input < layer.InputChannels; input++) value += current[source + input] * weights[kernel + input * layer.OutputChannels];
                    }
                }
                if (layer.BiasOffset >= 0) value += weights[layer.BiasOffset + channel];
                if (layer.AlphaOffset >= 0) value = MathF.Max(value, 0) + weights[layer.AlphaOffset + channel] * MathF.Min(value, 0);
                if (!float.IsFinite(value)) throw new RenderContractException("NEURAL_OUTPUT_NONFINITE");
                output[(y * width + x) * layer.OutputChannels + channel] = value;
            }
            if (inspect) trace.Add(new(layer.Name, width, height, layer.OutputChannels, [.. output]));
            current = output;
        }
        var learned = new float[checked(width * height * 4)];
        for (int y = 0; y < height * 2; y++) for (int x = 0; x < width * 2; x++)
            learned[y * width * 2 + x] = current[((y / 2) * width + x / 2) * 4 + (y % 2) * 2 + x % 2] + weights[model.OutputBiasOffset];
        return new(inputY, learned, trace.ToArray());
    }

    private static float SampleY(float[] input, int width, int height, float x, float y)
    {
        x = Math.Clamp(x, 0, width - 1); y = Math.Clamp(y, 0, height - 1);
        int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y); float tx = x - left, ty = y - top;
        int right = Math.Min(left + 1, width - 1), bottom = Math.Min(top + 1, height - 1);
        float a = input[top * width + left], b = input[top * width + right], c = input[bottom * width + left], d = input[bottom * width + right];
        float upper = a + (b - a) * tx, lower = c + (d - c) * tx;
        return upper + (lower - upper) * ty;
    }
}
